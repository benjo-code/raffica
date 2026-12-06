using Avalonia.Threading;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Viewing;

namespace Raffica.Write.Editing;

/// <summary>Why <see cref="EditSession.CanEdit"/> is false (the status hint names it).</summary>
internal enum EditBlockedReason
{
    /// <summary>Only a prefix of the file is open: the whole model is read on a pool thread and editing starts when it is there.</summary>
    StillOpening,

    /// <summary>A save runs (<see cref="EditSession.BeginSave"/>): input is queued and replayed after it.</summary>
    Saving,

    /// <summary>Write reads the document for a print or a PDF export (<see cref="EditSession.BeginPrint"/>): input is queued and replayed after it, as during a save.</summary>
    Printing,

    /// <summary>The open or the layout ended with an error, or the tab is closed: nothing will become editable.</summary>
    Faulted,
}

/// <summary>
/// The editing state of one tab: the <see cref="TextEditor"/> of its whole model, the caret and the selection, and the one way the document changes,
/// <see cref="Apply"/>. Made on first use (<see cref="WriteTab.EnsureEditor"/>), never at startup; the editor itself is made on the first operation.
/// </summary>
/// <remarks>
/// Rules. All members run on the UI thread (the dispatcher is captured at construction; a call from another thread throws). The model changes only inside
/// <see cref="Apply"/> (or the replay of the queue), under the runner's edit lease: no layout step runs while the model changes, and the layout that the view
/// shows is brought up to date with <see cref="DocumentLayout.ApplyEdit"/> before the lease ends, so a view that reads pages after <see cref="Changed"/> sees
/// pages and model agree (between the engine swap and the page swap of one edit <c>Locate</c> and <c>BlockAt</c> may mix old and new: nobody reads them in
/// that moment, because the UI thread is inside Apply). Only the active view's layout follows an edit (<see cref="ActiveMode"/>): the other one is dropped
/// (<see cref="LayoutRunner.DropFlowLayout"/>) or marked stale (<see cref="LayoutRunner.DropPageLayout"/>) and made again on the switch. The model is the
/// document the tab holds once it is whole; the object does not change after that (a reload would make the session start again with a new
/// <see cref="TextEditor"/>: when the tab's model is another object the session rebinds, <see cref="TextEditor.History"/> is cleared and the selection goes
/// to the start of the document).
/// </remarks>
internal sealed partial class EditSession
{
    /// <summary>The most operations that are kept while a save runs; more are refused (counted in <see cref="DroppedWhileSaving"/>).</summary>
    public const int MaxQueued = 10_000;

    /// <summary>
    /// A replace (or its undo or redo) that changed more paragraphs than this, or more than one note or section-ending paragraph, starts the layout over; else the layout takes the changed paragraphs one by one. One by one costs about a millisecond a paragraph,
    /// starting over costs the layout through the page asked for, whatever changed: under 2 ms at the front of the thesis, about 500 ms at its end (decision "Raffica Write: links, find and replace and breaks (M4.5c)").
    /// </summary>
    internal const int BatchRestartThreshold = 200;

    // The codec of the clipboard fragment (stateless, shared by every editor).
    private static readonly DocxFragmentCodec s_fragmentCodec = new();

