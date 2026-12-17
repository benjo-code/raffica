using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Panes;

// The composer in the footer of the pane: one text box for a new comment, a reply or an edit.
internal sealed partial class CommentsPane
{
    private Border _composerBox = null!;
    private TextBlock _composerTitle = null!;
    private TextBox _composerText = null!;
    private Button _post = null!;
    private Button _cancel = null!;
    private CommentPostKind _postKind;
    private Comment? _postTarget;
    private string _draft = string.Empty;
    private bool _focusPending;

    /// <summary>The longest comment the composer takes (characters): a limit on what a paste can cost the UI thread, far above any comment a person writes.</summary>
    internal const int MaxCommentLength = 200_000;

    /// <summary>Whether the composer is open.</summary>
    internal bool IsComposerOpen => _composerBox.IsVisible;

    /// <summary>The text in the composer (kept when it is closed with Esc or Cancel, for the next new comment or reply).</summary>
    internal string ComposerText => _composerText.Text ?? string.Empty;

    /// <summary>What the open composer will post.</summary>
    internal CommentPostKind ComposerKind => _postKind;

    /// <summary>
    /// Opens the composer for a new comment on the selection of the document (the window has asked for the author's name first). Refused with a note, and nothing opens, while the rules say the selection cannot take a comment.
    /// </summary>
    internal bool BeginAdd()
    {
        if (!IsLive)
        {
            return false;
        }

        var why = _actions.BlockedReason() ?? _actions.AddReason();
        if (why is not null)
        {
            _actions.Note?.Invoke(why);
            return false;
        }

        OpenComposer(CommentPostKind.Add, null, null);
        return true;
    }

    /// <summary>
    /// Opens the composer for a reply to the thread of <paramref name="comment"/> (the window has asked for the author's name first). A thread that the "Show resolved" filter hides turns the filter on. Refused with a note,
    /// and nothing opens, while the document is blocked or the comment is not among the rows read now.
    /// </summary>
    internal bool BeginReply(Comment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        if (!IsLive)
        {
            return false;
        }

        if (_actions.BlockedReason() is { } blocked)
        {
            _actions.Note?.Invoke(blocked);
            return false;
        }

        Refresh.Flush();
        var at = IndexOfComment(comment);
        if (at < 0 && _showResolved.IsChecked != true)
        {
            _showResolved.IsChecked = true;
            Refresh.Flush();
            at = IndexOfComment(comment);
        }

        if (at < 0 || _view is not { } view)
        {
            _actions.Note?.Invoke(WriteStrings.NoteCommentRowStale);
            ForceRefresh();
            return false;
        }

        OpenComposer(CommentPostKind.Reply, comment, view.Rows[at]);
        return true;
    }

    private int IndexOfComment(Comment comment)
    {
        if (_view is not { } view)
        {
            return -1;
        }

        for (var i = 0; i < view.Comments.Count && i < view.Rows.Count; i++)
        {
            if (ReferenceEquals(view.Comments[i], comment))
            {
                return i;
            }
        }

        return -1;
    }

    private void BuildComposer()
    {
        _composerTitle = Text("comments-line");
        _composerText = new TextBox
        {
            Name = "PART_Composer",
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            MinHeight = 72,
            MaxHeight = 160,
            MaxLength = MaxCommentLength,
        };
        AutomationProperties.SetName(_composerText, WriteStrings.CommentsComposerLabel);
        _composerText.TextChanged += (_, _) => OnComposerTextChanged();
        _composerText.GotFocus += (_, _) => _focusPending = false;
        _composerText.AddHandler(KeyDownEvent, OnComposerKey, RoutingStrategies.Tunnel);

        _post = ActionButton("PART_Post", WriteStrings.CommentsPost, PostNow);
        _post.Classes.Remove("boxed");
        _post.Classes.Add("primary");
        _cancel = ActionButton("PART_CancelComposer", ShellStrings.Cancel, CloseComposer);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        Grid.SetColumn(_cancel, 1);
        buttons.Children.Add(_post);
        buttons.Children.Add(_cancel);

        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(_composerTitle);
        stack.Children.Add(_composerText);
        stack.Children.Add(buttons);
        _composerBox = new Border { Name = "PART_ComposerBox", Child = stack, IsVisible = false };
        _composerBox.Classes.Add("comments-composer");
    }

    // The first Add or Reply with no author name asks for it once (the window shows the card and saves the answer); on Cancel nothing opens and nothing is written.
    private void WithAuthor(Action then) => _ = ContinueWithAuthorAsync(then);

    private async Task ContinueWithAuthorAsync(Action then)
    {
        if (await _actions.EnsureAuthorAsync() && IsLive)
        {
            then();
        }
    }

