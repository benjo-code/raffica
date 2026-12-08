using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Find;
using Raffica.Write.Model;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The find run (<c>--measure-find</c>) and the typing run with the find bar (<c>--measure-typing-find</c>) of <see cref="Measurement"/>: search, replace and links of milestone 4.5c through the find bar and the page
/// view, on the file of the command line (the thesis).
/// <para>
/// The find run writes rows <c>find case=&lt;case&gt; view=page n=… median-ms=… p95-ms=… max-ms=… handler-median-ms=… frame-median-ms=… …</c> (the words of a typing row) for the cases of <see cref="FindPlaces.Names"/>.
/// <c>first-hit</c>: the find text changes (the pause before a search is skipped, as the pause timer of a field refresh is) with the caret in the middle of the document; the time ends with the frame that shows the
/// current hit marked. <c>next-far</c>: Find next on the last hit, which goes back to the first, at least half the document away. For these two the judged time is the measured work from
/// the call until that frame: the handler, the turns of the search, the render passes of the page view (pages and the overlay with the marks) and the page draws. Layout (measure and arrange) passes, the find bar's own
/// re-layout and rendering and other dispatcher work are not in it. <c>replace-all</c> (a word with hundreds of hits, once
/// the search is complete) and <c>link-insert</c> (the answer of the Link card for a selected word, an address) are judged as a command is: the handler, the render pass that shows the result and its page draws. Both
/// are undone outside the timing, and the run fails when the document is not exactly the one it was, or when the search that follows a replace all does not show that hundreds of hits are gone. The first link of a document adds the <c>Hyperlink</c> style when it lacks one, which starts the layout over: it is
/// a line of its own (<c>find-link-first view=page n=1 ms=… handler-ms=…</c>), not a sample of <c>link-insert</c>. After each case <c>find-turns case=… view=… n=… median-ms=… max-ms=… step-max-ms=…
/// resolve-max-ms=… marks-max-ms=… over8=… alloc-kb=… gc0=… gc1=… gc2=… gc-pause-ms=… sum-median-ms=… keys=… running=…</c> records every turn of the search during the case (<c>sum-median-ms</c>: the turns inside one
/// judged sample). The judged metrics <c>find-first</c>, <c>find-next</c>, <c>find-replace-all</c> and <c>find-link</c> of <c>measure.cs</c> are the medians of the four rows against fixed limits; everything else is
/// recorded and never judged.
/// </para>
/// <para>
/// The typing run with the find bar types at the places of <see cref="TypingPlaces"/> in both views with the bar open and a frequent word in the find box. Before every key the search starts again, as it does after a
/// pause of the typing, and the key goes in from the dispatcher between two turns of it: every other key right behind the first turn that searched (the search is at work), the others right behind the first turn that
/// put the marks. Its typing rows count into the judged metric <c>typing</c>; after each a <c>find-turns</c> line, whose <c>keys</c> are the keys typed and <c>running</c> those that found the search at work.
/// </para>
/// <para>No line holds a find text, a replacement or any text of the document.</para>
/// </summary>
internal sealed partial class Measurement
{
    /// <summary>The runs per case of the find run when the count is the default one (a replace of every hit lays the document out again, and so does its undo).</summary>
    public const int FindRuns = 12;

    /// <summary>The keys per place and view of the typing run with the find bar when the count is the default one: every key waits for a new search, so fewer than <see cref="TypingKeys"/> keep the run inside its watchdog.</summary>
    public const int TypingFindKeys = 60;

    /// <summary>Frequent words of the generated thesis: the first is the one with hundreds of hits that is replaced and stepped through; the first-hit case changes between the two.</summary>
    internal static readonly string[] FindWords = ["laeruquon", "liriar"];

    private const string FindReplacement = "measured";
    private const string FindAddress = "https://example.org/";
    private const int FindHundreds = 200;
    private const string LinkFirst = "link-first";

    private readonly bool _findRun;
    private readonly bool _typingFindRun;
    private readonly List<FindTurn> _turns = [];
    private readonly List<double> _turnSums = [];
    private FindController? _find;
    private string? _findFingerprint;
    private int _findStage;
    private int _findAfter;
    private int _findSample;
    private int _findHits;
    private int _findPage;
    private long _findWaiting;
    private int _findArm;
    private long _findArmedAt;
    private int _findRunning;

    // A sample that ends with the marked hit (first-hit, next-far): the turns, the render passes and the page draws between the call and that frame are added to the handler.
    private bool _findAccumulates;
    private TextRange? _findMarkBefore;
    private double _findTurnMs;
    private double _findRenderMs;
    private long _findRenderStart;
    private int _findHanded;
    private int _findDrawsAtKey;
    private long _findTicksAtKey;

