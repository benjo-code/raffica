using System.Globalization;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets.Reading;

/// <summary>
/// An open file and the one thread that uses it. The worker reads the sheets step by step (<see cref="ReadSteps"/>), the one asked for first, and answers questions in
/// between: a job that can be answered interrupts the read, which then goes on where it was. The file and its model belong to the worker alone; everybody else reads
/// what it publishes, immutable objects that each step replaces. Every member may be used from any thread, and none waits for the worker.
/// A session can be opened with a hold: then what follows the first screen is not read before its frame was drawn, so that the read does not compete with that
/// frame (<see cref="ReleaseRead"/>).
/// </summary>
internal sealed class WorkbookSession : IDisposable
{
    /// <summary>From this many texts of the pool and rows together, the heap is compacted when a text file was read to its end. A workbook never causes it.</summary>
    internal const int CompactFrom = 200_000;

    /// <summary>
    /// How long the app's sessions wait at most for the first frame before they read on by themselves: the file of a tab that is never drawn is read all the same.
    /// </summary>
    internal static readonly TimeSpan RestHold = TimeSpan.FromMilliseconds(500);

    private readonly CultureInfo _culture;
    private readonly DateOnly _today;
    private readonly Action<ReadStep>? _beforeStep;
    private readonly Func<string, XlsxFile> _openWorkbook;
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Of the worker alone.
    private XlsxFile? _workbookFile;
    private CsvFile? _textFile;
    private CsvOptions _options = new();
    private CsvImport? _import;
    private Workbook _workbook = null!;
    private CellStyles _styles = null!;
    private int _sheetsToRead;
    private volatile int _compactions;
    private volatile bool _hasReadAll;

    // Written by the worker, read by everybody. The order of the writes is a promise, because nobody waits for the event: first the scene, then what says something
    // about it (_csv, and the failures before any later step), and _outline last. So who sees a complete outline sees every scene complete.
    private SheetScene?[] _scenes = [];
    private Exception?[] _failures = [];
    private volatile WorkbookOutline _outline = WorkbookOutline.Empty;
    private volatile CsvDetails? _csv;
    private volatile Exception? _failure;

    // Under the gate, which nobody holds for longer than a few steps. The worker waits on it when it has nothing to do.
    private readonly object _gate = new();
    private readonly List<Job> _jobs = [];
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _interrupt;
    private int _reading = -1;
    private int _wanted;
    private bool _isDisposed;

    // Until then, by Environment.TickCount64, no read is picked; 0, or a time gone by, holds nothing back.
    private long _heldUntil;

    private WorkbookSession(CultureInfo culture, DateOnly today, Action<ReadStep>? beforeStep, Func<string, XlsxFile>? openWorkbook, TimeSpan restHold) =>
        (_culture, _today, _beforeStep, _openWorkbook, Hold) = (culture, today, beforeStep, openWorkbook ?? (path => XlsxFile.Open(path)), restHold);

    /// <summary>
    /// Raised by the worker after each step, each change of a column and a failure; the state is there already, and the task of a changed column may have ended.
    /// A handler has to return at once (it posts to its own thread) and must not throw, or the session ends. After <see cref="Dispose"/> has returned it is not called
    /// any more. What happened before the handler was added has to be read.
    /// </summary>
    public event Action? Changed;

    /// <summary>The sheet that is shown first, -1 when the workbook has no visible sheet of cells.</summary>
    public int FirstSheet { get; private set; } = -1;

    public WorkbookOutline Outline => _outline;

    /// <summary>What was found out about a text file; null for a workbook.</summary>
    public CsvDetails? Csv => _csv;

    /// <summary>
    /// Why a sheet could not be read to its end: the first such exception, as the library threw it. The rows that are shown stay, those behind them are never loaded,
    /// and the other sheets are read nevertheless (<see cref="FailureOf"/>).
    /// </summary>
    public Exception? Failure => _failure;

    /// <summary>For tests: how long the session waits at most for the first frame.</summary>
    internal TimeSpan Hold { get; }