    private void OpenComposer(CommentPostKind kind, Comment? target, CommentRow? row)
    {
        // Another target while the composer holds typed text of a new comment or a reply: the text is kept as the draft, not overwritten.
        if (_composerBox.IsVisible && _postKind != CommentPostKind.Edit)
        {
            _draft = _composerText.Text ?? string.Empty;
        }

        _postKind = kind;
        _postTarget = target;
        _composerTitle.Text = kind switch
        {
            CommentPostKind.Add => WriteStrings.CommentsComposerAdd,
            CommentPostKind.Reply => WriteStrings.Fill(WriteStrings.CommentsComposerReply, row is null ? string.Empty : CommentWording.Author(row)),
            _ => WriteStrings.CommentsComposerEdit,
        };
        _composerText.Text = kind == CommentPostKind.Edit && target is not null ? CommentText.PlainText(target) : _draft;
        ShowComposer(true);
        UpdateControls();
        _focusPending = true;
        RetryComposerFocus();

        // A composer opened right after a card, or in a pane that has only just been shown, is not yet where it can take the keyboard (the pane is not laid out, the host of the cards has still to give the focus back to the
        // opener): the focus is asked for again at the later priorities, and by the window when the card has closed, until the box has it once. A key typed meanwhile must never reach the document.
        Dispatcher.Post(RetryComposerFocus, DispatcherPriority.Loaded);
        Dispatcher.Post(RetryComposerFocus, DispatcherPriority.Background);
    }

    // The composer is the footer of the pane while it is open; the slot hears of it at once, so it stands there before the focus is asked for.
    private void ShowComposer(bool open)
    {
        _composerBox.IsVisible = open;
        RaiseSheetChanged();
    }

    /// <summary>
    /// Gives the composer the keyboard if it is open and has not had it since it opened (nothing else is done once it has: the user may click elsewhere). The window calls it when a card closes.
    /// </summary>
    internal void RetryComposerFocus()
    {
        if (!_focusPending || IsDisposed || !_composerBox.IsVisible)
        {
            return;
        }

        if (_composerText.Focus(NavigationMethod.Tab) && _composerText.IsFocused)
        {
            _composerText.CaretIndex = _composerText.Text?.Length ?? 0;
        }
    }

    /// <summary>Whether the composer is open, shown and still waiting for the keyboard (a hidden pane, or one of a tab that is not shown, waits for nothing).</summary>
    internal bool IsWaitingForFocus => _focusPending && _composerBox.IsVisible && !IsDisposed && IsEffectivelyVisible;

    // A pane that leaves the screen, or the tree (its tab is not the shown one), gives up the wait: a card that closes later must not pull the focus into a composer that never got it.
    protected override void OnHidden()
    {
        _focusPending = false;
        CloseMoreMenu();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        _focusPending = false;
        CloseMoreMenu();
        base.OnDetachedFromVisualTree(e);
    }

    // Esc and Cancel close the composer; what was typed in a new comment or a reply stays for the next one (an edit starts from its comment again).
    private void CloseComposer()
    {
        if (!_composerBox.IsVisible)
        {
            return;
        }

        _focusPending = false;
        ShowComposer(false);
        _postTarget = null;
        if (_postKind != CommentPostKind.Edit)
        {
            _draft = _composerText.Text ?? string.Empty;
        }

        FocusAfterComposer();
    }

    // The composer is gone with the focus that was in it: the list takes it when it is shown and accepts it, else the page (a hidden control takes none).
    private void FocusAfterComposer()
    {
        if (_list.IsVisible && _list.Focus(NavigationMethod.Tab))
        {
            return;
        }

        _actions.FocusPage?.Invoke();
    }

    private void OnComposerTextChanged()
    {
        if (_composerBox.IsVisible)
        {
            UpdatePostButton();
        }
    }

    private void OnComposerKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseComposer();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Return && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            PostNow();
            e.Handled = true;
        }
    }

    private void PostNow()
    {
        if (!_composerBox.IsVisible)
        {
            return;
        }

        if (_actions.BlockedReason() is { } blocked)
        {
            _actions.Note?.Invoke(blocked);
            return;
        }

        var text = _composerText.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            _actions.Note?.Invoke(WriteStrings.CommentsEmptyText);
            return;
        }

        Refresh.Flush();
        var kind = _postKind;
        if (!_actions.Post(new CommentPost(kind, text, _postTarget)))
        {
            // Refused (the view said why in a note): the text stays, so nothing typed is lost.
            ForceRefresh();
            return;
        }

        if (kind != CommentPostKind.Edit)
        {
            _draft = string.Empty;
        }

        _focusPending = false;
        ShowComposer(false);
        _postTarget = null;
        ForceRefresh();
        FocusAfterComposer();
    }

    // Post is disabled with a reason while a save runs or the text is empty.
    private void UpdatePostButton()
    {
        var why = _actions.BlockedReason() ?? (string.IsNullOrWhiteSpace(_composerText.Text) ? WriteStrings.CommentsEmptyText : null);
        DisabledReason.Apply(_post, why);
    }

    // The rules of the buttons: a block (a save, an opening, a failed session) holds the row buttons and Post (the composer keeps its text), and the row buttons read their own rules.
    protected override void UpdateControls()
    {
        UpdateRowButtons();
        if (_composerBox.IsVisible)
        {
            UpdatePostButton();
        }
    }
}
