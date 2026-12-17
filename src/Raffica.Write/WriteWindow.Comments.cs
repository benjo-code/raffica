using Raffica.Write.Dialogs;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Panes;
using Raffica.Write.Settings;

namespace Raffica.Write;

/// <summary>
/// The comments pane of the window. It fills the same right slot as the formatting, Sections and revisions panes (one at a time), made on first use for each tab and kept until the tab closes; nothing of it (no source, no pane,
/// no timer, no read, no author card) exists before the user asks for it. The author's name is asked for once, by the first new comment or reply, through the author card, and the answer is saved into the settings through the
/// existing store; a Cancel writes nothing and aborts the comment. The commands of the Review tab (milestone 4.6b, Task 8) call <see cref="BeginAddCommentAsync"/> and <see cref="ToggleComments"/>.
/// </summary>
internal sealed partial class WriteWindow
{
    private Task<bool>? _authorAsk;

    /// <summary>Whether the comments pane is on (the user asked for it and a document is open).</summary>
    internal bool IsCommentsOpen => _rightPane == RightPane.Comments && FormattingHost.IsOpen;

    /// <summary>The comments pane of a tab, or null while none was made (tests).</summary>
    internal CommentsPane? CommentsOf(WriteTab tab) => _rightPanes?.Find<CommentsPane>(RightPane.Comments, tab);

    /// <summary>
    /// How the author card is shown: given the saved name and initials, the answer or null for Cancel. The window shows the card through its dialog queue; a test puts its own in. Null means the window's own card.
    /// </summary>
    internal Func<string, string, Task<(string Name, string Initials)?>>? AuthorCardOverride { get; set; }

    /// <summary>Puts the comments pane in the right slot (a second call keeps it there).</summary>
    internal void ShowComments() => ShowRightPane(RightPane.Comments);

    /// <summary>The command of the pane: a switch.</summary>
    internal void ToggleComments() => ToggleRightPane(RightPane.Comments);

    /// <summary>
    /// Starts a new comment on the selection of the active document: asks for the author's name first when there is none (Cancel ends it with nothing written), shows the pane and opens its composer. False when there is no document,
    /// the author's card was cancelled or the selection cannot take a comment (the window's note says why).
    /// </summary>
    internal async Task<bool> BeginAddCommentAsync()
    {
        if (Workspace.Active is not { } first || ViewOf(first) is null || !await EnsureCommentAuthorAsync())
        {
            return false;
        }

        if (Workspace.Active is not { } tab || ViewOf(tab) is null)
        {
            return false;
        }

        ShowRightPane(RightPane.Comments);
        return CommentsOf(tab)?.BeginAdd() ?? false;
    }

    /// <summary>The author a comment is written with (the saved name and initials), null while there is no name.</summary>
    internal CommentAuthor? CommentAuthorNow => Settings.App.AuthorName.Length == 0 ? null : new CommentAuthor(Settings.App.AuthorName, Settings.App.AuthorInitials);

    // One card at a time: a second ask while the card is open waits for the same answer. The answer is saved only when the card answered (never on Cancel).
    private Task<bool> EnsureCommentAuthorAsync()
    {
        if (Settings.App.AuthorName.Length > 0)
        {
            return Task.FromResult(true);
        }

        // A finished ask is never reused: a Cancel must ask again the next time, nothing was saved.
        return _authorAsk is { IsCompleted: false } running ? running : _authorAsk = AskAuthorAsync();
    }

    private async Task<bool> AskAuthorAsync()
    {
        var app = Settings.App;
        var answer = AuthorCardOverride is { } own
            ? await own(app.AuthorName, app.AuthorInitials)
            : await Dialogs.ShowAsync<(string Name, string Initials)?>(done => AuthorNameCard.Create(app.AuthorName, app.AuthorInitials, done));
        if (answer is not { } given)
        {
            return false;
        }

        Settings.SetAuthor(given.Name, given.Initials);
        return Settings.App.AuthorName.Length > 0;
    }

    private CommentsPane CreateCommentsPane(WriteTab tab)
    {
        var actions = new CommentsPaneActions(
            () => Viewing.PageView.SectionBlockedReason(tab),
            () => ViewOf(tab)?.CommentAddReason(),
            action => ViewOf(tab)?.RunCommentRow(action) ?? false,
            post => ViewOf(tab)?.PostComment(post, CommentAuthorNow) ?? false,
            comment => ViewOf(tab)?.GoToComment(comment) ?? false,
            () => ViewOf(tab)?.CommentAtCaret(),
            EnsureCommentAuthorAsync,
            text =>
            {
                if (ViewOf(tab) is { } view)
                {
                    ShowStructureNote(view, text);
                }
            },
            () => ViewOf(tab)?.Focus(),
            () => _paneFocus.LastInput);
        return new CommentsPane(tab, actions);
    }
}
