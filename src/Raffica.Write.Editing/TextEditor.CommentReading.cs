using Raffica.Write.Model;

namespace Raffica.Write.Editing;

public sealed partial class TextEditor
{
    private (WordDocument Model, long Moves, CommentView View)? _commentView;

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
}
