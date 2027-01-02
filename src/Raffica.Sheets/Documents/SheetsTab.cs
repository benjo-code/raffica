using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Documents;

/// <summary>An open file: its session, the sheet that is shown and the page that shows it. It owns the session and belongs to the UI thread, on which all its events come.</summary>
internal sealed partial class SheetsTab : IDisposable
{
    // As long as a sheet that is not read yet is only an empty place. Nearly every one is there earlier, and a word that comes and goes would flicker.
    private static readonly TimeSpan s_quietTime = TimeSpan.FromMilliseconds(200);

    private readonly SessionOpener _open;
    private readonly Func<Action, TimeSpan, IDisposable> _runLater;
    private readonly Dispatcher _dispatcher;

    // The places of the sheets that are not shown, as the view gave them: they hold more than their numbers say.
    private readonly Dictionary<SheetId, GridPosition> _positions = [];

    private EntryController? _entries;
    private Arrivals _arrivals;
    private CancellationTokenSource? _reopening;

    // Whose cells the view has.
    private (WorkbookSession Session, SheetId Sheet)? _shown;

    // Where the shown sheet is to go once it has a scene.
    private CellRange? _awaited;

    // What the last Changed was about.
    private (SheetScene? Scene, bool IsLost, WorkbookOutline Outline, bool IsReading, CsvDetails? Csv, bool CanUndo, bool CanRedo, bool IsDirty, ShownCalculation Calculation) _told;
    private bool _isFailureTold;

    // Says a refusal again when the shown sheet gets its cells, null when there is none to be said.
    private Action? _sayAgain;

    // Set while the shown sheet is loading.
    private IDisposable? _quiet;
    private bool _isLoadingSaid;
    private bool _isDisposed;

    /// <param name="path">A full path, null for a new workbook.</param>
    /// <param name="title">The name of the file, or that of the new workbook.</param>
    /// <param name="session">Has its first screen. The tab ends it.</param>
    /// <param name="open">Reads the file again.</param>
    /// <param name="shaper">Shapes the text of the cells; all pages of a thread share one.</param>
    /// <param name="runLater">Runs something on the UI thread after a time, unless it is disposed before.</param>
    public SheetsTab(string? path, string title, WorkbookSession session, SessionOpener open, TextShaper shaper, Func<Action, TimeSpan, IDisposable> runLater)
    {
        ArgumentException.ThrowIfNullOrEmpty(title);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(runLater);
        Path = path;
        _open = open;
        _runLater = runLater;
        Chip = new DocumentTab(title, path);
        View = new SheetPage(shaper);
        View.Cells.InView = TellSession;
        _dispatcher = View.Dispatcher;
        Session = session;
        ActiveSheet = session.FirstSheet;
        _arrivals = Follow(session);
        ShowState();
    }

    /// <summary>
    /// The scene, the sheet, the outline, what is known about the text file, whether something can be undone or redone or whether there are changes is another one, a save
    /// began, takes long or is over, what is said of the calculation is another word, the rest of the sheet that is shown cannot be read, nothing is read any more, or a choice for the text file was made or taken back.
    /// </summary>
    public event Action? Changed;

    /// <summary>The rest of a sheet cannot be read, and why. Raised once for a session, for the first such sheet; what was read stays.</summary>
    public event Action<OpenError>? ReadFailed;

    /// <summary>The file could not be read again. What was shown stays.</summary>
    public event Action<OpenError>? ReopenFailed;

    /// <summary>The first entry was opened: from now on there are <see cref="Entries"/>.</summary>
    public event Action? EntriesMade;

    /// <summary>Something is to be said about an entry, or null: what was said holds no more.</summary>
    public event Action<string?>? Noted;

    /// <summary>The tab in the title bar.</summary>
    public DocumentTab Chip { get; }

    public SheetPage View { get; }

    /// <summary>Another one after <see cref="ReopenCsvAsync"/>: not to be kept.</summary>
    public WorkbookSession Session { get; private set; }

    /// <summary>
    /// What the workbook consists of, as it is shown: <see cref="ActiveSheet"/> is always in it. That of the session can be a newer one, whose sheets are not shown yet.
    /// </summary>
    public WorkbookOutline Outline { get; private set; } = WorkbookOutline.Empty;

    /// <summary>The sheet that is shown, <see cref="SheetId.None"/> in a workbook without one that has cells. When it is deleted another one takes its place.</summary>
    public SheetId ActiveSheet { get; private set; }

    /// <summary>Whether more of the file is still to come. False too when what is missing cannot be read.</summary>
    public bool IsReading { get; private set; }

    /// <summary>Whether the tab is closed.</summary>
    public bool IsClosed => _isDisposed;

