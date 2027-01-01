namespace Raffica.Hosting.Recovery;

/// <summary>Why a recovery copy is not written now.</summary>
internal enum SnapshotSkip
{
    /// <summary>The tab is closed.</summary>
    Disposed,

    /// <summary>Only the start of the document is open.</summary>
    Prefix,

    /// <summary>The editing session is faulted, so the model may not be what the user sees.</summary>
    Faulted,

    /// <summary>A save runs, or something else reads the model (a print snapshot).</summary>
    Saving,

    /// <summary>A snapshot of the same file is already running.</summary>
    Busy,
}

/// <summary>What one write of a copy by a subject did.</summary>
/// <param name="Revision">The revision of the model that was written, read while the model was held.</param>
/// <param name="Held">How long the model was held.</param>
/// <param name="Skipped">The reason nothing was written; null when the copy was written.</param>
internal readonly record struct SnapshotWrite(long Revision, TimeSpan Held, SnapshotSkip? Skipped = null);

/// <summary>
/// What the snapshot writer needs of a tab (a seam: each app has its own, the tests use a small stand-in). <b>Threading precondition:</b> <see cref="RecoverySnapshot.WriteAsync"/> is
/// called on the UI thread, where the start of a save and the start of a snapshot are serialized; everything here but <see cref="WriteAsync"/> is read there.
/// </summary>
internal interface IRecoverySubject
{
    /// <summary>The id of the copy of this tab (32 lower-case hex digits), stable for the tab's life.</summary>
    string Id { get; }

    /// <summary>The tab's title (a file name or "Untitled").</summary>
    string Title { get; }

    /// <summary>The file the tab is bound to; null for an untitled document.</summary>
    string? OriginalPath { get; }

    /// <summary>Whether the model has unsaved changes.</summary>
    bool IsDirty { get; }

    /// <summary>The revision of the model.</summary>
    long Revision { get; }

    /// <summary>The object whose model is copied: there is one writer of a copy per object at a time.</summary>
    object File { get; }

    /// <summary>The reason no copy can be made now, or null.</summary>
    SnapshotSkip? CannotSnapshotNow { get; }

    /// <summary>How long the scheduler waits at least between the end of a copy and the next one; asked anew at each beat. Zero, so none, for a tab whose copies cost next to nothing.</summary>
    TimeSpan MinimumPause => TimeSpan.Zero;

    /// <summary>
    /// Writes the model to <paramref name="path"/> (the folder exists) and says which revision it was. Called after the folder work of the snapshot, on whatever thread that
    /// left; the subject takes the hold on its model itself and, while it holds it, checks once more that a copy can be made (<see cref="SnapshotWrite.Skipped"/> then). A write
    /// that fails throws and leaves a previous file at <paramref name="path"/> as it was.
    /// </summary>
    Task<SnapshotWrite> WriteAsync(string path, CancellationToken token);
}
