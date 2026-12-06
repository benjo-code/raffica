using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;

namespace Raffica.Write.Viewing;

/// <summary>
/// What the comments pane asks of the page view: a new comment on the selection, a reply, a new text, resolving, reopening and deleting are each one <see cref="EditSession.Apply"/> through <see cref="ApplyGuarded"/> (one
/// history step, never a write into the model), going to a comment selects its range, and the comment under the caret is looked up for the pane. A comment is named by the live object the pane's read holds; every operation
/// checks that identity against the document first (two comments with one number are told apart by object, a comment that is gone or was replaced by an undo is refused with a note) and a refusal of the editor is worded, never
/// silent. The text of a comment is never put into a note or a log.
/// </summary>
internal sealed partial class PageView
{
    private enum CommentLife
    {
        Live,
        Duplicate,
        Gone,
    }

    /// <summary>Why a comment cannot be put on the selection now, null when it can (the same check the editor makes; reads nothing while the session cannot be asked).</summary>
    internal string? CommentAddReason()
    {
        if (_released)
        {
            return null;
        }

        if (IsPrefixDocument)
        {
            return CommentWording.ReasonText(CommentRefusal.PrefixDocument);
        }

        if (_tab.Editor is not { BlockedReason: null } session)
        {
            return null;
        }

        if (session.Selection is not { } selection)
        {
            return CommentWording.ReasonText(CommentRefusal.NoRange);
        }

        try
        {
            return CommentWording.ReasonText(session.Editor.RefusalForComment(selection));
        }
        catch (StalePositionException)
        {
            return CommentWording.ReasonText(CommentRefusal.NoRange);
        }
    }

    /// <summary>The comment whose range holds the caret, null for none (and while the session cannot be asked).</summary>
    internal Comment? CommentAtCaret() =>
        !_released && _tab.Editor is { BlockedReason: null, Caret: { } caret } session && session.Selection != _commentSelection ? session.Editor.CommentAt(caret) : null;

    // The range the pane itself selected by choosing a row: while the selection is exactly that, the caret says nothing new (an inner comment that ends where the chosen one ends must not take the choice over).
    private TextRange? _commentSelection;
    private Comment? _commentChosen;

    /// <summary>
    /// Selects the range of a comment and scrolls there. False, with a note, when the comment is no longer in the document or has no place in the text; the range waits for its page like <see cref="ShowRange(TextRange, bool)"/>.
    /// </summary>
    internal bool GoToComment(Comment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        if (_released || SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return false;
        }

        if (LifeOf(comment) == CommentLife.Gone)
        {
            StructureNote?.Invoke(WriteStrings.NoteCommentRowStale);
            return false;
        }

        if (session.BlockedReason is not null || session.Editor.RangeOfComment(comment) is not { } range)
        {
            StructureNote?.Invoke(CommentWording.ProblemReason(CommentProblem.NoMarkers)!);
            return false;
        }

        session.SetObjectSelection(null);
        _commentSelection = range;
        _commentChosen = comment;
        ShowRange(range, select: true);
        return true;
    }

    /// <summary>
    /// Goes to the next or the previous comment thread in the text (<see cref="TextEditor.StepComment"/>): the range of its root is selected and shown like a choice in the pane. A walk that went round says so, a document with no
    /// comment that has a place says that. Null when it went nowhere (nothing is changed, the note says why where there is one); a walk is no edit and is refused only while a save runs.
    /// </summary>
    internal Comment? StepComments(bool forward)
    {
        if (_released || IsPrefixDocument && Refuse(CommentRefusal.PrefixDocument) || SessionForCommand() is not { } session || session.BlockedReason is not null)
        {
            return null;
        }

        var comment = session.Editor.StepComment(session.Caret, forward, out var wrapped);
        if (comment is null)
        {
            StructureNote?.Invoke(WriteStrings.ReasonCommentNone);
            return null;
        }

        if (!GoToComment(comment))
        {
            return null;
        }

        if (wrapped)
        {
            StructureNote?.Invoke(forward ? WriteStrings.NoteCommentWrappedForward : WriteStrings.NoteCommentWrappedBack);
        }

        return comment;
    }

