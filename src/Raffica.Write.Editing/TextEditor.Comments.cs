using Raffica.Write.Model;

namespace Raffica.Write.Editing;

public sealed partial class TextEditor
{
    private const int MaxControlDepth = 64;

    /// <summary>Why the last comment operation returned null (<see cref="CommentRefusal.None"/> after one that was done, and after one that found nothing to change).</summary>
    public CommentRefusal LastCommentRefusal { get; private set; }

    /// <summary>
    /// The reason a comment cannot be put on <paramref name="selection"/>, or <see cref="CommentRefusal.None"/>: the selection must lie in the body, in one list of blocks (the body, one table cell, one content control), must not start or end
    /// inside a field or lie in a field that spans paragraphs, and must not run from outside an inline content control into it; a collapsed selection means the word at the caret as Word takes it (<see cref="CommentRules.WordAt"/>), and no word is
    /// <see cref="CommentRefusal.NoRange"/>. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public CommentRefusal RefusalForComment(TextRange selection, bool prefixDocument = false) => PlanComment(selection, prefixDocument, out _);

    /// <summary>
    /// Puts a comment on the selection (the word at the caret for a collapsed one) as one history step: the range markers around it, the reference run behind the end marker and the comment in the comments part (made when the document has
    /// none, with the styles Word's comments use). The id is one above every id the document holds, the date the local wall-clock time to the minute with a <c>Z</c>, as Word writes it. Returns null and changes nothing (the reason is in
    /// <see cref="LastCommentRefusal"/>) when the range is refused (<see cref="RefusalForComment"/>) or the text is empty. The selection stays.
    /// </summary>
    public EditResult? AddComment(TextRange selection, string text, CommentAuthor author, bool prefixDocument = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(author);
        var refusal = PlanComment(selection, prefixDocument, out var planned);
        if (refusal == CommentRefusal.None && CommentRules.IsEmptyText(text))
        {
            refusal = CommentRefusal.EmptyText;
        }

        int? next = null;
        if (refusal == CommentRefusal.None && (next = NextCommentId()) is null)
        {
            refusal = CommentRefusal.NoRange;
        }

        if (refusal != CommentRefusal.None)
        {
            return RefuseComment(refusal);
        }

        var span = planned!;
        var id = next!.Value;
        var revision = History.BeginOperation();
        var old = CloneBlocks(span);
        var (styles, ids) = CommentOperations.EnsureStyles(_document);
        var made = _document.Comments is null;
        var collection = CommentParts.Ensure(_document);
        var comment = CommentOperations.Create(id, author, CommentOperations.DateOf(_time), text, ids);
        PlaceCommentMarkers(span, id, ids);
        var index = collection.Comments.Count;
        collection.Add(comment);

        _document.Edits.Raise();
        var count = span.LastIndex - span.FirstIndex + 1;
        var objects = new ObjectChange([], [], [], []) { CommentsAdded = [new CommentSnapshot(comment, index)], CommentsPartMade = made };
        var result = new EditResult(
            new TextPosition(span.Story, span.Last, span.LastOffset),
            [new BlockChange(span.Story, span.Container, span.FirstIndex, count, count, old)],
            Style: styles,
            KeepSelection: true,
            Objects: objects);
        result.Attribute(_document);
        History.Record(result, new EditHistory.Point(span.FirstIndex, span.FirstOffset), revision, null);
        LastCommentRefusal = CommentRefusal.None;
        return result;
    }

