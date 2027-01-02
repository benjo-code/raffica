using System.Diagnostics;
using System.Globalization;
using Raffica.Hosting.Recovery;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets.Reading;

// The recovery copies. The worker only freezes the workbook, which takes next to no time; another thread writes what was frozen, and the user goes on.
internal sealed partial class WorkbookSession
{
    /// <summary>The saved state of a workbook that is in no file of the user: no edit and no undo leads to it.</summary>
    private const long InNoFile = -1;

    // Under the gate: ends the copy that was asked for, null without one.
    private CancellationTokenSource? _copyStop;

    // Of the worker alone: the write of the last copy.
    private Task _copy = Task.CompletedTask;

    // Written by the thread that wrote a copy.
    private long _copyTicks;

    /// <summary>
    /// How long the last copy took that was written or failed, from the moment the worker began it: the time it waited for the worker says nothing about the workbook. One that was given
    /// up does not count. Any thread.
    /// </summary>
    public TimeSpan CopyTime => TimeSpan.FromTicks(Volatile.Read(ref _copyTicks));

    /// <summary>
    /// Opens a recovery copy. The workbook has changes until it is saved, whatever is done or undone. The file is read into memory first, as the next copy of the same workbook takes
    /// its place. The rest is as in <see cref="OpenAsync(string, bool, Csv.CsvOptions?, CultureInfo, DateOnly, CancellationToken)"/>.
    /// </summary>
    public static Task<WorkbookSession> RestoreAsync(string path, CultureInfo culture, DateOnly today, CancellationToken token) => RestoreAsync(path, culture, today, RestHold, null, token);

    internal static async Task<WorkbookSession> RestoreAsync(string path, CultureInfo culture, DateOnly today, TimeSpan restHold, SessionSeams? seams, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(culture);
        token.ThrowIfCancellationRequested();
        var session = new WorkbookSession(culture, today, null, static copy => XlsxFile.Open(File.ReadAllBytes(copy)), restHold, seams)
        {
            _savedState = InNoFile,
            _status = EditStatus.Empty with { SavedState = InNoFile },
        };
        return await session.StartAsync(path, isCsv: false, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the workbook, as it is behind the edits that were sent before, into a file beside its own: a workbook also when it was read from a text file. It holds up no edit, and
    /// neither the file nor what is known of it is changed. A save and <see cref="Dispose"/> give it up; the task is cancelled then, once nothing writes any more.
    /// </summary>
    /// <param name="path">The target. Whatever is there is replaced, so it has to be one of the files of the recovery store.</param>
    /// <param name="token">Gives the copy up.</param>
    /// <returns>The state that was written, or why there is no copy: there are no changes, not everything was read, or another copy is being made.</returns>
    /// <exception cref="OperationCanceledException">The copy was given up. What was at the target is still there.</exception>
    public async Task<SnapshotWrite> WriteCopyAsync(string path, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        CancellationTokenSource stop;
        lock (_gate)
        {
            if (_isDisposed || _copyStop is not null)
            {
                return new SnapshotWrite(0, TimeSpan.Zero, _isDisposed ? SnapshotSkip.Disposed : SnapshotSkip.Busy);
            }

            _copyStop = stop = CancellationTokenSource.CreateLinkedTokenSource(token, _stop.Token);
        }

        try
        {
            // A copy that the worker has not come to yet ends at once. One that is being written ends when its thread does.
            var isTaken = 0;
            var job = new Job<Copy>(SheetId.None, () => Interlocked.Exchange(ref isTaken, 1) == 0 ? BeginCopy(path, stop.Token) : throw new OperationCanceledException());
            await using var giveUp = stop.Token.Register(() =>
            {
                if (Interlocked.Exchange(ref isTaken, 1) == 0)
                {
                    job.Cancel();
                }
            }).ConfigureAwait(false);
            var copy = await Add(job).ConfigureAwait(false);
            await copy.Written.ConfigureAwait(false);
            return copy.What;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && stop.IsCancellationRequested)
        {
            // The file it reads from was closed under it.
            throw new OperationCanceledException(ex.Message, ex, stop.Token);
        }
        finally
        {
            lock (_gate)
            {
                _copyStop = null;
            }

            stop.Dispose();
        }
    }

    private Copy BeginCopy(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var state = _editor?.State ?? 0;
        if (_workbook.IsTruncated || (_textFile is not null && _workbook.Sheets.Any(sheet => !sheet.IsLoaded)))
        {
            return new Copy(new SnapshotWrite(state, TimeSpan.Zero, SnapshotSkip.Prefix), Task.CompletedTask);
        }

        if (state == _savedState)
        {
            // Saved or taken back since somebody asked.
            return new Copy(new SnapshotWrite(state, TimeSpan.Zero, SnapshotSkip.Saving), Task.CompletedTask);
        }

        var from = Stopwatch.GetTimestamp();

        // As the first save of a text file does it. The text file stays the file of the workbook.
        _workbookFile ??= XlsxFile.From(_workbook);
        var frozen = _workbookFile.Freeze();
        var held = Stopwatch.GetElapsedTime(from);
        _copy = WriteAsync();
        return new Copy(new SnapshotWrite(state, held), _copy);

        async Task WriteAsync()
        {
            try
            {
                if (_seams.BeforeCopy is { } before)
                {
                    await Task.Run(() => before(token), token).ConfigureAwait(false);
                }

                await XlsxFile.WriteCopyAsync(frozen, path, token).ConfigureAwait(false);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    Volatile.Write(ref _copyTicks, Stopwatch.GetElapsedTime(from).Ticks);
                }
            }
        }
    }

    // The copy of what is about to be saved is of no use, and it takes the disk and the processor from the save. It needs the worker for nothing, so the worker can wait for it.
    private void EndCopy()
    {
        lock (_gate)
        {
            _copyStop?.Cancel();
        }

        _ = Task.WaitAny(_copy);
    }

    private sealed record Copy(SnapshotWrite What, Task Written);
}