    /// <summary>Resolves, reopens or deletes a comment as one history step; true when it was done (or was already as asked).</summary>
    internal bool RunCommentRow(CommentRowAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var comment = action.Comment;
        if (_released || IsPrefixDocument && Refuse(CommentRefusal.PrefixDocument) || SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return false;
        }

        if (!CheckLife(comment))
        {
            return false;
        }

        var refusal = CommentRefusal.None;
        var result = ApplyGuarded(
            session,
            editor =>
            {
                var made = action.Command switch
                {
                    CommentRowCommand.Resolve => editor.SetCommentResolved(comment.Id, true),
                    CommentRowCommand.Reopen => editor.SetCommentResolved(comment.Id, false),
                    _ => editor.DeleteComment(comment.Id),
                };
                refusal = editor.LastCommentRefusal;
                return made;
            },
            outline: true);
        return Finish(session, result, refusal, nothingToDoIsDone: action.Command != CommentRowCommand.Delete);
    }

    /// <summary>
    /// Posts the composer's text as one history step: a new comment on the selection, a reply to the thread of a comment, or a new text for a comment. <paramref name="author"/> is the settings' name (null: nothing is written and
    /// the note says so). True when it was done; false when it was refused, with the editor's reason or the stale note.
    /// </summary>
    internal bool PostComment(CommentPost post, CommentAuthor? author)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (_released || IsPrefixDocument && Refuse(CommentRefusal.PrefixDocument) || SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return false;
        }

        if (post.Kind != CommentPostKind.Edit && author is null)
        {
            StructureNote?.Invoke(WriteStrings.AuthorProblemEmpty);
            return false;
        }

        if (post.Kind != CommentPostKind.Add && (post.Target is null || !CheckLife(post.Target)))
        {
            return false;
        }

        var refusal = CommentRefusal.None;
        var result = ApplyGuarded(
            session,
            editor =>
            {
                var made = post.Kind switch
                {
                    CommentPostKind.Add => session.Selection is { } selection ? editor.AddComment(selection, post.Text, author!) : null,
                    CommentPostKind.Reply => editor.ReplyToComment(post.Target!.Id, post.Text, author!),
                    _ => editor.SetCommentText(post.Target!.Id, post.Text),
                };
                refusal = post.Kind == CommentPostKind.Add && session.Selection is null ? CommentRefusal.NoRange : editor.LastCommentRefusal;
                return made;
            },
            outline: true);
        return Finish(session, result, refusal, nothingToDoIsDone: post.Kind == CommentPostKind.Edit);
    }

    // The end of an operation: a result is done; no result with no reason is "already so" (a thread already resolved, a text that did not change) for the operations where that is no error; anything else says why.
    private bool Finish(EditSession session, EditResult? result, CommentRefusal refusal, bool nothingToDoIsDone)
    {
        if (result is not null)
        {
            return true;
        }

        if (session.BlockedReason is not null)
        {
            return false;
        }

        if (refusal == CommentRefusal.None)
        {
            if (nothingToDoIsDone)
            {
                return true;
            }

            StructureNote?.Invoke(WriteStrings.NoteStructureFailed);
            return false;
        }

        StructureNote?.Invoke(CommentWording.ReasonText(refusal)!);
        return false;
    }

    private bool Refuse(CommentRefusal refusal)
    {
        StructureNote?.Invoke(CommentWording.ReasonText(refusal)!);
        return true;
    }

    // The comment must be the live object of the document: the editor names a comment by its number, so a comment that is not the first of its number, or one that is gone or was replaced by an undo, is refused here.
    private bool CheckLife(Comment comment)
    {
        switch (LifeOf(comment))
        {
            case CommentLife.Live:
                return true;
            case CommentLife.Duplicate:
                StructureNote?.Invoke(CommentWording.ProblemReason(CommentProblem.DuplicateId)!);
                return false;
            default:
                StructureNote?.Invoke(WriteStrings.NoteCommentRowStale);
                return false;
        }
    }

    private CommentLife LifeOf(Comment comment)
    {
        var comments = _tab.Docx.Model.Comments;
        if (comments is null || !comments.Comments.Any(c => ReferenceEquals(c, comment)))
        {
            return CommentLife.Gone;
        }

        return ReferenceEquals(comments.Find(comment.Id), comment) ? CommentLife.Live : CommentLife.Duplicate;
    }
}
