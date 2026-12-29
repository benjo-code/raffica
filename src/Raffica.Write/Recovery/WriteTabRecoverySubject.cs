using System.Diagnostics;
using Raffica.Hosting.Recovery;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Editing;

namespace Raffica.Write.Recovery;

/// <summary>
/// A <see cref="WriteTab"/> as the snapshot writer sees it. The model lease is the runner's edit lease taken on the calling (pool) thread, the same one a save takes; the
/// state that forbids a copy (closed, only a prefix open, faulted, a save running) is read on the UI thread before the snapshot and again on the pool thread inside the lease.
/// The file is written by <see cref="DocxRecoverySnapshot"/>.
/// </summary>
/// <param name="tab">The tab.</param>
/// <param name="id">The id of the copy: null makes a new one; a restored copy passes its own id (see <see cref="AutosaveScheduler.Adopt"/>).</param>
/// <param name="saveRunning">Asks the window's save flow whether a save of the tab runs (null: only the editing session's saving flag).</param>
internal sealed class WriteTabRecoverySubject(WriteTab tab, string? id = null, Func<bool>? saveRunning = null) : IRecoverySubject
{
    public WriteTab Tab { get; } = tab ?? throw new ArgumentNullException(nameof(tab));

    public string Id { get; } = id ?? RecoveryStore.NewId();

    public string Title => Tab.Title;

    // A tab made from a restored copy has no path but remembers the old name: the next copy keeps it.
    public string? OriginalPath => Tab.Path ?? Tab.SuggestedSavePath;

    public object File => Tab.Docx;

    public long Revision => Tab.Docx.Model.Edits.Revision;

    public bool IsDirty => Tab.IsDirty;

    /// <summary>The early check, on the UI thread: everything, the save flow's own record of a running save included.</summary>
    public SnapshotSkip? CannotSnapshotNow
    {
        get
        {
            if (CannotSnapshotInLease is { } reason)
            {
                return reason;
            }

            if (Tab.Editor?.BlockedReason == EditBlockedReason.Faulted)
            {
                return SnapshotSkip.Faulted;
            }

            return saveRunning?.Invoke() == true ? SnapshotSkip.Saving : null;
        }
    }

    /// <summary>
    /// The check the snapshot repeats on its pool thread inside the lease. Every input is safe to read from any thread: <see cref="WriteTab.IsDisposed"/> is a volatile read,
    /// <see cref="DocxFile.IsPrefix"/> is a get-only property of a file object that is never changed, <c>Runner.IsFaulted</c> is a volatile read of the fault (the runner exists
    /// already: the lease was taken through it, so no pool thread creates it), <c>Editor</c> is a reference written once and <c>Editor.IsReadingModel</c> a volatile read of two counters (a save or a print snapshot reads the model: a copy is skipped as <see cref="SnapshotSkip.Saving"/> for both).
    /// The save flow's collection of running saves is deliberately not read here (the UI thread changes it); a save that has not yet reached <c>BeginSave</c> waits for the
    /// snapshot in <c>WriteSaveFlow</c> (<see cref="RecoverySnapshot.WhenIdleAsync"/>), and one that has is seen as <c>IsReadingModel</c>.
    /// </summary>
    public SnapshotSkip? CannotSnapshotInLease
    {
        get
        {
            if (Tab.IsDisposed)
            {
                return SnapshotSkip.Disposed;
            }

            if (Tab.Docx.IsPrefix)
            {
                return SnapshotSkip.Prefix;
            }

            if (Tab.Runner.IsFaulted)
            {
                return SnapshotSkip.Faulted;
            }

            return Tab.Editor is { IsReadingModel: true } ? SnapshotSkip.Saving : null;
        }
    }

    public IDisposable TakeModelLease() => Tab.Runner.PauseForEdit();

    public Task<SnapshotWrite> WriteAsync(string path, CancellationToken token) => WriteAsync(path, TakeModelLease, token);

    /// <summary><see cref="WriteAsync(string, CancellationToken)"/> with another way to take the lease (a test seam: it waits before it takes the real one).</summary>
    internal Task<SnapshotWrite> WriteAsync(string path, Func<IDisposable> takeLease, CancellationToken token) =>
        DocxRecoverySnapshot.WriteAsync(Tab.Docx, takeLease, () => CannotSnapshotInLease, () => Revision, path, token);
}

/// <summary>
/// The write of a recovery copy of a DOCX file: <c>DocxFile.SaveSnapshotAsync</c> (the save to another path of 4.1: atomic replace, and neither the origin, the stamp nor the
/// snapshot of the file change; nothing is marked saved; the blocks of the body that did not change since the last copy are not written again, so the lease is held for the
/// changed ones only) under the shared <see cref="ModelReadLease"/>, so the lease is taken and released by the writing (pool) thread around the read of the model only. The
/// revision is read inside the lease, so the revision recorded is the one written.
/// </summary>
internal static class DocxRecoverySnapshot
{
    /// <summary>Writes the copy to <paramref name="path"/>; a failed write throws, a state that forbids it inside the lease is <see cref="SnapshotWrite.Skipped"/>.</summary>
    /// <param name="docx">The file whose model is copied.</param>
    /// <param name="takeLease">Takes the model-read lease on the calling thread.</param>
    /// <param name="cannotInLease">Asked inside the lease, on the writing (pool) thread: it reads thread-safe state only, never a collection the UI thread changes.</param>
    /// <param name="revision">Reads the revision of the model, inside the lease.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="token">Ends the write.</param>
    public static async Task<SnapshotWrite> WriteAsync(DocxFile docx, Func<IDisposable> takeLease, Func<SnapshotSkip?> cannotInLease, Func<long> revision, string path, CancellationToken token)
    {
        var originalAfter = docx.AfterModelRead;
        try
        {
            var written = -1L;
            var held = new Stopwatch();
            var heldTime = TimeSpan.Zero;

            // Set before Attach, so it runs after the lease is released: the time between the take and here is the time the model was held.
            docx.AfterModelRead = () => heldTime = held.Elapsed;
            using (ModelReadLease.Attach(docx, takeLease, () =>
            {
                held.Restart();

                // The state may have changed between the check at the start and the lease (a fault, a save that started): checked again where nothing can change it.
                if (cannotInLease() is { } late)
                {
                    throw new SkipSignal(late);
                }

                written = revision();
            }))
            {
                await docx.SaveSnapshotAsync(path, token).ConfigureAwait(false);
            }

            return new SnapshotWrite(written, heldTime);
        }
        catch (SkipSignal signal)
        {
            return new SnapshotWrite(-1, TimeSpan.Zero, signal.Reason);
        }
        finally
        {
            docx.AfterModelRead = originalAfter;
        }
    }

    private sealed class SkipSignal(SnapshotSkip reason) : Exception("The snapshot was skipped.")
    {
        public SnapshotSkip Reason { get; } = reason;
    }
}
