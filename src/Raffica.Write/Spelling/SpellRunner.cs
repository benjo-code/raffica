using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Proofing;

namespace Raffica.Write.Spelling;

/// <summary>The clocks and the threads of a <see cref="SpellRunner"/>, so that a test drives it by hand. Every member left null is the app's own.</summary>
internal sealed class SpellRunnerSeams
{
    /// <summary>The one timer of the runner (the pause after typing and the wait for a save).</summary>
    public IFieldClock? Timers { get; init; }

    /// <summary>The time in milliseconds, for the budget of a turn.</summary>
    public Func<double>? Milliseconds { get; init; }

    /// <summary>Runs an action on the UI thread below the input.</summary>
    public Action<Action>? Post { get; init; }

    /// <summary>Runs an action off the UI thread; the action itself posts its result back through <see cref="Post"/>.</summary>
    public Action<Action>? Pool { get; init; }
}

/// <summary>
/// The spell check of one tab: it finds the misspelled words of the body (tables and block content controls included; notes, headers, footers and comments are not checked) in the background and keeps them for the view to draw.
/// </summary>
/// <remarks>
/// <para>Everything runs in dispatcher turns on the UI thread below the input. A turn takes at most <see cref="TurnBudgetMs"/> and does one kind of work: it reads paragraphs (the projection and the word list, the view first and then outward
/// both ways, the paragraph at the caret before them), or it applies a result. The words of the paragraphs it read go to the pool as plain strings and records; the pool looks them up and posts the marks back through the
/// dispatcher captured when the runner was made. A result is used only when the paragraph's text is the text that was checked and the checker's generation is the one it was checked in; any other result is dropped.</para>
/// <para>Typing adds nothing to a queue. A change of the document only starts the one timer over (<see cref="Debounce"/>); when it fires the sweep asks the model's edit tracker which top-level blocks the edits changed and reads only those (a change nobody can place, like a style change, or a new model makes the sweep a full one), and every paragraph whose text or words are not those of its entry is
/// checked. Until then <see cref="MarksOf"/> brings an entry to the text a paragraph has now (<see cref="SpellMarkShift"/>), so the other marks of a paragraph stay while a word is typed. The word at the caret is not marked while the
/// caret stays where typing left it.</para>
/// <para>The model is read only in turns and in <see cref="MarksOf"/> (UI thread). Nothing is read while the work is paused, while a save runs, for a document that is open only as a prefix, or for a session that failed. A failure in a read or in the
/// pool is counted (<see cref="Failures"/>), retried once and never shown. No text of the document is logged or kept in a message.</para>
/// </remarks>
internal sealed class SpellRunner : IDisposable
{
    /// <summary>The time one turn may take.</summary>
    public const double TurnBudgetMs = 4;

    /// <summary>The paragraphs one batch for the pool holds at most.</summary>
    internal const int MaxBatchParagraphs = 100;

    /// <summary>The most blocks of the view the note about languages looks at.</summary>
    private const int MaxNoteBlocks = 500;

    private const int MaxDepth = 64;

    private static readonly SpellMark[] s_none = [];

    /// <summary>How long typing and editing must pause before the document is swept again.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    // How often a save is asked whether it is over.
    private static readonly TimeSpan SaveWait = TimeSpan.FromMilliseconds(250);

    private readonly WriteTab _tab;
    private readonly SpellChecker _checker;
    private readonly Dispatcher _dispatcher;
    private readonly IFieldClock _timers;
    private readonly Func<double> _milliseconds;
    private readonly Action<Action> _post;
    private readonly Action<Action> _pool;
    private readonly SpellCache _cache = new();
    private readonly Queue<Result> _results = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Paragraph, object> _retried = [];
    private IFieldTimer? _timer;
    private TimerKind _timerKind;
    private IEnumerator<Paragraph>? _sweep;
    private (int First, int Last)? _sweepView;
    private Batch? _flight;
    private bool _retryNeeded;
    private EditTracker? _tracker;
    private EditTracker? _recTracker;
    private EditStamp _recStamp;
    private long _recMoves;
    private int _serial;
    private bool _serialDirty;
    private bool _serialForcesFull;
    private (int Footnotes, int Endnotes) _recNotes;
    private (int Footnotes, int Endnotes) _sweepNotes;
    private WordDocument? _trackedModel;
    private readonly HashSet<Block> _dirty = new(ReferenceEqualityComparer.Instance);
    private bool _dirtyNested;
    private bool _fullDone;
    private bool _editPending;
    private bool _sweepFull;
    private bool _noteDirty = true;
    private int _epoch;
    private long _seenMoves;
    private (int First, int Last)? _noteView;
    private LayoutEffectiveFormat? _format;
    private (WordDocument Model, EditStamp Stamp)? _formatKey;
    private (Paragraph Paragraph, int Offset)? _typing;
    private int _seenGeneration;
    private int _pauses;
    private bool _turnPosted;
    private bool _quiet;
    private bool _inFlight;
    private bool _layoutWait;
    private bool _disposed;
    private string? _note;
    private EditSession? _selectionSource;

    public SpellRunner(WriteTab tab, SpellChecker checker, Dispatcher dispatcher)
        : this(tab, checker, dispatcher, null)
    {
    }

