using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;

namespace Raffica.Write;

/// <summary>
/// The focus after a card. The host of the dialogs gives it back to the control that had it, which for a command of the ribbon or of the command search is a button or the search box: typing and Undo would do nothing there
/// until the user clicked into the text, so such a card gives the focus to the page. A card opened from a pane gives it back to the pane.
/// </summary>
internal sealed partial class WriteWindow
{
    private void AttachCardFocus() => Host.PropertyChanged += (_, e) =>
    {
        if (e.Property == DialogHost.ActiveDialogProperty && e.NewValue is null)
        {
            // Posted: the host restores the focus after it announced the close, and a queued card may open at once.
            Dispatcher.UIThread.Post(FocusPageFromTheCommands, DispatcherPriority.Input);
        }
    };

    private void FocusPageFromTheCommands()
    {
        // A comment composer that opened with the card (or just before it closed) has not had the keyboard yet: it gets it, not the page, or the next keys would be typed into the document.
        if (!Host.IsOpen && !IsClosing && Workspace.Active is { } active && CommentsOf(active) is { IsWaitingForFocus: true } composing)
        {
            composing.RetryComposerFocus();
            return;
        }

        if (!Host.IsOpen && !IsClosing && ActiveView is { } view && IsOnTheCommands(FocusedElement()))
        {
            view.Focus();
        }
    }

    private bool IsOnTheCommands(IInputElement? focused)
    {
        bool Holds(Visual part) => focused is Visual visual && (ReferenceEquals(visual, part) || part.IsVisualAncestorOf(visual));
        return Holds(Ribbon.Band) || Holds(Ribbon.TabRow) || Holds(TitleSearch);
    }
}