    /// <summary>For tests: how often the heap was compacted (<see cref="CompactFrom"/>).</summary>
    internal int Compactions => _compactions;

    /// <summary>
    /// Whether every sheet of cells was read to its end and what follows that is over too (<see cref="CompactFrom"/>). Nothing is raised for it, and it stays false when a sheet
    /// cannot be read. For a measurement, which must not take the work of the read for its own.
    /// </summary>
    internal bool HasReadAll => _hasReadAll;

    /// <summary>Ends when the worker has stopped and the file is closed.</summary>
    internal Task Stopped { get; private set; } = Task.CompletedTask;

    /// <summary>For tests: the model, once the worker is done with it.</summary>
    internal Workbook StoppedWorkbook => Stopped.IsCompleted ? _workbook : throw new InvalidOperationException("The workbook belongs to the worker.");

    /// <summary>
    /// Opens a file on a thread of its own and ends with the first screen of the first sheet to show. Throws what the libraries throw; the file is closed then.
    /// A cancellation ends the task at once, and the worker closes the file as soon as it can; after the end of the task it has no effect.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="isCsv">Whether it is a delimited text file and not an XLSX file.</param>
    /// <param name="csv">What the user chose about a text file, and nothing that was only detected. Null: nothing. The number of rows of the first screen is not taken from it.</param>
    /// <param name="culture">The region whose number and date formats are shown.</param>
    /// <param name="today">The day the colour rules about dates go by.</param>
    /// <param name="token">Cancels the opening.</param>
    public static Task<WorkbookSession> OpenAsync(string path, bool isCsv, CsvOptions? csv, CultureInfo culture, DateOnly today, CancellationToken token) =>
        OpenAsync(path, isCsv, csv, culture, today, null, null, token);

