using System.Diagnostics;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace WriteLayoutBench;

/// <summary>
/// The review part of <c>edit</c>: the cases of <see cref="ReviewCases.Names"/> (accept and reject the change at the caret, accept and reject every change, the switch to Final and Next change from the last
/// change) through the editor and the layout, without a window, on the thesis with <see cref="ReviewSeed.Count"/> tracked changes that <see cref="ReviewSeed"/> puts into it (in memory, never saved) and the
/// markup shown: <see cref="TextEditor.ResolveRevisions"/> and <see cref="DocumentLayout.ApplyEdit"/> for every block change through the page after the first one (the layout starts over for a batch of more than 200
/// changes, as the app's edit session does), <see cref="DocumentLayout.SetMarkup"/> and <see cref="RevisionLocator.Step"/>. Every run is undone outside the timing (the markup switched on again) and the layout completed,
/// so each run starts from the state of the file. The rows are for the record: the limit of the review commands is judged on the app (<c>--measure-review</c>, the metric <c>review</c>). <see cref="ReviewCases"/> is a
/// near copy of the app's <c>ReviewPlaces</c> and <see cref="ReviewSeed"/> one of the app's (the bench cannot reference the app): change them together.
/// </summary>
internal static partial class EditCommand
{
    private const int ReviewRuns = 12;
    private const int ReviewRestartThreshold = 200;

