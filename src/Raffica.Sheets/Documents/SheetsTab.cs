using Avalonia.Threading;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Documents;

/// <summary>An open file: its session, the sheet that is shown and the page that shows it. It owns the session and belongs to the UI thread, on which all its events come.</summary>
internal sealed class SheetsTab : IDisposable
{
    private readonly SessionOpener _open;
    private readonly Dispatcher _dispatcher;

    // The places of the sheets that are not shown, as the view gave them: they hold more than their numbers say.
    private readonly Dictionary<int, GridPosition> _positions = [];

    private Arrivals _arrivals;
    private CancellationTokenSource? _reopening;

    // Whose cells the view has.
    private (WorkbookSession Session, int Sheet)? _shown;

    // What the last Changed was about.
    private (SheetScene? Scene, WorkbookOutline Outline, CsvDetails? Csv) _told;
    private bool _isFailureTold;
    private bool _isDisposed;

    /// <param name="path">A full path.</param>
    /// <param name="session">Has its first screen. The tab ends it.</param>
    /// <param name="open">Reads the file again.</param>
    /// <param name="shaper">Shapes the text of the cells; all pages of a thread share one.</param>
    public SheetsTab(string path, WorkbookSession session, SessionOpener open, TextShaper shaper)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(open);
        Path = path;
        _open = open;
        Chip = new DocumentTab(System.IO.Path.GetFileName(path), path);
        View = new SheetPage(shaper);
        _dispatcher = View.Dispatcher;
        Session = session;
        ActiveSheet = session.FirstSheet;
        _arrivals = Follow(session);
        ShowState();
    }

    /// <summary>The scene, the sheet, the outline or what is known about the text file is another one, or a choice for the text file was taken back.</summary>
    public event Action? Changed;

    /// <summary>The rest of the file cannot be read. Raised once for a session; what was read stays.</summary>
    public event Action? ReadFailed;

    /// <summary>The file could not be read again. What was shown stays.</summary>
    public event Action<OpenError>? ReopenFailed;

    public string Path { get; }

    /// <summary>The tab in the title bar.</summary>
    public DocumentTab Chip { get; }

    public SheetPage View { get; }

    /// <summary>Another one after <see cref="ReopenCsvAsync"/>: not to be kept.</summary>
    public WorkbookSession Session { get; private set; }

    /// <summary>The index of the sheet that is shown, -1 in a workbook without one that has cells.</summary>
    public int ActiveSheet { get; private set; }

    /// <summary>Shows a sheet where it was left. One of which nothing was read yet is read next.</summary>
    public void ShowSheet(int sheet)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sheet, (uint)Session.Outline.Sheets.Count, nameof(sheet));
        if (_isDisposed || sheet == ActiveSheet)
        {
            return;
        }

        KeepPosition();
        ActiveSheet = sheet;
        Session.Activate(sheet);
        ShowState();
        Changed?.Invoke();
    }

    /// <summary>
    /// Reads the text file again with other options. What is shown stays until the first screen is there, and for good when the file cannot be read; of several calls
    /// the last one counts.
    /// </summary>
    /// <param name="options">What the user chose: a change of the options in <see cref="CsvDetails"/>, never the format that was found.</param>
    /// <exception cref="InvalidOperationException">The file is no text file.</exception>
    public async Task ReopenCsvAsync(CsvOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_isDisposed)
        {
            return;
        }

        if (Session.Csv is null)
        {
            throw new InvalidOperationException("Only a text file can be read with other options.");
        }

        _reopening?.Cancel();
        using var stop = new CancellationTokenSource();
        _reopening = stop;
        var token = stop.Token;
        try
        {
            var session = await Task.Run(() => _open(Path, true, options, token), token);
            if (token.IsCancellationRequested)
            {
                session.Dispose();
                return;
            }

            Replace(session);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // A later choice or the end of the tab: nobody waits for this one.
        }
        catch (Exception ex)
        {
            ReopenFailed?.Invoke(OpenErrors.Of(ex));
            Changed?.Invoke();
        }
        finally
        {
            if (ReferenceEquals(_reopening, stop))
            {
                _reopening = null;
            }
        }
    }

    /// <summary>Ends the read. Nothing is raised afterwards, and the file is free a moment later.</summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _arrivals.Stop();
        _reopening?.Cancel();
        Session.Dispose();
    }

    private void Replace(WorkbookSession session)
    {
        KeepPosition();
        _arrivals.Stop();
        Session.Dispose();
        Session = session;
        ActiveSheet = session.FirstSheet;
        _isFailureTold = false;
        _arrivals = Follow(session);
        ShowState();
        Changed?.Invoke();
    }

    private void KeepPosition()
    {
        if (_shown is { } shown)
        {
            _positions[shown.Sheet] = View.Cells.Position;
        }
    }

    private void ShowState()
    {
        var scene = ActiveSheet < 0 ? null : Session.Scene(ActiveSheet);
        _told = (scene, Session.Outline, Session.Csv);
        var cells = View.Cells;
        if (scene is null)
        {
            _shown = null;
            cells.Clear();
        }
        else if (_shown == (Session, ActiveSheet))
        {
            if (!ReferenceEquals(cells.Scene, scene))
            {
                cells.Update(scene);
            }
        }
        else
        {
            _shown = (Session, ActiveSheet);
            cells.Show(scene, _positions.GetValueOrDefault(ActiveSheet));
        }

        View.Statement = ActiveSheet < 0 ? SheetsStrings.NoSheetOfCells : Session.Outline.Sheets[ActiveSheet].Kind != SheetKind.Cells ? SheetsStrings.SheetWithoutCells : null;
    }

    // What the worker published since the last time, however much it was.
    private void OnArrived()
    {
        var before = _told;
        ShowState();
        if (_told != before)
        {
            Changed?.Invoke();
        }

        if (Session.Failure is not null && !_isFailureTold && !_isDisposed)
        {
            _isFailureTold = true;
            ReadFailed?.Invoke();
        }
    }

    private Arrivals Follow(WorkbookSession session)
    {
        var arrivals = new Arrivals(this, session);

        // For what came between the first screen and now, a failure above all: whoever made the tab listens by the time this is run.
        arrivals.Post();
        return arrivals;
    }

    /// <summary>Brings the word of the worker to the UI thread. A read of hundreds of sheets says something each time; one message on its way is enough.</summary>
    private sealed class Arrivals
    {
        private readonly SheetsTab _tab;
        private readonly WorkbookSession _session;
        private int _isPosted;
        private bool _isStopped;

        public Arrivals(SheetsTab tab, WorkbookSession session)
        {
            (_tab, _session) = (tab, session);
            session.Changed += Post;
        }

        /// <summary>Called by the worker while it holds the session.</summary>
        public void Post()
        {
            if (Interlocked.Exchange(ref _isPosted, 1) == 0)
            {
                _tab._dispatcher.Post(Arrive, DispatcherPriority.Background);
            }
        }

        public void Stop()
        {
            _isStopped = true;
            _session.Changed -= Post;
        }

        private void Arrive()
        {
            // First, so that whatever is published while this reads the state comes again.
            Interlocked.Exchange(ref _isPosted, 0);
            if (!_isStopped)
            {
                _tab.OnArrived();
            }
        }
    }
}
