using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets.Reading;

/// <summary>
/// An open file and the one thread that uses it. The worker reads the sheets step by step (<see cref="ReadSteps"/>), the one asked for first, and
/// makes edits and calculates in between: a job that can be done interrupts everything else, which then goes on where it was. The file and its model belong to the worker
/// alone; everybody else reads what it publishes, immutable objects that each step replaces. Every member may be used from any thread, and none waits for the worker.
/// A session can be opened with a hold: then nothing that follows the first screen is done before its frame was drawn, so that it does not compete with that frame
/// (<see cref="ReleaseRead"/>).
/// </summary>
/// <remarks>
/// The worker does the first of these that there is (<see cref="Choose"/>): a job; what is known of the cells in view; the formulas in view, once an edit or a missing
/// value asks for them; the next step of the read; the index of the texts, once something was edited or an edit was begun; the rest of the calculation; the colour rules. See the other parts of
/// this class.
/// </remarks>
internal sealed partial class WorkbookSession : IDisposable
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
    private readonly SessionSeams _seams;
    private readonly Func<double> _clock;
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Of the worker alone.
    private bool _isHandlerBroken;
    private bool _cannotIndexTexts;
    private XlsxFile? _workbookFile;
    private CsvFile? _textFile;
    private CsvOptions _options = new();
    private CsvImport? _import;
    private Workbook _workbook = null!;
    private CellStyles _styles = null!;
    private int _sheetsToRead;
    private volatile int _compactions;
    private volatile bool _hasReadAll;

    // What the worker does now, its end when something else comes first, and whether something was published that nobody was told of.
    private CancellationToken _token;
    private bool _isNews;

    // Written by the worker, read by everybody. The order of the writes is a promise, because nobody waits for the event: first the scene, then what says something
    // about it (_csv, and the failures before any later step), _outline after it and _status last. So who sees a complete outline sees every scene complete.
    private readonly ConcurrentDictionary<SheetId, SheetScene> _scenes = [];
    private readonly ConcurrentDictionary<SheetId, Exception> _failures = [];
    private volatile WorkbookOutline _outline = WorkbookOutline.Empty;

    // The sheets that were in an outline and then in none: an undo can bring each of them back, and somebody may still ask for one that is gone. Written before the outline
    // without the sheet, and never taken back.
    private readonly ConcurrentDictionary<SheetId, bool> _former = [];
    private volatile CsvDetails? _csv;
    private volatile Exception? _failure;

    // Under the gate, which nobody holds for longer than a few steps. The worker waits on it when it has nothing to do.
    private readonly object _gate = new();
    private readonly List<Job> _jobs = [];
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _interrupt;
    private Step _step;
    private SheetId _reading;
    private SheetId _wanted;
    private bool _isIdle;
    private bool _isDisposed;

    // Written by the worker: from where on the time of its step is not counted yet, and what the steps behind the last edit took.
    private long _countedFrom;
    private double _restMs;

    // Until then, by Environment.TickCount64, no read is picked; 0, or a time gone by, holds nothing back.
    private long _heldUntil;

    private WorkbookSession(
        CultureInfo culture, DateOnly today, Action<ReadStep>? beforeStep, Func<string, XlsxFile>? openWorkbook, TimeSpan restHold, SessionSeams? seams)
    {
        (_culture, _today, _beforeStep, _openWorkbook, Hold) = (culture, today, beforeStep, openWorkbook ?? (path => XlsxFile.Open(path)), restHold);
        _seams = seams ?? new SessionSeams();
        _clock = _seams.Clock ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
    }

    /// <summary>What the worker can do.</summary>
    private enum Step
    {
        None,
        Job,
        LookAtView,
        TellAboutView,
        CalculateView,
        CalculateEntered,
        AnswerRules,
        Read,
        IndexTexts,
        CalculateAll,
        PrepareRules,
    }

    /// <summary>
    /// Raised by the worker after each step of the read, each edit and change of a column, whatever it calculated and a failure; the state is there already, and the task of
    /// an edit or a changed column may have ended.
    /// A handler has to return at once (it posts to its own thread) and must not throw, or the session ends. After <see cref="Dispose"/> has returned it is not called
    /// any more. What happened before the handler was added has to be read.
    /// </summary>
    public event Action? Changed;

    /// <summary>The sheet that is shown first, <see cref="SheetId.None"/> when the workbook has no visible sheet of cells.</summary>
    public SheetId FirstSheet { get; private set; }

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
    /// cannot be read.
    /// </summary>
    internal bool HasReadAll => _hasReadAll;

    /// <summary>
    /// Whether the worker has nothing to do: nothing more to read, to calculate or to answer, until somebody asks for something. For a measurement, which must not take
    /// that work for its own, and for tests.
    /// </summary>
    internal bool IsIdle
    {
        get
        {
            lock (_gate)
            {
                return _isIdle && _jobs.Count == 0;
            }
        }
    }

    /// <summary>
    /// For a measurement, once the worker is idle: how long it was at work behind the scenes of the last edit (<see cref="EditReply.WorkerMs"/>) and because of it, in milliseconds
    /// of wall time. What it read of the file meanwhile is not in it. 0 before the first edit.
    /// </summary>
    internal double RestMs
    {
        get
        {
            lock (_gate)
            {
                return _restMs;
            }
        }
    }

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
    /// screen included, and can hold it back. <paramref name="openWorkbook"/> opens an XLSX file in place of <see cref="XlsxFile.Open(string, XlsxLimits?)"/>;
    /// <paramref name="seams"/> has the others.
    /// </summary>
    internal static async Task<WorkbookSession> OpenAsync(
        string path, bool isCsv, CsvOptions? csv, CultureInfo culture, DateOnly today, Action<ReadStep>? beforeStep, Func<string, XlsxFile>? openWorkbook, CancellationToken token,
        TimeSpan restHold = default, SessionSeams? seams = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(culture);
        token.ThrowIfCancellationRequested();

        var session = new WorkbookSession(culture, today, beforeStep, openWorkbook, restHold, seams) { _options = (csv ?? new CsvOptions()) with { FirstRows = ReadSteps.First } };
        return await session.StartAsync(path, isCsv, token).ConfigureAwait(false);
    }

    /// <summary>
    /// A new workbook with one empty sheet, its page A4 or <paramref name="letter"/>. It has no file until it is saved. The rest is as in
    /// <see cref="OpenAsync(string, bool, CsvOptions?, CultureInfo, DateOnly, CancellationToken)"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Excel does not take the name.</exception>
    public static Task<WorkbookSession> NewAsync(string sheetName, bool letter, CultureInfo culture, DateOnly today) => NewAsync(sheetName, letter, culture, today, RestHold, null);

    internal static async Task<WorkbookSession> NewAsync(string sheetName, bool letter, CultureInfo culture, DateOnly today, TimeSpan restHold, SessionSeams? seams)
    {
        ArgumentNullException.ThrowIfNull(sheetName);
        ArgumentNullException.ThrowIfNull(culture);
        var session = new WorkbookSession(culture, today, null, _ => XlsxFile.New(sheetName, letter), restHold, seams);
        return await session.StartAsync(string.Empty, isCsv: false, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Whether the workbook has the sheet now. One that was deleted can come back.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It never had such a sheet.</exception>
    public bool HasSheet(SheetId sheet) =>
        _outline.TrySheet(sheet, out _) || (_former.ContainsKey(sheet) ? false : throw new ArgumentOutOfRangeException(nameof(sheet)));

    /// <summary>The newest state of a sheet; null as long as nothing of it was read, and always for one that has no cells or is deleted.</summary>
    public SheetScene? Scene(SheetId sheet)
    {
        if (_scenes.TryGetValue(sheet, out var scene))
        {
            return scene;
        }

        CheckSheet(sheet);
        return null;
    }

    /// <summary>
    /// Why this sheet could not be read to its end, or null. Ask this in front of <see cref="Scene"/>: with a failure and no scene nothing of the sheet will ever be there.
    /// </summary>
    public Exception? FailureOf(SheetId sheet)
    {
        if (_failures.TryGetValue(sheet, out var failure))
        {
            return failure;
        }

        CheckSheet(sheet);
        return null;
    }

    /// <summary>
    /// Reads this sheet before all others from now on. One that is loaded or has no cells changes nothing but the wait for the first frame, which ends.
    /// </summary>
    public void Activate(SheetId sheet)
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
    /// Changes the type of a column of a text file, see <see cref="ColumnTypes"/>, once the whole file was read; the new scene and <see cref="Csv"/> are there when the
    /// task ends. It always ends: with <see cref="Dispose"/> it is cancelled, when the read failed it throws that failure, and a column or type that is not possible is
    /// an <see cref="ArgumentOutOfRangeException"/>. After the first edit no type is changed any more, as the edit could not be taken back then: the task is cancelled.
    /// The counts of the result are for the caller; the workbook in it belongs to the worker.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file is no text file.</exception>
    public Task<CsvRetype> SetColumnTypeAsync(int column, ColumnType type) => _csv is null
        ? throw new InvalidOperationException("Only a text file has columns with a type.")
        : Add(new Job<CsvRetype>(_outline.Sheets[0].Id, () => Retype(column, type)));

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
            _calculated.ForEach(calculated => calculated.TrySetCanceled(CancellationToken.None));
            _calculated.Clear();
            _stop.Cancel();
            Wake();
        }
    }

    private void CheckSheet(SheetId sheet) => _ = HasSheet(sheet);

    // For the worker, which has sheets that nobody knows of yet.
    private SheetScene? SceneOf(SheetId sheet) => _scenes.GetValueOrDefault(sheet);

    // Starts the worker, and ends with the first screen.
    private async Task<WorkbookSession> StartAsync(string path, bool isCsv, CancellationToken token)
    {
        Stopped = Task.Factory.StartNew(() => Run(path, isCsv), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await using (token.Register(() => CancelOpening(token)).ConfigureAwait(false))
        {
            await _opened.Task.ConfigureAwait(false);
        }

        return this;
    }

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
            if (FindJob() is not null)
            {
                // The rows it needs are there. Any other job waits for the read and must not disturb it: that of a text file would begin again.
                _interrupt?.Cancel();
            }

            // Who edits has seen the first frame, and the read that a job waits for must not wait for one.
            EndHold();
        }

        _seams.AfterAsked?.Invoke(job.Result);
        return job.Result;
    }

    // Under the gate.
    private void EndHold()
    {
        _heldUntil = 0;
        Wake();
    }

    // Under the gate.
    private void Wake()
    {
        _isIdle = false;
        Monitor.Pulse(_gate);
    }

    // Under the gate. The next job when it can end: they are done one after the other as they were given.
    private Job? FindJob() => _jobs.Count > 0 && CanEnd(_jobs[0]) ? _jobs[0] : null;

    // Under the gate. The sheet of a job can be deleted by one before it: then nothing will ever be read for it, and the job says so.
    private bool CanEnd(Job job) =>
        job.Sheet == SheetId.None ? job.Needs == EditNeeds.Sheet || !HasSheetsToRead
        : !_outline.TrySheet(job.Sheet, out _) || _failures.ContainsKey(job.Sheet)
        || (IsWhole(job.Sheet) && (job.Needs == EditNeeds.Sheet || !HasSheetsToRead));

    private bool IsWhole(SheetId sheet) => SceneOf(sheet)?.Sheet.IsComplete == true;

    // Under the gate or by the worker, as the next one.
    private bool HasSheetsToRead => _outline.Sheets.Any(HasRowsToRead);

    private bool HasRowsToRead(SheetId sheet) => _outline.TrySheet(sheet, out var entry) && HasRowsToRead(entry);

    private bool HasRowsToRead(SheetEntry sheet) => sheet.Kind == SheetKind.Cells && !_failures.ContainsKey(sheet.Id) && !IsWhole(sheet.Id);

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
            Kind = _workbookFile.Kind;
        }

        // For a text file too, which has two workbooks one after the other: the styles of all its workbooks are the same ones.
        _styles = new CellStyles(_workbook.Styles, _workbook.Theme, _culture);
        _sheetsToRead = _workbook.Sheets.Count(s => s.Kind == SheetKind.Cells);
        _outline = WorkbookOutline.Of(_workbook);
        BeginCalculation();
        FirstSheet = _workbook.FirstSheetToShow();
        _wanted = FirstSheet;
        if (FirstSheet != SheetId.None)
        {
            ReadOn(FirstSheet, _stop.Token);
        }

        // A small file, of which the worker takes no step any more. The caller sees what is there when it gets the session.
        _hasReadAll = _sheetsToRead == 0;
        _isNews = false;
    }

    /// <summary>Does what there is to do until the session is disposed.</summary>
    private void Work()
    {
        while (Next(out var step, out var job, out var sheet))
        {
            _countedFrom = Stopwatch.GetTimestamp();
            try
            {
                try
                {
                    Do(step, job, sheet);
                }
                catch (Exception) when (!_isHandlerBroken && !_stop.IsCancellationRequested)
                {
                    // What was entered is in the workbook, and must not go with the worker because of what comes behind it.
                    GiveUp(step);
                }

                // Outside the job: what a handler throws ends the session and is no failure of a change that was made.
                Tell();
                EndCalculation();
            }
            finally
            {
                EndStep();
            }
        }
    }

    private void Do(Step step, Job? job, SheetId sheet)
    {
        switch (step)
        {
            case Step.Job:
                job!.Run();
                break;
            case Step.Read:
                Read(sheet);
                break;
            case Step.LookAtView:
                LookAtView();
                break;
            case Step.TellAboutView:
                TellAboutView();
                break;
            case Step.IndexTexts:
                _workbook.Strings.IndexTexts(() => _token.IsCancellationRequested);
                break;
            case Step.PrepareRules:
                PrepareRules();
                break;
            case Step.CalculateEntered:
                CalculateEntered();
                break;
            case Step.AnswerRules:
                AnswerRules();
                break;
            default:
                Calculate(step == Step.CalculateAll);
                break;
        }
    }

    // Behind an exception that nobody expected. Whatever is given up here is not begun again at once, or the worker would do nothing else.
    private void GiveUp(Step step)
    {
        switch (step)
        {
            case Step.IndexTexts:
                _faultsBefore++;
                _cannotIndexTexts = true;
                break;
            case Step.PrepareRules:
                _faultsBefore++;
                _rulesDue.Clear();
                break;
            case Step.TellAboutView or Step.CalculateView or Step.CalculateEntered or Step.CalculateAll or Step.AnswerRules:
                GiveUpCalculation();
                break;
            default:
                _faultsBefore++;
                break;
        }

        SetStatus();
    }

    private void Read(SheetId sheet)
    {
        Exception? failure = null;
        try
        {
            ReadOn(sheet, _token);
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
            // The next step goes on where this one was.
            return;
        }
        catch (Exception ex)
        {
            failure = ex;

            // The calculator has to hear of it: what a change reaches through this sheet is never known.
            _isSheetNew = true;
        }

        lock (_gate)
        {
            // What comes from here on has nothing to interrupt.
            _reading = SheetId.None;
            if (failure is not null)
            {
                _failures[sheet] = failure;
                _failure ??= failure;
            }
        }

        _isNews = true;
        Tell();

        // No step is taken any more once every sheet was read to its end, so this happens once.
        if (failure is null && _sheetsToRead == 0)
        {
            CompactAfterLargeText();
            _hasReadAll = true;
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

        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        _compactions++;
    }

    /// <summary>Waits for something to do: a job that can be done, else what <see cref="Choose"/> says. False when the session is disposed.</summary>
    private bool Next(out Step step, out Job? job, out SheetId sheet)
    {
        lock (_gate)
        {
            while (!_isDisposed)
            {
                _shown = _view;
                (step, job, sheet) = (Step.Job, FindJob(), SheetId.None);
                if (job is not null)
                {
                    _jobs.Remove(job);
                    if (_failures.TryGetValue(job.Sheet, out var failure) && !IsWhole(job.Sheet))
                    {
                        job.Fail(failure);
                        continue;
                    }
                }
                else
                {
                    step = Choose(out sheet);
                    if (step == Step.None)
                    {
                        _isIdle = true;
                        Monitor.Wait(_gate);
                        continue;
                    }

                    // Only this waits for the first frame: every job that can end was taken above.
                    var held = _heldUntil - Environment.TickCount64;
                    if (held > 0)
                    {
                        Monitor.Wait(_gate, TimeSpan.FromMilliseconds(held));
                        continue;
                    }
                }

                (_step, _reading) = (step, sheet);
                _interrupt = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                _token = _interrupt.Token;
                return true;
            }
        }

        (step, job, sheet) = (Step.None, null, SheetId.None);
        return false;
    }

    /// <summary>What comes first when no job can be done. By the worker, under the gate.</summary>
    private Step Choose(out SheetId sheet)
    {
        sheet = HasRowsToRead(_wanted) ? _wanted : _outline.Sheets.FirstOrDefault(HasRowsToRead)?.Id ?? SheetId.None;
        if (_workbook.IsTruncated)
        {
            // What is missing has values that formulas would need, so nothing is calculated, and nothing can be edited.
            return sheet != SheetId.None ? Step.Read : Step.None;
        }

        return HasViewToLookAt() ? Step.LookAtView
            : HasViewToTell() ? Step.TellAboutView
            : _isViewDue && MayCalculate ? Step.CalculateView
            : IsByHand && _calculator?.HasEntered == true ? Step.CalculateEntered
            : HasRulesToAsk() ? Step.AnswerRules
            : sheet != SheetId.None ? (_rulesDue.Contains(_shown.Sheet) ? Step.PrepareRules : Step.Read)
            : (_isEdited || _isEditExpected) && !_cannotIndexTexts && !_workbook.Strings.IsIndexed ? Step.IndexTexts
            : HasFormulasToRead || (_isRestDue && MayCalculate) ? Step.CalculateAll
            : _rulesDue.Count > 0 ? Step.PrepareRules
            : Step.None;
    }

    private void EndStep()
    {
        lock (_gate)
        {
            if (_isEdited && _step != Step.Read)
            {
                _restMs += Stopwatch.GetElapsedTime(_countedFrom).TotalMilliseconds;
            }

            _interrupt?.Dispose();
            (_interrupt, _step, _reading) = (null, Step.None, SheetId.None);
        }
    }

    /// <summary>Reads the next rows of a sheet and publishes them.</summary>
    private void ReadOn(SheetId id, CancellationToken token)
    {
        // A text file has two steps: a read of a part of the rest would not know the types of its columns.
        var stopRow = _textFile is not null && Scene(id) is not null ? int.MaxValue : ReadSteps.Next(Scene(id)?.Sheet.LoadedRows ?? 0);
        _beforeStep?.Invoke(new ReadStep(id, stopRow, token));
        if (_textFile is not null && stopRow == int.MaxValue)
        {
            _import = _textFile.ReadRest(token);
            var isManual = _workbook.Calc.Manual;
            _workbook = _import.Workbook;
            SetCalc(isManual);

            // Somebody who asked for a calculation before has made an editor for the first screen. The calculation stays due.
            DropEditor();
            if (_workbook.IsTruncated)
            {
                (_isViewDue, _isRestDue, _isAsked) = (false, false, false);
            }
        }

        // Both workbooks of a text file have one sheet with the same id, as it is the first of each.
        var sheet = _workbook.Sheet(id);
        _workbookFile?.ReadRows(sheet, stopRow, token);

        // Blank lines at the end of the first screen of a text file have no cells, so that the rows of its cells are all that is sure to be read.
        PublishRead(sheet, sheet.IsLoaded ? int.MaxValue : _textFile is null ? stopRow : sheet.Cells.RowCount);
    }

    // What was read of a sheet, or read in another way.
    private void PublishRead(Worksheet sheet, int loadedRows)
    {
        var isDone = sheet.IsLoaded && Scene(sheet.Id)?.Sheet.IsComplete != true;

        // The calculator does not know its formulas yet, and may have others that lacked the sheet.
        _isSheetNew |= isDone;
        if (isDone)
        {
            AskAgainForUnknown();
        }

        PublishScene(sheet, loadedRows, preparesRules: true);
        _sheetsToRead -= isDone ? 1 : 0;
        _csv = _import is null ? null : CsvDetails.Of(_import, _options);
        _outline = _outline.With(sheet, _sheetsToRead == 0);
        SetStatus();
    }

    /// <summary>Puts a new scene in the place of the one of a sheet.</summary>
    /// <param name="preparesRules">Whether the colour rules are prepared before, as the first time; otherwise that is done behind it, and they go by the former values until then.</param>
    private void PublishScene(Worksheet sheet, int loadedRows, bool preparesRules)
    {
        _styles.Take();
        var before = SceneOf(sheet.Id);
        var captured = GridSheet.Capture(_workbook, sheet, loadedRows, before?.Sheet);
        var rules = ConditionalRules.For(captured, _styles, _today, before?.Rules);
        if (preparesRules)
        {
            // Only the end of the session interrupts this: it begins from the start again, and would never be done for somebody who holds an arrow key down.
            Prepare(rules, sheet.Id, _stop.Token);
        }

        if (rules.IsPrepared)
        {
            _rulesDue.Remove(sheet.Id);
        }
        else
        {
            _rulesDue.Add(sheet.Id);
        }

        _published[sheet.Id] = RevisionsOf(sheet);
        var scene = new SheetScene(captured, _styles, rules, sheet.Hyperlinks.Snapshot(), sheet.Formulas.Snapshot(), FactsOf(sheet.Id, captured, rules), _editor?.State ?? 0);
        _scenes[sheet.Id] = scene;
        _unshown.Remove(sheet.Id);
        _untold = Shown.Nothing;
        _isNews = true;
    }

    private CsvRetype Retype(int column, ColumnType type)
    {
        if (_import is null || (_editor is { } editor && (editor.State != 0 || editor.CanUndo || editor.CanRedo)))
        {
            throw new OperationCanceledException("The file was edited or saved.");
        }

        var retype = ColumnTypes.Set(_import, column, type, _stop.Token);

        // The one before no longer describes the cells, and neither do the editor and the calculator, which were not told.
        _import = retype.Import;
        DropEditor();
        PublishRead(_workbook.Sheets[0], int.MaxValue);
        return retype;
    }

    /// <summary>Says what was published since the last time.</summary>
    private void Tell()
    {
        if (!_isNews)
        {
            return;
        }

        _isNews = false;

        // Under the gate, so that no call is on its way when Dispose returns.
        lock (_gate)
        {
            if (!_isDisposed)
            {
                // What a handler throws ends the session, whatever the worker is doing.
                _isHandlerBroken = true;
                Changed?.Invoke();
                _isHandlerBroken = false;
            }
        }

        _seams.AfterPublish?.Invoke(_token);
    }

    /// <summary>What the worker is asked to change, which it can as soon as the sheet was read to its end; without a sheet (<see cref="SheetId.None"/>) at any time.</summary>
    private abstract class Job(SheetId sheet)
    {
        public SheetId Sheet { get; } = sheet;

        /// <summary>What has to be there besides.</summary>
        public EditNeeds Needs { get; init; }

        public abstract void Run();

        public abstract void Fail(Exception failure);

        public abstract void Cancel();
    }

    private sealed class Job<T>(SheetId sheet, Func<T> work) : Job(sheet)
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
