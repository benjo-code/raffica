using Raffica.Write.Model;

namespace Raffica.Write.Editing;

public sealed partial class TextEditor
{
    private (WordDocument Model, long Moves, CommentView View)? _commentView;

    /// <summary>How many times <see cref="ReadComments"/> walked the document instead of answering from memory (tests: a frame, a pointer move and a caret move must add none).</summary>
    public int CommentWalks { get; private set; }

    /// <summary>How many times <see cref="CommentAt"/> looked a position up (tests: the marks and the page view must not ask per key or frame).</summary>
    public int CommentLookups { get; private set; }

    /// <summary>
    /// The anchors and the threads of the document with this editor's projection hosts (the offsets are the caret's and the layout's), remembered for the model and its edit moves: the same question asks nothing again, and an edit,
    /// an undo or a redo (which raise <see cref="DocumentEdits.Moves"/>) asks anew. Reads only; the comments pane and the commands use it.
    /// </summary>
    public CommentView ReadComments()
    {
        var moves = _document.Edits.Moves;
        if (_commentView is { } known && ReferenceEquals(known.Model, _document) && known.Moves == moves)
        {
            return known.View;
        }

        CommentWalks++;
        var view = CommentAnchors.View(_document, _hosts);
        _commentView = (_document, moves, view);
        return view;
    }

    /// <summary>The range of a comment as the caret sees it, or null when the comment has no place (<see cref="CommentView.AnchorOf"/>).</summary>
    public TextRange? RangeOfComment(Comment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return ReadComments().AnchorOf(comment) is { } anchor && StoryResolver.TryStory(_document, anchor.Story) is not null ? new TextRange(anchor.Start, anchor.End) : null;
    }

    /// <summary>
    /// The comment whose range holds <paramref name="position"/> (both edges count), the innermost one (the latest start) when several do; null when none does. A document with no comment answers without a walk.
    /// </summary>
    public Comment? CommentAt(TextPosition position)
    {
        CommentLookups++;
        if (_document.Comments is not { Comments.Count: > 0 })
        {
            return null;
        }

        var view = ReadComments();
        Dictionary<Paragraph, int>? order = null;
        Comment? best = null;
        var (bestOrder, bestOffset) = (-1, -1);
        foreach (var anchor in view.Anchors)
        {
            if (anchor.Comment is not { } comment || anchor.Story != position.Story)
            {
                continue;
            }

            if (order is null)
            {
                order = [];
                if (StoryResolver.TryStory(_document, position.Story) is not { } story)
                {
                    return null;
                }

                var index = 0;
                foreach (var paragraph in BookmarkOperations.ParagraphsOf(story.Blocks))
                {
                    order[paragraph] = index++;
                }
            }

            if (!order.TryGetValue(position.Paragraph, out var at) || !order.TryGetValue(anchor.Start.Paragraph, out var from) || !order.TryGetValue(anchor.End.Paragraph, out var to))
            {
                continue;
            }

            var afterStart = at > from || (at == from && position.Offset >= anchor.Start.Offset);
            var beforeEnd = at < to || (at == to && position.Offset <= anchor.End.Offset);
            if (afterStart && beforeEnd && (from > bestOrder || (from == bestOrder && anchor.Start.Offset >= bestOffset)))
            {
                best = comment;
                (bestOrder, bestOffset) = (from, anchor.Start.Offset);
            }
        }

        return best;
    }

    /// <summary>The root of the thread a comment belongs to (the comment itself for a root), or null when the comment is not in the document's threads.</summary>
    public Comment? RootOfComment(Comment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return FindThread(ReadComments(), comment)?.Root;
    }

    /// <summary>
    /// The root of the thread the walk through the comments reaches from <paramref name="from"/>: the thread after the one that holds the position, or the first one that starts after the position when no comment does (the
    /// previous ones the other way), in document order of the roots' ranges. It goes round: <paramref name="wrapped"/> says it passed the end (or the start). Null when no thread has a place. A position in a story that holds no
    /// comment (a header, say) and no position at all count as before everything forward and after everything backward, so the walk starts at the first thread forward and at the last backward.
    /// </summary>
    public Comment? StepComment(TextPosition? from, bool forward, out bool wrapped)
    {
        wrapped = false;
        var view = ReadComments();
        var roots = new List<CommentAnchor>();
        foreach (var thread in view.Threads)
        {
            if (view.AnchorOf(thread.Root) is { } anchor && StoryResolver.TryStory(_document, anchor.Story) is not null)
            {
                roots.Add(anchor);
            }
        }

        if (roots.Count == 0)
        {
            return null;
        }

        var next = forward ? -1 : roots.Count;
        var started = false;
        if (from is { } position && roots.Any(a => a.Story == position.Story))
        {
            started = true;
            var here = CommentAt(position) is { } inside ? RootOfComment(inside) : null;
            var current = here is null ? -1 : roots.FindIndex(a => ReferenceEquals(a.Comment, here));
            if (current >= 0)
            {
                next = current + (forward ? 1 : -1);
            }
            else
            {
                next = StepFromPosition(roots, position, forward);
            }
        }

        // No position in a story with comments: the first thread forward, the last backward (nothing passed).
        if (!started)
        {
            return roots[forward ? 0 : roots.Count - 1].Comment;
        }

        if (next >= roots.Count)
        {
            next = 0;
            wrapped = true;
        }
        else if (next < 0)
        {
            next = roots.Count - 1;
            wrapped = true;
        }

        return roots[next].Comment;
    }

    // The index of the first root that starts after the position (forward), or the last that starts before it (backward); roots.Count or -1 when there is none. The roots of the position's story are contiguous.
    private int StepFromPosition(List<CommentAnchor> roots, TextPosition position, bool forward)
    {
        var story = StoryResolver.TryStory(_document, position.Story);
        var order = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        if (story is not null)
        {
            foreach (var paragraph in BookmarkOperations.ParagraphsOf(story.Blocks))
            {
                order[paragraph] = order.Count;
            }
        }

        var here = (order.TryGetValue(position.Paragraph, out var at) ? at : -1, position.Offset);
        var first = roots.FindIndex(a => a.Story == position.Story);
        var last = roots.FindLastIndex(a => a.Story == position.Story);
        if (forward)
        {
            for (var i = first; i <= last; i++)
            {
                if (order.TryGetValue(roots[i].Start.Paragraph, out var p) && (p, roots[i].Start.Offset).CompareTo(here) > 0)
                {
                    return i;
                }
            }

            return last + 1;
        }

        for (var i = last; i >= first; i--)
        {
            if (order.TryGetValue(roots[i].Start.Paragraph, out var p) && (p, roots[i].Start.Offset).CompareTo(here) < 0)
            {
                return i;
            }
        }

        return first - 1;
    }
}