    /// <summary>The rows of the review measurement (one per case that the document allows).</summary>
    internal static List<EditRow> MeasureReview(string file, int count, TextWriter error)
    {
        var bytes = File.ReadAllBytes(file);
        using var docx = DocxFile.Open(bytes);
        var model = docx.Model;
        var added = ReviewSeed.Add(model, ReviewSeed.Count);
        var rows = new List<EditRow>();
        if (added < ReviewSeed.Count)
        {
            error.WriteLine($"write-layout-bench: the document has room for {added} tracked changes, the review measurement needs {ReviewSeed.Count}");
            return rows;
        }

        var layout = DocumentLayout.Create(model, FontCatalog.CreateShipped(), new LayoutOptions(LayoutMode.Pages, ImageBytes: new PackageImages(bytes).Read, Markup: true));
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        if (!layout.IsComplete)
        {
            throw new InvalidOperationException("the layout did not complete");
        }

        var format = new RefreshingFormat(model);
        var editor = new TextEditor(model, (story, paragraph) => layout.ProjectionHost(story, paragraph), format: format);
        var blocks = model.Body.Blocks;
        var half = blocks.Count / 2;

        int Through() => Math.Min(Math.Max(0, layout.LaidOutPages - 1), 1);

        void Apply(EditResult? result)
        {
            if (result is null)
            {
                throw new InvalidOperationException("an operation of the review measurement was refused");
            }

            if (result.Sections is not null)
            {
                layout.Resection(Through());
            }
            else if (result.Style is not null)
            {
                format.Invalidate();
                layout.Restyle(Through());
            }
            else if (result.Batch && result.Changes.Count > ReviewRestartThreshold)
            {
                layout.Restyle(Through());
            }
            else
            {
                foreach (var change in result.ChangesInApplyOrder())
                {
                    layout.ApplyEdit(change, Through());
                }
            }
        }

        // The revision of a kind nearest to the middle of the body (an insertion is accepted and a deletion rejected, as the app's run does), and the last one of the document.
        var scan = RevisionScanner.Scan(model);
        var items = scan.Items
            .Where(i => i.Story.Kind == StoryKind.Body && i.Target == RevisionTarget.Content && i.Kind is RevisionKind.Insert or RevisionKind.Delete)
            .Select(i => (Item: i, Block: blocks.Select((b, at) => (b, at)).Where(p => ReferenceEquals(p.b, i.Position.Paragraph)).Select(p => p.at).DefaultIfEmpty(-1).First()))
            .Where(p => p.Block >= 0)
            .ToList();
        RevisionItem? Nearest(RevisionKind kind) => items.Where(p => p.Item.Kind == kind).OrderBy(p => Math.Abs(p.Block - half)).ThenBy(p => p.Block).Select(p => p.Item).FirstOrDefault();
        var last = items.OrderByDescending(p => p.Block).Select(p => p.Item).FirstOrDefault();
        if (items.Count == 0)
        {
            error.WriteLine("write-layout-bench: the document holds no tracked change of the body");
            return rows;
        }

        // One case: the timed operation, then the change undone (or the markup switched on again) and the layout completed.
        void Add(string name, Func<EditResult?> timed, Action? restore = null)
        {
            var millis = new double[count];
            var characters = blocks.OfType<Paragraph>().Sum(p => p.Inlines.Count);
            for (var i = 0; i < count; i++)
            {
                Complete(layout);
                var start = Stopwatch.GetTimestamp();
                var result = timed();
                if (result is not null)
                {
                    Apply(result);
                }

                millis[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Complete(layout);
                if (restore is not null)
                {
                    restore();
                }
                else if (editor.History.UndoCount > 0)
                {
                    Apply(editor.History.Undo());
                }

                Complete(layout);
            }

            if (editor.History.UndoCount != 0 || blocks.OfType<Paragraph>().Sum(p => p.Inlines.Count) != characters)
            {
                throw new InvalidOperationException($"the case '{name}' did not leave the document as it found it");
            }

            rows.Add(new EditRow(name, "page", string.Empty, millis, 0, 0, null));
        }

        EditResult? Resolve(RevisionAction action, Func<RevisionSelector?> select)
        {
            var result = editor.ResolveRevisions(action, select() ?? throw new InvalidOperationException("the review measurement found no revision to resolve"));
            return result ?? throw new InvalidOperationException("the review measurement resolved nothing");
        }

        // The item of a one-revision case is read from a fresh scan for every run (an undo replaces paragraph objects, and a selector holds the state it was read from).
        RevisionSelector? One(RevisionKind kind)
        {
            var wanted = Nearest(kind);
            var fresh = RevisionScanner.Scan(model).Items.FirstOrDefault(i => wanted is not null && i.Story.Equals(wanted.Story) && i.Kind == kind && i.Id == wanted.Id && i.Author == wanted.Author);
            return fresh is null ? null : new RevisionSelector.One(fresh);
        }

        Add(ReviewCases.AcceptOne, () => Resolve(RevisionAction.Accept, () => One(RevisionKind.Insert)));
        Add(ReviewCases.RejectOne, () => Resolve(RevisionAction.Reject, () => One(RevisionKind.Delete)));
        Add(ReviewCases.AcceptAll, () => Resolve(RevisionAction.Accept, () => new RevisionSelector.All()));
        Add(ReviewCases.RejectAll, () => Resolve(RevisionAction.Reject, () => new RevisionSelector.All()));
        Add(
            ReviewCases.ToggleMarkup,
            () =>
            {
                layout.SetMarkup(false, Through());
                return null;
            },
            () => layout.SetMarkup(true, Through()));
        Add(
            ReviewCases.NextChange,
            () =>
            {
                var fresh = RevisionScanner.Scan(model);
                var from = fresh.Items.Where(i => last is not null && i.Id == last.Id && i.Author == last.Author).Select(i => (TextPosition?)i.Position).FirstOrDefault();
                var target = RevisionLocator.Step(model, fresh, from, forward: true) ?? throw new InvalidOperationException("Next change found no revision");
                _ = layout.Caret(target.Position, 0);
                return null;
            });
        return rows;
    }
}

/// <summary>The cases of the review measurement (<c>ReviewPlaces.Names</c> of the Write app and <c>WriteRun.ReviewNames</c> of measure.cs, near copies: change the three together).</summary>
internal static class ReviewCases
{
    public const string AcceptOne = "accept-one";
    public const string RejectOne = "reject-one";
    public const string AcceptAll = "accept-all";
    public const string RejectAll = "reject-all";
    public const string ToggleMarkup = "toggle-markup";
    public const string NextChange = "next-change";

    /// <summary>The cases in the order of the rows.</summary>
    public static readonly string[] Names = [AcceptOne, RejectOne, AcceptAll, RejectAll, ToggleMarkup, NextChange];
}

/// <summary>
/// The tracked changes of the review measurement, a near copy of <c>ReviewSeed</c> of the Write app (the bench cannot reference the app): <see cref="Count"/> of the plain paragraphs of the body, spread evenly, each get
/// a change by one of three made-up authors, alternating an insertion (the first run wrapped) and a deletion (a new run of deleted words behind the first run). No clock, no random number.
/// </summary>
internal static class ReviewSeed
{
    public const int Count = 200;

    private const string Date = "2026-03-02T09:00:00Z";

    private static readonly string[] s_authors = ["Ada Reviewer", "Ben Editor", "Cleo Author"];

    /// <summary>Puts up to <paramref name="count"/> changes into <paramref name="model"/> (in memory) and returns how many it made.</summary>
    public static int Add(WordDocument model, int count)
    {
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
                var deleted = new Run();
                deleted.Content.Add(new DeletedText("these words were deleted by a reviewer "));
                change.Inlines.Add(deleted);
                paragraph.Inlines.Insert(1, change);
            }
        }

        return wanted;
    }
}
