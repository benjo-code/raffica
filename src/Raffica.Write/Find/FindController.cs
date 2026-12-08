using System.Diagnostics;
using Avalonia.Threading;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.Write.Find;

/// <summary>What one turn of a search does; a turn does one of these and nothing of the others.</summary>
internal enum FindTurnKind
{
    /// <summary>Searches more paragraphs.</summary>
    Step,

    /// <summary>Does what the search was started for: chooses and shows a hit, or replaces all.</summary>
    Resolve,

    /// <summary>Asks the ranges of the hits of the visible pages and puts the marks over them.</summary>
    Marks,
}

/// <summary>
/// The work of one turn, for tests and measurements: the paragraphs searched, the hits whose ranges were asked and the hits found, the time, what the garbage collector did meanwhile and how long the thread spent compiling (none in a Native AOT app).
/// </summary>
internal readonly record struct FindTurn(FindTurnKind Kind, int Paragraphs, int Ranges, int NewHits, double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2, double GcPauseMs, double CompilingMs);

/// <summary>
/// The search of one tab behind its find bar: the texts and switches, the running search, the current hit, the marks over the visible pages and the two replaces. Made on the first use of a find command; the window
/// owns it and disposes it with its tab. UI thread only (the dispatcher is captured at construction).
/// </summary>
/// <remarks>
/// <para>The search never blocks typing: it runs in turns of the dispatcher below the input (<see cref="FindTurnKind"/>). A turn steps the editor's search one paragraph at a time until <see cref="SliceBudget"/> is used
/// up, or resolves what the search is for, or asks the ranges of some of the visible hits; never two of these. A change of the texts, the switches, the view or the content starts the search again after a pause
/// (<see cref="DebounceDelay"/>), and every further change starts the pause again. A bar that is closed, and one of a tab that is not shown, follows nothing and searches nothing.</para>
/// <para>The selection belongs to the user: what a search was asked to show, step to or replace is given up as soon as the user has used the selection or changed the document, and the hits are only marked
/// (<see cref="PageView.SelectionMovedSince"/>). A replace all that is given up says so.</para>
/// <para>A hit counts only for the content it was found in: after any change (an edit, an undo, a redo, a field refresh) the marks go at once and the document is searched again. Ranges are asked for the hits of the
/// visible pages and for the current hit only, so tens of thousands of hits cost no more to show than a few.</para>
/// <para>Nothing of the search text is logged or stored.</para>
/// </remarks>
internal sealed class FindController : IDisposable
{
    /// <summary>The most characters of the find and the replace text (Word's limit); a surrogate pair at the limit is left out as a whole.</summary>
    public const int MaxText = 255;

    /// <summary>The most marks of one paragraph; a paragraph with more shows those around the current hit, or its first ones.</summary>
    internal const int MaxMarksPerParagraph = 2000;

    /// <summary>The most paragraphs one turn searches, whatever the time says.</summary>
    internal const int MaxParagraphsPerTurn = 1000;

    /// <summary>After this many hits' ranges a turn asks no further paragraph; the paragraph that reaches it is finished.</summary>
    internal const int MaxRangesPerTurn = 1000;

    /// <summary>How long typing and editing must pause before the document is searched again.</summary>
    public static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(150);

    // How often the marks follow a search that is still running.
    private static readonly TimeSpan MarkInterval = TimeSpan.FromMilliseconds(100);

    private readonly WriteTab _tab;
    private readonly PageView _view;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<Paragraph, (int First, int Count)> _groups = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Paragraph, (int First, TextRange?[] Ranges)> _ranges = new(ReferenceEqualityComparer.Instance);

    private SearchRun? _run;
    private TextEditor? _editor;

    // The editor that keeps what the last search read, until the bar closes (also when the run itself was dropped).
    private TextEditor? _searched;
    private WordDocument? _model;
    private EditSession? _followed;
    private WriteView _mode;
    private Intent _intent;
    private PageView.SelectionMark _intentSelection;
    private TextPosition? _anchor;
    private int? _firstAtAnchor;
    private (Paragraph Paragraph, int From, int To)? _replaced;
    private TextRange? _shownSelection;
    private TextPosition? _shownStart;
    private WordDocument? _seenModel;
    private long _seenMoves;
    private ((object? Layout, int Revision, int First, int Last) Pages, int? Current, int Hits) _marked;
    private (object? Layout, int Revision) _rangesOf;
    private long _markedAt;
    private string? _message;
    private int _grouped;
    private int _generation;
    private int _turnParagraphs;
    private int _turnRanges;
    private int _turnHits;
    private bool _inTurn;
    private bool _marksPosted;
    private bool _waiting;
    private bool _currentShown;
    private bool _active = true;
    private bool _disposed;

