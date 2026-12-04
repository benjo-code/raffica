using System.Globalization;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>What is odd about the place of a comment in a file (see <see cref="CommentAnchors"/>); <see cref="None"/> for a comment that lies as it should.</summary>
public enum CommentProblem
{
    None,

    /// <summary>The comment has its reference run (or only one of its two range markers) but no range: it is shown with an empty anchor where the first of them is.</summary>
    NoMarkers,

    /// <summary>Range markers or a reference run whose id no comment has.</summary>
    MarkersWithoutComment,

    /// <summary>The end marker stands before the start marker: Word reads an empty scope at the end marker, and so does the anchor.</summary>
    EndBeforeStart,

    /// <summary>Another comment has the same id; the k-th comment of an id belongs to the k-th set of markers of that id.</summary>
    DuplicateId,

    /// <summary>The comment names a parent that no comment has; Word reads it as a root comment, and so does <see cref="CommentAnchors.Threads"/>.</summary>
    MissingParent,
}

/// <summary>A comment and the comments that reply to it, in the order of the comments part. A reply to a reply belongs to the root, as Word has it.</summary>
public sealed record CommentThread(Comment Root, IReadOnlyList<Comment> Replies);

/// <summary>
/// Where a comment lies: the story and the projection offsets of its range (the offsets of the layout's flat paragraph text, which the caret and the search use), <see cref="Start"/> equal to <see cref="End"/> for a
/// collapsed anchor. There is one anchor for each comment that has a place, and one for each set of markers no comment has.
/// </summary>
public sealed record CommentAnchor(int Id, StoryRef Story, TextPosition Start, TextPosition End, CommentProblem Problem);

/// <summary>
/// The reading side of comments: where each range lies and which comments make a thread. The stories are walked once each, in document order: the body (through tables and content controls), the headers and footers, the
/// footnotes and the endnotes; the comments' own stories are not read. A paragraph that holds no marker is not projected. Nothing here changes the document.
/// <para>
/// The shapes are Word's (<c>Docs/write-word-check.md</c>, "Comments"): the k-th comment of an id belongs to the k-th set of markers of that id in document order; a comment with its reference run and no range markers has an empty
/// anchor at the reference run; an end before its start is an empty anchor at the end marker; a parent that is not there makes a root. A comment that has no marker and no reference run at all has no place, so it has no anchor
/// (<see cref="Threads"/> lists its thread last).
/// </para>
/// </summary>
public static class CommentAnchors
{
    private const int MaxDepth = BookmarkOperations.MaxDepth;

    private static readonly IProjectionHost s_referencesTakeNoRoom = new ReferencesTakeNoRoom();

    /// <summary>The anchors in document order, with the offsets of a host that gives a comment reference no room (as the layout's does) and nothing else.</summary>
    public static IReadOnlyList<CommentAnchor> Read(WordDocument document) => Read(document, static (_, _) => s_referencesTakeNoRoom);

