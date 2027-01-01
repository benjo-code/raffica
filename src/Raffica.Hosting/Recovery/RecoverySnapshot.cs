using System.Diagnostics;
using System.Runtime.CompilerServices;
namespace Raffica.Hosting.Recovery;

/// <summary>What one snapshot did.</summary>
internal abstract record SnapshotResult
{
    private SnapshotResult()
    {
    }

    /// <summary>A copy was written.</summary>
    /// <param name="Revision">The revision of the model that was written (read while the model was held).</param>
    /// <param name="LeaseHeld">How long the model was held.</param>
    /// <param name="Total">How long the whole snapshot took.</param>
    public sealed record Written(long Revision, TimeSpan LeaseHeld, TimeSpan Total) : SnapshotResult;

    /// <summary>Nothing was written, for the reason.</summary>
    public sealed record Skipped(SnapshotSkip Reason) : SnapshotResult;

    /// <summary>The copy could not be written; a previous copy of the id is untouched. The exception is kept for the caller and never shown.</summary>
    public sealed record Failed(Exception Error) : SnapshotResult;
}

/// <summary>
/// Writes the recovery copy of one tab: the subject writes the file at <see cref="RecoveryStore.CopyPathOf"/> (<see cref="IRecoverySubject.WriteAsync"/>, which holds its own model
/// while it reads it), and this class then writes the sidecar.
/// </summary>
/// <remarks>
/// <b>One writer per file.</b> A snapshot and a user save of a file may share state that has no gate of its own (the hooks of a DOCX file, the lease of its runner). So
/// <see cref="WriteAsync"/> must be called on the UI thread, where the start of a save and the start of a snapshot are serialized: it marks the file "snapshot in flight"
/// synchronously, before its first await, and clears the mark in <c>finally</c>. A second snapshot of the same file meanwhile is <see cref="SnapshotSkip.Busy"/>; a save
/// awaits <see cref="WhenIdleAsync"/> (and re-checks <see cref="IsRunning"/> with no await in between) before it starts, so the two never overlap. The
/// mark is a <see cref="ConditionalWeakTable{TKey, TValue}"/> keyed by <see cref="IRecoverySubject.File"/>, so it dies with the file.
/// <para>
/// <b>Write order and failure.</b> The copy first, the sidecar second; the sidecar is the commit marker (the listing ignores a copy without one, because a live instance may be
/// between the two writes). Later copies: the file is replaced atomically and the old sidecar beside it stays listable and openable (only its size and time are older); a failed
/// write of the copy touches neither file. First copy: when the sidecar write fails after the copy was written, this call deletes the file it created (best effort, silent), so no orphan
/// stays in a running process. A crash in the milliseconds between the two writes of a first copy loses only that first copy and leaves an orphan file; that is a known limit.
/// The failure is returned, never thrown.
/// </para>
/// </remarks>
internal static class RecoverySnapshot
{
    private static readonly ConditionalWeakTable<object, InFlight> s_inFlight = [];
    private static readonly Lock s_gate = new();
    private static (int Id, DateTimeOffset Started)? s_self;

    private static Func<(int Id, DateTimeOffset Started)> s_readSelf = DefaultReadSelf;

    /// <summary>Test seam: reads the identity of this process (id and start time); setting it forgets what was cached.</summary>
    internal static Func<(int Id, DateTimeOffset Started)> ReadSelf
    {
        get => s_readSelf;
        set
        {
            lock (s_gate)
            {
                s_readSelf = value;
                s_self = null;
            }
        }
    }

    /// <summary>Whether a snapshot of the file is in flight.</summary>
    public static bool IsRunning(object file)
    {
        ArgumentNullException.ThrowIfNull(file);
        lock (s_gate)
        {
            return s_inFlight.TryGetValue(file, out _);
        }
    }

    /// <summary>
    /// A task that completes when no snapshot of the file is in flight (at once when none is). Await it. Only a window that has closed may wait on it, for a moment and once the write was
    /// told to end: nothing runs behind an await when the app ends with the window. The write needs nothing of the UI thread.
    /// </summary>
    public static Task WhenIdleAsync(object file)
    {
        ArgumentNullException.ThrowIfNull(file);
        lock (s_gate)
        {
            return s_inFlight.TryGetValue(file, out var running) ? running.Done.Task : Task.CompletedTask;
        }
    }

    /// <summary>Writes the copy. Call it on the UI thread (see the remarks of the type); the subject writes off it.</summary>
    public static async Task<SnapshotResult> WriteAsync(IRecoverySubject subject, RecoveryStore store, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(store);
        if (subject.CannotSnapshotNow is { } skip)
        {
            return new SnapshotResult.Skipped(skip);
        }

        var file = subject.File;
        var mark = new InFlight();
        lock (s_gate)
        {
            if (s_inFlight.TryGetValue(file, out _))
            {
                return new SnapshotResult.Skipped(SnapshotSkip.Busy);
            }

            s_inFlight.Add(file, mark);
        }

        try
        {
            return await WriteMarkedAsync(subject, store, token).ConfigureAwait(false);
        }
        finally
        {
            lock (s_gate)
            {
                s_inFlight.Remove(file);
            }

            mark.Done.TrySetResult();
        }
    }

    private static async Task<SnapshotResult> WriteMarkedAsync(IRecoverySubject subject, RecoveryStore store, CancellationToken token)
    {
        var total = Stopwatch.StartNew();
        var copyWritten = false;
        var hadSidecar = false;
        var id = subject.Id;
        try
        {
            // Everything that can fail before the model is read comes first, on a pool thread: the identity of this process (the first time it is a process query), the folder
            // and the look at the sidecar are file system and operating system calls the UI thread need not wait for. The in-flight mark was set before this point, by the UI thread.
            var (pid, started, path, existing) = await Task.Run(() =>
            {
                var self = Self();
                store.EnsureFolder();
                return (self.Id, self.Started, store.CopyPathOf(id), store.SidecarExists(id));
            }, CancellationToken.None).ConfigureAwait(false);
            hadSidecar = existing;
            var write = await subject.WriteAsync(path, token).ConfigureAwait(false);
            if (write.Skipped is { } late)
            {
                return new SnapshotResult.Skipped(late);
            }

            copyWritten = true;
            var entry = new RecoveryEntry(id, subject.Title, subject.OriginalPath, DateTimeOffset.Now, new FileInfo(path).Length, pid, started);
            await store.WriteSidecarAsync(entry).ConfigureAwait(false);
            return new SnapshotResult.Written(write.Revision, write.Held, total.Elapsed);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (copyWritten && !hadSidecar)
            {
                // This call created the copy and no sidecar commits it: take it away again (silent; a later copy of the id starts clean).
                store.Delete(id);
            }

            return new SnapshotResult.Failed(ex);
        }
    }

    // The identity of this process, read at the first snapshot (never at start) and cached only when the read worked, so a read that threw is tried again next time.
    private static (int Id, DateTimeOffset Started) Self()
    {
        lock (s_gate)
        {
            return s_self ??= s_readSelf();
        }
    }

    private static (int Id, DateTimeOffset Started) DefaultReadSelf()
    {
        using var process = Process.GetCurrentProcess();
        return (Environment.ProcessId, new DateTimeOffset(process.StartTime));
    }

    private sealed class InFlight
    {
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