    public FindController(WriteTab tab, PageView view)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(view);
        _tab = tab;
        _view = view;
        _dispatcher = Dispatcher.UIThread;
        Debounce = new FormatDisplayRefresh(StartSearch, Delay);
        Bar = new FindBar(this) { IsVisible = false };
        tab.Disposing += Dispose;
    }

    // What the search is to do with its hits: mark them (and keep the one that is selected current), show the first at the anchor, go to the next or previous one from the anchor or from the current one, or replace
    // them all. Every one but marking is something the user asked for, and it is given up when the user takes the selection or changes the document.
    private enum Intent
    {
        None,
        Mark,
        Show,
        Next,
        Previous,
        StepForward,
        StepBackward,
        ReplaceAll,
    }

    /// <summary>The pause new searches get (tests make it long, to prove that typing faster than the pause starts nothing).</summary>
    internal static TimeSpan Delay { get; set; } = DebounceDelay;

    /// <summary>The bar of this tab.</summary>
    public FindBar Bar { get; }

    public bool IsOpen { get; private set; }

    /// <summary>Whether the replace row is shown.</summary>
    public bool ShowsReplace { get; private set; }

    public string Query { get; private set; } = string.Empty;

    public string Replacement { get; private set; } = string.Empty;

    public bool MatchCase { get; private set; }

    public bool WholeWord { get; private set; }

    /// <summary>The hits found so far; 0 while a new search has not started.</summary>
    public int HitCount => _run?.Hits.Count ?? 0;

    /// <summary>The place of the current hit among the hits, from 0; null when there is none.</summary>
    public int? CurrentIndex { get; private set; }

    /// <summary>True while the search waits for its pause, for the document, or for a turn that searches or resolves.</summary>
    public bool IsSearching => IsOpen && (Debounce.IsPending || _waiting || _run is { IsDone: false } || (_run is not null && _intent != Intent.None));

    /// <summary>The pause before a search starts again (tests run it now).</summary>
    internal FormatDisplayRefresh Debounce { get; }

    /// <summary>How long a turn goes on to the next paragraph; one paragraph is the smallest step, so a turn can take longer.</summary>
    internal TimeSpan SliceBudget { get; set; } = TimeSpan.FromMilliseconds(4);

    /// <summary>How many turns have searched paragraphs (tests).</summary>
    internal int SlicesRun { get; private set; }

    /// <summary>The longest turn so far, in milliseconds (tests and reports).</summary>
    internal double LongestSliceMs { get; set; }

    /// <summary>Hears of every turn (tests and measurements); null, and nothing is measured, in the app.</summary>
    internal Action<FindTurn>? Probe { get; set; }

    private bool IsWriting => _view.Mode == WriteView.Writing;

    // Why the document cannot be edited now; also before the first session.
    private EditBlockedReason? Blocked => EditCommandState.Of(_tab).Blocked;

    // Something the user asked the search for is still to be done.
    private bool IsAsked => _intent is not (Intent.None or Intent.Mark);

    /// <summary>What stands beside the find box: the current hit among all, the number of hits, or that the search runs.</summary>
    public string CountText
    {
        get
        {
            if (Query.Length == 0 || _run is not { } run)
            {
                return string.Empty;
            }

            if (!run.IsDone)
            {
                return WriteStrings.FindSearching;
            }

            var count = run.Hits.Count;
            if (count == 0)
            {
                return WriteStrings.Fill(WriteStrings.FindCountFormat, 0, 0);
            }

            return CurrentIndex is { } current ? WriteStrings.Fill(WriteStrings.FindCountFormat, current + 1, count) : WriteStrings.Fill(WriteStrings.FindFoundFormat, count);
        }
    }

    /// <summary>The line under the boxes: what a replace did or why it did nothing, that the search waits, that there is no hit, or what the writing view leaves out; null for none.</summary>
    public string? MessageText
    {
        get
        {
            if (_message is not null)
            {
                return _message;
            }

            if (Blocked == EditBlockedReason.Faulted)
            {
                return WriteStrings.EditUnavailable;
            }

            if (Query.Length == 0)
            {
                return null;
            }

            // While a save runs no search starts and no key goes to a hit; the line goes with the save.
            if (Blocked is EditBlockedReason.Saving or EditBlockedReason.Printing)
            {
                return Blocked == EditBlockedReason.Printing ? WriteStrings.ReasonEditPrinting : WriteStrings.ReasonEditSaving;
            }

            if (_waiting && Blocked == EditBlockedReason.StillOpening)
            {
                return WriteStrings.FindWaiting;
            }

            if (_run is not { IsDone: true } run)
            {
                return null;
            }

            if (run.Hits.Count == 0)
            {
                return IsWriting ? WriteStrings.FindNoResultsWriting : WriteStrings.FindNoResults;
            }

            return IsWriting ? WriteStrings.FindWritingScope : null;
        }
    }

    /// <summary>Why Replace and Replace all are disabled; null when they are not.</summary>
    public string? ReplaceReason => Query.Length == 0 ? WriteStrings.ReasonFindEmpty : Blocked switch
    {
        EditBlockedReason.StillOpening => WriteStrings.ReasonEditOpening,
        EditBlockedReason.Saving => WriteStrings.ReasonEditSaving,
        EditBlockedReason.Printing => WriteStrings.ReasonEditPrinting,
        EditBlockedReason.Faulted => WriteStrings.EditUnavailable,
        _ => null,
    };

    /// <summary>Why going to a hit is disabled; null when it is not.</summary>
    public string? StepReason => Query.Length == 0 ? WriteStrings.ReasonFindEmpty : Blocked switch
    {
        EditBlockedReason.Saving => WriteStrings.ReasonEditSaving,
        EditBlockedReason.Printing => WriteStrings.ReasonEditPrinting,
        EditBlockedReason.Faulted => WriteStrings.EditUnavailable,
        _ => null,
    };

    /// <summary>The text of a find or replace box as it is taken: line breaks become blanks, other control characters but the tab go, and it ends after <see cref="MaxText"/> characters without half a surrogate pair.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var cleaned = new System.Text.StringBuilder(Math.Min(text.Length, MaxText + 1));
        for (var i = 0; i < text.Length && cleaned.Length <= MaxText; i++)
        {
            var c = text[i];

            // Line feed, return, the other line ends of Unicode (next line, line and paragraph separator).
            if (c is '\r' or '\n' or '\v' or '\f' or (char)0x85 or (char)0x2028 or (char)0x2029)
            {
                // A pair of CR and LF is one break.
                if (c != '\n' || i == 0 || text[i - 1] != '\r')
                {
                    cleaned.Append(' ');
                }
            }
            else if (c == '\t' || !char.IsControl(c))
            {
                cleaned.Append(c);
            }
        }

        if (cleaned.Length > MaxText)
        {
            cleaned.Length = MaxText;
        }

        if (cleaned.Length > 0 && char.IsHighSurrogate(cleaned[^1]))
        {
            cleaned.Length--;
        }

        return cleaned.ToString();
    }

    /// <summary>Shows the bar, with the replace row when asked for, takes a selection within one paragraph as the find text and gives the box the focus.</summary>
    public void Open(bool replace)
    {
        if (_disposed)
        {
            return;
        }

        var wasOpen = IsOpen;

        // The hit the bar itself selected is not taken over as a new find text (a hit in a field selects the whole result).
        var selected = _shownSelection is not null && !SelectionMoved() ? null : SelectedText();
        IsOpen = true;
        ShowsReplace |= replace;
        Bar.IsVisible = true;
        if (!wasOpen)
        {
            Follow();
        }

        var taken = selected is not null && selected != Query;
        if (taken)
        {
            Query = selected!;
            Bar.ShowQuery(Query);
        }

        if (!wasOpen || taken)
        {
            _message = null;
            _shownStart = null;
            Restart(Intent.Show, AnchorFrom(end: false), now: true);
        }

        Bar.Refresh();
        Bar.FocusBox(replace && Query.Length > 0);
    }

    /// <summary>Hides the bar, ends the search, releases what it read and removes the marks; the current hit stays selected. With <paramref name="focusPage"/> the page takes the focus.</summary>
    public void Close(bool focusPage = true)
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        Unfollow();
        Debounce.Cancel();
        Drop();

        // A closed bar keeps nothing of the document: not what the search read of every paragraph, and not the places it was at.
        _searched?.ReleaseSearch();
        _searched = null;
        _anchor = null;
        _replaced = null;
        _shownStart = null;
        _intent = Intent.None;
        _waiting = false;
        _message = null;
        Bar.IsVisible = false;
        if (focusPage && !_tab.IsDisposed)
        {
            _view.Focus();
        }
    }

    /// <summary>The tab of this search is shown again: it searches again when the content changed meanwhile.</summary>
    public void Activate()
    {
        if (_active)
        {
            return;
        }

        _active = true;
        if (!IsOpen)
        {
            return;
        }

        if (_run is { IsDone: true, IsStale: false } && ReferenceEquals(_model, _tab.Docx.Model) && _mode == _view.Mode)
        {
            RefreshMarks(force: true);
        }
        else
        {
            Restart(Intent.Mark, null, now: false);
        }

        Bar.Refresh();
    }

    /// <summary>Another tab is shown: the search stops, and what it was still to do is given up.</summary>
    public void Deactivate()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        Debounce.Cancel();
        _generation++;
        _marksPosted = false;
        var unfinished = _run is { IsDone: false } || IsAsked;
        Abandon();
        _intent = Intent.None;
        if (unfinished)
        {
            Drop();
        }
        else
        {
            _view.CancelShow();
            _view.SetFindMarks([], null);
            _marked = default;
        }
    }

    public void SetQuery(string text)
    {
        var cleaned = Clean(text);
        if (cleaned == Query)
        {
            return;
        }

        // The anchor is asked before the old search is dropped: it is the start of the hit that is shown.
        var anchor = AnchorFrom(end: false);
        Query = cleaned;
        Bar.ShowQuery(cleaned);
        TextsChanged(anchor);
    }

    public void SetOptions(bool matchCase, bool wholeWord)
    {
        if (matchCase == MatchCase && wholeWord == WholeWord)
        {
            return;
        }

        var anchor = AnchorFrom(end: false);
        MatchCase = matchCase;
        WholeWord = wholeWord;
        TextsChanged(anchor);
    }

    public void SetReplacement(string text)
    {
        var cleaned = Clean(text);
        if (cleaned == Replacement)
        {
            return;
        }

        Replacement = cleaned;
        Bar.ShowReplacement(cleaned);

        // A replace all that waits was asked for with the other text: it is given up, never run with one the user did not choose it for.
        if (_intent == Intent.ReplaceAll)
        {
            Abandon();
            Bar.Refresh();
        }
    }

    /// <summary>Runs a search that waits for its pause now.</summary>
    internal void Flush() => Debounce.Flush();

    /// <summary>Searches again now, as the pause after a change does, to mark the hits only (the typing measurement, which types while the search is at work).</summary>
    internal void Recount()
    {
        Restart(Intent.Mark, null, now: true);
        Bar.Refresh();
    }

    /// <summary>Goes to the next hit: behind the current one, or behind the selection when the user moved it; wraps around. A closed bar opens first.</summary>
    public void Next() => Go(forward: true);

    /// <summary>Goes to the previous hit, in the same way.</summary>
    public void Previous() => Go(forward: false);

    /// <summary>
    /// Replaces the current hit and goes to the next one. Without a current hit, or when the user moved the selection, it only goes to the next hit. A hit that cannot be replaced, and one that is not on screen yet,
    /// say why nothing was replaced.
    /// </summary>
    public void Replace()
    {
        if (!IsOpen || !_active || Query.Length == 0)
        {
            return;
        }

        _message = null;
        if (RefusedNow())
        {
            return;
        }

        if (_intent == Intent.ReplaceAll)
        {
            // The user wants one replace now: the replace all is given up and says so.
            Abandon();
            Debounce.Flush();
            Bar.Refresh();
            return;
        }

        if (IsAsked)
        {
            // The search still has to find or show its hit: nothing is replaced before the user has seen it.
            _message = WriteStrings.FindReplaceNotShown;
            Debounce.Flush();
            Bar.Refresh();
            return;
        }

        if (Debounce.IsPending || _waiting || _run is null || CurrentIndex is not { } current || SelectionMoved())
        {
            Go(forward: true);
            if (IsAsked || _view.IsShowPending)
            {
                _message = WriteStrings.FindReplaceNotShown;
            }

            Bar.Refresh();
            return;
        }

        if (_view.IsShowPending)
        {
            _message = WriteStrings.FindReplaceNotShown;
            Bar.Refresh();
            return;
        }

        if (!_currentShown)
        {
            // Its wait for the page was ended (a scroll, a press, the outline, another tab) before it was ever on screen: it is shown now, and replaced only when Replace is chosen again.
            ShowHit(current);
            _message = WriteStrings.FindReplaceNotShown;
            Bar.Refresh();
            return;
        }

        var hit = _run.Hits[current];
        if (_run.IsStale || _editor!.RangeOf(hit) is not { } range)
        {
            Restart(Intent.Mark, null, now: true);
            return;
        }

        if (!hit.Replaceable)
        {
            _message = WriteStrings.FindNotReplaceable;
            Bar.Refresh();
            return;
        }

        if (_view.ReplaceHit(hit, Replacement) is not { } result)
        {
            _message = Blocked == EditBlockedReason.Faulted ? WriteStrings.EditUnavailable : WriteStrings.NoteStructureFailed;
            Bar.Refresh();
            return;
        }

        // The next hit is the first behind the new text, which is never taken for it, also when it holds the find text.
        _shownStart = null;
        _shownSelection = null;
        Restart(Intent.Next, result.Caret, now: false);
        _replaced = (result.Caret.Paragraph, range.Start.Offset, result.Caret.Offset);
        Debounce.Flush();
    }

    /// <summary>Replaces every hit that can be replaced, as one undo step, once the search is complete, and says how many were replaced and how many not.</summary>
    public void ReplaceAll()
    {
        if (!IsOpen || !_active || Query.Length == 0)
        {
            return;
        }

        _message = null;
        if (RefusedNow())
        {
            return;
        }

        if (Debounce.IsPending || _waiting || _run is null || _run.IsStale)
        {
            Restart(Intent.ReplaceAll, null, now: true);
        }
        else if (!_run.IsDone)
        {
            Want(Intent.ReplaceAll);
        }
        else
        {
            ReplaceFound();
        }

        Bar.Refresh();
    }

    /// <summary>One turn that searches (the dispatcher calls it; tests too).</summary>
    internal void Slice() => Turn(FindTurnKind.Step, run =>
    {
        if (run.IsDone)
        {
            return;
        }

        var started = Stopwatch.GetTimestamp();
        do
        {
            run.Step(1);

            // The step that finds the end searches no paragraph.
            if (!run.IsDone)
            {
                _turnParagraphs++;
            }
        }
        while (!run.IsDone && !run.IsStale && _turnParagraphs < MaxParagraphsPerTurn && Stopwatch.GetElapsedTime(started) < SliceBudget);

        SlicesRun++;
        Group(run);
        if (CanResolve(run))
        {
            Post(ResolveTurn);
        }
        else
        {
            Continue(run);
        }
    });

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Close(focusPage: false);
        _disposed = true;
        Debounce.Dispose();
        _tab.Disposing -= Dispose;
    }

    private void ResolveTurn() => Turn(FindTurnKind.Resolve, run =>
    {
        Resolve(run);

        // A replace all has changed the content and started another run.
        if (ReferenceEquals(_run, run))
        {
            Continue(run);
        }
    });

    private void MarksTurn()
    {
        _marksPosted = false;
        Turn(FindTurnKind.Marks, _ => UpdateMarks());
    }

    // What follows a turn of the search: the marks when they are due, in a turn of their own, and the next paragraphs.
    private void Continue(SearchRun run)
    {
        if (run.IsDone || Stopwatch.GetElapsedTime(_markedAt) >= MarkInterval)
        {
            RequestMarks();
        }

        if (!run.IsDone)
        {
            Post(Slice);
        }
    }

    // One turn: nothing for a search that is gone or whose content changed; a failure ends the search and says so.
    private void Turn(FindTurnKind kind, Action<SearchRun> work)
    {
        if (_disposed || !IsOpen || !_active || _run is not { } run)
        {
            return;
        }

        if (run.IsStale || !ReferenceEquals(_model, _tab.Docx.Model))
        {
            ContentMayHaveChanged();
            return;
        }

        if (Blocked == EditBlockedReason.Faulted)
        {
            Drop();
            Bar.Refresh();
            return;
        }

        var probe = Probe;
        var measured = probe is null ? default : (Allocated: GC.GetAllocatedBytesForCurrentThread(), Gen0: GC.CollectionCount(0), Gen1: GC.CollectionCount(1), Gen2: GC.CollectionCount(2), Pause: GC.GetTotalPauseDuration(), Compiling: System.Runtime.JitInfo.GetCompilationTime(currentThread: true));
        (_turnParagraphs, _turnRanges, _turnHits) = (0, 0, 0);
        var started = Stopwatch.GetTimestamp();
        _inTurn = true;
        try
        {
            work(run);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A search must never take the app down: it ends and says so. Only the type is traced: a message can hold text of the document.
            Trace.TraceError("A search turn failed: " + ex.GetType().Name);
            Drop();
            _intent = Intent.None;
            _message = WriteStrings.NoteStructureFailed;
        }
        finally
        {
            _inTurn = false;
        }

        Bar.Refresh();
        var milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        LongestSliceMs = Math.Max(LongestSliceMs, milliseconds);
        probe?.Invoke(new FindTurn(
            kind,
            _turnParagraphs,
            _turnRanges,
            _turnHits,
            milliseconds,
            GC.GetAllocatedBytesForCurrentThread() - measured.Allocated,
            GC.CollectionCount(0) - measured.Gen0,
            GC.CollectionCount(1) - measured.Gen1,
            GC.CollectionCount(2) - measured.Gen2,
            (GC.GetTotalPauseDuration() - measured.Pause).TotalMilliseconds,
            (System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - measured.Compiling).TotalMilliseconds));
    }

    private void TextsChanged(TextPosition? anchor)
    {
        _message = null;
        if (IsOpen && _active)
        {
            Restart(Intent.Show, anchor, now: false);
        }

        Bar.Refresh();
    }

    // A replace asked for while the document cannot be edited: the reason is said; the one of a save goes with the save (MessageText).
    private bool RefusedNow()
    {
        if (ReplaceReason is not { } reason)
        {
            return false;
        }

        _message = Blocked is EditBlockedReason.Saving or EditBlockedReason.Printing ? null : reason;
        Bar.Refresh();
        return true;
    }

    private void Go(bool forward)
    {
        if (_disposed || !_active)
        {
            return;
        }

        switch (Blocked)
        {
            case EditBlockedReason.Faulted:
                Bar.Refresh();
                return;
            case EditBlockedReason.Saving or EditBlockedReason.Printing:
                // Going to a hit moves the selection, which waits for the end of the save: the line says so.
                _message = null;
                Bar.Refresh();
                return;
            default:
                break;
        }

        var step = forward ? Intent.Next : Intent.Previous;
        if (!IsOpen)
        {
            // Opening shows the hit at the caret; a step goes on from the selection instead, which the hit of before may still be.
            Open(replace: false);
            if (Query.Length > 0)
            {
                Restart(step, AnchorFrom(end: forward), now: true);
                Bar.Refresh();
            }

            return;
        }

        if (Query.Length == 0)
        {
            Bar.FocusBox(replace: false);
            return;
        }

        // The latest step takes the place of whatever the search was still to do. Right after typing, Enter asks for what the search is about to show anyway.
        _message = null;
        var asShown = forward && _intent == Intent.Show && !_view.SelectionMovedSince(_intentSelection);
        if (Debounce.IsPending || _waiting)
        {
            if (asShown)
            {
                Want(Intent.Show);
            }
            else
            {
                _anchor = AnchorFrom(end: forward);
                _replaced = null;
                Want(step);
            }

            Debounce.Flush();
        }
        else if (_run is not { IsStale: false } run || !ReferenceEquals(_model, _tab.Docx.Model))
        {
            Restart(step, AnchorFrom(end: forward), now: true);
        }
        else if (_intent is Intent.Show or Intent.Next or Intent.Previous or Intent.ReplaceAll)
        {
            // Its turn is still to come. From the same paragraph the run goes on; from another one it starts again, to find the place of that paragraph among the hits.
            if (!asShown)
            {
                var anchor = AnchorFrom(end: forward);
                if (ReferenceEquals(anchor?.Paragraph, run.Watched))
                {
                    _anchor = anchor;
                    Want(step);
                }
                else
                {
                    Restart(step, anchor, now: true);
                }
            }
        }
        else if (CurrentIndex is { } current && !SelectionMoved())
        {
            _intent = Intent.None;
            var next = forward ? current + 1 : current - 1;
            if (next >= 0 && next < run.Hits.Count)
            {
                ShowHit(next);
            }
            else if (run.IsDone)
            {
                ShowHit(forward ? 0 : run.Hits.Count - 1);
            }
            else
            {
                // The hit asked for is still to be found.
                Want(forward ? Intent.StepForward : Intent.StepBackward);
            }
        }
        else
        {
            // The user is elsewhere: the next hit from there.
            Restart(step, AnchorFrom(end: forward), now: true);
        }

        Bar.Refresh();
    }

    // Takes what the search is to do from now, for the selection as it is now. Whatever takes the place of a waiting replace all, it says that nothing was replaced.
    private void Want(Intent intent)
    {
        if (_intent == Intent.ReplaceAll && intent != Intent.ReplaceAll)
        {
            _message = WriteStrings.FindReplaceAllDropped;
        }

        _intent = intent;
        _intentSelection = _view.MarkSelection();
        _firstAtAnchor = null;
    }

    // The user has gone elsewhere: nothing is selected, shown or replaced any more, the hits are only marked. A replace all says that it replaced nothing.
    private void Abandon()
    {
        if (_intent == Intent.ReplaceAll)
        {
            _message = WriteStrings.FindReplaceAllDropped;
        }
        else if (_message == WriteStrings.FindReplaceNotShown)
        {
            _message = null;
        }

        _intent = Intent.Mark;
    }

    // Starts the search again, now or after the pause; the old hits and marks go at once.
    private void Restart(Intent intent, TextPosition? anchor, bool now)
    {
        Drop();
        _anchor = anchor;
        _replaced = null;
        Want(intent);
        if (now)
        {
            StartSearch();
        }
        else
        {
            Debounce.Request();
        }
    }

    private void Drop()
    {
        _generation++;
        _marksPosted = false;
        _run = null;
        _editor = null;
        _model = null;
        CurrentIndex = null;
        _currentShown = false;
        _firstAtAnchor = null;
        _groups.Clear();
        _ranges.Clear();
        _grouped = 0;
        _marked = default;
        _view.CancelShow();
        _view.SetFindMarks([], null);
    }

    private void StartSearch()
    {
        Debounce.Cancel();
        if (_disposed || !IsOpen || !_active || _tab.IsDisposed)
        {
            return;
        }

        Drop();
        _waiting = false;
        var session = _tab.EnsureEditor();
        FollowSession(session);
        var blocked = session.BlockedReason;

        // The content this search is about. Reading the whole file replaces the prefix, which is no change anybody made.
        _seenModel = blocked == EditBlockedReason.StillOpening ? null : _tab.Docx.Model;
        _seenMoves = _seenModel?.Edits.Moves ?? 0;
        if (Query.Length == 0)
        {
            _intent = Intent.None;
            Bar.Refresh();
            return;
        }

        switch (blocked)
        {
            case EditBlockedReason.Faulted:
                _intent = Intent.None;
                break;
            case EditBlockedReason.StillOpening:
                // The whole model is read on a pool thread; the search starts when it is there.
                _waiting = true;
                _ = _tab.Runner.FullModelTask.ContinueWith(_ => _dispatcher.Post(Wake), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                break;
            case EditBlockedReason.Saving or EditBlockedReason.Printing:
                _waiting = true;
                Debounce.Request();
                break;
            default:
                _editor = session.Editor;
                _model = _tab.Docx.Model;
                _mode = _view.Mode;
                _run = _editor.Search(new SearchQuery(Query, MatchCase, WholeWord), _mode == WriteView.Writing ? SearchScope.Body : SearchScope.BodyAndNotes);
                _searched = _editor;
                _run.Watched = _anchor?.Paragraph;
                if (_run.IsDone)
                {
                    _intent = Intent.None;
                }
                else
                {
                    Post(Slice);
                }

                break;
        }

        Bar.Refresh();
    }

    private void Wake()
    {
        if (!_disposed && _waiting && Blocked != EditBlockedReason.StillOpening)
        {
            // What a replace asked for during the wait was refused for the wait; that is over.
            if (_message == WriteStrings.ReasonEditOpening)
            {
                _message = null;
            }

            StartSearch();
        }
    }

    // The next turn comes below the input, so a key is never behind the search; a turn of a search that was dropped does nothing.
    private void Post(Action turn)
    {
        var generation = _generation;
        _dispatcher.Post(
            () =>
            {
                if (generation == _generation)
                {
                    turn();
                }
            },
            DispatcherPriority.Background);
    }

    // The hits of a paragraph follow each other.
    private void Group(SearchRun run)
    {
        for (; _grouped < run.Hits.Count; _grouped++)
        {
            var paragraph = run.Hits[_grouped].Paragraph;
            _groups[paragraph] = _groups.TryGetValue(paragraph, out var group) ? (group.First, group.Count + 1) : (_grouped, 1);
            _turnHits++;
        }
    }

    // Whether the search has found enough for what it was started for.
    private bool CanResolve(SearchRun run) => _intent switch
    {
        Intent.None => false,
        Intent.Mark or Intent.ReplaceAll or Intent.StepBackward => run.IsDone,
        Intent.StepForward => run.IsDone || (CurrentIndex is { } current && run.Hits.Count > current + 1),
        _ when run.IsDone => true,
        _ when run.Hits.Count == 0 => false,
        _ when _anchor is null => _intent != Intent.Previous,
        _ => run.HitsBeforeWatched is not null && (_firstAtAnchor is not { } first || (_intent == Intent.Previous ? first > 0 : first < run.Hits.Count)),
    };

    // Does what the search was started for as soon as enough hits are there.
    private void Resolve(SearchRun run)
    {
        // Nothing is selected or replaced for a user who has gone elsewhere, or while a save queues what is typed.
        if (IsAsked && (Blocked is EditBlockedReason.Saving or EditBlockedReason.Printing || _view.SelectionMovedSince(_intentSelection)))
        {
            Abandon();
        }

        var count = run.Hits.Count;
        switch (_intent)
        {
            case Intent.Mark when run.IsDone:
                _intent = Intent.None;
                CurrentIndex = SelectedHit(run);
                break;
            case Intent.ReplaceAll when run.IsDone:
                _intent = Intent.None;
                ReplaceFound();
                break;
            case Intent.StepForward when CurrentIndex is { } current && (count > current + 1 || run.IsDone):
                _intent = Intent.None;
                ShowHit(count > current + 1 ? current + 1 : 0);
                break;
            case Intent.StepBackward when run.IsDone:
                _intent = Intent.None;
                ShowHit(count - 1);
                break;
            case Intent.Show or Intent.Next or Intent.Previous:
                if (count == 0)
                {
                    if (run.IsDone)
                    {
                        NothingToShow();
                    }

                    return;
                }

                var backward = _intent == Intent.Previous;

                // The first hit at or behind the anchor.
                int first;
                if (_anchor is { } anchor && run.HitsBeforeWatched is { } before)
                {
                    first = _firstAtAnchor ??= FirstAtOrAfter(run, before, anchor);
                }
                else if (_anchor is not null && !run.IsDone)
                {
                    return;
                }
                else if (backward && !run.IsDone)
                {
                    return;
                }
                else
                {
                    // No anchor, or one in a story that is not searched.
                    first = backward ? count : 0;
                }

                var index = backward ? first - 1 : first;
                if (index < 0 || index >= count)
                {
                    if (!run.IsDone)
                    {
                        return;
                    }

                    index = backward ? count - 1 : 0;
                }

                var replaced = _replaced;
                _replaced = null;
                if (replaced is { } range && ReferenceEquals(run.Hits[index].Paragraph, range.Paragraph)
                    && RangeOf(run.Hits[index]) is { } at && at.Start.Offset >= range.From && at.Start.Offset < range.To)
                {
                    // Only the new text itself holds the find text: there is no next hit.
                    NothingToShow();
                    RefreshMarks(force: true);
                    return;
                }

                _intent = Intent.None;
                ShowHit(index);
                break;
            default:
                break;
        }
    }

    private void NothingToShow()
    {
        _intent = Intent.None;
        if (_message == WriteStrings.FindReplaceNotShown)
        {
            _message = null;
        }
    }

    private TextRange? RangeOf(SearchHit hit)
    {
        _turnRanges++;
        return _editor!.RangeOf(hit);
    }

    // The ranges of hits that follow each other, in one call.
    private IReadOnlyList<TextRange?> RangesOf(SearchRun run, int first, int count)
    {
        var hits = new SearchHit[count];
        for (var i = 0; i < count; i++)
        {
            hits[i] = run.Hits[first + i];
        }

        _turnRanges += count;
        return _editor!.RangesOf(hits);
    }

    private int FirstAtOrAfter(SearchRun run, int before, TextPosition anchor)
    {
        var end = before;
        while (end < run.Hits.Count && ReferenceEquals(run.Hits[end].Paragraph, anchor.Paragraph))
        {
            end++;
        }

        if (end == before)
        {
            return before;
        }

        var ranges = RangesOf(run, before, end - before);
        for (var i = 0; i < ranges.Count; i++)
        {
            if (ranges[i] is { } range && range.Start.Offset >= anchor.Offset)
            {
                return before + i;
            }
        }

        return end;
    }

    // The hit that is the selection, or null.
    private int? SelectedHit(SearchRun run)
    {
        if (_followed is not { CanEdit: true } session || session.Selection is not { } selection || !_groups.TryGetValue(selection.Start.Paragraph, out var group))
        {
            return null;
        }

        var wanted = selection.Normalized();
        var ranges = RangesOf(run, group.First, group.Count);
        for (var i = 0; i < ranges.Count; i++)
        {
            if (ranges[i] is { } range && Same(Whole(range), wanted))
            {
                _shownSelection = selection;
                _shownStart = range.Start;

                // The selection is on it: whoever made it has had it in front of them.
                _currentShown = true;
                return group.First + i;
            }
        }

        return null;
    }

    private void ShowHit(int index)
    {
        if (_run is not { } run || _editor is not { } editor || (uint)index >= (uint)run.Hits.Count)
        {
            return;
        }

        var hit = run.Hits[index];
        if (RangeOf(hit) is not { } range)
        {
            Restart(Intent.Mark, null, now: false);
            return;
        }

        CurrentIndex = index;
        _currentShown = false;
        _shownStart = range.Start;
        _shownSelection = _followed is { CanEdit: true } session ? session.Selection : null;

        // A caret never rests inside a table of contents: a hit there is marked and scrolled to, and the selection stays.
        var select = Same(editor.SnapCaret(range.Start), range.Start) && Same(editor.SnapCaret(range.End), range.End);
        _view.ShowRange(
            () => !run.IsStale && editor.RangeOf(hit) is { } now ? Whole(now) : null,
            select,
            shown =>
            {
                _currentShown = true;
                if (select)
                {
                    _shownStart = shown.Start;
                    _shownSelection = _followed?.Selection;
                }

                // The selection the search has just made is no move of the user for what is asked next.
                if (_intent != Intent.None)
                {
                    _intentSelection = _view.MarkSelection();
                }

                if (_message == WriteStrings.FindReplaceNotShown)
                {
                    _message = null;
                    Bar.Refresh();
                }
            });
        RefreshMarks(force: true);
    }

    // The range as it can be selected: a field result is one unit, so a hit inside it takes all of it.
    private TextRange Whole(TextRange range)
    {
        if (_followed is not { } session)
        {
            return range;
        }

        var paragraph = range.Start.Paragraph;
        var projection = ParagraphProjection.Build(paragraph, session.ProjectionHostFor(range.Start.Story, paragraph));
        var start = projection.AtomicAt(range.Start.Offset) is var (from, to) && range.Start.Offset > from && range.Start.Offset < to ? from : range.Start.Offset;
        var end = projection.AtomicAt(range.End.Offset) is var (first, last) && range.End.Offset > first && range.End.Offset < last ? last : range.End.Offset;
        return new TextRange(range.Start with { Offset = start }, range.End with { Offset = end });
    }

    private void ReplaceFound()
    {
        // Done here and now: nothing else the search was asked for is left, and the edit below is not a change that gives it up.
        _intent = Intent.None;
        if (_run is not { IsDone: true, IsStale: false } run || run.Hits.Count == 0)
        {
            return;
        }

        if (ReplaceReason is { } reason)
        {
            _message = Blocked is EditBlockedReason.Saving or EditBlockedReason.Printing ? WriteStrings.FindReplaceAllDropped : reason;
            return;
        }

        if (_view.ReplaceAllHits([.. run.Hits], Replacement) is not { } outcome)
        {
            _message = Blocked == EditBlockedReason.Faulted ? WriteStrings.EditUnavailable : WriteStrings.NoteStructureFailed;
            return;
        }

        _message = outcome.Skipped > 0
            ? WriteStrings.Fill(WriteStrings.FindReplacedSkippedFormat, outcome.Replaced, outcome.Skipped)
            : WriteStrings.Fill(WriteStrings.FindReplacedFormat, outcome.Replaced);
        _shownStart = null;
        _shownSelection = null;
        if (outcome.Result is not null)
        {
            Restart(Intent.Mark, null, now: true);
        }
    }

    // The marks follow the pages in view. Inside a turn of the search they get a turn of their own; else (a scroll, a step of the user) the first of them are put at once.
    private void RefreshMarks(bool force = false)
    {
        if (force)
        {
            _marked = default;
        }

        if (_inTurn)
        {
            RequestMarks();
        }
        else
        {
            UpdateMarks();
        }
    }

    private void RequestMarks()
    {
        if (!_marksPosted && _run is not null)
        {
            _marksPosted = true;
            Post(MarksTurn);
        }
    }

    // Puts the marks of the hits of the visible pages over the view; nothing is done while the same pages, hits and current hit are shown. At most about MaxRangesPerTurn ranges, or the time of a turn, are asked
    // at once: the rest follows in turns of their own.
    private void UpdateMarks()
    {
        if (!IsOpen || !_active || _run is not { IsStale: false } run || _editor is null || !ReferenceEquals(_model, _tab.Docx.Model))
        {
            return;
        }

        var key = (_view.VisiblePagesKey(), CurrentIndex, run.Hits.Count);
        if (key.Equals(_marked))
        {
            return;
        }

        var started = Stopwatch.GetTimestamp();
        _markedAt = started;

        // The offsets of a paragraph are those of the layout that shows it: another layout or revision asks again.
        var layout = (key.Item1.Layout, key.Item1.Revision);
        if (!layout.Equals(_rangesOf))
        {
            _ranges.Clear();
            _rangesOf = layout;
        }

        var marks = new List<TextRange>();
        TextRange? current = null;
        var asked = 0;
        var complete = true;
        foreach (var paragraph in _view.VisibleParagraphs())
        {
            if (!_groups.TryGetValue(paragraph, out var group))
            {
                continue;
            }

            var first = group.First;
            var count = Math.Min(group.Count, MaxMarksPerParagraph);
            if (CurrentIndex is { } at && at >= first + count && at < group.First + group.Count)
            {
                first = Math.Min(at - (count / 2), group.First + group.Count - count);
            }

            if (!_ranges.TryGetValue(paragraph, out var known) || known.First != first || known.Ranges.Length != count)
            {
                if (asked > 0 && (asked >= MaxRangesPerTurn || Stopwatch.GetElapsedTime(started) >= SliceBudget))
                {
                    complete = false;
                    continue;
                }

                known = (first, [.. RangesOf(run, first, count)]);
                _ranges[paragraph] = known;
                asked += count;
            }

            foreach (var range in known.Ranges)
            {
                if (range is { } found)
                {
                    marks.Add(found);
                }
            }
        }

        if (CurrentIndex is { } index && index < run.Hits.Count)
        {
            current = _ranges.TryGetValue(run.Hits[index].Paragraph, out var entry) && index >= entry.First && index < entry.First + entry.Ranges.Length
                ? entry.Ranges[index - entry.First]
                : RangeOf(run.Hits[index]);
        }

        _view.SetFindMarks(marks, current);
        if (complete)
        {
            _marked = key;
        }
        else
        {
            _marked = default;
            RequestMarks();
        }
    }

    // The place a search starts from: the hit that is shown while the user has not moved away from it, else the selection (its end for the next hit, its start otherwise).
    private TextPosition? AnchorFrom(bool end)
    {
        if (!end && _shownStart is { } shown && !SelectionMoved())
        {
            return shown;
        }

        if (_tab.Editor is not { CanEdit: true } session || session.Selection is not { } selection)
        {
            return null;
        }

        var normalized = selection.Normalized();
        return end ? normalized.End : normalized.Start;
    }

    // Whether the selection is another one than the one the current hit was shown with. A hit that still waits for its page has not moved it yet.
    private bool SelectionMoved()
    {
        if (_view.IsShowPending)
        {
            return false;
        }

        if (_tab.Editor is not { CanEdit: true } session || session.Selection is not { } selection || _shownSelection is not { } shown)
        {
            return true;
        }

        return !Same(selection, shown);
    }

    private static bool Same(TextPosition a, TextPosition b) => ReferenceEquals(a.Paragraph, b.Paragraph) && a.Offset == b.Offset;

    private static bool Same(TextRange a, TextRange b) => Same(a.Start, b.Start) && Same(a.End, b.End);

    private string? SelectedText()
    {
        if (_tab.IsDisposed)
        {
            return null;
        }

        var session = _tab.EnsureEditor();
        if (!session.CanEdit || session.ObjectSelection is not null || session.Selection is not { IsEmpty: false } selection)
        {
            return null;
        }

        var range = selection.Normalized();
        if (!ReferenceEquals(range.Start.Paragraph, range.End.Paragraph))
        {
            return null;
        }

        var text = ParagraphProjection.Build(range.Start.Paragraph, session.ProjectionHostFor(range.Start.Story, range.Start.Paragraph)).Text;
        var from = Math.Clamp(range.Start.Offset, 0, text.Length);
        var to = Math.Clamp(range.End.Offset, from, text.Length);
        var taken = text[from..to];
        return taken.Length == 0 || taken.Contains(ParagraphProjection.ObjectChar, StringComparison.Ordinal) || taken.Contains('\n', StringComparison.Ordinal) ? null : Clean(taken);
    }

    // Following: only while the bar is open, so a closed bar costs nothing on any key.
    private void Follow()
    {
        _tab.ModelEdited += ContentMayHaveChanged;
        _tab.Runner.Changed += OnLayoutChanged;
        _tab.Runner.Faulted += OnFaulted;
        _view.ViewChanged += OnViewChanged;
        if (_tab.Editor is { } session)
        {
            FollowSession(session);
        }
    }

    private void FollowSession(EditSession session)
    {
        if (ReferenceEquals(_followed, session))
        {
            return;
        }

        _followed = session;
        session.Changed += ContentMayHaveChanged;
        session.SaveStarted += OnSaveStarted;
    }

    private void Unfollow()
    {
        if (!_tab.IsDisposed)
        {
            _tab.Runner.Changed -= OnLayoutChanged;
            _tab.Runner.Faulted -= OnFaulted;
        }

        _tab.ModelEdited -= ContentMayHaveChanged;
        _view.ViewChanged -= OnViewChanged;
        if (_followed is { } session)
        {
            session.Changed -= ContentMayHaveChanged;
            session.SaveStarted -= OnSaveStarted;
            _followed = null;
        }
    }

    // Cheap when nothing changed (a selection change raises the same events): one comparison. Every change counts, also while the search waits for its pause: the pause starts again.
    private void ContentMayHaveChanged()
    {
        if (!IsOpen || !_active || _seenModel is not { } seen)
        {
            return;
        }

        var model = _tab.Docx.Model;
        if (ReferenceEquals(model, seen) && model.Edits.Moves == _seenMoves)
        {
            return;
        }

        _seenModel = model;
        _seenMoves = model.Edits.Moves;

        // Whatever the search was to do with the old content is given up; the selection stays where the change left it.
        Abandon();
        if (Query.Length > 0)
        {
            if (_run is not null)
            {
                Drop();
            }

            _anchor = null;
            _replaced = null;
            Debounce.Request();
        }

        Bar.Refresh();
    }

    private void OnLayoutChanged()
    {
        Wake();
        ContentMayHaveChanged();
        RefreshMarks();
    }

    private void OnViewChanged()
    {
        if (_run is not null && _mode != _view.Mode)
        {
            // The writing view searches less, and its offsets are those of another layout.
            Abandon();
            Restart(Intent.Mark, null, now: false);
            Bar.Refresh();
            return;
        }

        ContentMayHaveChanged();
        RefreshMarks();
    }

    private void OnFaulted() => Bar.Refresh();

    // A save queues what is typed: a hit selected from now on would be selected in front of that text, and the next key would replace it. So whatever the search was asked to do is given up, and a range that waits
    // for its page with it; the hits stay marked.
    private void OnSaveStarted()
    {
        if (IsAsked)
        {
            Abandon();
            if (_run is { IsDone: true })
            {
                _intent = Intent.None;
            }
        }

        // The save says what it is; the line of a replace that waited for its hit goes.
        if (_message == WriteStrings.FindReplaceNotShown)
        {
            _message = null;
        }

        _view.CancelShow();
        Bar.Refresh();
    }
}
