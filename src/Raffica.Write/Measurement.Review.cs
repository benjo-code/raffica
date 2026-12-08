using System.Diagnostics;
using System.Globalization;
using Raffica.Hosting;
using Raffica.Write.Commands;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The review run (<c>--measure-review</c>) and the typing run with the revisions pane open (<c>--measure-typing-review</c>) of <see cref="Measurement"/>: the Review commands of milestone 4.6a through the page view and the
/// window, as the Review tab, the revisions pane or the command search would run them, with the time the typing run judges (the handler, the render pass that shows the result and the page draws of that frame; the frame
/// latency is recorded). Both runs measure the thesis with <see cref="ReviewSeed.Count"/> tracked changes that <see cref="ReviewSeed.Prepare"/> put into a copy of it before the window opened (see there), shown as markup.
/// <para>
/// Rows <c>review case=&lt;case&gt; view=page n=… median-ms=… p95-ms=… max-ms=… handler-median-ms=… frame-median-ms=… …</c> (the words of a typing row) for the cases of <see cref="ReviewPlaces.Names"/>: accept and reject the
/// change at the caret (an insertion and a deletion near the middle of the body), accept and reject all of them (the caret in the middle, the view follows the first change), the switch to Final (Show markup off) at the middle of the
/// document, and Next change from the last change of the document (it goes on from the first one: the longest jump). After each case one <c>review-refresh case=… view=page n=1 ms=…</c> row: the debounced refresh of the
/// ribbon states that follows the last change (the facts of the Review commands included). Every sample is undone outside the timing (the history, or the markup switched on again) and the layout is complete again before the
/// next one; a sample that changed nothing, or that cannot be taken back, ends the run. The judged metric <c>review</c> of <c>measure.cs</c> is the worst median of the six rows against a fixed limit
/// (<c>CheckCommand.ReviewBudget</c>); the other rows are recorded and never judged.
/// </para>
/// <para>
/// The typing run is the typing rows at the eight places of <see cref="TypingPlaces"/> in both views with the revisions pane open (its subscribers hear of every edit and selection change, as for a user), and the same
/// <c>typing-refresh</c> row as the other pane runs; its rows count into the judged metric <c>typing</c>.
/// </para>
/// </summary>
internal sealed partial class Measurement
{
    /// <summary>The runs per case of the review run when the count is the default one (accept all and the switch to Final lay the document out again, and the layout is brought to rest after every sample).</summary>
    public const int ReviewRuns = 12;

    private readonly bool _reviewRun;
    private readonly bool _typingReviewRun;
    private int _reviewStage;

    // The place of a case is placed (caret, then the view follows it) in two frames of their own before the timed command, as the sections run does (a caret set in the same frame as the command is the one the last undo left).
    private bool PlaceForReview(PageView view, EditSession session, WordDocument model)
    {
        if (_job?.Place is not { } place || model.Body.Blocks[place.HintBlock] is not Paragraph at || _reviewStage >= 2)
        {
            return false;
        }

        if (_reviewStage == 0)
        {
            var position = new TextPosition(place.Story, at, Math.Min(place.Offset, ParagraphProjection.Build(at, view.Runner.PageLayout.ProjectionHost(place.Story, at)).Text.Length));
            session.SetSelection(new TextRange(position, position));
            view.ScrollToBlock(place.HintBlock);
        }
        else
        {
            view.EnsureCaretVisible();
        }

        _reviewStage++;
        NextTypingFrame();
        return true;
    }

