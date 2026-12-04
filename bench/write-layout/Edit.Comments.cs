using System.Diagnostics;
using System.Globalization;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace WriteLayoutBench;

/// <summary>
/// The comments part of <c>edit</c>: the cases of <see cref="CommentCases.Names"/> (a new comment, a reply, resolving a thread, deleting a thread with a reply, a new text for a comment, and the walk that reads every
/// anchor and thread of the document) through the editor and the layout, without a window, on the thesis with <see cref="CommentSeed.Count"/> comments that <see cref="CommentSeed"/> puts into it (in memory, never saved):
/// <see cref="TextEditor.AddComment"/> and its siblings with <see cref="DocumentLayout.ApplyEdit"/> for every block change through the page after the first one, and <see cref="CommentAnchors.View"/>, the one read the
/// comments pane and the anchor marks make. Every change is undone outside the timing and the layout completed, so each run starts from the state of the file. The rows are for the record: the limit of the comment
/// commands is judged on the app (<c>--measure-comments</c>, the metric <c>comments</c>). <see cref="CommentCases"/> starts with the same four names as the app's <c>CommentPlaces</c> and <see cref="CommentSeed"/> is a
/// near copy of the app's (the bench cannot reference the app): change them together.
/// </summary>
internal static partial class EditCommand
{
    private const int CommentRuns = 12;

    private static readonly CommentAuthor s_commentAuthor = new("Measure Author", "MA");

    /// <summary>The rows of the comments measurement (one per case that the document allows).</summary>
    internal static List<EditRow> MeasureComments(string file, int count, TextWriter error)
    {
        var bytes = File.ReadAllBytes(file);
        using var docx = DocxFile.Open(bytes);
        var model = docx.Model;
        var added = CommentSeed.Add(model, CommentSeed.Count);
        var rows = new List<EditRow>();
        if (added < CommentSeed.Count)
        {
            error.WriteLine($"write-layout-bench: the document has room for {added} comments, the comments measurement needs {CommentSeed.Count}");
            return rows;
        }

        var layout = LayOut(model, FontCatalog.CreateShipped(), new PackageImages(bytes), LayoutMode.Pages);
        var format = new RefreshingFormat(model);
        var editor = new TextEditor(model, (story, paragraph) => layout.ProjectionHost(story, paragraph), format: format);
        var blocks = model.Body.Blocks;
        var half = blocks.Count / 2;

        string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, layout.ProjectionHost(StoryRef.Body, paragraph)).Text;

        int Through() => Math.Min(Math.Max(0, layout.LaidOutPages - 1), 1);