    /// <summary>The line <c>find-turns …</c> for the turns of the search during one case; <paramref name="sampleSums"/> are the milliseconds the turns took inside each judged sample (empty where they are no part of it).</summary>
    internal static string FindTurnsLine(string name, string view, IReadOnlyList<FindTurn> turns, IReadOnlyList<double> sampleSums, int keys = 0, int running = 0)
    {
        var sorted = turns.Select(t => t.Milliseconds).Order().ToArray();
        var sums = sampleSums.Order().ToArray();
        double Longest(FindTurnKind kind) => turns.Where(t => t.Kind == kind).Select(t => t.Milliseconds).DefaultIfEmpty(0).Max();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"find-turns case={name} view={view} n={sorted.Length} median-ms={(sorted.Length == 0 ? 0 : Median(sorted)):0.00} max-ms={(sorted.Length == 0 ? 0 : sorted[^1]):0.00} step-max-ms={Longest(FindTurnKind.Step):0.00} resolve-max-ms={Longest(FindTurnKind.Resolve):0.00} marks-max-ms={Longest(FindTurnKind.Marks):0.00} over8={sorted.Count(ms => ms > 8)} alloc-kb={turns.Sum(t => t.AllocatedBytes) / 1024} gc0={turns.Sum(t => t.Gen0)} gc1={turns.Sum(t => t.Gen1)} gc2={turns.Sum(t => t.Gen2)} gc-pause-ms={turns.Sum(t => t.GcPauseMs):0.00} sum-median-ms={(sums.Length == 0 ? 0 : Median(sums)):0.00} keys={keys} running={running}");
    }

    /// <summary>
    /// What a replace or a link that was not taken back would change, over every story of the document: the blocks, and for every paragraph its style and each inline with its kind, its target and the text and number of
    /// its run content. Only a hash leaves it.
    /// </summary>
    internal static string ContentFingerprint(WordDocument model)
    {
        var hash = new HashCode();
        var count = 0;

        void Blocks(IList<Block> blocks)
        {
            hash.Add(blocks.Count);
            foreach (var block in blocks)
            {
                count++;
                hash.Add(block.GetType().Name, StringComparer.Ordinal);
                switch (block)
                {
                    case Paragraph paragraph:
                        hash.Add(paragraph.Properties.StyleId, StringComparer.Ordinal);
                        Inlines(paragraph.Inlines);
                        break;
                    case Table table:
                        foreach (var cell in table.Rows.OfType<TableRow>().SelectMany(r => r.Items).OfType<TableCell>())
                        {
                            Blocks(cell.Blocks);
                        }

                        break;
                    case ContentControlBlock control:
                        Blocks(control.Content);
                        break;
                }
            }
        }

        void Inlines(IList<Inline> inlines)
        {
            hash.Add(inlines.Count);
            foreach (var inline in inlines)
            {
                hash.Add(inline.GetType().Name, StringComparer.Ordinal);
                switch (inline)
                {
                    case Run run:
                        hash.Add(run.Properties.StyleId, StringComparer.Ordinal);
                        hash.Add(run.Content.Count);
                        foreach (var content in run.Content)
                        {
                            hash.Add(content.GetType().Name, StringComparer.Ordinal);
                            if (content is TextContent text)
                            {
                                hash.Add(text.Text, StringComparer.Ordinal);
                            }
                        }

                        break;
                    case Hyperlink link:
                        hash.Add(link.RelationshipId, StringComparer.Ordinal);
                        hash.Add(link.Anchor, StringComparer.Ordinal);
                        Inlines(link.Inlines);
                        break;
                    case ContentControlInline control:
                        Inlines(control.Inlines);
                        break;
                    case SimpleField field:
                        Inlines(field.Inlines);
                        break;
                }
            }
        }

        Blocks(model.Body.Blocks);
        foreach (var notes in new[] { model.Footnotes, model.Endnotes })
        {
            foreach (var note in notes?.Notes ?? [])
            {
                Blocks(note.Content.Blocks);
            }
        }

        foreach (var key in model.HeadersFooters.Keys.Order(StringComparer.Ordinal))
        {
            Blocks(model.HeadersFooters[key].Content.Blocks);
        }

        return string.Create(CultureInfo.InvariantCulture, $"{count}:{hash.ToHashCode()}");
    }

    // ---- the bar ------------------------------------------------------------------------------------------------------------------

    // Opens the find and replace bar of the tab, once per run, and listens to the turns of its search.
    private bool OpenFindBar(PageView view)
    {
        // The first command attaches the session to the view (and resets the selection): do that before a caret is placed.
        view.ApplyOperation(_ => null);
        if (!_window.RunCommand(WriteCommandIds.FindReplace) || _window.ActiveFind is not { } find)
        {
            FailTyping("the find bar could not be opened");
            return false;
        }

        find.Probe = turn => OnFindTurn(view, turn);
        _find = find;
        return true;
    }

    private void OnFindTurn(PageView view, FindTurn turn)
    {
        _turns.Add(turn);
        if (_awaiting && _findAccumulates && !_renderSeen)
        {
            _findTurnMs += turn.Milliseconds;
        }

        // The key of the typing run goes in from the dispatcher, between this turn and the next one.
        if (_findArm == 1 && turn.Kind == (_keyInJob % 2 == 0 ? FindTurnKind.Step : FindTurnKind.Marks))
        {
            _findArm = 2;
            Dispatcher.UIThread.Post(() => SendFindKey(view), DispatcherPriority.Input);
        }
    }

    // True once nothing is searched, shown or laid out any more; a search that waits for its pause is run now. False with the next frame asked for, or after the run ended.
    private bool FindRested(PageView view)
    {
        if (_find!.Debounce.IsPending)
        {
            _find.Flush();
        }

        if (!_find.IsSearching && !view.IsShowPending && view.IsLayoutComplete)
        {
            _findWaiting = 0;
            return true;
        }

        if (_findWaiting == 0)
        {
            _findWaiting = Stopwatch.GetTimestamp();
        }

        if (Stopwatch.GetElapsedTime(_findWaiting) > s_notReady)
        {
            FailTyping($"the search did not come to rest within 60 s ({_job?.Case})");
            return false;
        }

        NextTypingFrame();
        return false;
    }

    // ---- the find run -------------------------------------------------------------------------------------------------------------

    private List<Job> PlanFind(PageView view)
    {
        var middle = TypingPlaces.Pick(view.Tab.Docx.Model, view.Runner.PageLayout).FirstOrDefault(p => p.Name == "middle");
        if (middle is null || view.Tab.Docx.Model.Body.Blocks[0] is not Paragraph || !OpenFindBar(view))
        {
            _error.WriteLine("error: the document has no places for the find run");
            return [];
        }

        _findFingerprint = ContentFingerprint(view.Tab.Docx.Model);
        var runs = _typingKeys == TypingKeys ? FindRuns : _typingKeys;
        var jobs = new List<Job>();
        foreach (var name in FindPlaces.Names)
        {
            if (name == "link-insert")
            {
                jobs.Add(new Job(LinkFirst, WriteView.Page, null, middle, 1, "find-" + LinkFirst));
            }

            jobs.Add(new Job(name, WriteView.Page, null, middle, runs, "find-" + name));
        }

        return jobs;
    }

    // One run of a find case: what it needs in frames of its own, then the timed call.
    private void SendFind(PageView view, string kind)
    {
        if (!FindRested(view))
        {
            return;
        }

        var find = _find!;
        var session = view.Tab.EnsureEditor();
        var blocks = view.Tab.Docx.Model.Body.Blocks;
        var block = kind == "next-far" ? 0 : _job!.Place.HintBlock;
        if (blocks[block] is not Paragraph paragraph)
        {
            FailTyping($"the place of the case has changed ({_job!.Case})");
            return;
        }

        void Select(int from, int to)
        {
            session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, paragraph, from), new TextPosition(StoryRef.Body, paragraph, to)));
            view.ScrollToBlock(block);
        }

        switch (kind)
        {
            case "first-hit":
                if (_findStage == 0)
                {
                    Select(0, 0);
                    break;
                }

                if (_findStage == 1)
                {
                    view.EnsureCaretVisible();
                    break;
                }

                var word = FindWords[_findSample % FindWords.Length];
                TimeShown(view, () =>
                {
                    find.SetQuery(word);
                    find.Flush();
                });
                return;

            case "next-far":
                if (_findStage == 0)
                {
                    find.SetQuery(string.Empty);
                    Select(0, 0);
                    break;
                }

                if (_findStage == 1)
                {
                    // With the caret at the start of the document the first hit is the one that is shown.
                    find.SetQuery(FindWords[0]);
                    find.Flush();
                    break;
                }

                if (_findStage == 2)
                {
                    if (find.CurrentIndex != 0 || find.HitCount < FindHundreds)
                    {
                        FailTyping($"the first of hundreds of hits is not current ({find.CurrentIndex} of {find.HitCount})");
                        return;
                    }

                    // Back from the first hit: the last one.
                    find.Previous();
                    break;
                }

                if (find.CurrentIndex != find.HitCount - 1 || PageOfMark(view) is not { } page)
                {
                    FailTyping($"the last hit was not reached ({find.CurrentIndex} of {find.HitCount})");
                    return;
                }

                _findPage = page;
                TimeShown(view, find.Next);
                return;

            case "replace-all":
                if (_findStage == 0)
                {
                    find.SetQuery(FindWords[0]);
                    find.SetReplacement(FindReplacement);
                    Select(0, 0);
                    break;
                }

                if (_findStage == 1)
                {
                    view.EnsureCaretVisible();
                    break;
                }

                if (find.HitCount < FindHundreds)
                {
                    FailTyping($"the word to replace has {find.HitCount} hits, fewer than {FindHundreds}");
                    return;
                }

                _findHits = find.HitCount;
                TimeEdit(view, find.ReplaceAll);
                return;

            default:
                var length = Length(view, paragraph);
                var text = ParagraphProjection.Build(paragraph, view.Runner.PageLayout.ProjectionHost(StoryRef.Body, paragraph)).Text;
                if (_findStage == 0)
                {
                    // The first word of the paragraph; the bar is closed, so that no search follows the new link.
                    find.Close();
                    var end = text.IndexOf(' ', StringComparison.Ordinal);
                    Select(0, end > 0 ? end : Math.Min(8, length));
                    break;
                }

                if (_findStage == 1)
                {
                    view.EnsureCaretVisible();
                    break;
                }

                if (view.PrepareLinkCard() is not { } card)
                {
                    FailTyping("no link can be made at the selected word");
                    return;
                }

                TimeEdit(view, () => view.RunLinkCommand(card, new LinkEditRequest(LinkEditAction.Apply, card.Context.Text, FindAddress, null)));
                return;
        }

        _findStage++;
        NextTypingFrame();
    }

    private static int? PageOfMark(PageView view) =>
        view.CurrentFindMark is { } mark ? view.Runner.PageLayout.Caret(mark.Start, 0)?.Page : null;

    // A sample that ends with the frame that shows the marked hit: the handler, the turns, the render passes and the page draws until then.
    private void TimeShown(PageView view, Action call)
    {
        _findAccumulates = true;
        _findTurnMs = 0;
        _findRenderMs = 0;
        _findRenderStart = 0;
        _findHanded = 0;
        _findDrawsAtKey = Volatile.Read(ref _draws);
        _findTicksAtKey = Volatile.Read(ref _drawTicks);
        Time(view, call);
        NextTypingFrame();
    }

    // A command that changes the document, judged as a key is.
    private void TimeEdit(PageView view, Action call)
    {
        _findAccumulates = false;
        var revision = view.Tab.Docx.Model.Edits.Revision;
        Time(view, call);
        if (view.Tab.Docx.Model.Edits.Revision == revision)
        {
            _awaiting = false;
            FailTyping($"the command changed nothing ({_job?.Case})");
            return;
        }

        NextTypingFrame();
    }

    private void Time(PageView view, Action call)
    {
        var session = view.Tab.EnsureEditor();
        _findMarkBefore = view.CurrentFindMark;
        _findStage = 0;
        _keyIncomplete = false;
        _renderSeen = false;
        _renderStart = 0;
        _awaiting = true;
        session.Phases = _phases;
        _phases.Reset();
        BeginKeyProbe();
        _keyAt = Stopwatch.GetTimestamp();
        call();
        _handlerEnd = Stopwatch.GetTimestamp();
        EndKeyProbe();
    }

    // The render passes of the page view while a sample waits for its marked hit: the page layer (overlay false) and the overlay that draws the marks.
    private void FindRender(PageView view, int handed, bool overlay)
    {
        // A command that changes the document is judged by the first render pass of the page layer alone.
        if (!_awaiting || !_findAccumulates)
        {
            return;
        }

        if (handed < 0)
        {
            _findRenderStart = Stopwatch.GetTimestamp();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        _findRenderMs += Stopwatch.GetElapsedTime(_findRenderStart, now).TotalMilliseconds;
        _findHanded += handed;
        if (overlay && !_renderSeen && view.CurrentFindMark is { } mark && mark != _findMarkBefore)
        {
            _renderSeen = true;
            _renderStamp = now;
        }
    }

    // After a sample: the search comes to rest, a change is undone and the document must be the one it was. True when the next sample may start.
    private bool FinishFindSample(PageView view)
    {
        if (!FindRested(view))
        {
            return false;
        }

        var find = _find!;
        switch (_job!.Case)
        {
            case "first-hit":
                if (find.CurrentIndex is null)
                {
                    FailTyping("no hit is current after the find text changed");
                    return false;
                }

                _turnSums.Add(_findTurnMs);
                break;
            case "next-far":
                var pages = view.Runner.PageLayout.LaidOutPages;
                if (find.CurrentIndex != 0 || PageOfMark(view) is not { } page || Math.Abs(page - _findPage) < pages / 2)
                {
                    FailTyping($"Find next did not go to a far page ({_findPage} of {pages})");
                    return false;
                }

                _turnSums.Add(_findTurnMs);

                // The next sample starts from the first hit again.
                _findStage = 2;
                break;
            default:
                var history = view.Tab.EnsureEditor().Editor.History;
                if (_findAfter == 1)
                {
                    // The search that followed the replace has come to rest. The replacement does not hold the word, so what it still finds was skipped: a replace that did less than its work would be a fast sample.
                    if (_job.Case == "replace-all" && !(find.CountText.Length > 0 && (find.HitCount == 0 || _findHits - find.HitCount >= FindHundreds)))
                    {
                        FailTyping($"the replace all left {find.HitCount} of {_findHits} hits, fewer than {FindHundreds} were replaced");
                        return false;
                    }

                    if (!UndoSteps(view, 1))
                    {
                        FailTyping($"a measured find case could not be undone ({_job.Case})");
                        return false;
                    }

                    _findAfter = 2;
                    NextTypingFrame();
                    return false;
                }

                // A sample that cannot be taken back changes the document for every case after it: the measurement ends, it never goes on silently.
                if (history.UndoCount != 0 || ContentFingerprint(view.Tab.Docx.Model) != _findFingerprint || (_job.Case == "replace-all" && find.HitCount != _findHits))
                {
                    FailTyping($"a measured find case left the document changed ({_job.Case})");
                    return false;
                }

                break;
        }

        _findSample++;
        _findAfter = 0;
        return true;
    }

    // ---- the typing run with the find bar -----------------------------------------------------------------------------------------

    private List<Job> PlanTypingFind(PageView view)
    {
        var places = TypingPlaces.Pick(view.Tab.Docx.Model, view.Runner.PageLayout);
        if (!OpenFindBar(view))
        {
            return [];
        }

        _find!.SetQuery(FindWords[0]);
        _find.Flush();
        view.Focus();
        var keys = _typingKeys == TypingKeys ? TypingFindKeys : _typingKeys;
        return [.. new[] { WriteView.Page, WriteView.Writing }.SelectMany(mode => places.Select(place => new Job(place.Name, mode, null, place, keys)))];
    }

    // Starts the search again for the next key; the key follows from the dispatcher (OnFindTurn), the frames only wait for it.
    private void ArmFindKey()
    {
        if (_findArm == 0)
        {
            _findArm = 1;
            _findArmedAt = Stopwatch.GetTimestamp();
            _find!.Recount();
        }
        else if (Stopwatch.GetElapsedTime(_findArmedAt) > s_noFrameAfterKey)
        {
            FailTyping($"the search made no turn for the next key within 5 s ({_job?.Case})");
            return;
        }

        NextTypingFrame();
    }

    private void SendFindKey(PageView view)
    {
        if (_finished)
        {
            return;
        }

        _findArm = 0;
        if (_find!.IsSearching)
        {
            _findRunning++;
        }

        SendKey(view);
    }

    // At the end of a case of one of the two runs: the turns of the search while it ran.
    private void WriteFindTurns()
    {
        if (_job!.Case != LinkFirst)
        {
            Write(FindTurnsLine(_job.Case, ViewName(_job.View), _turns, _turnSums, _typingFindRun ? _keyInJob : 0, _findRunning));
        }
    }

    private void ResetFindCase()
    {
        _turns.Clear();
        _turnSums.Clear();
        _findStage = 0;
        _findSample = 0;
        _findRunning = 0;
    }
}

/// <summary>
/// The cases of <c>--measure-find</c> (<c>FindCases.Names</c> of the bench and <c>WriteRun.FindNames</c> of <c>measure.cs</c> have the same list: change them together).
/// </summary>
internal static class FindPlaces
{
    public static readonly string[] Names = ["first-hit", "next-far", "replace-all", "link-insert"];
}