    /// <summary>
    /// Replies to a comment: a comment of its own with its own markers at the anchor of the thread (right behind the last start marker of the thread, and its end marker and reference run behind the last reference run of it, as Word writes
    /// them), the thread's root as its parent whatever comment <paramref name="parentId"/> names (Word attaches a reply to a reply to the root) and the thread's done state. The root is given a key and an extended entry when it has none (a root that
    /// has replies carries one); everything is one history step. Null, with the reason, for an unknown comment, an empty text, a comment with no place or one outside the body, and a place in a field that spans paragraphs.
    /// </summary>
    public EditResult? ReplyToComment(int parentId, string text, CommentAuthor author, bool prefixDocument = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(author);
        if (prefixDocument)
        {
            return RefuseComment(CommentRefusal.PrefixDocument);
        }

        if (_document.CommentsUnreadable)
        {
            return RefuseComment(CommentRefusal.CommentsPartUnreadable);
        }

        if (_document.Comments?.Find(parentId) is not { } parent)
        {
            return RefuseComment(CommentRefusal.UnknownComment);
        }

        if (CommentRules.IsEmptyText(text))
        {
            return RefuseComment(CommentRefusal.EmptyText);
        }

        var thread = ThreadOf(parent);
        var root = thread.Root;
        var members = new List<Comment> { root };
        members.AddRange(thread.Replies);
        var sites = CommentOperations.Sites.Read(_document, IdsOf(members));
        CommentOperations.Site? lastStart = null;
        CommentOperations.Site? lastReference = null;
        CommentOperations.Site? lastEnd = null;
        foreach (var member in members)
        {
            var (start, end, reference) = sites.Of(member);
            lastStart = Later(lastStart, start);
            lastEnd = Later(lastEnd, end);
            lastReference = Later(lastReference, reference);
        }

        var closing = lastReference ?? lastEnd;
        if (lastStart is null && closing is null)
        {
            return RefuseComment(CommentRefusal.UnknownComment);
        }

        foreach (var site in new[] { lastStart, closing })
        {
            if (site is not null && CommentRules.ForStory(site.Story) is { } refusal)
            {
                return RefuseComment(refusal);
            }
        }

        if (NextCommentId() is not { } id)
        {
            return RefuseComment(CommentRefusal.NoRange);
        }

        var groups = GroupParagraphs(new[] { lastStart, closing }.Where(s => s is not null).Select(s => (s!.Story, s.Paragraph)));
        if (groups.Any(InMultiParagraphField))
        {
            return RefuseComment(CommentRefusal.CrossesField);
        }

        var revision = History.BeginOperation();
        var caret = CaretOfComment(root, sites);
        var (styles, ids) = groups.Count <= 1 ? CommentOperations.EnsureStyles(_document) : (null, CommentOperations.FindStyles(_document));
        var collection = _document.Comments!;
        var removed = new List<CommentSnapshot>();
        var added = new List<CommentSnapshot>();
        var start2 = new CommentRangeStart(id);
        var end2 = new CommentRangeEnd(id);
        var reference2 = CommentOperations.ReferenceRun(id, ids);
        if (lastStart is not null)
        {
            InsertAfter(lastStart, start2);
            if (closing is not null)
            {
                InsertAfter(closing, end2, reference2);
            }
            else
            {
                InsertAfter(new CommentOperations.Site(lastStart.Story, lastStart.Paragraph, start2, 0), end2, reference2);
            }
        }
        else
        {
            InsertAfter(closing!, start2, end2, reference2);
        }

        var rootNow = root;
        if (root.ParaId is null || root.DoneText is null)
        {
            var rootIndex = IndexOfComment(collection, root);
            var copy = CommentOperations.Copy(root);
            copy.DoneText ??= "0";
            collection.Comments[rootIndex] = copy;
            if (copy.ParaId is null)
            {
                collection.EnsureParaId(copy);
            }

            removed.Add(new CommentSnapshot(root, rootIndex));
            added.Add(new CommentSnapshot(copy, rootIndex));
            rootNow = copy;
        }

        var reply = CommentOperations.Create(id, author, CommentOperations.DateOf(_time), text, ids);
        reply.ParentParaId = rootNow.ParaId;
        reply.DoneText = rootNow.Done ? "1" : "0";
        var at = members.Max(member => IndexOfComment(collection, ReferenceEquals(member, root) ? rootNow : member)) + 1;
        collection.Comments.Insert(at, reply);
        collection.EnsureParaId(reply);
        added.Add(new CommentSnapshot(reply, at));

        return CommitComments(groups, new ObjectChange([], [], [], []) { CommentsAdded = added, CommentsRemoved = removed }, styles, caret, revision);
    }