        void Apply(EditResult? result)
        {
            if (result is null)
            {
                throw new InvalidOperationException("an operation of the comments measurement was refused");
            }

            if (result.Style is not null)
            {
                format.Invalidate();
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

        // A plain paragraph with no comment near the middle for the new comment, and the threads the other cases act on (nearest to the middle, as the app's run picks them).
        var plain = Enumerable.Range(0, blocks.Count)
            .Where(i => blocks[i] is Paragraph { SectionBreak: null } p && p.Inlines.Count > 0 && p.Inlines.All(x => x is Run r && r.Content.Count > 0 && r.Content.All(c => c is TextContent)) && TextOf((Paragraph)blocks[i]).Length >= 40)
            .OrderBy(i => Math.Abs(i - half)).ThenBy(i => i).DefaultIfEmpty(-1).First();
        var threads = CommentAnchors.Threads(model);
        var order = Enumerable.Range(0, threads.Count).OrderBy(i => Math.Abs(i - (threads.Count / 2))).ThenBy(i => i).Select(i => threads[i]).ToList();
        var anyRoot = order.FirstOrDefault()?.Root.Id;
        var openRoot = order.FirstOrDefault(t => !t.Root.Done)?.Root.Id;
        var repliedRoot = order.FirstOrDefault(t => t.Replies.Count > 0)?.Root.Id;
        if (plain < 0 || anyRoot is null || openRoot is null || repliedRoot is null)
        {
            error.WriteLine("write-layout-bench: the document has no place for the comments measurement");
            return rows;
        }

        // One case: the timed operation, then the change undone and the layout completed.
        void Add(string name, Func<EditResult?> timed, bool edits = true)
        {
            var millis = new double[count];
            var comments = model.Comments!.Comments.Count;
            for (var i = 0; i < count; i++)
            {
                Complete(layout);
                var start = Stopwatch.GetTimestamp();
                var result = timed();
                if (edits)
                {
                    Apply(result);
                }

                millis[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Complete(layout);
                if (edits)
                {
                    Apply(editor.History.Undo());
                    Complete(layout);
                }
            }

            if (editor.History.UndoCount != 0 || model.Comments!.Comments.Count != comments)
            {
                throw new InvalidOperationException($"the case '{name}' did not leave the document as it found it");
            }

            rows.Add(new EditRow(name, "page", string.Empty, millis, 0, 0, null));
        }

        EditResult? Made(EditResult? result) => result ?? throw new InvalidOperationException($"the comments measurement was refused ({editor.LastCommentRefusal})");

        Add(
            CommentCases.Add,
            () =>
            {
                var paragraph = (Paragraph)blocks[plain];
                var range = new TextRange(new TextPosition(StoryRef.Body, paragraph, CommentSeed.AddedOffset), new TextPosition(StoryRef.Body, paragraph, CommentSeed.AddedOffset + CommentSeed.AddedSpan));
                return Made(editor.AddComment(range, "A comment that the measurement adds.", s_commentAuthor));
            });
        Add(CommentCases.Reply, () => Made(editor.ReplyToComment(anyRoot.Value, "A reply that the measurement adds.", s_commentAuthor)));
        Add(CommentCases.Resolve, () => Made(editor.SetCommentResolved(openRoot.Value, true)));
        Add(CommentCases.DeleteThread, () => Made(editor.DeleteComment(repliedRoot.Value)));
        Add(CommentCases.EditText, () => Made(editor.SetCommentText(anyRoot.Value, "A new text that the measurement gives.")));
        Add(
            CommentCases.AnchorsWalk,
            () =>
            {
                var view = CommentAnchors.View(model, (story, paragraph) => layout.ProjectionHost(story, paragraph));
                return view.Anchors.Count < CommentSeed.Count ? throw new InvalidOperationException("the walk found fewer anchors than comments") : null;
            },
            edits: false);
        return rows;
    }
}

/// <summary>The cases of the comments measurement (the first four are <c>CommentPlaces.Names</c> of the Write app and of <c>WriteRun.CommentsNames</c> of measure.cs, which adds the opening of the pane: change the three together).</summary>
internal static class CommentCases
{
    public const string Add = "add";
    public const string Reply = "reply";
    public const string Resolve = "resolve";
    public const string DeleteThread = "delete-thread";
    public const string EditText = "edit-text";
    public const string AnchorsWalk = "anchors-walk";

    /// <summary>The cases in the order of the rows.</summary>
    public static readonly string[] Names = [Add, Reply, Resolve, DeleteThread, EditText, AnchorsWalk];
}

/// <summary>
/// The comments of the comments measurement, a near copy of <c>CommentSeed</c> of the Write app (the bench cannot reference the app): 240 threads on plain paragraphs of the body spread evenly, a reply in every fourth
/// and every eighth thread resolved, made through the editor's own operations. No clock (the date is fixed), no random number (FNV-1a of the number). A test of each side pins the same fingerprint.
/// </summary>
internal static class CommentSeed
{
    public const int Count = 300;
    public const int Roots = 240;
    public const int AddedOffset = 5;
    public const int AddedSpan = 10;

    private static readonly CommentAuthor[] s_authors = [new("Ada Reviewer", "AR"), new("Ben Editor", "BE"), new("Cleo Author", "CA")];

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class PlainHost : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    private static readonly PlainHost s_host = new();

    /// <summary>Puts up to <paramref name="count"/> comments into <paramref name="model"/> (in memory) and returns how many it made.</summary>
    public static int Add(WordDocument model, int count)
    {
        var blocks = model.Body.Blocks;
        var candidates = Enumerable.Range(0, blocks.Count)
            .Where(i => blocks[i] is Paragraph { SectionBreak: null } p && p.Inlines.Count > 0 && p.Inlines.All(x => x is Run r && r.Content.Count > 0 && r.Content.All(c => c is TextContent)) && LengthOf(p) >= 40)
            .ToList();
        var roots = Math.Min(count * Roots / Count, candidates.Count);
        var editor = new TextEditor(model, (_, _) => s_host, new FixedTime());
        var ids = new List<int>();
        for (var i = 0; i < roots; i++)
        {
            var block = candidates[(int)((long)i * candidates.Count / roots)];
            var paragraph = (Paragraph)blocks[block];
            var hash = Fnv(i);
            var length = LengthOf(paragraph);
            var start = (int)(hash % 10);
            var end = Math.Min(length, start + 5 + (int)(hash / 10 % 20));
            var range = new TextRange(new TextPosition(StoryRef.Body, paragraph, start), new TextPosition(StoryRef.Body, paragraph, end));
            if (editor.AddComment(range, "Comment " + i.ToString(CultureInfo.InvariantCulture) + " of the measurement.", s_authors[i % s_authors.Length]) is null)
            {
                throw new InvalidOperationException($"a comment of the seed was refused ({editor.LastCommentRefusal})");
            }

            ids.Add(model.Comments!.Comments[^1].Id);
        }

        var made = roots;
        for (var i = 3; i < roots && made < count; i += 4)
        {
            if (editor.ReplyToComment(ids[i], "Reply " + i.ToString(CultureInfo.InvariantCulture) + " of the measurement.", s_authors[(i + 1) % s_authors.Length]) is null)
            {
                throw new InvalidOperationException($"a reply of the seed was refused ({editor.LastCommentRefusal})");
            }

            made++;
        }

        for (var i = 7; i < roots; i += 8)
        {
            if (editor.SetCommentResolved(ids[i], true) is null)
            {
                throw new InvalidOperationException($"a resolve of the seed was refused ({editor.LastCommentRefusal})");
            }
        }

        return made;
    }

    private static int LengthOf(Paragraph paragraph) => paragraph.Inlines.OfType<Run>().Sum(r => r.Content.OfType<TextContent>().Sum(t => t.Text.Length));

    private static uint Fnv(int value)
    {
        var hash = 2166136261u;
        for (var shift = 0; shift < 32; shift += 8)
        {
            hash = (hash ^ (byte)(value >> shift)) * 16777619u;
        }

        return hash;
    }
}