    /// <summary>Whether the bytes of a clipboard fragment can be read by the codec (the editor treats a fragment that cannot as absent). The bytes are untrusted: a refusal of any kind is "no".</summary>
    internal static bool FragmentReadable(byte[] bytes)
    {
        try
        {
            return s_fragmentCodec.Read(bytes).Count > 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private readonly WriteTab _tab;
    private readonly Dispatcher _ui;
    private readonly List<(Func<TextEditor, EditResult?> Operation, int ThroughPage, object? Key, bool Typing)> _queue = [];
    private readonly RefreshableFormat _format = new();
    private ((WordDocument Model, EditStamp Stamp, TextRange Range) Key, FormatFacts Facts)? _facts;
    private ((WordDocument Model, EditStamp Stamp, TextRange Range) Key, InspectorView? View)? _inspected;
    private ((WordDocument Model, EditStamp Stamp, TextRange Range) Key, ListFacts Facts)? _listed;
    private object? _numberingSeen;
    private ((WordDocument Model, EditStamp Stamp, TextRange Range) Key, SelectionFormat Format)? _shown;
    private (SelectionFormat Base, IReadOnlyList<PropertyChange> Pending, SelectionFormat Result)? _overlay;
    private bool _selectionDirty;
    private TextEditor? _editor;
    private WordDocument? _bound;
    private TextRange? _selection;
    private LayoutMode _activeMode = LayoutMode.Pages;
    private int _saving;
    private int _printing;
    private TaskCompletionSource? _idle;
    private int _dropped;

    /// <param name="tab">The tab; made on the UI thread (the session keeps that thread's dispatcher).</param>
    public EditSession(WriteTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        _tab = tab;
        _ui = Dispatcher.UIThread;
    }

    /// <summary>
    /// The character format the next typed text takes (owned by the session, never in the model, the history or the revision). Cleared by a real selection change
    /// (<see cref="SetSelection"/> or an operation that moves the selection), by every <see cref="Apply"/> that is not typed text, and by the view on Esc.
    /// </summary>
    public PendingFormat Pending { get; } = new();

    /// <summary>
    /// Raised on the UI thread when the selection really changed (another position or another paragraph object): by <see cref="SetSelection"/> at once, by an edit or by the
    /// replay of a save's queue after <see cref="Changed"/> (once per batch).
    /// </summary>
    public event Action? SelectionChanged;

    /// <summary>Raised on the UI thread once after an operation that changed the document or the selection (not for a refused one), after the lease ended.</summary>
    public event Action? Changed;

    /// <summary>
    /// Raised on the UI thread, before <see cref="Changed"/>, when an operation, an undo or a redo added a picture to the document or took one away (<see cref="ObjectChange.MediaAdded"/> and <see cref="ObjectChange.MediaRemoved"/>): the owner of
    /// the layout's picture cache clears it and prefetches the pictures in view.
    /// </summary>
    public event Action? PicturesChanged;

    /// <summary>
    /// Rises whenever an operation, an undo or a redo may have changed the sections or what they share (section properties, a move, a change in the body); it stays the same while text is typed in a header or footer.
    /// What is worked out from the sections (the status line of a shared footer) is kept while it is the same.
    /// </summary>
    public int SectionEpoch { get; private set; }

    /// <summary>
    /// Raised on the UI thread, once, when a replace failed and faulted the session (<see cref="Replace"/>), and once per replayed batch when input that a save queued was not (fully) replayed and the user must hear of it: the session could no longer
    /// edit when the save ended (the reason says why), or a replayed operation failed and faulted the session (<see cref="EditBlockedReason.Faulted"/>). The operations that were
    /// not replayed are counted in <see cref="DroppedWhileSaving"/>. A stale-position refusal of one operation is only skipped and raises nothing.
    /// </summary>
    public event Action<EditBlockedReason>? InputDropped;

    /// <summary>
    /// Whether an exception of an operation must fault the session: every exception except <see cref="StalePositionException"/>, the text editor's own refusal of a stale position,
    /// which it throws before it has changed anything. Any other exception, argument exceptions of the framework included, may have been thrown after the model changed and before
    /// the revision was raised (the revision is raised at the end of an operation), so nothing can tell whether model, history and layout still agree. The key path, the command path
    /// and the replay of a save's queue use this one rule.
    /// </summary>
    internal static bool MustFault(Exception exception) => exception is not StalePositionException;

    /// <summary>Why editing is not possible now; null when it is. Faulted wins over StillOpening, which wins over Saving, which wins over Printing.</summary>
    public EditBlockedReason? BlockedReason
    {
        get
        {
            if (_tab.IsDisposed || _tab.Runner.IsFaulted)
            {
                return EditBlockedReason.Faulted;
            }

            if (!_tab.Runner.FullModelReady)
            {
                return EditBlockedReason.StillOpening;
            }

            return _saving > 0 ? EditBlockedReason.Saving : _printing > 0 ? EditBlockedReason.Printing : null;
        }
    }

    /// <summary>True from <see cref="BeginSave"/> until the last save handle is disposed: a save runs (what was queued is replayed when the last scope of either kind ends, on the UI thread).</summary>
    public bool IsSaving => Volatile.Read(ref _saving) > 0;

    /// <summary>True from <see cref="BeginPrint"/> until the last print handle is disposed: the document is read for a print or a PDF export.</summary>
    public bool IsPrinting => Volatile.Read(ref _printing) > 0;

    /// <summary>
    /// True while a save or a print scope is open (<see cref="BeginSave"/>, <see cref="BeginPrint"/>): a pool thread may read the model, so nothing may change it or start work that would (input is queued).
    /// A volatile read of two counters, safe from any thread.
    /// </summary>
    public bool IsReadingModel => Volatile.Read(ref _saving) + Volatile.Read(ref _printing) > 0;

    /// <summary>True when the whole model is loaded, nothing failed and no save or print scope is open.</summary>
    public bool CanEdit => BlockedReason is null;

    /// <summary>The caret: the moving end of the selection; null before the first operation or for a document without a paragraph at the top level.</summary>
    public TextPosition? Caret => Selection?.End;

    /// <summary>The selection (collapsed for a caret); the start of the document before the first operation once the model is whole. Positions belong to the current model.</summary>
    public TextRange? Selection
    {
        get
        {
            if (_selection is null && CanEdit)
            {
                Bind();
            }

            return _selection;
        }
    }

    /// <summary>Puts the selection (the pointer and keys of the view do; the positions must belong to the model). Raises nothing.</summary>
    public void SetSelection(TextRange? selection)
    {
        VerifyAccess();
        // Choosing a text selection ends the selection of an object, also when the text selection is the one that was there.
        ClearObjectSelection();
        if (SameSelection(_selection, selection))
        {
            return;
        }

        _selection = selection;
        Pending.Clear();
        SelectionChanged?.Invoke();
    }

    private static bool SameSelection(TextRange? a, TextRange? b) =>
        a is null || b is null ? a is null && b is null : SamePosition(a.Value.Start, b.Value.Start) && SamePosition(a.Value.End, b.Value.End);

    private static bool SamePosition(TextPosition a, TextPosition b) => ReferenceEquals(a.Paragraph, b.Paragraph) && a.Offset == b.Offset && a.Story.Equals(b.Story);

    // Puts the selection of an operation (inside Run): the event is due when it moved, and anything but typed text ends the pending format.
    private void MoveSelection(TextRange selection, bool typing)
    {
        if (!SameSelection(_selection, selection))
        {
            _selectionDirty = true;
            DropObjectSelectionInOperation();
        }

        _selection = selection;
        if (!typing)
        {
            Pending.Clear();
        }
    }

    private bool _picturesChanged;

    // Once per batch of operations, before Changed: the view clears its picture cache and decodes what is in view.
    private void RaisePicturesChanged()
    {
        if (_picturesChanged)
        {
            _picturesChanged = false;
            PicturesChanged?.Invoke();
        }
    }

    private void RaiseSelectionChanged()
    {
        if (_selectionDirty)
        {
            _selectionDirty = false;
            SelectionChanged?.Invoke();
        }
    }

    /// <summary>
    /// The layout the next edit follows: pages (the default) or strips. Switching to pages makes a stale pages layout again at once
    /// (<see cref="LayoutRunner.RebuildPageLayoutIfStale"/>), so the pages layout is never both active and stale.
    /// </summary>
    public LayoutMode ActiveMode
    {
        get => _activeMode;
        set
        {
            VerifyAccess();
            _activeMode = value;
            if (value == LayoutMode.Pages && !_tab.IsDisposed)
            {
                _tab.Runner.RebuildPageLayoutIfStale();
                WakeFields();
            }
        }
    }

    /// <summary>The operations refused because the queue of a save was full.</summary>
    public int DroppedWhileSaving => Volatile.Read(ref _dropped);

    /// <summary>The operations waiting for a save to end.</summary>
    public int PendingCount => _queue.Count;

    /// <summary>True when an undo step is there. Safe: read on the UI thread between operations (no lease is held then); false before the first operation.</summary>
    public bool CanUndo => _editor?.History.CanUndo ?? false;

    /// <summary>True when a redo step is there (see <see cref="CanUndo"/>).</summary>
    public bool CanRedo => _editor?.History.CanRedo ?? false;

    /// <summary>
    /// The facts the rules of the formatting commands need about <paramref name="range"/> (see <see cref="TextEditor.ReadFormatFacts"/>, which bounds the read for a large selection). The answer
    /// is remembered for the model, its edit stamp (revision and derived version) and the range, so every further question while nothing of the three changed (a scroll, a zoom, the next command asked) costs nothing; a
    /// selection change, an edit (a style edit raises the revision too) or a new model reads again. Call it on the UI thread and only while <see cref="CanEdit"/>.
    /// </summary>
    public FormatFacts ReadFormatFacts(TextRange range)
    {
        var model = _tab.Docx.Model;
        var key = (model, model.Edits.Stamp, range);
        if (_facts is { } known && known.Key.Equals(key))
        {
            return known.Facts;
        }

        var facts = Editor.ReadFormatFacts(range);
        FactReads++;
        _facts = (key, facts);
        return facts;
    }

    /// <summary>
    /// What the formatting pane lists for <paramref name="range"/> (see <see cref="TextEditor.InspectBounded"/>): null when the selection touches more blocks than the pane reads. The answer is
    /// remembered for the model, its edit stamp and the range, so asking again while none of the three changed costs nothing. Call it on the UI thread and only while <see cref="CanEdit"/>.
    /// </summary>
    public InspectorView? ReadInspector(TextRange range)
    {
        var model = _tab.Docx.Model;
        var key = (model, model.Edits.Stamp, range);
        if (_inspected is { } known && known.Key.Equals(key))
        {
            return known.View;
        }

        var view = Editor.InspectBounded(range);
        InspectorReads++;
        _inspected = (key, view);
        return view;
    }

    /// <summary>How many times <see cref="ReadInspector"/> read the model instead of answering from memory (tests).</summary>
    internal int InspectorReads { get; private set; }

    /// <summary>How many times <see cref="ReadFormatFacts"/> read the model instead of answering from memory (tests).</summary>
    internal int FactReads { get; private set; }

    /// <summary>
    /// What the list commands need to know about <paramref name="range"/> (see <see cref="TextEditor.ReadListFacts"/>, which builds story-wide data and is not remembered by the editor). The answer is
    /// remembered for the model, its edit stamp and the range, so asking again while none of the three changed costs nothing. Call it on the UI thread and only while <see cref="CanEdit"/>, and never
    /// from the key path: it is asked by the debounced refresh of the ribbon.
    /// </summary>
    public ListFacts ReadListFacts(TextRange range)
    {
        var model = _tab.Docx.Model;
        var key = (model, model.Edits.Stamp, range);
        if (_listed is { } known && known.Key.Equals(key))
        {
            return known.Facts;
        }

        var facts = Editor.ReadListFacts(range);
        ListReads++;
        _listed = (key, facts);
        return facts;
    }

    /// <summary>How many times <see cref="ReadListFacts"/> read the model instead of answering from memory (tests).</summary>
    internal int ListReads { get; private set; }

    /// <summary>
    /// The formatting of <paramref name="range"/> as the ribbon shows it (see <see cref="SelectionFormat"/>), with the pending format on top at a caret. The read of the model is remembered for the
    /// model, its edit stamp and the range, so every further question while nothing of the three changed costs nothing, and it never walks more than <see cref="TextEditor.MaxFactBlocks"/> blocks
    /// (a larger selection shows everything as mixed). Call it on the UI thread and only while <see cref="CanEdit"/>.
    /// </summary>
    public SelectionFormat ReadSelectionFormat(TextRange range)
    {
        var model = _tab.Docx.Model;
        var key = (model, model.Edits.Stamp, range);
        if (_shown is not { } known || !known.Key.Equals(key))
        {
            var covered = Editor.ReadCovered(range);
            var defaultStyle = model.Styles?.Styles.FirstOrDefault(style => style.IsDefault && (style.Type ?? "paragraph") == "paragraph")?.Id;
            known = (key, SelectionFormat.Read(covered, _format.Current(), defaultStyle));
            _shown = known;
            FormatReads++;
        }

        if (!range.IsEmpty || Pending.Changes.Count == 0)
        {
            return known.Format;
        }

        // The pending overlay is made once per pending format and base.
        if (_overlay is { } shown && ReferenceEquals(shown.Base, known.Format) && ReferenceEquals(shown.Pending, Pending.Changes))
        {
            return shown.Result;
        }

        var result = known.Format.WithPending(Pending.Changes);
        _overlay = (known.Format, Pending.Changes, result);
        return result;
    }

    /// <summary>The fully resolved formatting of a paragraph as the layout resolves it (styles, numbering and the table style of the cell the paragraph is in): the one definition a command reads before it flips or steps a value.</summary>
    public ResolvedParagraph ResolveParagraph(StoryRef story, Paragraph paragraph) => _format.Current().ResolveParagraph(story, paragraph);

    /// <summary>How many times <see cref="ReadSelectionFormat"/> read the model instead of answering from memory (tests).</summary>
    internal int FormatReads { get; private set; }

    /// <summary>The text editor of the current model; made on first use. Throws unless <see cref="CanEdit"/>. Use it only inside an operation of <see cref="Apply"/>.</summary>
    public TextEditor Editor => Bind();

    /// <summary>
    /// Runs one editing operation on the model and brings the active layout up to date: takes the edit lease, runs <paramref name="operation"/> on the UI thread,
    /// calls <see cref="DocumentLayout.ApplyEdit"/> for every <see cref="BlockChange"/> of the result in order on the active layout (pages through
    /// <paramref name="throughPage"/> are right when this returns), drops the other layout, sets the caret from the result (a <see cref="EditResult.Selected"/>
    /// range becomes the selection and the document stays as it is), ends the lease and raises <see cref="Changed"/> once. A refused operation (a null result, or
    /// no changes and no <c>Selected</c>) changes nothing and raises nothing. Returns the result, or null when refused, blocked or queued (<see cref="BlockedReason"/>
    /// says which of the last two).
    /// </summary>
    /// <remarks>
    /// While a save runs the operation is queued (null is returned) and replayed in arrival order when the save ends, through the same path under one lease for the
    /// whole batch with one <see cref="Changed"/>; an operation that is queued must read the caret and selection when it runs, not when it is queued. The queue holds
    /// <see cref="MaxQueued"/> operations; later ones are refused and counted. An operation with a <paramref name="coalesceKey"/> that directly follows a queued operation with the same key (the same object) replaces it, so a gesture that
    /// changes the selection many times (a drag) costs one slot; an operation of another kind in between ends the run. If an operation of the replay throws, the exception does not reach the caller of the save handle's Dispose: a
    /// <see cref="StalePositionException"/> only skips that operation (counted in <see cref="DroppedWhileSaving"/>), any other exception faults the session (<see cref="MustFault"/>), the failed
    /// operation and the rest of the batch are counted in <see cref="DroppedWhileSaving"/> and <see cref="InputDropped"/> is raised once. An operation that is not queued and throws propagates to
    /// the caller of <see cref="Apply"/>, which decides with <see cref="MustFault"/> whether the session must fault. The <see cref="BlockChange.OldBlocks"/> of the returned result are read-only snapshots (the history's own for an undo or redo; a move's are the live pre-move objects, never mutate them): never
    /// change them. A cut is a copy and a delete: when its result has no <c>Changes</c> the delete was refused and the clipboard must not be replaced. An exception of
    /// the layout (it is faulted for good) makes the session faulted (<see cref="EditBlockedReason.Faulted"/>, the runner's fault is the same one): it goes to the caller once, after the lease ended and <see cref="Changed"/> was raised; every later call is refused without touching the model.
    /// </remarks>
    public EditResult? Apply(Func<TextEditor, EditResult?> operation, int throughPage, object? coalesceKey = null, bool typing = false)
    {
        ArgumentNullException.ThrowIfNull(operation);
        VerifyAccess();
        switch (BlockedReason)
        {
            case null:
                break;
            case EditBlockedReason.Saving or EditBlockedReason.Printing:
                if (coalesceKey is not null && _queue.Count > 0 && ReferenceEquals(_queue[^1].Key, coalesceKey))
                {
                    // The same gesture again (a drag): the latest operation replaces the one before it, which nothing has followed.
                    _queue[^1] = (operation, throughPage, coalesceKey, typing);
                }
                else if (_queue.Count >= MaxQueued)
                {
                    Interlocked.Increment(ref _dropped);
                }
                else
                {
                    _queue.Add((operation, throughPage, coalesceKey, typing));
                }

                return null;
            default:
                return null;
        }

        EditResult? result = null;
        var changed = false;
        try
        {
            var stamp = Stamp();
            using var lease = _tab.Runner.PauseForEdit();
            Mark(EditPhases.Lease, stamp);
            result = Run(operation, throughPage, typing, ref changed);
        }
        finally
        {
            var stamp = Stamp();
            if (changed)
            {
                RaisePicturesChanged();
                Changed?.Invoke();
            }

            Mark(EditPhases.Changed, stamp);
            PublishFieldNotice();
            stamp = Stamp();
            RaiseSelectionChanged();
            RaiseObjectSelectionChanged();
            Mark(EditPhases.SelectionEvent, stamp);
        }

        return result;
    }

    /// <summary>
    /// Replaces one search hit (<see cref="TextEditor.Replace"/>) through <see cref="Apply"/>. Null when nothing was replaced: the hit is stale or not replaceable, or the session cannot edit now. Unlike typed input a replace
    /// is never queued behind a save (<see cref="BlockedReason"/>). A prefix document cannot be edited at all (<see cref="EditBlockedReason.StillOpening"/>). Nothing is thrown for a failure of the operation: it faults
    /// the session (<see cref="MustFault"/>), raises <see cref="Changed"/> and <see cref="InputDropped"/> and gives null.
    /// </summary>
    public EditResult? Replace(SearchHit hit, string replacement, int throughPage) =>
        CanEdit ? Guarded(() => Apply(editor => editor.Replace(hit, replacement), throughPage)) : null;

    /// <summary>
    /// Replaces the search hits as one undo step (<see cref="TextEditor.ReplaceAll"/>) through <see cref="Apply"/> and says how many were replaced and skipped. Null when the session cannot edit now: a save runs (a replace is
    /// never queued), the whole model is not there yet, the session has failed, or this replace failed it (see <see cref="Replace"/>).
    /// </summary>
    public ReplaceAllResult? ReplaceAll(IReadOnlyList<SearchHit> hits, string replacement, int throughPage)
    {
        ArgumentNullException.ThrowIfNull(hits);
        if (!CanEdit)
        {
            return null;
        }

        return Guarded(() =>
        {
            ReplaceAllResult? outcome = null;
            Apply(editor => (outcome = editor.ReplaceAll(hits, replacement)).Result, throughPage);
            return outcome;
        });
    }

    // A command that has no view to guard it, under the rule of the keys (MustFault): any failure but the editor's refusal of a stale position faults the session, because the model may have changed without an edit being
    // raised, and the view and the owner of the tab hear of it. The failure stays with the runner; the caller gets null.
    private T? Guarded<T>(Func<T?> command)
        where T : class
    {
        try
        {
            return command();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var runner = _tab.Runner;
            if (BlockedReason != EditBlockedReason.Faulted)
            {
                if (!MustFault(ex))
                {
                    return null;
                }

                runner.FailEdit(ex);
                Changed?.Invoke();
            }

            // A failure of the layout has faulted the session inside Apply, which raised Changed.
            InputDropped?.Invoke(EditBlockedReason.Faulted);
            return null;
        }
    }

    /// <summary>The measurement's record of where the time of an edit goes; null in a normal run (see <see cref="EditPhases"/>).</summary>
    internal EditPhases? Phases { get; set; }

    private long Stamp() => Phases is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

    private void Mark(int phase, long stamp) => Phases?.Add(phase, stamp);

    /// <summary>
    /// Shows <paramref name="text"/> as the input method preedit at <paramref name="at"/> on the active layout, or removes it (null or empty text), under the edit
    /// lease: the preedit is in no model, so it does not touch the history, the revision or the dirty state, and a save may run while it is shown (it is allowed
    /// while <see cref="EditBlockedReason.Saving"/>). Refused (false) while only a prefix is open, after a failure, and when the layout cannot show it there. A layout failure
    /// faults the session as for an edit and goes on to the caller.
    /// </summary>
    public bool SetPreedit(TextPosition at, string? text, int throughPage)
    {
        VerifyAccess();
        if (BlockedReason is EditBlockedReason.Faulted or EditBlockedReason.StillOpening)
        {
            return false;
        }

        var runner = _tab.Runner;
        var active = _activeMode == LayoutMode.Flow ? runner.FlowLayout : (runner.PageLayoutIsStale ? null : runner.PageLayout);
        if (active is null)
        {
            return false;
        }

        try
        {
            using var lease = runner.PauseForEdit();
            return active.SetPreedit(at, text, throughPage);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            runner.FailEdit(ex);
            DropOther(runner);
            throw;
        }
    }

    /// <summary>
    /// Starts a save: <see cref="CanEdit"/> is false with the reason <see cref="EditBlockedReason.Saving"/> until the returned handle is disposed (twice is safe), and
    /// input meanwhile is queued. Disposing the last open handle replays the queue. For the save flow of 4.3b; nests. <c>BeginSave</c> is a UI-thread call; the
    /// handle may be disposed on any thread (twice, or from two threads, ends the save once): a dispose off the UI thread is marshaled to the UI thread through
    /// the dispatcher captured at construction, so the save ends (and the replay runs) when that thread next runs its queue, and <see cref="CanEdit"/> stays false until then.
    /// An exception of the replay then reaches the dispatcher's unhandled-exception path instead of the disposing caller.
    /// </summary>
    public IDisposable BeginSave()
    {
        VerifyAccess();
        var first = !IsReadingModel;
        _saving++;
        if (first)
        {
            SaveStarted?.Invoke();
        }

        return new SaveScope(this, print: false);
    }

    /// <summary>
    /// Starts a print scope: the queue of <see cref="BeginSave"/> (input is queued and replayed in arrival order when the last scope of either kind ends), with the reason <see cref="EditBlockedReason.Printing"/>
    /// while no save scope is open (<see cref="EditBlockedReason.Saving"/> otherwise). For the print snapshot (<see cref="Printing.PrintSnapshot"/>), which reads the model on a pool thread under the lease; nests.
    /// A UI-thread call; the handle may be disposed on any thread (twice is safe), as the save handle.
    /// </summary>
    public IDisposable BeginPrint()
    {
        VerifyAccess();
        var first = !IsReadingModel;
        _printing++;
        if (first)
        {
            SaveStarted?.Invoke();
        }

        return new SaveScope(this, print: true);
    }

    /// <summary>Completes when no save or print scope is open any more (at once when none is); the continuation runs after the replay of what was queued. UI thread.</summary>
    internal Task WhenNotReadingModelAsync()
    {
        VerifyAccess();
        if (!IsReadingModel)
        {
            return Task.CompletedTask;
        }

        _idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _idle.Task;
    }

    // On the UI thread (SaveScope marshals).
    private void EndSave() => EndScope(print: false);

    private void EndPrint() => EndScope(print: true);

    private void EndScope(bool print)
    {
        if (print)
        {
            _printing--;
        }
        else
        {
            _saving--;
        }

        if (!IsReadingModel && _idle is { } idle)
        {
            // The waiters run later (asynchronous continuations), after the replay below.
            _idle = null;
            idle.TrySetResult();
        }

        try
        {
            ReplayQueue();
        }
        finally
        {
            if (!IsReadingModel)
            {
                ReadingEnded?.Invoke();
            }
        }
    }

    // What was queued while a save or a print read the model, once the last scope has ended. On the UI thread.
    private void ReplayQueue()
    {
        if (IsReadingModel || _queue.Count == 0)
        {
            return;
        }

        var batch = _queue.ToArray();
        _queue.Clear();
        if (BlockedReason is { } blocked)
        {
            // Nothing can be replayed (the session failed during the save, or the model is no longer whole): the input is dropped, counted, and the user is told.
            Interlocked.Add(ref _dropped, batch.Length);
            InputDropped?.Invoke(blocked);
            return;
        }

        var changed = false;
        EditBlockedReason? dropped = null;
        try
        {
            using var lease = _tab.Runner.PauseForEdit();
            for (var i = 0; i < batch.Length; i++)
            {
                try
                {
                    Run(batch[i].Operation, batch[i].ThroughPage, batch[i].Typing, ref changed);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    var runner = _tab.Runner;
                    if (BlockedReason != EditBlockedReason.Faulted)
                    {
                        if (!MustFault(ex))
                        {
                            // The editor refused a stale position before changing anything: this one operation is lost, the rest still run.
                            Interlocked.Increment(ref _dropped);
                            continue;
                        }

                        runner.FailEdit(ex);
                        DropOther(runner);
                    }

                    // The session is faulted (by the layout inside Run, or just now): the failed operation and the rest of the batch are not replayed.
                    Interlocked.Add(ref _dropped, batch.Length - i);
                    changed = true;
                    dropped = EditBlockedReason.Faulted;
                    break;
                }
            }
        }
        finally
        {
            if (changed)
            {
                RaisePicturesChanged();
                Changed?.Invoke();
            }

            PublishFieldNotice();
            RaiseSelectionChanged();
            RaiseObjectSelectionChanged();
        }

        if (dropped is { } reason)
        {
            InputDropped?.Invoke(reason);
        }
    }

    // The operation and the layout, under the lease. Sets changed when the document or the selection changed (also when the layout then throws).
    private EditResult? Run(Func<TextEditor, EditResult?> operation, int throughPage, bool typing, ref bool changed)
    {
        var stamp = Stamp();
        var editor = Bind();
        var model = _tab.Docx.Model;
        var derivedBefore = model.Edits.Stamp.DerivedVersion;
        var result = operation(editor);
        NoteNumbering(_tab.Docx.Model);
        Mark(EditPhases.Operation, stamp);

        // The derived version moved and the result does not say why (a refused undo that rolled a derived record back swaps equal clones into the document): the layout still shows the old objects, so it starts over.
        var unexplained = model.Edits.Stamp.DerivedVersion != derivedBefore && result?.DerivedChanges is null;
        if (result is null)
        {
            if (unexplained)
            {
                changed = true;
                NoteForFields(null, resync: true);
                ResyncLayout(throughPage);
            }

            return null;
        }

        var styled = result.Style is not null;
        var sectioned = result.Sections is not null;

        // The state of a comment (resolved or open) and the comments an undo or redo brings back or takes away are in the comments part and change no block: the document changed all the same (the revision and the moves rose), so the
        // tab is dirty and the pane, the marks and the outline are told. The layout shows no comment, so no layout work follows (the loop over the changes below has none to apply).
        var commented = result.Objects is { CommentsAdded.Count: > 0 } or { CommentsRemoved.Count: > 0 };
        if (result.Changes.Count == 0 && !styled && !sectioned && !commented && result.DerivedChanges is null && !unexplained)
        {
            if (result.Selected is { } selected)
            {
                MoveSelection(selected, typing);
                changed = true;
                return result;
            }

            return null;
        }

        // The sections and what they share can only have changed when the result carries section properties, a move, or a change outside a header or footer story; typing in a footer changes none of it.
        if (sectioned || result.Move is not null || result.Changes.Any(c => c.Story.Kind != StoryKind.HeaderFooter))
        {
            SectionEpoch++;
        }

        // The model has changed now: whatever happens next, the view must hear of it.
        changed = true;
        NoteForFields(result, unexplained);
        if (result.Objects is { } objects && (objects.MediaAdded.Count > 0 || objects.MediaRemoved.Count > 0))
        {
            _picturesChanged = true;
        }

        // A formatting operation changes no text: the selection that was there stays (a toggle pressed twice must see the same selection twice).
        stamp = Stamp();
        MoveSelection(result.KeepSelection && _selection is { } kept ? kept : new TextRange(result.Caret, result.Caret), typing);
        if (styled)
        {
            // The style sheet changed (a style step, or an undo or redo that carries one): the editor's resolver snapshots the styles and is made again.
            _format.Invalidate(_tab.Docx.Model);
        }

        // A selected object stays only while the model still holds it (nothing is read when none is selected).
        ReconcileObjectSelection();
        Mark(EditPhases.Selection, stamp);

        var runner = _tab.Runner;
        var active = ActiveLayout;
        stamp = Stamp();
        try
        {
            if (active is not null)
            {
                if (sectioned)
                {
                    // Section properties changed (page setup, header and footer references, left and right pages): the engine read them once, so the layout starts over on a fresh engine
                    // as for a style, and the block changes (a carrier paragraph) are not applied into it either. Nothing else is rebuilt: the editor's format does not read sections.
                    active.Resection(throughPage);
                }
                else if (styled || unexplained || CarriesRefreshRecords(result) || (result.Batch && IsCheaperStartedOver(result.Changes)))
                {
                    // Restyle starts the layout over on a fresh engine that reads the model as it is now, block changes included: applying the block changes into it as well
                    // would plan the same blocks twice, so they are not applied (the oracle gates of the formatting steps do the same). A replace of many paragraphs, or of
                    // several that would each start the layout over, is cheaper that way than one by one; one that also carries refresh records has indices to give it that no
                    // longer fit.
                    active.Restyle(throughPage);
                }
                else
                {
                    foreach (var change in result.ChangesInApplyOrder())
                    {
                        active.ApplyEdit(change, throughPage);
                    }
                }
            }

            Mark(EditPhases.Layout, stamp);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The layout is faulted for good and no longer shows the model: the session is faulted with it (CanEdit false, nothing more is edited), the other
            // layout is dropped too, and the caller hears of it once (Apply raises Changed, then the exception goes on).
            runner.FailEdit(ex);
            DropOther(runner);
            throw;
        }

        DropOther(runner);
        return result;
    }

    // An undo or redo of a replace that also reverted or replayed the records of a field refresh: the indices of its changes and of its records are each those of one moment (see EditResult.DerivedChanges) and need not
    // fit the model as it is now, which holds all of them. Nothing is read at those indices: the layout starts over and the next field refresh looks at everything.
    private static bool CarriesRefreshRecords(EditResult result) => result.Batch && result.DerivedChanges is { Count: > 0 };

    // Whether the layout takes the changes of a replace faster started over than one by one: more of them than the threshold, or more than one that can start it over by itself. A note the layout does not show (yet,
    // or any more: an earlier change cuts the pages behind the one asked for) and a paragraph that ends a section each do that, every time. The block as it was says whether it ends one (a replace does not change that),
    // so no index of a change is read: after a redo the records of a refresh may have moved the blocks.
    private static bool IsCheaperStartedOver(IReadOnlyList<BlockChange> changes) =>
        changes.Count > BatchRestartThreshold
        || changes.Count(change => change.Story.Kind != StoryKind.Body || (change.OldBlocks.Count > 0 && change.OldBlocks[0] is Paragraph { SectionBreak: not null })) > 1;

    // A list command on a document that had no numbering part makes one inside the edit; the editor's resolver was built with none and would not see any list (a toggle of the same list would add
    // one again). The resolver is made again whenever the numbering part is another object than the one it was built for (a part that appears, never one that goes: definitions are never removed).
    private void NoteNumbering(WordDocument model)
    {
        if (!ReferenceEquals(_numberingSeen, model.Numbering))
        {
            _numberingSeen = model.Numbering;
            _format.Invalidate(model);
        }
    }

    /// <summary>The layout the next edit follows (pages, or strips in the writing view); null while the pages layout is stale.</summary>
    internal DocumentLayout? ActiveLayout => _activeMode == LayoutMode.Flow ? _tab.Runner.FlowLayout : (_tab.Runner.PageLayoutIsStale ? null : _tab.Runner.PageLayout);

    /// <summary>The projection host of the active layout for a paragraph: what the layout counts as the text of a field result there.</summary>
    internal IProjectionHost ProjectionHostFor(StoryRef story, Paragraph paragraph) => Host(story, paragraph);

    // The layout starts over on the model as it is now (its objects were swapped for equal clones, or it is unknown which blocks changed); a failure faults the session as for an edit.
    private void ResyncLayout(int throughPage)
    {
        var runner = _tab.Runner;
        try
        {
            ActiveLayout?.Restyle(throughPage);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            runner.FailEdit(ex);
            DropOther(runner);
            throw;
        }

        DropOther(runner);
    }

    // What the field refresh has to look at after the operations of one batch: the blocks they changed, or everything (a style or section change, or a layout that had to start over).
    private List<BlockChange>? _fieldTouched;
    private bool _fieldAll;

    private void NoteForFields(EditResult? result, bool resync)
    {
        if (!_tab.RefreshesFields)
        {
            return;
        }

        if (resync || result is null || result.Style is not null || result.Sections is not null || CarriesRefreshRecords(result))
        {
            _fieldAll = true;
            return;
        }

        (_fieldTouched ??= []).AddRange(result.Changes);
        if (result.DerivedChanges is { } derived)
        {
            _fieldTouched.AddRange(derived);
        }
    }

    // The pages view is back: a refresh runner the tab already has (a mode switch makes none) brings the page results current that it could not read in the writing view. It only restarts its timer; nothing is refreshed here.
    private void WakeFields()
    {
        if (!_tab.RefreshesFields)
        {
            return;
        }

        try
        {
            _tab.Fields?.PagesBack();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The refresh is a convenience: it must never break the switch of the view.
            _tab.FieldWiringFailures++;
        }
    }

    // Once per batch, after Changed: tells the tab's refresh runner (made here on the first edit) which blocks changed. It only stores them and restarts a timer; nothing is refreshed in the key handler.
    private void PublishFieldNotice()
    {
        if (_fieldTouched is null && !_fieldAll)
        {
            return;
        }

        var touched = _fieldAll ? null : _fieldTouched;
        _fieldTouched = null;
        _fieldAll = false;
        if (_tab.IsDisposed || !_tab.RefreshesFields)
        {
            return;
        }

        try
        {
            _tab.EnsureFields().Notify(touched);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The refresh is a convenience: it must never break the edit that asked for it.
            _tab.FieldWiringFailures++;
        }
    }

    /// <summary>
    /// A field refresh rewrote the results of <paramref name="content"/> (under the lease, on the UI thread): the selection follows them (a position inside a replaced result goes to its start, one behind it moves with it). Raises
    /// <see cref="SelectionChanged"/> when it moved. Not an edit: nothing is recorded and the pending format stays.
    /// </summary>
    internal void FollowDerivedContent(IReadOnlyList<BlockChange> content)
    {
        VerifyAccess();
        if (_selection is not { } selection || content.Count == 0)
        {
            return;
        }

        var moved = new TextRange(FieldPositions.Follow(selection.Start, content), FieldPositions.Follow(selection.End, content));
        if (SameSelection(selection, moved))
        {
            return;
        }

        _selection = moved;
        _selectionDirty = true;
        RaiseSelectionChanged();
    }

    /// <summary>The style sheet gained styles outside an edit (a field refresh added entry styles): the editor's format, whose resolver snapshots the styles, is made again.</summary>
    internal void FollowAddedStyles()
    {
        VerifyAccess();
        _format.Invalidate(_tab.Docx.Model);
    }

    /// <summary>Drops the layout the session does not follow (needs the edit lease): a refresh changed the model, so the other view is made again from it on its next use.</summary>
    internal void DropInactiveLayout() => DropOther(_tab.Runner);

    private void DropOther(LayoutRunner runner)
    {
        if (_activeMode == LayoutMode.Flow)
        {
            runner.DropPageLayout();
        }
        else
        {
            runner.DropFlowLayout();
        }
    }

    // The editor of the tab's current model: made on first use; another model object makes a new one (and ends the history of the old).
    private TextEditor Bind()
    {
        if (BlockedReason is { } reason)
        {
            throw new InvalidOperationException($"The document cannot be edited now ({reason}).");
        }

        var model = _tab.Docx.Model;
        if (_editor is null || !ReferenceEquals(_bound, model))
        {
            _editor?.History.Clear();
            if (_editor is not null)
            {
                DropObjectSelectionInOperation();
            }

            _format.Invalidate(model);
            _editor = new TextEditor(model, Host, EditorTime, format: _format) { FragmentCodec = s_fragmentCodec, PictureBytes = ReadPictureBytes, AcceptsAddress = OpensAddress };
            _bound = model;
            _numberingSeen = model.Numbering;
            _selection = StartOf(model);
        }

        return _editor;
    }

    /// <summary>The addresses Write writes and opens: what the gate of Core accepts (web and e-mail addresses).</summary>
    internal static bool OpensAddress(string address) => Raffica.Core.Text.ExternalLink.TryParse(address, out _);

    /// <summary>The clock of the editor the session makes (null: the system clock). A test sets it before the editor is first used, so that the one-step-per-second rule of the nudges cannot depend on how long the machine takes.</summary>
    internal TimeProvider? EditorTime { get; set; }

    // The original bytes of a picture of the main story, for Reset size: the pending pictures first, then the package (the source does both); null when they are not at hand.
    private ReadOnlyMemory<byte>? ReadPictureBytes(string relationshipId)
    {
        try
        {
            var bytes = _tab.Images.Read(relationshipId);
            return bytes.IsEmpty ? null : bytes;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException)
        {
            return null;
        }
    }

    private IProjectionHost Host(StoryRef story, Paragraph paragraph)
    {
        var runner = _tab.Runner;
        var layout = (_activeMode == LayoutMode.Flow ? runner.FlowLayout : null) ?? runner.PageLayout;
        return layout.ProjectionHost(story, paragraph);
    }

    private static TextRange? StartOf(WordDocument model)
    {
        foreach (var block in model.Body.Blocks)
        {
            if (block is Paragraph paragraph)
            {
                var start = new TextPosition(StoryRef.Body, paragraph, 0);
                return new TextRange(start, start);
            }
        }

        return null;
    }

    private void VerifyAccess()
    {
        if (!_ui.CheckAccess())
        {
            throw new InvalidOperationException("The editing session belongs to the UI thread.");
        }
    }

    // The editor's format resolver snapshots the styles when it is made: made again after every style change and for another model.
    private sealed class RefreshableFormat : IEffectiveFormat
    {
        private LayoutEffectiveFormat? _inner;
        private WordDocument? _model;

        public void Invalidate(WordDocument model)
        {
            _model = model;
            _inner = null;
        }

        public EffectiveRun ForRun(StoryRef story, Paragraph paragraph, Run run) => Inner().ForRun(story, paragraph, run);

        public Func<Run, EffectiveRun> RunsOf(StoryRef story, Paragraph paragraph) => Inner().RunsOf(story, paragraph);

        public EffectiveRun ForMark(StoryRef story, Paragraph paragraph) => Inner().ForMark(story, paragraph);

        public EffectiveParagraph ForParagraph(StoryRef story, Paragraph paragraph) => Inner().ForParagraph(story, paragraph);

        public LayoutEffectiveFormat Current() => Inner();

        private LayoutEffectiveFormat Inner() => _inner ??= new LayoutEffectiveFormat(_model ?? throw new InvalidOperationException("No document."));
    }

    // The handle of a save or a print scope.
    private sealed class SaveScope(EditSession owner, bool print) : IDisposable
    {
        private EditSession? _owner = owner;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is not { } session)
            {
                return;
            }

            Action end = print ? session.EndPrint : session.EndSave;
            if (session._ui.CheckAccess())
            {
                end();
            }
            else
            {
                session._ui.Post(end, DispatcherPriority.Normal);
            }
        }
    }
}