    // One run of a review case: the command a user would give, through the page view (the switch to Final through the window, which owns it).
    private void SendReview(PageView view, string kind)
    {
        var session = view.Tab.EnsureEditor();
        var model = view.Tab.Docx.Model;
        if (PlaceForReview(view, session, model))
        {
            return;
        }

        Func<bool> run = kind switch
        {
            "accept-one" => () => view.RunReviewCommand(WriteCommandIds.AcceptChange),
            "reject-one" => () => view.RunReviewCommand(WriteCommandIds.RejectChange),
            "accept-all" => () => view.RunReviewCommand(WriteCommandIds.AcceptAll),
            "reject-all" => () => view.RunReviewCommand(WriteCommandIds.RejectAll),
            "toggle-markup" => () => _window.RunCommand(WriteCommandIds.ShowMarkup),
            _ => () => view.RunReviewStep(forward: true),
        };

        var edits = kind is "accept-one" or "reject-one" or "accept-all" or "reject-all";
        var revision = model.Edits.Revision;
        var caret = session.Caret;
        var markup = _window.MarkupOn;
        _reviewStage = 0;
        _keyIncomplete = false;
        _renderSeen = false;
        _renderStart = 0;
        _awaiting = true;
        session.Phases = _phases;
        _phases.Reset();
        BeginKeyProbe();
        _keyAt = Stopwatch.GetTimestamp();
        run();
        _handlerEnd = Stopwatch.GetTimestamp();
        EndKeyProbe();
        var changed = kind switch
        {
            "toggle-markup" => _window.MarkupOn != markup,
            _ when edits => model.Edits.Revision != revision,
            _ => session.Caret is { } now && caret is { } before && !now.Equals(before),
        };
        if (!changed)
        {
            _awaiting = false;
            FailTyping($"the review command changed nothing ({_job?.Case})");
            return;
        }

        if (edits)
        {
            // One step of history per command (every resolve is one EditSession.Apply); RestoreReview undoes what was counted.
            _structureUndos++;
        }

        NextTypingFrame();
    }

    // After a sample: every change of the run is undone, so the next run starts from the file's state (the switch to Final is switched on again, the move of the caret needs nothing: the next run places it).
    private void RestoreReview(PageView view)
    {
        if (_job?.Case == "toggle-markup")
        {
            _window.RunCommand(WriteCommandIds.ShowMarkup);
            if (!_window.MarkupOn || !view.Runner.MarkupShown)
            {
                FailTyping("the markup could not be switched on again after the review case");
                return;
            }
        }

        RestoreStructure(view);
    }

    // At the end of a case: the refresh of the ribbon states that follows the last change (the timer would run it 100 ms after it), the facts of the Review commands among them. Recorded, never judged.
    private void WriteReviewRefresh()
    {
        var start = Stopwatch.GetTimestamp();
        _window.ViewStatesRefresh?.Flush();
        _window.FormatRefresh?.Flush();
        Write(string.Create(CultureInfo.InvariantCulture, $"review-refresh case={_job!.Case} view=page n=1 ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.00}"));
    }

    private List<Job> PlanReview(PageView view)
    {
        var model = view.Tab.Docx.Model;
        var runs = _typingKeys == TypingKeys ? ReviewRuns : _typingKeys;
        var scan = RevisionScanner.Scan(model);
        if (scan.Count < ReviewSeed.Count || !view.Runner.MarkupShown)
        {
            _error.WriteLine($"error: the document holds {scan.Count} tracked changes and shows {(view.Runner.MarkupShown ? "their" : "no")} markup, the review run needs {ReviewSeed.Count} (is the file the prepared copy?)");
            return [];
        }

        var blocks = model.Body.Blocks;
        var half = blocks.Count / 2;
        int BlockOf(RevisionItem item) => blocks.Select((b, i) => (b, i)).Where(p => ReferenceEquals(p.b, item.Position.Paragraph)).Select(p => p.i).DefaultIfEmpty(-1).First();
        var items = scan.Items.Where(i => i.Story.Kind == StoryKind.Body && i.Target == RevisionTarget.Content && i.Kind is RevisionKind.Insert or RevisionKind.Delete).Select(i => (Item: i, Block: BlockOf(i))).Where(p => p.Block >= 0).ToList();
        var places = TypingPlaces.Pick(model, view.Runner.PageLayout);
        var jobs = new List<Job>();
        foreach (var name in ReviewPlaces.Names)
        {
            TypingPlace? place = null;
            switch (name)
            {
                case "accept-one" or "reject-one":
                    {
                        // An insertion is accepted and a deletion rejected: the first is unwrapped, the second gets its text back.
                        var wanted = name == "accept-one" ? RevisionKind.Insert : RevisionKind.Delete;
                        var pick = items.Where(p => p.Item.Kind == wanted).OrderBy(p => Math.Abs(p.Block - half)).ThenBy(p => p.Block).Select(p => ((RevisionItem Item, int Block)?)p).FirstOrDefault();
                        if (pick is { } found && RevisionLocator.At(scan, found.Item.Position) is { } at && ReferenceEquals(at, found.Item))
                        {
                            place = new TypingPlace(name, StoryRef.Body, found.Item.Position.Paragraph, found.Item.Position.Offset, found.Block);
                        }

                        break;
                    }

                case "next-change":
                    {
                        // The last change of the document: the next one is the first, the longest jump the command has.
                        var pick = items.OrderByDescending(p => p.Block).Select(p => ((RevisionItem Item, int Block)?)p).FirstOrDefault();
                        if (pick is { } found)
                        {
                            place = new TypingPlace(name, StoryRef.Body, found.Item.Position.Paragraph, found.Item.Position.Offset, found.Block);
                        }

                        break;
                    }

                default:
                    place = places.FirstOrDefault(p => p.Name == "middle");
                    break;
            }

            if (place is null)
            {
                _error.WriteLine($"error: the document has no place for '{name}'");
                continue;
            }

            jobs.Add(new Job(name, WriteView.Page, null, place with { Name = name }, runs, "review-" + name));
        }

        return jobs;
    }
}