    /// <summary>What is typed into the cells. It is made for the first entry.</summary>
    public EntryController Entries
    {
        get
        {
            if (_entries is null)
            {
                _entries = new EntryController(this);
                EntriesMade?.Invoke();
            }

            return _entries;
        }
    }

    /// <summary>The entries, null as long as nobody typed anything.</summary>
    public EntryController? EntriesIfMade => _entries;

    /// <summary>
    /// Shows a sheet where it was left. One of which nothing was read yet is read next. Nothing happens when an entry is open that cannot end, which is said, and when the sheet was deleted.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The workbook never had such a sheet.</exception>
    public void ShowSheet(SheetId sheet)
    {
        if (!Session.HasSheet(sheet) || _isDisposed || sheet == ActiveSheet || _entries?.MayLeaveSheet(sheet) == false || sheet == ActiveSheet)
        {
            return;
        }

        KeepPosition();
        _awaited = null;
        ActiveSheet = sheet;
        Session.Activate(sheet);
        ShowState();
        Changed?.Invoke();
    }

    /// <summary>The same, and says the name of the sheet, also when it is shown already: the keyboard stays in the cells, and nothing else would tell.</summary>
    public void VisitSheet(SheetId sheet)
    {
        ShowSheet(sheet);
        if (ActiveSheet == sheet)
        {
            SayName();
        }
    }

    /// <summary>Shows a range of a sheet and selects it, as soon as the first rows of the sheet are there. A sheet shown in the meantime drops it.</summary>
    public void GoTo(SheetId sheet, CellRange range)
    {
        ShowSheet(sheet);
        if (ActiveSheet != sheet)
        {
            return;
        }

        if (View.Cells.Scene is not null)
        {
            View.Cells.GoTo(range);
        }
        else if (!_isDisposed)
        {
            _awaited = range;
        }
    }

    /// <summary>
    /// Reads the text file again with other options. What is shown stays until the first screen is there, and for good when the file cannot be read; of several calls
    /// the last one counts. Nothing that was entered is lost: when there is anything, now or when the file is read, the file stays as it is shown, and why is said.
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

        if (Session.Csv is null || Path is not { } path)
        {
            throw new InvalidOperationException("Only a text file can be read with other options.");
        }

        if (ReasonNotToReread is { } reason)
        {
            Note(reason);
            return;
        }

