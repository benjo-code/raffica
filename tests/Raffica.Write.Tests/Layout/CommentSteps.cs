using System.Globalization;
using System.Text;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>The kinds of comment step of the oracle gate.</summary>
internal enum CommentStepKind
{
    Add,
    Reply,
    ReplyToReply,
    Resolve,
    Reopen,
    EditText,
    DeleteReply,
    DeleteRoot,
    Undo,
    Redo,
}

/// <summary>
/// The comment steps of the oracle gate (milestone 4.6b): add, reply, reply to a reply, resolve, reopen, edit the text, delete a reply and delete a root, each made by the real <see cref="TextEditor"/>, then undo and redo. A result is
/// brought into the layout as the session does it (a first comment adds styles, which starts the layout over with <see cref="DocumentLayout.Restyle"/>; anything else is <see cref="DocumentLayout.ApplyEdit"/> change by change) and compared,
/// exactly, with a full layout. What <see cref="CommentAnchors"/> reads (every anchor and every thread, with the author, the text and the done state of each comment) must be equal after an undo to what it read before the step, and
/// after a redo to what it read after it. A step the editor refuses (null) is counted as a refusal, except an undo and a redo with something on the stack, which must always change something.
/// </summary>
internal sealed class CommentSteps
{
    /// <summary>The number of kinds.</summary>
    public static readonly int Kinds = Enum.GetValues<CommentStepKind>().Length;

    private static readonly LayoutOptions s_options = new();
    private static readonly CommentAuthor[] s_authors = [new("Ann Author", "AA"), new("Ben", "B")];

    private readonly WordDocument _model;
    private readonly DocumentLayout _layout;
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private string _current;
    private int _counter;

    public CommentSteps(WordDocument model, DocumentLayout layout)
    {
        _model = model;
        _layout = layout;
        Editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
        _current = Signature();
    }

    public TextEditor Editor { get; }

    /// <summary>For each kind, how many of its steps changed something and were compared.</summary>
    public int[] RanPerKind { get; } = new int[Kinds];

    /// <summary>For each kind, how many attempts the editor refused (null).</summary>
    public int[] RefusedPerKind { get; } = new int[Kinds];

    /// <summary>Why the editor refused, by reason (a kind whose attempts found nothing to act on counts as <see cref="CommentRefusal.None"/>).</summary>
    public Dictionary<CommentRefusal, int> Reasons { get; } = [];

    /// <summary>How many steps were compared.</summary>
    public int Compared { get; private set; }

    /// <summary>How many steps started the layout over (a first comment adds styles).</summary>
    public int Restarts { get; private set; }