    /// <summary>
    /// With <paramref name="restHold"/> the read behind the first screen waits for <see cref="ReleaseRead"/>, at most that long from the first screen on; the app
    /// gives <see cref="RestHold"/>, zero waits for nothing. For tests: <paramref name="beforeStep"/> is called by the worker in front of each step, the first
    /// screen included, and can hold it back. <paramref name="openWorkbook"/> opens an XLSX file in place of <see cref="XlsxFile.Open(string, XlsxLimits?)"/>.
    /// </summary>
    internal static async Task<WorkbookSession> OpenAsync(
        string path, bool isCsv, CsvOptions? csv, CultureInfo culture, DateOnly today, Action<ReadStep>? beforeStep, Func<string, XlsxFile>? openWorkbook, CancellationToken token,
        TimeSpan restHold = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(culture);
        token.ThrowIfCancellationRequested();

        var session = new WorkbookSession(culture, today, beforeStep, openWorkbook, restHold) { _options = (csv ?? new CsvOptions()) with { FirstRows = ReadSteps.First } };
        session.Stopped = Task.Factory.StartNew(() => session.Run(path, isCsv), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        using (token.Register(() => session.CancelOpening(token)))
        {
            await session._opened.Task.ConfigureAwait(false);
        }

        return session;
    }

    /// <summary>The newest state of a sheet; null as long as nothing of it was read, and always for one that has no cells.</summary>
    public SheetScene? Scene(int sheet)
    {
        CheckSheet(sheet);
        return Volatile.Read(ref _scenes[sheet]);
    }

    /// <summary>
    /// Why this sheet could not be read to its end, or null. Ask this in front of <see cref="Scene"/>: with a failure and no scene nothing of the sheet will ever be there.
    /// </summary>
    public Exception? FailureOf(int sheet)
    {
        CheckSheet(sheet);
        return Volatile.Read(ref _failures[sheet]);
    }

    /// <summary>
    /// Reads this sheet before all others from now on. One that is loaded or has no cells changes nothing but the wait for the first frame, which ends.
    /// </summary>
    public void Activate(int sheet)
    {
        CheckSheet(sheet);
        lock (_gate)
        {
            // Somebody is at work: the frame of another sheet may never be drawn.
            EndHold();
            _wanted = sheet;
            if (_reading != sheet && HasRowsToRead(sheet))
            {
                _interrupt?.Cancel();
            }
        }
    }

    /// <summary>
    /// The formula of a cell without its equals sign, null for a cell that has none; a text file and a sheet without cells have none at all. For a row that is not
    /// shown yet the task waits until it is. It always ends: with <see cref="Dispose"/> it is cancelled, and when the read of the sheet failed before that row it throws
    /// that failure. A cell outside a sheet of a workbook is an <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public Task<string?> FormulaAsync(int sheet, CellRef cell)
    {
        CheckSheet(sheet);
        return _csv is not null || _outline.Sheets[sheet].Kind != SheetKind.Cells
            ? Task.FromResult<string?>(null)
            : Add(new Job<string?>(sheet, cell.Row, () => _workbook.Sheets[sheet].FormulaText(cell)));
    }

    /// <summary>
    /// Changes the type of a column of a text file, see <see cref="ColumnTypes"/>, once the whole file was read; the new scene and <see cref="Csv"/> are there when the
    /// task ends. It always ends: with <see cref="Dispose"/> it is cancelled, when the read failed it throws that failure, and a column or type that is not possible is
    /// an <see cref="ArgumentOutOfRangeException"/>. The counts of the result are for the caller; the workbook in it belongs to the worker.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file is no text file.</exception>
    public Task<CsvRetype> SetColumnTypeAsync(int column, ColumnType type) => _csv is null
        ? throw new InvalidOperationException("Only a text file has columns with a type.")
        : Add(new Job<CsvRetype>(0, int.MaxValue, () => Retype(column, type)));

    /// <summary>
    /// The first frame is drawn, so the rest is read from now on. A session without a hold, one that was released and a disposed one ignore it.
    /// </summary>
    internal void ReleaseRead()
    {
        lock (_gate)
        {
            EndHold();
        }
    }

    /// <summary>Returns at once; what waits is cancelled, and the worker closes the file when it stops (<see cref="Stopped"/>). What was published can be read on.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _jobs.ForEach(job => job.Cancel());
            _jobs.Clear();
            _stop.Cancel();
            Monitor.Pulse(_gate);
        }
    }

    private void CheckSheet(int sheet) => ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sheet, (uint)_scenes.Length, nameof(sheet));

    private void CancelOpening(CancellationToken token)
    {
        // The session is the caller's when the file was opened before.
        if (_opened.TrySetCanceled(token))
        {
            Dispose();
        }
    }

    private Task<T> Add<T>(Job<T> job)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                job.Cancel();
                return job.Result;
            }

            _jobs.Add(job);
            if (CanEnd(job))
            {
                // The rows it needs are there. Any other job waits for the read and must not disturb it: that of a text file would begin again.
                _interrupt?.Cancel();
                Monitor.Pulse(_gate);
            }
            else
            {
                // And the read must not wait for a frame.
                EndHold();
            }

            return job.Result;
        }
    }

    // Under the gate.
    private void EndHold()
    {
        _heldUntil = 0;
        Monitor.Pulse(_gate);
    }

    // Under the gate.
    private bool CanEnd(Job job) => _failures[job.Sheet] is not null || IsShown(job.Sheet, job.Row);

    private bool IsShown(int sheet, int row) => Scene(sheet)?.Sheet is { } shown && (shown.IsComplete || shown.LoadedRows > row);

    // Under the gate.
    private bool HasRowsToRead(int sheet) => _outline.Sheets[sheet].Kind == SheetKind.Cells && _failures[sheet] is null && Scene(sheet)?.Sheet.IsComplete != true;

    private void Run(string path, bool isCsv)
    {
        try
        {
            try
            {
                Open(path, isCsv);
            }
            catch (Exception ex)
            {
                CloseFile();
                _opened.TrySetException(ex);
                return;
            }

            // Before anybody has the session, so that no release can be overwritten.
            _heldUntil = Environment.TickCount64 + (long)Hold.TotalMilliseconds;
            _opened.TrySetResult();
            Work();
        }
        finally
        {
            // Also when a handler of the event threw: nobody may wait for a worker that is gone.
            Dispose();
            CloseFile();
            _stop.Dispose();
        }
    }

    private void CloseFile()
    {
        _workbookFile?.Dispose();
        _textFile?.Dispose();
    }

    private void Open(string path, bool isCsv)
    {
        if (isCsv)
        {
            _textFile = CsvFile.Open(path, _options);
            _import = _textFile.ReadFirstScreen();
            _workbook = _import.Workbook;
        }
        else
        {
            _workbookFile = _openWorkbook(path);
            _workbook = _workbookFile.Workbook;
        }

        // For a text file too, which has two workbooks one after the other: the styles of all its workbooks are the same ones.
        _styles = new CellStyles(_workbook.Styles, _workbook.Theme, _culture);
        _scenes = new SheetScene?[_workbook.Sheets.Count];
        _failures = new Exception?[_workbook.Sheets.Count];
        _sheetsToRead = _workbook.Sheets.Count(s => s.Kind == SheetKind.Cells);
        _outline = WorkbookOutline.Of(_workbook);
        FirstSheet = _workbook.FirstSheetToShow();
        _wanted = Math.Max(0, FirstSheet);
        if (FirstSheet >= 0)
        {
            ReadOn(FirstSheet, _stop.Token);
        }

        // A small file, of which the worker takes no step any more.
        _hasReadAll = _sheetsToRead == 0;
    }

    /// <summary>Answers the jobs and reads the rest until the session is disposed.</summary>
    private void Work()
    {
        while (Next(out var job, out var sheet, out var token))
        {
            if (job is not null)
            {
                // Outside the job: what a handler throws ends the session and is no failure of a change that was made. Only a changed column has another import.
                var import = _import;
                job.Run();
                if (!ReferenceEquals(_import, import))
                {
                    RaiseChanged();
                }

                continue;
            }

            Exception? failure = null;
            try
            {
                ReadOn(sheet, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The next step goes on where this one was.
                continue;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                EndRead();
            }

            if (failure is not null)
            {
                lock (_gate)
                {
                    Volatile.Write(ref _failures[sheet], failure);
                    _failure ??= failure;
                }
            }

            RaiseChanged();

            // No step is taken any more once every sheet was read to its end, so this happens once.
            if (failure is null && _sheetsToRead == 0)
            {
                CompactAfterLargeText();
                _hasReadAll = true;
            }
        }
    }

    /// <summary>
    /// The read of a large text file leaves the heap far larger than what is kept: this gives the rest back to the system. It stops every thread for a moment, so it is made
    /// once, outside the gate, never on the way to the first screen (<see cref="Open"/>) and not for a small file, which must not be held up by it. The read of a large
    /// workbook leaves too little behind for that.
    /// </summary>
    private void CompactAfterLargeText()
    {
        if (_textFile is null || _workbook.Strings.Count + _workbook.Sheets[0].Cells.RowCount < CompactFrom)
        {
            return;
        }

        Raffica.Fonts.TmpTrace.Mark("before compaction " + Raffica.Fonts.TmpTrace.Memory() + $" ws={Environment.WorkingSet / 1048576.0:0.0}");
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Raffica.Fonts.TmpTrace.Mark("after compaction " + Raffica.Fonts.TmpTrace.Memory() + $" ws={Environment.WorkingSet / 1048576.0:0.0}");
        _compactions++;
    }

    /// <summary>Waits for something to do: a job that can be answered, else the sheet to read on. False when the session is disposed.</summary>
    private bool Next(out Job? job, out int sheet, out CancellationToken token)
    {
        lock (_gate)
        {
            while (!_isDisposed)
            {
                (job, sheet, token) = (_jobs.Find(CanEnd), -1, default);
                if (job is not null)
                {
                    _jobs.Remove(job);
                    if (_failures[job.Sheet] is { } failure && !IsShown(job.Sheet, job.Row))
                    {
                        job.Fail(failure);
                        continue;
                    }

                    return true;
                }

                sheet = HasRowsToRead(_wanted) ? _wanted : Enumerable.Range(0, _scenes.Length).FirstOrDefault(HasRowsToRead, -1);
                if (sheet >= 0)
                {
                    // Only the read waits for the first frame: every job that can end was taken above.
                    var held = _heldUntil - Environment.TickCount64;
                    if (held > 0)
                    {
                        Monitor.Wait(_gate, TimeSpan.FromMilliseconds(held));
                        continue;
                    }

                    _reading = sheet;
                    _interrupt = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    token = _interrupt.Token;
                    return true;
                }

                Monitor.Wait(_gate);
            }
        }

        (job, sheet, token) = (null, -1, default);
        return false;
    }

    private void EndRead()
    {
        lock (_gate)
        {
            _interrupt?.Dispose();
            (_interrupt, _reading) = (null, -1);
        }
    }

    /// <summary>Reads the next rows of a sheet and publishes them.</summary>
    private void ReadOn(int index, CancellationToken token)
    {
        // A text file has two steps: a read of a part of the rest would not know the types of its columns.
        var stopRow = _textFile is not null && Scene(index) is not null ? int.MaxValue : ReadSteps.Next(Scene(index)?.Sheet.LoadedRows ?? 0);
        _beforeStep?.Invoke(new ReadStep(index, stopRow, token));
        Raffica.Fonts.TmpTrace.Mark($"read begins, to row {stopRow}");
        if (_textFile is not null && stopRow == int.MaxValue)
        {
            _import = _textFile.ReadRest(token);
            _workbook = _import.Workbook;
        }

        var sheet = _workbook.Sheets[index];
        _workbookFile?.ReadRows(sheet, stopRow, token);

        Raffica.Fonts.TmpTrace.Mark($"read done, to row {stopRow}");

        // Blank lines at the end of the first screen of a text file have no cells, so that the rows of its cells are all that is sure to be read.
        Publish(sheet, sheet.IsLoaded ? int.MaxValue : _textFile is null ? stopRow : sheet.Cells.RowCount);
    }

    private void Publish(Worksheet sheet, int loadedRows)
    {
        var captured = GridSheet.Capture(_workbook, sheet, loadedRows);
        var rules = new ConditionalRules(captured, _styles, _today);

        // Only the end of the session interrupts this: it begins from the start again, and would never be done for somebody who holds an arrow key down.
        rules.Prepare(_stop.Token);
        var scene = new SheetScene(captured, _styles, rules, [.. sheet.Hyperlinks]);
        _sheetsToRead -= sheet.IsLoaded && Scene(sheet.Index)?.Sheet.IsComplete != true ? 1 : 0;
        Volatile.Write(ref _scenes[sheet.Index], scene);
        _csv = _import is null ? null : CsvDetails.Of(_import, _options);
        _outline = _outline.With(sheet, _sheetsToRead == 0);
    }

    private CsvRetype Retype(int column, ColumnType type)
    {
        var retype = ColumnTypes.Set(_import!, column, type, _stop.Token);

        // The one before no longer describes the cells.
        _import = retype.Import;
        Publish(_workbook.Sheets[0], int.MaxValue);
        return retype;
    }

    private void RaiseChanged()
    {
        // Under the gate, so that no call is on its way when Dispose returns.
        lock (_gate)
        {
            if (!_isDisposed)
            {
                Changed?.Invoke();
            }
        }
    }

    /// <summary>A question to the worker, which it can answer when the row is shown; <see cref="int.MaxValue"/> stands for the whole sheet.</summary>
    private abstract class Job(int sheet, int row)
    {
        public int Sheet { get; } = sheet;

        public int Row { get; } = row;

        public abstract void Run();

        public abstract void Fail(Exception failure);

        public abstract void Cancel();
    }

    private sealed class Job<T>(int sheet, int row, Func<T> work) : Job(sheet, row)
    {
        // The worker must not run what its caller does with the result.
        private readonly TaskCompletionSource<T> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<T> Result => _result.Task;

        public override void Run()
        {
            try
            {
                _result.SetResult(work());
            }
            catch (OperationCanceledException)
            {
                Cancel();
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        public override void Fail(Exception failure) => _result.TrySetException(failure);

        public override void Cancel() => _result.TrySetCanceled(CancellationToken.None);
    }
}