        _reopening?.Cancel();
        using var stop = new CancellationTokenSource();
        (_reopening, _pending) = (stop, options);
        var token = stop.Token;
        try
        {
            var session = await Task.Run(() => _open(path, true, options, token), token);
            if (token.IsCancellationRequested)
            {
                session.Dispose();
                return;
            }

            _pending = null;
            if (ReasonNotToReread is { } since)
            {
                session.Dispose();
                Note(since);
                Changed?.Invoke();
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
            _pending = null;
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
        _entries?.Drop();
        View.Cells.EndDrag();
        View.Cells.Announcer.Release();
        (View.FixBar as FixBar)?.Announcer.Release();
        (View.Notes as NotesBar)?.Announcer.Release();
        _arrivals.Stop();
        _quiet?.Dispose();
        _calculating?.Dispose();
        _reopening?.Cancel();
        Session.Dispose();
    }

    /// <summary>Says something about an entry, or takes back what was said.</summary>
    internal void Note(string? text)
    {
        StopSayingAgain();
        Noted?.Invoke(text);
    }

    /// <summary>
    /// Says why something was refused. What was pressed can have shown the sheet of its tab too, and the first cells of a sheet take away what was said before they came: when they come it is
    /// said again, if it still holds and nothing else was said since.
    /// </summary>
    /// <param name="reasonOf">Gives the reason, or null when there is none any more.</param>
    internal void Refuse(Func<string?> reasonOf)
    {
        ArgumentNullException.ThrowIfNull(reasonOf);
        Note(reasonOf());
        if (View.Cells.Scene is null)
        {
            var sheet = ActiveSheet;
            _sayAgain = () =>
            {
                StopSayingAgain();
                if (ActiveSheet == sheet && reasonOf() is { } reason)
                {
                    Note(reason);
                }
            };
            View.Cells.SelectionChanged += _sayAgain;
        }
    }

    /// <summary>Shows what the worker has published by now, without waiting for its word.</summary>
    internal void Refresh() => OnArrived();

    /// <summary>Runs something on the UI thread after a time, unless it is disposed before.</summary>
    internal IDisposable RunLater(Action run, TimeSpan after) => _runLater(run, after);

    private void StopSayingAgain()
    {
        View.Cells.SelectionChanged -= _sayAgain;
        _sayAgain = null;
    }

    private void Replace(WorkbookSession session)
    {
        _entries?.Drop();
        KeepPosition();
        _arrivals.Stop();
        Session.Dispose();
        Session = session;
        ActiveSheet = session.FirstSheet;
        _isFailureTold = false;
        LastChange = null;
        ForgetCalculation();
        _pendingTypes.Clear();
        _arrivals = Follow(session);
        ShowState();
        Changed?.Invoke();

        // The view has drawn its first frame and says so once, so this session is let on by hand: behind the render pass that makes the frame of its first screen.
        _dispatcher.Post(session.ReleaseRead, DispatcherPriority.Background);
    }

    // The worker calculates first what is on screen. Asked by a render pass, and it waits for nobody.
    private void TellSession(CellRange view)
    {
        if (_shown is { } shown && !_isDisposed)
        {
            shown.Session.ShowView(shown.Sheet, view);
        }
    }

    private void KeepPosition()
    {
        if (_shown is { } shown)
        {
            _positions[shown.Sheet] = View.Cells.Position;
        }
    }

    // Not of a tab that nobody sees: the word would be taken for one about what is on screen.
    private void SayName()
    {
        if (View.IsAttachedToVisualTree() && View.IsEffectivelyVisible && Outline.TrySheet(ActiveSheet, out var sheet))
        {
            var name = SheetWording.NameOf(sheet);
            View.Cells.Announcer.Say(sheet.Kind == SheetKind.Cells ? name : $"{name}. {View.Statement}");
        }
    }

    private void ShowState()
    {
        UserPlace? left = null;
        bool isLost;
        SheetScene? scene;
        do
        {
            Outline = Session.Outline;
            if (ActiveSheet != SheetId.None && !Outline.TrySheet(ActiveSheet, out _))
            {
                // It was deleted, or an undo took it. Where it was left counts again when it comes back.
                left ??= EntryController.PlaceIn(this);
                KeepPosition();
                _awaited = null;
                ActiveSheet = Outline.SheetToShow;
                if (ActiveSheet != SheetId.None)
                {
                    Session.Activate(ActiveSheet);
                }
            }

            // In front of the scene, which the worker published earlier: so a sheet of which something was read never counts as one that cannot be read.
            isLost = ActiveSheet != SheetId.None && Session.FailureOf(ActiveSheet) is not null;
            scene = ActiveSheet == SheetId.None ? null : Session.Scene(ActiveSheet);

            // A sheet leaves the outline before its scene goes: with the same outline behind it, this is a scene of a sheet that is there.
        }
        while (!ReferenceEquals(Outline, Session.Outline));

        var isOther = !ReferenceEquals(_told.Outline, Outline);
        IsReading = HasMoreToRead();
        FollowCalculation();
        _told = (scene, isLost, Outline, IsReading, Session.Csv, Session.Status.CanUndo, Session.Status.CanRedo, IsDirty, Calculation);
        FollowDirty();
        var cells = View.Cells;
        var shown = _shown;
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
            if (_awaited is { } range)
            {
                _awaited = null;
                cells.GoTo(range);
            }
        }

        if (left is { } place)
        {
            _entries?.Lead(place);
        }

        if (isOther)
        {
            _entries?.FollowOutline();
        }

        if (_shown != shown)
        {
            _entries?.FollowSheet();
        }

        _entries?.FollowScene();
        SheetKind? kind = ActiveSheet != SheetId.None ? Outline.Sheet(ActiveSheet).Kind : null;
        var hasCells = kind == SheetKind.Cells;
        FollowLoading(hasCells && scene is null && !isLost);
        View.Statement = ActiveSheet == SheetId.None ? SheetsStrings.NoSheetOfCells
            : kind == SheetKind.Chart ? SheetsStrings.ChartNotShown
            : !hasCells ? SheetsStrings.SheetWithoutCells
            : scene is not null ? null
            : isLost ? SheetsStrings.SheetNotRead
            : _isLoadingSaid ? SheetsStrings.SheetLoading
            : null;
        if (left is not null)
        {
            SayName();
        }
    }

    // Not what the outline says: it is never complete when a sheet cannot be read.
    private bool HasMoreToRead() => !Outline.IsComplete
        && Outline.Sheets.Any(s => s.Kind == SheetKind.Cells && Session.FailureOf(s.Id) is null && Session.Scene(s.Id)?.Sheet.IsComplete != true);

    // From one sheet that is loading to the next the time goes on, and the word stays: the place of the cells is empty all along.
    private void FollowLoading(bool isLoading)
    {
        if (!isLoading)
        {
            _quiet?.Dispose();
            (_quiet, _isLoadingSaid) = (null, false);
            return;
        }

        _quiet ??= _runLater(
            () =>
            {
                _isLoadingSaid = true;

                // The cells can be there by now with their word still on the way: whatever is shown here is said here.
                OnArrived();
            },
            s_quietTime);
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

        if (Session.Failure is { } failure && !_isFailureTold && !_isDisposed)
        {
            _isFailureTold = true;
            ReadFailed?.Invoke(OpenErrors.Of(failure));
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