    /// <summary>The anchors in document order, with the offsets of the projection hosts of the editor, so they are those the layout and the caret use.</summary>
    public static IReadOnlyList<CommentAnchor> Read(WordDocument document, Func<StoryRef, Paragraph, IProjectionHost> hosts)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(hosts);
        return [.. Analyze(document, hosts).Where(e => e.Anchor is not null).Select(e => e.Anchor!)];
    }

    /// <summary>
    /// The threads of the document, in document order of the root's anchor; the threads whose root has no place come last, in the order of the part. Every comment is in exactly one thread, as the root or as a reply.
    /// </summary>
    public static IReadOnlyList<CommentThread> Threads(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Comments is not { Comments.Count: > 0 } collection)
        {
            return [];
        }

        var comments = collection.Comments;
        var sequence = new Dictionary<Comment, int>(ReferenceEqualityComparer.Instance);
        foreach (var entry in Analyze(document, static (_, _) => s_referencesTakeNoRoom))
        {
            if (entry.Comment is { } comment)
            {
                sequence[comment] = entry.Sequence;
            }
        }

        var byParaId = ByParaId(comments);
        var roots = new List<Comment>();
        var replies = new Dictionary<Comment, List<Comment>>(ReferenceEqualityComparer.Instance);
        foreach (var comment in comments)
        {
            var root = RootOf(comment, byParaId);
            if (ReferenceEquals(root, comment))
            {
                roots.Add(comment);
            }
            else
            {
                if (!replies.TryGetValue(root, out var list))
                {
                    replies[root] = list = [];
                }

                list.Add(comment);
            }
        }

        // A stable order: the sequence of the root's anchor, then the order of the part.
        return [.. roots.Select((root, index) => (root, index)).OrderBy(r => sequence.GetValueOrDefault(r.root, int.MaxValue)).ThenBy(r => r.index).Select(r => new CommentThread(r.root, replies.TryGetValue(r.root, out var list) ? list : []))];
    }

    // The comment's thread root: its parent's parent and so on. A parent that is not there, or a chain that comes back to itself or runs deeper than any real thread, makes the comment its own root (it is never lost).
    private static Comment RootOf(Comment comment, Dictionary<string, Comment> byParaId)
    {
        var current = comment;
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            if (current.ParentParaId is not { } parentId || !byParaId.TryGetValue(parentId, out var parent))
            {
                return current;
            }

            if (ReferenceEquals(parent, comment) || ReferenceEquals(parent, current))
            {
                return comment;
            }

            current = parent;
        }

        return comment;
    }

    private static Dictionary<string, Comment> ByParaId(IList<Comment> comments)
    {
        var byParaId = new Dictionary<string, Comment>(comments.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var comment in comments)
        {
            if (comment.ParaId is { } id)
            {
                byParaId.TryAdd(id, comment);
            }
        }

        return byParaId;
    }

    private enum SiteKind
    {
        Start,
        End,
        Reference,
    }

    private readonly record struct Site(SiteKind Kind, int Id, StoryRef Story, Paragraph Paragraph, int Offset, int Sequence)
    {
        public TextPosition Position => new(Story, Paragraph, Offset);
    }

    private sealed class SiteGroup
    {
        public List<Site> Starts { get; } = [];

        public List<Site> Ends { get; } = [];

        public List<Site> References { get; } = [];

        public int Longest => Math.Max(Starts.Count, Math.Max(Ends.Count, References.Count));

        public static Site? At(List<Site> sites, int index) => index < sites.Count ? sites[index] : null;
    }

    /// <summary>A comment (null for markers no comment has) with its anchor (null when it has no place), and where in the document the anchor is.</summary>
    private sealed record Entry(Comment? Comment, CommentAnchor? Anchor, int Sequence);

    private static List<Entry> Analyze(WordDocument document, Func<StoryRef, Paragraph, IProjectionHost> hosts)
    {
        var groups = new Dictionary<int, SiteGroup>();
        foreach (var site in Scan(document, hosts))
        {
            if (!groups.TryGetValue(site.Id, out var group))
            {
                groups[site.Id] = group = new SiteGroup();
            }

            (site.Kind switch { SiteKind.Start => group.Starts, SiteKind.End => group.Ends, _ => group.References }).Add(site);
        }

        var comments = document.Comments?.Comments ?? [];
        var counts = new Dictionary<int, int>();
        foreach (var comment in comments)
        {
            counts[comment.Id] = counts.GetValueOrDefault(comment.Id) + 1;
        }

        var byParaId = ByParaId(comments);
        var entries = new List<Entry>(comments.Count);
        var seen = new Dictionary<int, int>();
        foreach (var comment in comments)
        {
            var index = seen.GetValueOrDefault(comment.Id);
            seen[comment.Id] = index + 1;
            groups.TryGetValue(comment.Id, out var group);
            var anchor = Place(comment.Id, SiteGroup.At(group?.Starts ?? [], index), SiteGroup.At(group?.Ends ?? [], index), SiteGroup.At(group?.References ?? [], index), out var sequence);
            var problem = anchor?.Problem ?? CommentProblem.None;
            if (problem == CommentProblem.None && counts[comment.Id] > 1)
            {
                problem = CommentProblem.DuplicateId;
            }

            if (problem == CommentProblem.None && comment.ParentParaId is { } parent && !byParaId.ContainsKey(parent))
            {
                problem = CommentProblem.MissingParent;
            }

            entries.Add(new Entry(comment, anchor is null ? null : anchor with { Problem = problem }, sequence));
        }

        // The markers no comment accounts for: more sets of an id than comments of it.
        foreach (var (id, group) in groups)
        {
            for (var index = counts.GetValueOrDefault(id); index < group.Longest; index++)
            {
                if (Place(id, SiteGroup.At(group.Starts, index), SiteGroup.At(group.Ends, index), SiteGroup.At(group.References, index), out var sequence) is { } anchor)
                {
                    entries.Add(new Entry(null, anchor with { Problem = CommentProblem.MarkersWithoutComment }, sequence));
                }
            }
        }

        // Sequences are unique among the entries that have an anchor, so the order is the document's.
        entries.Sort(static (a, b) => a.Sequence.CompareTo(b.Sequence));
        return entries;
    }

    // The anchor of one set of markers: its range, or an empty anchor at the first marker that is there. Null when the set holds nothing. The problem of the result is the shape's.
    private static CommentAnchor? Place(int id, Site? start, Site? end, Site? reference, out int sequence)
    {
        sequence = int.MaxValue;
        if (start is { } s && end is { } e)
        {
            if (s.Story != e.Story)
            {
                sequence = s.Sequence;
                return new CommentAnchor(id, s.Story, s.Position, s.Position, CommentProblem.NoMarkers);
            }

            if (e.Sequence < s.Sequence)
            {
                sequence = e.Sequence;
                return new CommentAnchor(id, e.Story, e.Position, e.Position, CommentProblem.EndBeforeStart);
            }

            sequence = s.Sequence;
            return new CommentAnchor(id, s.Story, s.Position, e.Position, CommentProblem.None);
        }

        if ((start ?? end ?? reference) is not { } only)
        {
            return null;
        }

        sequence = only.Sequence;
        return new CommentAnchor(id, only.Story, only.Position, only.Position, CommentProblem.NoMarkers);
    }

    // Every range marker and reference run of the document in document order, each with its projection offset. One walk over the stories, one projection of each paragraph that has a site.
    private static List<Site> Scan(WordDocument document, Func<StoryRef, Paragraph, IProjectionHost> hosts)
    {
        var sites = new List<Site>();
        var sequence = 0;
        foreach (var (story, blocks) in Stories(document))
        {
            foreach (var paragraph in BookmarkOperations.ParagraphsOf(blocks))
            {
                if (!HoldsSites(paragraph.Inlines, 0))
                {
                    continue;
                }

                foreach (var site in BookmarkOperations.SitesOf(paragraph, hosts(story, paragraph), static i => i is CommentRangeStart or CommentRangeEnd, static c => c is CommentReference))
                {
                    sites.Add(site.Inline switch
                    {
                        CommentRangeStart start => new Site(SiteKind.Start, start.Id, story, paragraph, site.Offset, sequence++),
                        CommentRangeEnd end => new Site(SiteKind.End, end.Id, story, paragraph, site.Offset, sequence++),
                        _ => new Site(SiteKind.Reference, ((CommentReference)site.Content!).Id, story, paragraph, site.Offset, sequence++),
                    });
                }
            }
        }

        return sites;
    }

    // The stories that can hold a range: the body, the headers and footers, the footnotes and the endnotes (the story keys are those of the editor: the relationship id, the note id, "endnote:" and the id).
    private static IEnumerable<(StoryRef Story, IList<Block> Blocks)> Stories(WordDocument document)
    {
        yield return (StoryRef.Body, document.Body.Blocks);
        foreach (var (key, part) in document.HeadersFooters)
        {
            yield return (new StoryRef(StoryKind.HeaderFooter, key), part.Content.Blocks);
        }

        foreach (var (prefix, notes) in new[] { (string.Empty, document.Footnotes), ("endnote:", document.Endnotes) })
        {
            foreach (var note in notes?.Notes ?? [])
            {
                if (note.Kind == NoteKind.Normal)
                {
                    yield return (new StoryRef(StoryKind.Note, prefix + note.Id.ToString(CultureInfo.InvariantCulture)), note.Content.Blocks);
                }
            }
        }
    }

    // A cheap look at the inlines before a paragraph is projected: a marker, or a run with a reference.
    private static bool HoldsSites(IList<Inline> inlines, int depth)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case CommentRangeStart or CommentRangeEnd:
                    return true;
                case Run run:
                    foreach (var content in run.Content)
                    {
                        if (content is CommentReference)
                        {
                            return true;
                        }
                    }

                    break;
                default:
                    if (depth < MaxDepth && ParagraphMap.ChildrenOf(inline) is { } children && HoldsSites(children, depth + 1))
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }

    // A comment reference shows nothing in the layout, so it takes no offset (the layout's host says the same).
    private sealed class ReferencesTakeNoRoom : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }
}