    /// <summary>
    /// Resolves or reopens the thread of a comment (a reply names its thread's root: Word resolves the whole thread, never a reply alone) as one history step: <c>done</c> is written as <c>1</c> or <c>0</c> on the root and on every reply that differs
    /// (a value is never removed), and a comment that has none gets its key and entry. Null for a thread that already is in that state (nothing changes, no step) and, with the reason, for an unknown comment.
    /// </summary>
    public EditResult? SetCommentResolved(int rootId, bool done, bool prefixDocument = false)
    {
        if (prefixDocument)
        {
            return RefuseComment(CommentRefusal.PrefixDocument);
        }

        if (_document.CommentsUnreadable)
        {
            return RefuseComment(CommentRefusal.CommentsPartUnreadable);
        }

        if (_document.Comments?.Find(rootId) is not { } comment)
        {
            return RefuseComment(CommentRefusal.UnknownComment);
        }

        var thread = ThreadOf(comment);
        var changed = new List<Comment>();
        if (thread.Root.Done != done)
        {
            changed.Add(thread.Root);
        }

        changed.AddRange(thread.Replies.Where(reply => reply.Done != done));
        LastCommentRefusal = CommentRefusal.None;
        if (changed.Count == 0)
        {
            return null;
        }

        var revision = History.BeginOperation();
        var caret = CaretOfComment(thread.Root);
        var collection = _document.Comments;
        var (removed, added) = Replace(collection, changed, copy =>
        {
            copy.DoneText = done ? "1" : "0";
            if (copy.ParaId is null)
            {
                collection.EnsureParaId(copy);
            }
        });
        return CommitComments([], new ObjectChange([], [], [], []) { CommentsAdded = added, CommentsRemoved = removed }, null, caret, revision);
    }