    public static DocumentLayout Laid(WordDocument model)
    {
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, s_options);
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(layout.IsComplete);
        return layout;
    }

    /// <summary>
    /// One of every operation in a fixed order (add, reply, reply to the reply, resolve, reopen, edit, delete the reply, delete the root), each followed by its undo and its redo so that the next one starts from the state it left,
    /// then <paramref name="steps"/> random steps from <paramref name="random"/>. Returns how many steps were compared.
    /// </summary>
    public async Task<int> RunAsync(Random random, int steps, string label)
    {
        var before = Compared;
        for (var kind = 0; kind < (int)CommentStepKind.Undo; kind++)
        {
            var order = (CommentStepKind)kind;
            if (await RunKindAsync(order, random, $"{label} forced {order}"))
            {
                await RunKindAsync(CommentStepKind.Undo, random, $"{label} forced {order} undo");
                await RunKindAsync(CommentStepKind.Redo, random, $"{label} forced {order} redo");
            }
        }

        for (var i = 0; i < steps; i++)
        {
            var kind = (CommentStepKind)random.Next(Kinds);
            await RunKindAsync(kind, random, $"{label} step {i} {kind}");
        }

        return Compared - before;
    }

    /// <summary>Runs one step of a kind. Returns true when it changed something and was compared.</summary>
    public async Task<bool> RunKindAsync(CommentStepKind kind, Random random, string label)
    {
        switch (kind)
        {
            case CommentStepKind.Undo:
                if (!Editor.History.CanUndo)
                {
                    return false;
                }

                var undone = Editor.History.Undo();
                _redo.Push(_current);
                var wasBefore = _undo.Pop();
                return await CheckAsync(kind, undone, label, required: true, wasBefore);
            case CommentStepKind.Redo:
                if (!Editor.History.CanRedo)
                {
                    return false;
                }

                var redone = Editor.History.Redo();
                _undo.Push(_current);
                var comes = _redo.Pop();
                return await CheckAsync(kind, redone, label, required: true, comes);
        }

        var before = _current;
        var idsBefore = Ids();
        var result = Make(kind, random);
        if (result is null)
        {
            RefusedPerKind[(int)kind]++;
            Reasons[Editor.LastCommentRefusal] = Reasons.GetValueOrDefault(Editor.LastCommentRefusal) + 1;
            return false;
        }

        _undo.Push(before);
        _redo.Clear();
        var compared = await CheckAsync(kind, result, label, required: false, null);
        AssertEffect(kind, idsBefore, label);
        return compared;
    }

    private EditResult? Make(CommentStepKind kind, Random random)
    {
        var view = CommentAnchors.View(_model, (s, p) => _layout.ProjectionHost(s, p));
        var comments = _model.Comments?.Comments ?? [];
        _counter++;
        var text = "Oracle comment " + _counter.ToString(CultureInfo.InvariantCulture);
        var author = s_authors[random.Next(s_authors.Length)];
        switch (kind)
        {
            case CommentStepKind.Add:
                return Range(random) is { } range ? Editor.AddComment(range, text, author) : null;
            case CommentStepKind.Reply:
                return comments.Count == 0 ? null : Editor.ReplyToComment(comments[random.Next(comments.Count)].Id, text, author);
            case CommentStepKind.ReplyToReply:
                {
                    var replies = view.Threads.SelectMany(t => t.Replies).ToList();
                    return replies.Count == 0 ? null : Editor.ReplyToComment(replies[random.Next(replies.Count)].Id, text, author);
                }

            case CommentStepKind.Resolve:
            case CommentStepKind.Reopen:
                {
                    var done = kind == CommentStepKind.Resolve;
                    var threads = view.Threads.Where(t => t.Root.Done != done || t.Replies.Any(r => r.Done != done)).ToList();
                    return threads.Count == 0 ? null : Editor.SetCommentResolved(PickAny(threads[random.Next(threads.Count)], random).Id, done);
                }

            case CommentStepKind.EditText:
                {
                    var plain = comments.Where(CommentText.IsPlain).ToList();
                    if (plain.Count == 0)
                    {
                        return null;
                    }

                    var edited = random.Next(3) == 0 ? "Edited " + _counter.ToString(CultureInfo.InvariantCulture) + "\nsecond line" : "Edited " + _counter.ToString(CultureInfo.InvariantCulture);
                    return Editor.SetCommentText(plain[random.Next(plain.Count)].Id, edited);
                }

            case CommentStepKind.DeleteReply:
                {
                    var replies = view.Threads.SelectMany(t => t.Replies).ToList();
                    return replies.Count == 0 ? null : Editor.DeleteComment(replies[random.Next(replies.Count)].Id);
                }

            default:
                {
                    var roots = view.Threads.Select(t => t.Root).ToList();
                    return roots.Count == 0 ? null : Editor.DeleteComment(roots[random.Next(roots.Count)].Id);
                }
        }
    }

    private static Comment PickAny(CommentThread thread, Random random)
    {
        var all = new List<Comment> { thread.Root };
        all.AddRange(thread.Replies);
        return all[random.Next(all.Count)];
    }

    // A random range of the body: a collapsed one (the word at the caret), one inside a paragraph, or one that runs into the next paragraph (refused when that is another list of blocks).
    private TextRange? Range(Random random)
    {
        var paragraphs = new List<Paragraph>(BookmarkOperations.ParagraphsOf(_model.Body.Blocks));
        if (paragraphs.Count == 0)
        {
            return null;
        }

        var texts = paragraphs.Select(p => Length(p)).ToList();
        var withText = Enumerable.Range(0, paragraphs.Count).Where(i => texts[i] > 0).ToList();
        var index = withText.Count > 0 && random.Next(10) < 9 ? withText[random.Next(withText.Count)] : random.Next(paragraphs.Count);
        var first = paragraphs[index];
        var start = random.Next(texts[index] + 1);
        TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);
        switch (random.Next(4))
        {
            case 0:
                return new TextRange(At(first, start), At(first, start));
            case 1 when index + 1 < paragraphs.Count:
                var next = paragraphs[index + 1];
                return new TextRange(At(first, start), At(next, random.Next(texts[index + 1] + 1)));
            default:
                return new TextRange(At(first, start), At(first, start + random.Next(texts[index] - start + 1)));
        }

        int Length(Paragraph paragraph) => ParagraphProjection.Build(paragraph, _layout.ProjectionHost(StoryRef.Body, paragraph)).Text.Length;
    }

    private List<int> Ids() => [.. (_model.Comments?.Comments ?? []).Select(c => c.Id)];

    // What the step did to the comments, from the ids alone: an add made one more with a clean anchor, a delete took one or more away with their markers, the rest changed none.
    private void AssertEffect(CommentStepKind kind, List<int> before, string label)
    {
        var after = Ids();
        switch (kind)
        {
            case CommentStepKind.Add:
            case CommentStepKind.Reply:
            case CommentStepKind.ReplyToReply:
                Assert.True(after.Count == before.Count + 1 && after.Count(id => !before.Contains(id)) == 1, $"{label}: the comment count went from {before.Count} to {after.Count}");
                var view = CommentAnchors.View(_model, (s, p) => _layout.ProjectionHost(s, p));
                var anchor = view.AnchorOf(_model.Comments!.Comments.Single(c => !before.Contains(c.Id)));
                Assert.True(anchor is not null && anchor.Problem == CommentProblem.None, $"{label}: the new comment has no clean anchor ({anchor?.Problem})");
                break;
            case CommentStepKind.DeleteReply:
            case CommentStepKind.DeleteRoot:
                Assert.True(kind == CommentStepKind.DeleteReply ? after.Count == before.Count - 1 : after.Count < before.Count, $"{label}: a delete took {before.Count - after.Count} comments away");
                var removed = before.Where(id => !after.Contains(id)).ToList();
                Assert.True(!BookmarkOperations.CommentMarkerIds(_model).Intersect(removed).Any(), $"{label}: a deleted comment still has markers");
                break;
            default:
                Assert.True(after.SequenceEqual(before), $"{label}: the step changed which comments exist");
                break;
        }
    }

    // Brings a result into the layout the way the session does, compares it with a full layout, and what the anchors read with the state the step leads to.
    private async Task<bool> CheckAsync(CommentStepKind kind, EditResult? result, string label, bool required, string? expected)
    {
        if (result is null || (result.Changes.Count == 0 && result.Style is null && result.Objects is null))
        {
            Assert.False(required, label + ": the step returned no change");
            RefusedPerKind[(int)kind]++;
            return false;
        }

        if (result.Style is not null)
        {
            _layout.Restyle(2);
            Restarts++;
        }
        else
        {
            foreach (var change in result.ChangesInApplyOrder())
            {
                _layout.ApplyEdit(change, 2);
            }
        }

        await _layout.LayOutRestAsync(null, CancellationToken.None);
        LayoutOracle.AssertEqualToFull(_layout, _model, s_options, label);

        var signature = Signature();
        if (expected is not null)
        {
            Assert.True(string.Equals(expected, signature, StringComparison.Ordinal), $"{label}: the anchors and threads are not the ones of the state it returned to{Difference(expected, signature)}");
        }
        else
        {
            Assert.False(string.Equals(_current, signature, StringComparison.Ordinal), $"{label}: the step changed no anchor, thread or comment");
        }

        _current = signature;
        Compared++;
        RanPerKind[(int)kind]++;
        return true;
    }

    /// <summary>Every anchor (story, paragraph place in the story, offsets, problem, comment) and every thread (roots and replies with their author, text and done state) in one text, independent of object identity.</summary>
    public string Signature()
    {
        var view = CommentAnchors.View(_model, (s, p) => _layout.ProjectionHost(s, p));
        var lists = new Dictionary<StoryRef, List<Paragraph>>();
        int Place(StoryRef story, Paragraph paragraph)
        {
            if (!lists.TryGetValue(story, out var list))
            {
                var blocks = StoryResolver.TryBlocks(_model, story);
                lists[story] = list = blocks is null ? [] : [.. BookmarkOperations.ParagraphsOf(blocks)];
            }

            return list.FindIndex(p => ReferenceEquals(p, paragraph));
        }

        string Describe(Comment comment) =>
            $"{comment.Id}|{comment.Author}|{comment.Initials}|{comment.DateText}|{(comment.Done ? 1 : 0)}|{CommentText.PlainText(comment).Replace("\n", "\\n", StringComparison.Ordinal)}|{(comment.ParentParaId is null ? "root" : "reply")}";

        var text = new StringBuilder();
        foreach (var anchor in view.Anchors)
        {
            text.Append("anchor ").Append(anchor.Id).Append(' ').Append(anchor.Story).Append(" [")
                .Append(Place(anchor.Start.Story, anchor.Start.Paragraph)).Append(':').Append(anchor.Start.Offset).Append(" - ")
                .Append(Place(anchor.End.Story, anchor.End.Paragraph)).Append(':').Append(anchor.End.Offset).Append("] ")
                .Append(anchor.Problem).Append(' ').Append(anchor.Comment is null ? "no comment" : Describe(anchor.Comment)).Append('\n');
        }

        foreach (var thread in view.Threads)
        {
            text.Append("thread ").Append(Describe(thread.Root));
            foreach (var reply in thread.Replies)
            {
                text.Append(" <- ").Append(Describe(reply));
            }

            text.Append('\n');
        }

        return text.ToString();
    }

    private static string Difference(string a, string b)
    {
        var x = a.Split('\n');
        var y = b.Split('\n');
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var p = i < x.Length ? x[i] : "<none>";
            var q = i < y.Length ? y[i] : "<none>";
            if (!string.Equals(p, q, StringComparison.Ordinal))
            {
                return $" (line {i}: '{p}' against '{q}')";
            }
        }

        return string.Empty;
    }
}