    internal SpellRunner(WriteTab tab, SpellChecker checker, Dispatcher dispatcher, SpellRunnerSeams? seams)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(checker);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _tab = tab;
        _checker = checker;
        _dispatcher = dispatcher;
        _timers = seams?.Timers ?? new DispatcherFieldClock();
        _milliseconds = seams?.Milliseconds ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);

        // The dispatcher is the one captured here, on the UI thread: a pool thread never reads Dispatcher.UIThread.
        _post = seams?.Post ?? (action => dispatcher.Post(action, DispatcherPriority.Background));
        _pool = seams?.Pool ?? (action => ThreadPool.QueueUserWorkItem(static state => ((Action)state!)(), action));
        _seenGeneration = checker.Generation;
        tab.Disposing += Dispose;
        tab.ModelEdited += OnModelEdited;
        tab.Runner.Changed += OnContentChanged;
        tab.EditorCreated += OnEditorCreated;
        checker.GenerationChanged += GenerationChanged;
        if (tab.Editor is { } existing)
        {
            OnEditorCreated(existing);
        }

        RequestTurn();
    }

    /// <summary>Raised on the UI thread when marks of a story changed (a result was applied, or the checker's generation made the marks go): the view draws them again.</summary>
    public event Action<StoryRef>? Changed;

    /// <summary>How many times <see cref="Changed"/> was raised: what a cache of marks keys on, next to <see cref="Generation"/> (UI thread).</summary>
    public int ChangeCount { get; private set; }

    private void RaiseChanged()
    {
        ChangeCount++;
        Changed?.Invoke(StoryRef.Body);
    }

    /// <summary>The checker's generation: it rises when a word is added to the user dictionary or ignored. Marks of an older generation are not shown.</summary>
    public int Generation => _checker.Generation;

    /// <summary>
    /// The English names of the languages of the text in the view that has no dictionary, joined with a comma (never text of the document); null when there is none. The words are not marked and the status may say so.
    /// </summary>
    public string? UnsupportedLanguageNote => _note;

    /// <summary>Raised on the UI thread when <see cref="UnsupportedLanguageNote"/> changed: the status line follows.</summary>
    public event Action? NoteChanged;

    /// <summary>The checker the marks come from: the menu asks it for suggestions, to add a word and to ignore one.</summary>
    internal SpellChecker Checker => _checker;

    /// <summary>Gives the top-level body blocks the view shows (first and last), or null when it shows none; the sweep starts there. Set by the window.</summary>
    internal Func<(int First, int Last)?>? VisibleBlocks { get; set; }

    /// <summary>The layout whose projections the marks follow (the view's mode); null is the tab's page layout. Set by the window.</summary>
    internal Func<DocumentLayout?>? LayoutSource { get; set; }

    /// <summary>How many failures were counted (a read, a lookup in the pool): never shown, retried once.</summary>
    internal int Failures { get; private set; }

    /// <summary>How many paragraphs were read in all (tests).</summary>
    internal int ParagraphsRead { get; private set; }

    /// <summary>How many paragraphs the last read turn read (tests).</summary>
    internal int LastTurnParagraphs { get; private set; }

    /// <summary>How many turns ran (tests).</summary>
    internal int Turns { get; private set; }

    /// <summary>How many results were dropped because the text or the generation was not the one checked (tests).</summary>
    internal int ResultsDropped { get; private set; }

    /// <summary>How many batches were handed to the pool (tests).</summary>
    internal int Batches { get; private set; }

    /// <summary>Whether the sweep has been through the whole body for the document as it is (tests).</summary>
    internal bool IsComplete => _fullDone && !_serialForcesFull && !_inFlight && !_editPending && _sweep is null && _dirty.Count == 0 && !_dirtyNested && _checker.Generation == _seenGeneration && ReferenceEquals(_trackedModel, _tab.Docx.Model);

    /// <summary>
    /// Whether every paragraph of the top-level blocks in view (<see cref="VisibleBlocks"/>; tables included) has an entry of the checker's generation that is not provisional: its marks, or the fact that it has none, are known.
    /// This is the end of the "first pass" the spelling run times; false without a view. A paragraph the layout has not reached has no entry, so it is false until it has. Reads no model. UI thread.
    /// </summary>
    internal bool IsViewChecked()
    {
        if (_disposed || VisibleNow() is not { } view)
        {
            return false;
        }

        var blocks = _tab.Docx.Model.Body.Blocks;
        var generation = _checker.Generation;
        var last = Math.Min(view.Last, blocks.Count - 1);
        for (var i = Math.Max(0, view.First); i <= last; i++)
        {
            foreach (var paragraph in ParagraphsOf(blocks[i], 0))
            {
                if (!_cache.TryGet(paragraph, out var entry) || entry.Generation != generation || entry.Provisional)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>How many paragraphs had their text and words read from the model in all: the sweeps, the application of results and <see cref="MarksOf"/> (tests: the work of an edit is the paragraphs it changed).</summary>
    internal int ParagraphsProjected { get; private set; }

    /// <summary>Set by the view while it draws the marks: a read of a paragraph then is a bug (a frame reads no model) and is counted in <see cref="ProjectionsInRenderPass"/>.</summary>
    internal bool InRenderPass { get; set; }

    /// <summary>How many paragraphs were read while <see cref="InRenderPass"/> was set (tests pin 0).</summary>
    internal int ProjectionsInRenderPass { get; private set; }

    /// <summary>The marks of <paramref name="paragraph"/>: empty until it was checked, for a story that is not checked, after a change of the generation and for the word at the caret while typing. UI thread.</summary>
    public IReadOnlyList<SpellMark> MarksOf(StoryRef story, Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        if (_disposed || story != StoryRef.Body || !_cache.TryGet(paragraph, out var entry) || entry.Generation != _checker.Generation)
        {
            return s_none;
        }

        var model = _tab.Docx.Model;
        var stamp = model.Edits.Stamp;
        var moves = model.Edits.Moves;
        if (!IsCurrent(entry, stamp, moves))
        {
            try
            {
                var brought = BringUpToDate(paragraph, entry, LayoutSource?.Invoke() ?? _tab.Runner.PageLayout, stamp, moves);
                if (brought is null)
                {
                    return s_none;
                }

                entry = brought;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Failures++;
                return s_none;
            }
        }

        return WithoutTheWordAtTheCaret(paragraph, entry.Marks);
    }

    /// <summary>
    /// The marks of <paramref name="paragraph"/> for a frame: the same answer as <see cref="MarksOf"/> for a paragraph whose entry is known to fit its text, and nothing for any other (it never reads the model, so the render pass may call it).
    /// An entry fits after an edit once <see cref="Reconcile"/> has brought the edited paragraphs up to date; between the edit and that call a frame shows no marks rather than marks at the offsets of the old text. UI thread.
    /// </summary>
    public IReadOnlyList<SpellMark> MarksForDraw(StoryRef story, Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        if (_disposed || story != StoryRef.Body || !_cache.TryGet(paragraph, out var entry) || entry.Generation != _checker.Generation)
        {
            return s_none;
        }

        var edits = _tab.Docx.Model.Edits;
        return IsCurrent(entry, edits.Stamp, edits.Moves) ? WithoutTheWordAtTheCaret(paragraph, entry.Marks) : s_none;
    }

    /// <summary>The runner's account of the edits: the state of the document it last reconciled, and the serial that says which entries fit paragraphs no edit since touched.</summary>
    private bool IsCurrent(SpellEntry entry, EditStamp stamp, long moves) =>
        (entry.Stamp == stamp && entry.Moves == moves) || (entry.Serial == _serial && _recStamp == stamp && _recMoves == moves);

    // Brings an entry that is behind the document to the text its paragraph has now: equal text is the same entry (stamped), other text gives the shifted entry (provisional until the paragraph is checked again). Null when the text cannot be read yet.
    private SpellEntry? BringUpToDate(Paragraph paragraph, SpellEntry entry, DocumentLayout layout, EditStamp stamp, long moves)
    {
        var current = ProjectedText(paragraph, layout);
        if (current is null)
        {
            return null;
        }

        if (string.Equals(current, entry.Text, StringComparison.Ordinal))
        {
            // Equal text is not equal words: a language or noProof change edits a run and leaves the text alone, so the sweep compares the words before it trusts this entry.
            entry.Stamp = stamp;
            entry.Moves = moves;
            entry.Serial = _serial;
            entry.WordsUnverified = true;
            return entry;
        }

        var shifted = new SpellEntry(current, entry.Words, entry.Generation, SpellMarkShift.Apply(entry.Text, current, entry.Marks), entry.Unsupported, provisional: true, stamp, moves, entry.Epoch);
        SetEntry(paragraph, shifted);
        return shifted;
    }

    private void SetEntry(Paragraph paragraph, SpellEntry entry)
    {
        entry.Serial = _serial;
        _cache.Set(paragraph, entry);
    }

    /// <summary>
    /// Called by the view after an edit (and by the runner when the content changed): reads the paragraphs the edit changed, once, and brings their entries to the new text, so the marks of the others stay valid without a read and a frame
    /// reads no model. The paragraphs come from a tracker of the runner's own (<see cref="EditTracker"/>); an edit nobody can place raises the serial, and the marks of the paragraphs wait for the next check. UI thread; cheap when nothing changed.
    /// </summary>
    public void Reconcile()
    {
        var model = _tab.Docx.Model;
        if (_disposed || _recTracker is null || !ReferenceEquals(_trackedModel, model))
        {
            return;
        }

        var stamp = model.Edits.Stamp;
        var moves = model.Edits.Moves;
        if (_recStamp == stamp && _recMoves == moves)
        {
            return;
        }

        var changes = _recTracker.Take();
        if (UnplaceableChange(model, changes, moves, _recMoves, ref _recNotes))
        {
            _serial++;
            _serialDirty = true;
            _serialForcesFull = true;
        }
        else if (changes.Dirty.Count + changes.NestedDirty.Count > 0)
        {
            var layout = LayoutSource?.Invoke() ?? _tab.Runner.PageLayout;
            try
            {
                foreach (var block in changes.Dirty.Concat(changes.NestedDirty))
                {
                    foreach (var paragraph in ParagraphsOf(block, 0))
                    {
                        ReconcileParagraph(paragraph, layout, stamp, moves);
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Failures++;
                _serial++;
                _serialDirty = true;
                _serialForcesFull = true;
            }
        }

        _recStamp = stamp;
        _recMoves = moves;
    }

    // The one rule of an edit the runner cannot place: the edit record is incomplete, the notes were added or removed (every later note reference is renumbered, and the mark text of a reference is part of the text of its paragraph,
    // which no tracker lists as changed), or the revision moved with nothing in the body to show for it (a style change, an undo that put other paragraphs in). An edit of another story (a note, a header, a comment) places itself:
    // no text of the body changed. Page numbers: the result of a PAGE or NUMPAGES field is the layout's and changes with the pagination, not with an edit of its paragraph; that is not covered (see the known limits).
    private static bool UnplaceableChange(WordDocument model, EditTracker.Changes changes, long moves, long previousMoves, ref (int Footnotes, int Endnotes) notes)
    {
        var now = NoteCounts(model);
        var notesChanged = now != notes;
        notes = now;
        return notesChanged || !changes.Complete || (changes.Dirty.Count == 0 && !changes.NestedChanged && !changes.OtherStoryChanged && moves != previousMoves);
    }

    private static (int Footnotes, int Endnotes) NoteCounts(WordDocument model) => (model.Footnotes?.Notes.Count ?? 0, model.Endnotes?.Notes.Count ?? 0);

    // An entry of a paragraph an edit changed: read once (the edited one), or waiting when the layout has not reached it.
    private void ReconcileParagraph(Paragraph paragraph, DocumentLayout layout, EditStamp stamp, long moves)
    {
        if (!_cache.TryGet(paragraph, out var entry))
        {
            return;
        }

        if (BringUpToDate(paragraph, entry, layout, stamp, moves) is null)
        {
            entry.Serial = int.MinValue;
            _serialDirty = true;
        }
    }

    /// <summary>The mark that holds <paramref name="position"/> (either edge counts as inside), or null; only the body is checked. UI thread.</summary>
    public SpellMark? MarkAt(TextPosition position)
    {
        if (position.Story != StoryRef.Body)
        {
            return null;
        }

        foreach (var mark in MarksOf(position.Story, position.Paragraph))
        {
            if (position.Offset >= mark.Start && position.Offset <= mark.End)
            {
                return mark;
            }
        }

        return null;
    }

    /// <summary>
    /// The first mark that starts at or after the place given (a paragraph of the body and an offset in it; a null paragraph is the start of the body), going through the paragraphs in document order, else the first mark of
    /// the document with <c>Wrapped</c> true, else null. It reads the marks the runner holds and checks nothing itself: a part of the document that has not been checked yet has none. UI thread, for a command, never per key.
    /// </summary>
    internal (Paragraph Paragraph, SpellMark Mark, bool Wrapped)? FindNext(Paragraph? from, int offset)
    {
        if (_disposed || _tab.Docx.IsPrefix)
        {
            return null;
        }

        var seen = from is null;
        (Paragraph, SpellMark)? first = null;
        foreach (var block in _tab.Docx.Model.Body.Blocks)
        {
            foreach (var paragraph in ParagraphsOf(block, 0))
            {
                var here = !seen && ReferenceEquals(paragraph, from);
                var marks = MarksOf(StoryRef.Body, paragraph);
                if (marks.Count > 0)
                {
                    first ??= (paragraph, marks[0]);
                    foreach (var mark in marks)
                    {
                        if (seen || (here && mark.Start >= offset))
                        {
                            return (paragraph, mark, false);
                        }
                    }
                }

                // Marks of the caret's paragraph before the caret are behind us; every later paragraph counts whole.
                seen |= here;
            }
        }

        return first is { } wrapped ? (wrapped.Item1, wrapped.Item2, true) : null;
    }

    /// <summary>Stops the work (a save, a modal state): turns that run meanwhile do nothing, and nothing is read. Calls nest.</summary>
    public void Pause() => _pauses++;

    /// <summary>Ends one <see cref="Pause"/>; the work goes on when the last one is over.</summary>
    public void Resume()
    {
        if (_pauses > 0 && --_pauses == 0)
        {
            RequestTurn();
        }
    }

    /// <summary>The view changed (scroll, zoom, mode): cheap, adds work only when what the view shows has not been looked at. UI thread.</summary>
    public void ViewChanged()
    {
        if (_disposed)
        {
            return;
        }

        if (IsComplete && _noteView == VisibleNow())
        {
            return;
        }

        if (_sweep is not null && VisibleNow() != _sweepView)
        {
            // What the view shows is somewhere else: the sweep starts there.
            _sweep.Dispose();
            _sweep = null;
        }

        RequestTurn();
    }

    /// <summary>The user dictionary or the ignore list changed (or the language of the document): the marks of the older generation go and the visible paragraphs are checked first. UI thread.</summary>
    public void GenerationChanged()
    {
        if (_disposed)
        {
            return;
        }

        RequestTurn();
        if (_checker.Generation != _seenGeneration)
        {
            RaiseChanged();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tab.Disposing -= Dispose;
        _tab.ModelEdited -= OnModelEdited;
        _tab.EditorCreated -= OnEditorCreated;
        _checker.GenerationChanged -= GenerationChanged;
        if (_selectionSource is { } source)
        {
            source.SelectionChanged -= OnSelectionChanged;
            _selectionSource = null;
        }

        try
        {
            _tab.Runner.Changed -= OnContentChanged;
        }
        catch (ObjectDisposedException)
        {
            // The tab is closing.
        }

        _timer?.Dispose();
        _timer = null;
        _sweep?.Dispose();
        _sweep = null;
        _results.Clear();
        _dirty.Clear();
        _tracker = null;
        _recTracker = null;
        _trackedModel = null;
        _format = null;
    }

    // ---- what tells the runner of a change: each of these is trivial (a flag, a timer start, a post) ----

    // Every edit, undo and redo of the session (also a field refresh): the sweep is over, nothing is queued, and the one timer starts over. The caret where typing left it is remembered for the word at the caret.
    private void OnModelEdited()
    {
        if (_disposed)
        {
            return;
        }

        // What changed is asked of the edit tracker when the next sweep starts (never per key): here only the flag, the quiet time and the caret.
        _sweep?.Dispose();
        _sweep = null;
        _editPending = true;
        _quiet = true;
        _typing = _tab.Editor?.Caret is { } caret && caret.Story == StoryRef.Body ? (caret.Paragraph, caret.Offset) : null;
        Arm(TimerKind.Debounce, Debounce);
    }

    private void OnEditorCreated(EditSession session)
    {
        if (_disposed || ReferenceEquals(_selectionSource, session))
        {
            return;
        }

        if (_selectionSource is { } old)
        {
            old.SelectionChanged -= OnSelectionChanged;
        }

        _selectionSource = session;
        session.SelectionChanged += OnSelectionChanged;
    }

    // Fires for every typed character, so it stays a comparison: once the caret is anywhere but where typing left it, the word it touched is marked again.
    private void OnSelectionChanged()
    {
        if (_typing is not { } typing)
        {
            return;
        }

        if (_tab.Editor?.Caret is { } caret && ReferenceEquals(caret.Paragraph, typing.Paragraph) && caret.Offset == typing.Offset)
        {
            return;
        }

        _typing = null;
        if (!_disposed)
        {
            RaiseChanged();
        }
    }

    // The layout moved on (more of the document is laid out, the whole model arrived): a sweep that waited for that goes on.
    private void OnContentChanged()
    {
        Reconcile();
        if (_layoutWait || !IsComplete)
        {
            RequestTurn();
        }
    }

    private void Arm(TimerKind kind, TimeSpan delay)
    {
        _timer ??= _timers.CreateTimer(OnTimer);
        _timerKind = kind;
        _timer.Restart(delay);
    }

    private void OnTimer()
    {
        if (_disposed)
        {
            return;
        }

        if (_timerKind == TimerKind.Debounce)
        {
            _quiet = false;
        }

        RequestTurn();
    }

    private void RequestTurn()
    {
        if (_disposed || _turnPosted || _quiet || _pauses > 0)
        {
            return;
        }

        _turnPosted = true;
        _post(Turn);
    }

    // ---- the turn ----

    private void Turn()
    {
        _turnPosted = false;
        if (_disposed || _quiet || _pauses > 0 || !CanWork())
        {
            return;
        }

        Turns++;
        try
        {
            var started = _milliseconds();
            if (_checker.Generation != _seenGeneration)
            {
                // A new generation: the older marks are not shown (MarksOf), the sweep starts over from the view.
                _seenGeneration = _checker.Generation;
                _sweep?.Dispose();
                _sweep = null;
                _fullDone = false;
            }

            if (_results.Count > 0)
            {
                ApplyTurn(started);
            }
            else if (!_inFlight)
            {
                ReadTurn(started);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Spelling must never take the app down: the turn is lost, counted, and the sweep starts over once.
            Failures++;
            _sweep?.Dispose();
            _sweep = null;
            if (Failures <= 3)
            {
                RequestTurn();
            }
        }
    }

    // Whether the model may be read now. A save asks again later by the timer; a prefix, a layout that is not complete enough or a failed session ask again when the layout moves.
    private bool CanWork()
    {
        var runner = _tab.Runner;
        if (_tab.IsDisposed || _tab.Docx.IsPrefix || !runner.FullModelReady || runner.IsFaulted)
        {
            return false;
        }

        if (_tab.Editor is { } session)
        {
            if (session.IsSaving)
            {
                Arm(TimerKind.Save, SaveWait);
                return false;
            }
        }

        return true;
    }

    private void ReadTurn(double started)
    {
        var model = _tab.Docx.Model;
        var layout = LayoutSource?.Invoke() ?? _tab.Runner.PageLayout;
        TakeChanges(model);
        if (_sweep is null && _fullDone && _dirty.Count == 0 && !_dirtyNested)
        {
            // Nothing changed since the last sweep ended (a scroll, a layout step): only the note about languages may follow the view.
            RefreshNote();
            return;
        }

        _sweep ??= StartSweep(model);
        var ui = WriteStrings.Culture;
        var stamp = model.Edits.Stamp;
        var moves = model.Edits.Moves;
        var generation = _checker.Generation;
        var paragraphs = new List<Paragraph>();
        var texts = new List<string>();
        var wordLists = new List<IReadOnlyList<SpellWord>>();
        var unsupported = new List<string?>();
        var read = 0;
        var finished = true;

        while (_sweep.MoveNext())
        {
            var paragraph = _sweep.Current;
            read++;
            ParagraphsRead++;
            try
            {
                ReadParagraph(model, layout, paragraph, stamp, moves, generation, ui, paragraphs, texts, wordLists, unsupported);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Failures++;
                if (_retried.TryGetValue(paragraph, out _))
                {
                    // The second failure: the paragraph is left unmarked until its text changes.
                    SetEntry(paragraph, new SpellEntry(string.Empty, [], generation, s_none, null, provisional: false, stamp, moves, _epoch));
                    _noteDirty = true;
                }
                else
                {
                    _retried.Add(paragraph, new object());
                    _retryNeeded = true;
                }
            }

            if (paragraphs.Count >= MaxBatchParagraphs || _milliseconds() - started >= TurnBudgetMs)
            {
                finished = false;
                break;
            }
        }

        LastTurnParagraphs = read;
        if (finished)
        {
            _sweep.Dispose();
            _sweep = null;

            // Paragraphs the layout has not reached were left (they are read when it moves on), or a read failed once (it is tried again): then the sweep counts as not done and the changed blocks stay.
            if (!_layoutWait && !_retryNeeded)
            {
                _fullDone |= _sweepFull;
                _dirty.Clear();
                _dirtyNested = false;
                if (_serialDirty)
                {
                    // Entries the check found equal to their paragraphs after an edit nobody could place were not drawn meanwhile: they are now, and no result of a batch need follow.
                    _serialDirty = false;
                    RaiseChanged();
                }
            }
        }

        if (paragraphs.Count > 0)
        {
            Submit(new Batch([.. paragraphs], [.. texts], [.. wordLists], [.. unsupported], generation, ui, 0, moves, _epoch, stamp));
        }

        if (finished || paragraphs.Count == 0)
        {
            RefreshNote();
        }

        if ((!finished && !_inFlight) || (finished && _retryNeeded && !_layoutWait))
        {
            RequestTurn();
        }
    }

    // Reads one paragraph: fresh, or equal to its entry (the stamp is brought up to date), or empty of words (an entry at once), or handed to the batch.
    private void ReadParagraph(
        WordDocument model,
        DocumentLayout layout,
        Paragraph paragraph,
        EditStamp stamp,
        long moves,
        int generation,
        CultureInfo ui,
        List<Paragraph> paragraphs,
        List<string> texts,
        List<IReadOnlyList<SpellWord>> wordLists,
        List<string?> unsupported)
    {
        var known = _cache.TryGet(paragraph, out var entry);
        if (known && !entry!.Provisional && entry.Generation == generation && entry.Epoch == _epoch && entry.Stamp == stamp && entry.Moves == moves && !entry.WordsUnverified)
        {
            return;
        }

        var host = layout.ProjectionHost(StoryRef.Body, paragraph);
        if (ReferenceEquals(host, ProjectionHost.Plain) && !layout.IsComplete)
        {
            // The layout has not reached this paragraph: its hidden text, fields and notes are not known yet, so its text and offsets would not be the page's.
            _layoutWait = true;
            return;
        }

        ParagraphsProjected++;
        var projection = ParagraphProjection.Build(paragraph, host);
        var runs = FormatFor(model, stamp).RunsOf(StoryRef.Body, paragraph);
        var words = WordTokenizer.Words(projection, run => runs(run).Language, WordTokenizer.IsNoProof);
        if (known && !entry!.Provisional && entry.Generation == generation && string.Equals(entry.Text, projection.Text, StringComparison.Ordinal) && SameWords(entry.Words, words))
        {
            entry.Stamp = stamp;
            entry.Moves = moves;
            entry.Epoch = _epoch;
            entry.Serial = _serial;
            entry.WordsUnverified = false;
            return;
        }

        var missing = UnsupportedTag(words, ui);
        if (words.Count == 0)
        {
            SetEntry(paragraph, new SpellEntry(projection.Text, words, generation, s_none, missing, provisional: false, stamp, moves, _epoch));
            _noteDirty = true;
            return;
        }

        paragraphs.Add(paragraph);
        texts.Add(projection.Text);
        wordLists.Add(words);
        unsupported.Add(missing);
    }

    private IEnumerator<Paragraph> StartSweep(WordDocument model)
    {
        _layoutWait = false;
        _retryNeeded = false;
        _sweepFull = !_fullDone;
        var caret = _tab.Editor?.Caret is { } position && position.Story == StoryRef.Body ? position.Paragraph : null;
        if (!_sweepFull && (caret is null || !_dirty.Contains(caret)))
        {
            // A sweep of the changed blocks reads the caret's paragraph first only when it is one of them.
            caret = null;
        }

        _sweepView = VisibleNow();
        return Sweep(model, _sweepView, caret, _sweepFull ? null : _dirty, _dirtyNested).GetEnumerator();
    }

    // What the edits since the last sweep changed, from the tracker the model keeps (asked once per sweep, never per key). A change nobody can place (a raise that was not attributed, or one that touches no block, like a style) makes the next sweep a full one.
    private void TakeChanges(WordDocument model)
    {
        if (_tracker is null || !ReferenceEquals(_trackedModel, model))
        {
            // A first look at this model: everything is read, and the tracker sees what changes from now on.
            _tracker = model.Edits.Track(model.Body.Blocks);
            _recTracker = model.Edits.Track(model.Body.Blocks);
            _recStamp = model.Edits.Stamp;
            _recMoves = model.Edits.Moves;
            _recNotes = NoteCounts(model);
            _sweepNotes = _recNotes;
            _trackedModel = model;
            _editPending = false;
            _seenMoves = model.Edits.Moves;
            _serialForcesFull = false;
            StartOver();
            return;
        }

        if (!_editPending && !_serialForcesFull)
        {
            return;
        }

        _editPending = false;
        var changes = _tracker.Take();
        var moves = model.Edits.Moves;
        var unplaceable = UnplaceableChange(model, changes, moves, _seenMoves, ref _sweepNotes);

        // The edits of one burst are taken together here: an edit the reconciling could not place (a style step beside a typed key) raised the serial and hid every entry that no read since has made current, so the whole body is read, not only the blocks the key changed.
        if (unplaceable || _serialForcesFull)
        {
            _serialForcesFull = false;
            StartOver();
        }
        else
        {
            _dirty.UnionWith(changes.Dirty);
            _dirtyNested |= changes.NestedChanged;
        }

        _seenMoves = moves;
    }

    // Every paragraph is read again, whatever its entry says.
    private void StartOver()
    {
        _fullDone = false;
        _epoch++;
        _dirty.Clear();
        _dirtyNested = false;
        _sweep?.Dispose();
        _sweep = null;
    }

    // The paragraph at the caret, then the blocks of the view, then outward from it, one more block after the view and one more before it in turn. With a set of changed blocks only those blocks (and, when a nested list changed, every block that is not a paragraph) are read.
    private static IEnumerable<Paragraph> Sweep(WordDocument model, (int First, int Last)? view, Paragraph? caret, HashSet<Block>? only, bool nested)
    {
        if (caret is not null)
        {
            yield return caret;
        }

        var blocks = model.Body.Blocks;
        var count = blocks.Count;
        if (count == 0)
        {
            yield break;
        }

        var first = view is { } v ? Math.Clamp(v.First, 0, count - 1) : 0;
        var last = view is { } w ? Math.Clamp(w.Last, first, count - 1) : count - 1;
        foreach (var index in BlockOrder(count, first, last))
        {
            if (index >= blocks.Count)
            {
                yield break;
            }

            var block = blocks[index];
            if (only is not null && !only.Contains(block) && !(nested && block is not Paragraph))
            {
                continue;
            }

            foreach (var paragraph in ParagraphsOf(block, 0))
            {
                if (!ReferenceEquals(paragraph, caret))
                {
                    yield return paragraph;
                }
            }
        }
    }

    private static IEnumerable<int> BlockOrder(int count, int first, int last)
    {
        for (var i = first; i <= last; i++)
        {
            yield return i;
        }

        for (var step = 1; first - step >= 0 || last + step < count; step++)
        {
            if (last + step < count)
            {
                yield return last + step;
            }

            if (first - step >= 0)
            {
                yield return first - step;
            }
        }
    }

    private static IEnumerable<Paragraph> ParagraphsOf(Block block, int depth)
    {
        switch (block)
        {
            case Paragraph paragraph:
                yield return paragraph;
                break;
            case Table table when depth < MaxDepth:
                for (var r = 0; r < table.Rows.Count; r++)
                {
                    foreach (var inner in ParagraphsOfRow(table.Rows[r], depth + 1))
                    {
                        yield return inner;
                    }
                }

                break;
            case ContentControlBlock control when depth < MaxDepth:
                for (var i = 0; i < control.Content.Count; i++)
                {
                    foreach (var inner in ParagraphsOf(control.Content[i], depth + 1))
                    {
                        yield return inner;
                    }
                }

                break;
            default:
                break;
        }
    }

    private static IEnumerable<Paragraph> ParagraphsOfRow(RowItem item, int depth)
    {
        switch (item)
        {
            case TableRow row when depth < MaxDepth:
                for (var i = 0; i < row.Items.Count; i++)
                {
                    foreach (var inner in ParagraphsOfRow(row.Items[i], depth + 1))
                    {
                        yield return inner;
                    }
                }

                break;
            case TableCell cell when depth < MaxDepth:
                for (var i = 0; i < cell.Blocks.Count; i++)
                {
                    foreach (var inner in ParagraphsOf(cell.Blocks[i], depth + 1))
                    {
                        yield return inner;
                    }
                }

                break;
            default:
                break;
        }
    }

    // ---- the pool and back ----

    private sealed record Batch(Paragraph[] Paragraphs, string[] Texts, IReadOnlyList<SpellWord>[] Words, string?[] Unsupported, int Generation, CultureInfo Ui, int Attempt, long Moves, int Epoch, EditStamp Stamp);

    private sealed class Result(Batch batch, SpellMark[][]? marks)
    {
        public Batch Batch { get; } = batch;

        public SpellMark[][]? Marks { get; } = marks;

        public int Next { get; set; }
    }

    private void Submit(Batch batch)
    {
        _inFlight = true;
        _flight = batch;
        Batches++;

        // The pool gets the word lists, the checker and the culture, never a paragraph or the model; the marks come back through the dispatcher, and the batch itself never leaves the UI thread.
        var words = batch.Words;
        var checker = _checker;
        var ui = batch.Ui;
        var post = _post;
        Action<SpellMark[][]?> arrive = Arrive;
        _pool(() =>
        {
            var marks = Lookup(words, checker, ui);
            post(() => arrive(marks));
        });
    }

    private static SpellMark[][]? Lookup(IReadOnlyList<SpellWord>[] words, SpellChecker checker, CultureInfo ui)
    {
        try
        {
            var marks = new SpellMark[words.Length][];
            for (var i = 0; i < words.Length; i++)
            {
                marks[i] = [.. ParagraphSpelling.Marks(words[i], checker, ui)];
            }

            return marks;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    // On the UI thread; only queues: the application of a result is a turn of its own.
    private void Arrive(SpellMark[][]? marks)
    {
        var batch = _flight;
        _flight = null;
        _inFlight = false;
        if (_disposed || batch is null)
        {
            return;
        }

        if (marks is null)
        {
            Failures++;
            if (batch.Attempt == 0)
            {
                // Retried once, the same words.
                Submit(batch with { Attempt = 1 });
                return;
            }

            // The second failure: the paragraphs are left unmarked until their text changes.
            _results.Enqueue(new Result(batch, [.. batch.Paragraphs.Select(static _ => s_none)]));
        }
        else
        {
            _results.Enqueue(new Result(batch, marks));
        }

        RequestTurn();
    }

    private void ApplyTurn(double started)
    {
        var model = _tab.Docx.Model;
        var layout = LayoutSource?.Invoke() ?? _tab.Runner.PageLayout;
        var stamp = model.Edits.Stamp;
        var moves = model.Edits.Moves;
        var generation = _checker.Generation;
        var applied = false;
        var processed = 0;
        while (_results.Count > 0)
        {
            var result = _results.Peek();
            var batch = result.Batch;
            for (; result.Next < batch.Paragraphs.Length; result.Next++)
            {
                if (processed > 0 && _milliseconds() - started >= TurnBudgetMs)
                {
                    break;
                }

                processed++;

                var i = result.Next;
                var paragraph = batch.Paragraphs[i];
                var text = generation == batch.Generation ? ProjectedText(paragraph, layout) : null;
                if (text is null || !string.Equals(text, batch.Texts[i], StringComparison.Ordinal))
                {
                    ResultsDropped++;
                    _retried.Remove(paragraph);
                    if (generation != batch.Generation || text is null || moves == batch.Moves)
                    {
                        // Not an edit's doing (an edit is in the tracker and reads the paragraph again): the sweep starts over.
                        _fullDone = false;
                        _epoch++;
                        _sweep?.Dispose();
                        _sweep = null;
                    }

                    continue;
                }

                // The words were read before an edit that may have changed only a run (a language): the entry is current by text alone until the sweep has compared the words.
                SetEntry(paragraph, new SpellEntry(batch.Texts[i], batch.Words[i], batch.Generation, result.Marks![i], batch.Unsupported[i], provisional: false, stamp, moves, batch.Epoch) { WordsUnverified = batch.Stamp != stamp || batch.Moves != moves });
                _noteDirty = true;
                applied = true;
            }

            if (result.Next < batch.Paragraphs.Length)
            {
                break;
            }

            _results.Dequeue();
        }

        if (applied)
        {
            RefreshNote();
            RaiseChanged();
        }

        if (_results.Count > 0 || !_inFlight)
        {
            RequestTurn();
        }
    }

    // ---- reading the text, the language and the note ----

    private string? ProjectedText(Paragraph paragraph, DocumentLayout layout)
    {
        var host = layout.ProjectionHost(StoryRef.Body, paragraph);
        if (ReferenceEquals(host, ProjectionHost.Plain) && !layout.IsComplete)
        {
            return null;
        }

        ParagraphsProjected++;
        if (InRenderPass)
        {
            ProjectionsInRenderPass++;
        }

        return ParagraphProjection.Build(paragraph, host).Text;
    }

    // The resolver snapshots the styles when it is made: one per state of the document.
    private LayoutEffectiveFormat FormatFor(WordDocument model, EditStamp stamp)
    {
        if (_format is null || _formatKey is not { } key || !ReferenceEquals(key.Model, model) || key.Stamp != stamp)
        {
            _format = new LayoutEffectiveFormat(model);
            _formatKey = (model, stamp);
        }

        return _format;
    }

    private static bool SameWords(IReadOnlyList<SpellWord> a, IReadOnlyList<SpellWord> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    // The tag of the first word in a language the dictionaries do not cover (a text with no language says the UI language), never "zxx" (no linguistic content).
    private static string? UnsupportedTag(IReadOnlyList<SpellWord> words, CultureInfo ui)
    {
        foreach (var word in words)
        {
            if (SpellLanguages.For(word.Language, ui) is null)
            {
                var tag = string.IsNullOrWhiteSpace(word.Language) ? ui.Name : word.Language.Trim();
                if (tag.Length > 0 && !tag.StartsWith("zxx", StringComparison.OrdinalIgnoreCase))
                {
                    return tag;
                }
            }
        }

        return null;
    }

    private (int First, int Last)? VisibleNow() => VisibleBlocks?.Invoke();

    // The languages of the paragraphs in view (the entries know them): bounded by the number of blocks it looks at.
    private void RefreshNote()
    {
        var view = VisibleNow();
        if (!_noteDirty && view == _noteView)
        {
            return;
        }

        _noteDirty = false;
        _noteView = view;
        string? note = null;
        if (view is { } range && !_tab.Docx.IsPrefix)
        {
            var blocks = _tab.Docx.Model.Body.Blocks;
            var first = Math.Max(0, range.First);
            var last = Math.Min(blocks.Count - 1, Math.Min(range.Last, first + MaxNoteBlocks));
            var tags = new List<string>();
            for (var i = first; i <= last && tags.Count < 3; i++)
            {
                foreach (var paragraph in ParagraphsOf(blocks[i], 0))
                {
                    if (_cache.TryGet(paragraph, out var entry) && entry.Unsupported is { } tag && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    {
                        tags.Add(tag);
                    }
                }
            }

            if (tags.Count > 0)
            {
                note = string.Join(", ", tags.Select(NameOf));
            }
        }

        var changed = !string.Equals(_note, note, StringComparison.Ordinal);
        _note = note;
        if (changed)
        {
            NoteChanged?.Invoke();
        }
    }

    private static string NameOf(string tag)
    {
        try
        {
            return CultureInfo.GetCultureInfo(tag.Split('-', '_')[0]).EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return tag;
        }
    }

    // The word the caret touches stays unmarked while the caret is where typing left it (the same place in the same paragraph).
    private SpellMark[] WithoutTheWordAtTheCaret(Paragraph paragraph, SpellMark[] marks)
    {
        if (marks.Length == 0 || _typing is not { } typing || !ReferenceEquals(typing.Paragraph, paragraph))
        {
            return marks;
        }

        if (_tab.Editor?.Caret is not { } caret || !ReferenceEquals(caret.Paragraph, paragraph) || caret.Offset != typing.Offset)
        {
            return marks;
        }

        var offset = typing.Offset;
        return marks.Any(m => m.Start <= offset && offset <= m.End) ? [.. marks.Where(m => !(m.Start <= offset && offset <= m.End))] : marks;
    }

    private enum TimerKind
    {
        Debounce,
        Save,
    }
}