    /// <summary>
    /// Gives a comment a new text as one history step: its paragraphs are replaced by plain ones, one for each line, in the style of the old first paragraph, with the run properties of the first text run it had, the comment's own mark in the first
    /// and the key (<c>w14:paraId</c>) of the old last paragraph on the last, so the thread and the extended entry keep their link. Author and date stay. Null, with the reason, for an unknown comment, an empty text and a comment that holds more
    /// than text (<see cref="CommentText.IsPlain"/>); null without a reason when the text is the same.
    /// </summary>
    public EditResult? SetCommentText(int id, string text, bool prefixDocument = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (prefixDocument)
        {
            return RefuseComment(CommentRefusal.PrefixDocument);
        }

        if (_document.CommentsUnreadable)
        {
            return RefuseComment(CommentRefusal.CommentsPartUnreadable);
        }

        if (_document.Comments?.Find(id) is not { } comment)
        {
            return RefuseComment(CommentRefusal.UnknownComment);
        }

        if (CommentRules.IsEmptyText(text))
        {
            return RefuseComment(CommentRefusal.EmptyText);
        }

        if (!CommentText.IsPlain(comment))
        {
            return RefuseComment(CommentRefusal.NotPlain);
        }

        LastCommentRefusal = CommentRefusal.None;
        if (string.Join('\n', TextBoundaries.Lines(text)) == CommentText.PlainText(comment))
        {
            return null;
        }

        var revision = History.BeginOperation();
        var caret = CaretOfComment(comment);
        var collection = _document.Comments;
        var first = comment.Content.Blocks.OfType<Paragraph>().FirstOrDefault();
        var annotation = first?.Inlines.OfType<Run>().FirstOrDefault(r => r.Content.Count > 0 && r.Content[0] is UnknownRunContent { Content.Element.Name.LocalName: "annotationRef" })?.Clone();
        var textRun = comment.Content.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).FirstOrDefault(r => r.Content.OfType<TextContent>().Any());
        var key = comment.ParaId;
        var (removed, added) = Replace(collection, [comment], copy =>
        {
            copy.Content.Blocks.Clear();
            foreach (var paragraph in CommentOperations.Paragraphs(text, CommentOperations.FindStyles(_document), first?.Properties, annotation, textRun?.Properties))
            {
                copy.Content.Blocks.Add(paragraph);
            }

            if (key is not null)
            {
                CommentOperations.SetParaId(copy, key);
            }
        });
        return CommitComments([], new ObjectChange([], [], [], []) { CommentsAdded = added, CommentsRemoved = removed }, null, caret, revision);
    }

    /// <summary>
    /// Deletes a comment as one history step: the comment, its range markers and its reference run (a comment never stays without its reference run: Word refuses a file with one); the root of a thread takes its replies with it, as Word's
    /// <c>DeleteRecursively</c> does, and a reply goes alone. The text stays. When the last comment goes the comments part stays, empty: Word writes none then, but opens a file with an empty part without repair and finds no comment in it (<c>Docs/write-word-check.md</c>, row "Deleting the last comment, saved with an empty part"). Null, with the reason, for an unknown comment.
    /// </summary>
    public EditResult? DeleteComment(int id, bool prefixDocument = false)
    {
        if (prefixDocument)
        {
            return RefuseComment(CommentRefusal.PrefixDocument);
        }

        if (_document.CommentsUnreadable)
        {
            return RefuseComment(CommentRefusal.CommentsPartUnreadable);
        }

        if (_document.Comments?.Find(id) is not { } comment)
        {
            return RefuseComment(CommentRefusal.UnknownComment);
        }

        var thread = ThreadOf(comment);
        var members = ReferenceEquals(thread.Root, comment) ? [comment, .. thread.Replies] : new List<Comment> { comment };
        var sites = CommentOperations.Sites.Read(_document, IdsOf(members));
        var touched = new List<(StoryRef Story, Paragraph Paragraph)>();
        var found = new List<(Comment Member, CommentOperations.Site? Start, CommentOperations.Site? End, CommentOperations.Site? Reference)>();
        foreach (var member in members)
        {
            var (start, end, reference) = sites.Of(member);
            found.Add((member, start, end, reference));
            foreach (var site in new[] { start, end, reference })
            {
                if (site is not null)
                {
                    touched.Add((site.Story, site.Paragraph));
                }
            }
        }

        var groups = GroupParagraphs(touched);
        if (groups.Any(InMultiParagraphField))
        {
            return RefuseComment(CommentRefusal.CrossesField);
        }

        var revision = History.BeginOperation();
        var caret = CaretOfComment(comment, sites);
        var collection = _document.Comments;
        foreach (var (_, start, end, reference) in found)
        {
            foreach (var marker in new[] { start, end })
            {
                if (marker is not null)
                {
                    BookmarkOperations.Remove(marker.Paragraph.Inlines, marker.Inline);
                }
            }

            if (reference is { Reference: { } content })
            {
                var run = (Run)reference.Inline;
                run.Content.Remove(content);
                if (run.Content.Count == 0)
                {
                    BookmarkOperations.Remove(reference.Paragraph.Inlines, run);
                }
            }

        }

        var removed = members.Select(member => new CommentSnapshot(member, IndexOfComment(collection, member))).OrderBy(s => s.Index).ToList();
        foreach (var snapshot in removed)
        {
            collection.Remove(snapshot.Comment);
        }

        return CommitComments(groups, new ObjectChange([], [], [], []) { CommentsRemoved = removed }, null, caret, revision);
    }

    /// <summary>How many times an operation walked the whole document for the id of a new comment (tests: one walk for each new comment, whatever else the operation reads).</summary>
    internal int CommentIdWalks { get; private set; }

    private int? NextCommentId()
    {
        CommentIdWalks++;
        return CommentOperations.NextId(_document);
    }

    private EditResult? RefuseComment(CommentRefusal refusal)
    {
        LastCommentRefusal = refusal;
        return null;
    }

    // The one definition of "the thread of a comment" (by object, since two comments can share a number): null when the comment is in no thread.
    private static CommentThread? FindThread(CommentView view, Comment comment) =>
        view.Threads.FirstOrDefault(thread => ReferenceEquals(thread.Root, comment) || thread.Replies.Any(reply => ReferenceEquals(reply, comment)));

    // The thread of a comment for a command, from the comments part alone (the anchors of every comment are not needed to act on one thread).
    private CommentThread ThreadOf(Comment comment) =>
        CommentAnchors.ThreadOf(_document, comment) ?? throw new InvalidOperationException("The comment is in no thread.");

    private static HashSet<int> IdsOf(IEnumerable<Comment> comments)
    {
        var ids = new HashSet<int>();
        foreach (var comment in comments)
        {
            ids.Add(comment.Id);
        }

        return ids;
    }

    private static CommentOperations.Site? Later(CommentOperations.Site? current, CommentOperations.Site? other) =>
        other is not null && (current is null || other.Sequence > current.Sequence) ? other : current;

    private static int IndexOfComment(CommentCollection collection, Comment comment)
    {
        for (var i = 0; i < collection.Comments.Count; i++)
        {
            if (ReferenceEquals(collection.Comments[i], comment))
            {
                return i;
            }
        }

        throw new InvalidOperationException("The comment is not in the comments part.");
    }

    // Puts a changed copy of each comment in its place (the old object stays untouched, a step may hold it): what the callback does to the copy is the change.
    private static (List<CommentSnapshot> Removed, List<CommentSnapshot> Added) Replace(CommentCollection? collection, IEnumerable<Comment> comments, Action<Comment> change)
    {
        var removed = new List<CommentSnapshot>();
        var added = new List<CommentSnapshot>();
        foreach (var comment in comments)
        {
            var index = IndexOfComment(collection!, comment);
            var copy = CommentOperations.Copy(comment);
            collection!.Comments[index] = copy;
            change(copy);
            removed.Add(new CommentSnapshot(comment, index));
            added.Add(new CommentSnapshot(copy, index));
        }

        removed.Sort((a, b) => a.Index.CompareTo(b.Index));
        added.Sort((a, b) => a.Index.CompareTo(b.Index));
        return (removed, added);
    }

    private static void InsertAfter(CommentOperations.Site site, params Inline[] inlines)
    {
        var at = BookmarkOperations.Find(site.Paragraph.Inlines, site.Inline) ?? throw new InvalidOperationException("The marker is not in its paragraph.");
        for (var i = 0; i < inlines.Length; i++)
        {
            at.Owner.Insert(at.Index + 1 + i, inlines[i]);
        }
    }

    // Where the caret of a result that changes a comment stands: the start of the comment's anchor, else the start of the body.
    private TextPosition CaretOfComment(Comment comment, CommentOperations.Sites? sites = null)
    {
        sites ??= CommentOperations.Sites.Read(_document, IdsOf([comment]));
        if (CommentAnchors.StartOf(_document, _hosts, comment, sites) is { } anchor && StoryResolver.TryStory(_document, anchor.Story) is not null)
        {
            return anchor.Start;
        }

        var first = FirstParagraph(_document.Body.Blocks) ?? throw new InvalidOperationException("The body holds no paragraph.");
        return new TextPosition(StoryRef.Body, first, 0);
    }

    // The blocks the changed paragraphs lie in, one group for each list of blocks (a cell, a control, the story): the range from the first to the last of them, cloned before anything changes.
    private sealed record CommentGroup(StoryRef Story, IList<Block> Container, int First, int Last, Block[] Old)
    {
        public int Count => Last - First + 1;
    }

    private List<CommentGroup> GroupParagraphs(IEnumerable<(StoryRef Story, Paragraph Paragraph)> paragraphs)
    {
        var ranges = new List<(StoryRef Story, IList<Block> Container, int First, int Last)>();
        foreach (var (story, paragraph) in paragraphs)
        {
            var (_, container, index) = Locate(new TextPosition(story, paragraph, 0));
            var at = ranges.FindIndex(r => ReferenceEquals(r.Container, container));
            if (at < 0)
            {
                ranges.Add((story, container, index, index));
            }
            else
            {
                ranges[at] = ranges[at] with { First = Math.Min(ranges[at].First, index), Last = Math.Max(ranges[at].Last, index) };
            }
        }

        return [.. ranges.Select(r => new CommentGroup(r.Story, r.Container, r.First, r.Last, [.. Enumerable.Range(r.First, r.Last - r.First + 1).Select(i => r.Container[i].Clone())]))];
    }

    private bool InMultiParagraphField(CommentGroup group) => IsInFieldAt(StoryOf(group.Story).Blocks, group.Container, group.First, group.Last);

    // The one commit of the operations that touch paragraphs only through markers and the comments part: raise, result, attribution and history (no block change: the style-only step, one: the ordinary one, several: a batch).
    private EditResult CommitComments(List<CommentGroup> groups, ObjectChange objects, StyleChange? style, TextPosition caret, int revision)
    {
        _document.Edits.Raise();
        var changes = groups.Select(g => new BlockChange(g.Story, g.Container, g.First, g.Count, g.Count, g.Old)).ToList();
        var result = new EditResult(caret, changes, Style: style, KeepSelection: true, Objects: objects, Batch: changes.Count > 1);
        result.Attribute(_document);
        if (changes.Count > 1)
        {
            History.RecordBatch(result, new EditHistory.Point(groups[0].First, 0), revision);
        }
        else if (changes.Count == 1)
        {
            var place = new EditHistory.Point(groups[0].First, 0);
            History.Record(result, place, revision, null, after: groups[0].Container.IndexOf(caret.Paragraph) >= 0 ? null : place);
        }
        else
        {
            var index = FindIn(StoryOf(caret.Story).Blocks, caret.Paragraph)?.Index ?? 0;
            History.Record(result, new EditHistory.Point(index, Math.Max(0, caret.Offset)), revision, null);
        }

        LastCommentRefusal = CommentRefusal.None;
        return result;
    }

    // The range a comment goes on, or the reason it cannot. A collapsed selection is the word at the caret.
    private CommentRefusal PlanComment(TextRange selection, bool prefixDocument, out Span? planned)
    {
        planned = null;
        if (prefixDocument)
        {
            return CommentRefusal.PrefixDocument;
        }

        if (_document.CommentsUnreadable)
        {
            return CommentRefusal.CommentsPartUnreadable;
        }

        if ((CommentRules.ForStory(selection.Start.Story) ?? CommentRules.ForStory(selection.End.Story)) is { } storyRefusal)
        {
            return storyRefusal;
        }

        if (Resolve(selection) is not { } span)
        {
            return CommentRefusal.CrossesControlEdge;
        }

        if (span.IsCollapsed)
        {
            var map = Map(span.Story, span.First);
            var offset = EditRules.Snap(map, span.FirstOffset);
            if (CommentRules.WordAt(map.Projection.Text, offset) is { } word)
            {
                span = span with { FirstOffset = word.Start, LastOffset = word.End };
            }
            else
            {
                Span? above = null;
                for (var i = span.FirstIndex - 1; i >= 0 && above is null; i--)
                {
                    if (span.Container[i] is Paragraph previous && CommentRules.LastWord(Map(span.Story, previous).Projection.Text) is { } last)
                    {
                        above = new Span(span.Story, span.Container, i, previous, last.Start, i, previous, last.End);
                    }
                }

                if (above is null)
                {
                    return CommentRefusal.NoRange;
                }

                span = above;
            }
        }

        if (IsInFieldAt(StoryOf(span.Story).Blocks, span.Container, span.FirstIndex, span.LastIndex)
            || SplitsUnit(span.Story, span.First, span.FirstOffset) || SplitsUnit(span.Story, span.Last, span.LastOffset))
        {
            return CommentRefusal.CrossesField;
        }

        if (!SameControls(ControlsOfCharacter(span.Story, span.First, span.FirstOffset, atStart: true), ControlsOfCharacter(span.Story, span.Last, span.LastOffset, atStart: false)))
        {
            return CommentRefusal.CrossesControlEdge;
        }

        planned = span;
        return CommentRefusal.None;
    }

    // True when the offset lies inside an atomic unit (a field result, ...): a marker there would cut it.
    private bool SplitsUnit(StoryRef story, Paragraph paragraph, int offset)
    {
        var map = Map(story, paragraph);
        var clamped = Math.Clamp(offset, 0, map.Projection.Text.Length);
        return EditRules.Snap(map, clamped) != clamped;
    }

    // The inline content controls around the first character of a range (atStart) or its last one: a range is inside a control when its characters are.
    private List<ContentControlInline> ControlsOfCharacter(StoryRef story, Paragraph paragraph, int offset, bool atStart)
    {
        var map = Map(story, paragraph);
        var length = map.Projection.Text.Length;
        var index = atStart ? offset : offset - 1;
        var controls = new List<ContentControlInline>();
        if (index < 0 || index >= length)
        {
            return controls;
        }

        var piece = map.Projection.Pieces.FirstOrDefault(p => p.Length > 0 && p.Start <= index && index < p.End);
        if (piece?.Run is { } run)
        {
            CollectControls(paragraph.Inlines, run, controls, 0);
        }

        return controls;
    }

    private static bool CollectControls(IEnumerable<Inline> inlines, Run target, List<ContentControlInline> controls, int depth)
    {
        if (depth > MaxControlDepth)
        {
            return false;
        }

        foreach (var inline in inlines)
        {
            if (ReferenceEquals(inline, target))
            {
                return true;
            }

            if (ParagraphMap.ChildrenOf(inline) is not { } children)
            {
                continue;
            }

            var control = inline as ContentControlInline;
            if (control is not null)
            {
                controls.Add(control);
            }

            if (CollectControls(children, target, controls, depth + 1))
            {
                return true;
            }

            if (control is not null)
            {
                controls.RemoveAt(controls.Count - 1);
            }
        }

        return false;
    }

    private static bool SameControls(List<ContentControlInline> a, List<ContentControlInline> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (!ReferenceEquals(a[i], b[i]))
            {
                return false;
            }
        }

        return true;
    }

    // The markers of a new comment: the start, then the end from a fresh map (zero-width, so no offset changes), then the reference run right behind the end marker.
    private void PlaceCommentMarkers(Span span, int id, CommentOperations.StyleIds ids)
    {
        var startMap = Map(span.Story, span.First);
        PlaceRun(span.First, startMap, EditRules.Snap(startMap, Math.Max(0, span.FirstOffset)), new CommentRangeStart(id));
        var endMap = Map(span.Story, span.Last);
        var end = new CommentRangeEnd(id);
        PlaceRun(span.Last, endMap, EditRules.Snap(endMap, Math.Max(0, span.LastOffset)), end);
        var at = BookmarkOperations.Find(span.Last.Inlines, end) ?? throw new InvalidOperationException("The end marker was not placed.");
        at.Owner.Insert(at.Index + 1, CommentOperations.ReferenceRun(id, ids));
    }
}