/// <summary>The cases of <c>--measure-review</c> (<c>ReviewCases.Names</c> of the bench and <c>WriteRun.ReviewNames</c> of <c>measure.cs</c> have the same list: change the three together).</summary>
internal static class ReviewPlaces
{
    public static readonly string[] Names = ["accept-one", "reject-one", "accept-all", "reject-all", "toggle-markup", "next-change"];
}

/// <summary>
/// The tracked changes of the review runs (measurement only, never part of a normal run): a copy of the thesis in which <see cref="Count"/> of the plain paragraphs of the body, spread evenly over it, hold a change by one of
/// three made-up authors, alternating an insertion (the first run wrapped) and a deletion (a new run of deleted words behind the first run). It is made once before the window opens (<see cref="Prepare"/>) so that the
/// window opens it like any file: the first read finds the revisions, the layout shows the markup and no product code needs a way to put revisions into an open document. The same document in every run: no clock, no
/// random number. <c>ReviewSeed</c> of <c>bench/write-layout</c> is a near copy (the bench cannot reference the app): change both together.
/// </summary>
internal static class ReviewSeed
{
    /// <summary>The number of changes the run needs.</summary>
    public const int Count = 200;

    private const string Date = "2026-03-02T09:00:00Z";

    private static readonly string[] s_authors = ["Ada Reviewer", "Ben Editor", "Cleo Author"];

    /// <summary>The name of the prepared copy in the folder of the settings file.</summary>
    public const string FileName = "review-thesis.docx";

    /// <summary>Writes the prepared copy of <paramref name="source"/> next to the settings file (<paramref name="settingsFile"/>) and returns its path.</summary>
    public static string Prepare(string source, string? settingsFile)
    {
        var target = Path.Combine(AppFiles.ConfigDirectoryFor(settingsFile), FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var docx = DocxFile.Open(source);
        var added = Add(docx.Model, Count);
        if (added < Count)
        {
            throw new InvalidOperationException($"the document has room for {added} changes, the review run needs {Count}");
        }

        Task.Run(() => docx.SaveAsync(target, CancellationToken.None)).GetAwaiter().GetResult();
        return target;
    }

    /// <summary>
    /// Puts up to <paramref name="count"/> changes into <paramref name="model"/> (in memory) and returns how many it made. A candidate is a body paragraph that is no section break and holds nothing but runs of
    /// plain text (no field, link, picture or note, so a resolve never cuts a structure in two); the changes are on every n-th candidate, n as large as the count allows.
    /// </summary>
    public static int Add(WordDocument model, int count)
    {
        ArgumentNullException.ThrowIfNull(model);
        var candidates = model.Body.Blocks.OfType<Paragraph>()
            .Where(p => p.SectionBreak is null && p.Inlines.Count > 0 && p.Inlines.All(i => i is Run run && run.Content.Count > 0 && run.Content.All(c => c is TextContent)))
            .ToList();
        var wanted = Math.Min(count, candidates.Count);
        for (var i = 0; i < wanted; i++)
        {
            var paragraph = candidates[(int)((long)i * candidates.Count / wanted)];
            var first = (Run)paragraph.Inlines[0];
            var info = new RevisionInfo(1000 + i, s_authors[i % s_authors.Length], Date);
            if (i % 2 == 0)
            {
                var change = new TrackedChange(TrackedChangeKind.Insert, info);
                paragraph.Inlines[0] = change;
                change.Inlines.Add(first);
            }
            else
            {
                var change = new TrackedChange(TrackedChangeKind.Delete, info);
                var run = new Run();
                run.Content.Add(new DeletedText("these words were deleted by a reviewer "));
                change.Inlines.Add(run);
                paragraph.Inlines.Insert(1, change);
            }
        }

        return wanted;
    }
}
