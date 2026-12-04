using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;

namespace Raffica.Write;

/// <summary>
/// The comment commands of the window (the Comments group of the Review tab): what the ribbon, the command search and the macOS menu run, and the facts that enable them. They act on the thread the comments pane has chosen, else
/// on the one the caret is in, and share the entries the pane made (<see cref="BeginAddCommentAsync"/>, the pane's composer, the row actions of the page view), so a button of the pane and its command do the same. Nothing exists before
/// the first question: the facts source is made when a rule first asks (the Review band, the command search or a command by id) and reads nothing for a tab without an editing session.
/// </summary>
internal sealed partial class WriteWindow
{
    private CommentFactsSource? _commentFacts;

    /// <summary>Whether the facts source of the comment commands exists (tests; false before the first question of a command that needs facts).</summary>
    internal bool CommentFactsExist => _commentFacts is not null;

    /// <summary>How many times the document was looked at for the facts of the comment commands (tests; 0 before the first ask).</summary>
    internal int CommentFactReads => _commentFacts?.Reads ?? 0;

    // The facts of the rules; the comment the pane has chosen counts (a pane that does not exist chose none).
    private CommentAsk ReadCommentFacts(string id) => (_commentFacts ??= new CommentFactsSource()).Read(Workspace.Active, id, ChosenComment(Workspace.Active));

    private Comment? ChosenComment(WriteTab? tab) => tab is null ? null : CommentsOf(tab)?.SelectedComment;

    private void AddCommentActions()
    {
        _actions[WriteCommandIds.CommentAdd] = () => _ = BeginAddCommentAsync();
        _actions[WriteCommandIds.CommentReply] = () => _ = BeginReplyAsync();
        _actions[WriteCommandIds.CommentResolve] = ResolveComment;
        _actions[WriteCommandIds.CommentDelete] = DeleteComment;
        _actions[WriteCommandIds.CommentNext] = () => StepComment(forward: true);
        _actions[WriteCommandIds.CommentPrevious] = () => StepComment(forward: false);
        _actions[WriteCommandIds.CommentPane] = ToggleComments;
        _actions[WriteCommandIds.CommentAuthorName] = ChangeAuthorName;
    }

    // Whether the pane switch is on (the one switch of the group).
    private bool CommentIsOn(string id) => id == WriteCommandIds.CommentPane && _rightPane == RightPane.Comments;

    // The name and the initials: the card is shown with the saved ones, and only an answer is saved (a Cancel writes nothing). A card that is open is not asked twice.
    private void ChangeAuthorName()
    {
        if (_authorAsk is { IsCompleted: false })
        {
            return;
        }

        _authorAsk = AskAuthorAsync();
    }

    // Reply: the author's name first (a Cancel ends it with nothing written), then the pane and its composer for the thread.
    internal async Task<bool> BeginReplyAsync()
    {
        if (Workspace.Active is not { } first || ViewOf(first) is null || !await EnsureCommentAuthorAsync())
        {
            return false;
        }

        if (Workspace.Active is not { } tab || ViewOf(tab) is null || (_commentFacts ??= new CommentFactsSource()).TargetOf(tab, ChosenComment(tab), root: true) is not { } target)
        {
            if (Workspace.Active is { } current && ViewOf(current) is { } view)
            {
                ShowStructureNote(view, WriteStrings.ReasonCommentNoneAtCaret);
            }

            return false;
        }

        ShowRightPane(RightPane.Comments);
        return CommentsOf(tab)?.BeginReply(target) ?? false;
    }

    // The comment a Resolve or a Delete acts on. A tab that was never edited has no session yet, and the facts need one (the caret): it is made here, as every command that edits makes it, so the command never does nothing
    // without a word; when no comment is chosen or at the caret the note says so. Null (with the note) when there is nothing to act on.
    private (WriteTab Tab, Viewing.PageView View, Comment Target)? TargetForCommand(bool root)
    {
        if (Workspace.Active is not { } tab || ViewOf(tab) is not { } view)
        {
            return null;
        }

        if (tab.Editor is null && !tab.Docx.IsPrefix)
        {
            _ = tab.EnsureEditor();
        }

        if ((_commentFacts ??= new CommentFactsSource()).TargetOf(tab, ChosenComment(tab), root) is not { } target)
        {
            ShowStructureNote(view, WriteStrings.ReasonCommentNoneAtCaret);
            return null;
        }

        return (tab, view, target);
    }

    // Resolve acts on the root of the thread and turns into Reopen for a thread that is resolved; the note says which it was.
    private void ResolveComment()
    {
        if (TargetForCommand(root: true) is not { } found)
        {
            return;
        }

        var (tab, view, root) = found;

        var reopen = root.Done;
        if (view.RunCommentRow(new CommentRowAction(reopen ? CommentRowCommand.Reopen : CommentRowCommand.Resolve, root)))
        {
            ShowStructureNote(view, reopen ? WriteStrings.NoteCommentReopened : WriteStrings.NoteCommentResolved);
            AfterCommentCommand(tab, view);
        }
    }

    // Delete takes the comment that is chosen in the pane, or the thread the caret is in (a root takes its replies with it); no question is asked: the note says that undo brings it back.
    private void DeleteComment()
    {
        if (TargetForCommand(root: false) is not { } found)
        {
            return;
        }

        var (tab, view, target) = found;

        if (view.RunCommentRow(new CommentRowAction(CommentRowCommand.Delete, target)))
        {
            ShowStructureNote(view, WriteStrings.NoteCommentDeleted);
            AfterCommentCommand(tab, view);
        }
    }

    // The walk goes to the next or the previous thread, makes its row the pane's choice and leaves the keyboard on the page.
    private void StepComment(bool forward)
    {
        if (Workspace.Active is not { } tab || ViewOf(tab) is not { } view)
        {
            return;
        }

        if (view.StepComments(forward) is { } comment)
        {
            CommentsOf(tab)?.SelectComment(comment);
        }

        if (!view.IsFocused)
        {
            view.Focus();
        }
    }

    // A change of the pane's list is read now (a pane that exists follows the edit through its refresh as well) and the keyboard goes back to the page, as after a Review command.
    private void AfterCommentCommand(WriteTab tab, Viewing.PageView view)
    {
        CommentsOf(tab)?.Refresh.Flush();
        if (!view.IsFocused)
        {
            view.Focus();
        }
    }
}
