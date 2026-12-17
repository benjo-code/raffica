using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Panes;
using Raffica.Shell.Frame;

namespace Raffica.Pdf;

/// <summary>
/// The sides of the window: the side index at each window edge with one tab per pane, and what opens and closes the pane beside it. A tab, the close button of a pane, the item of the status
/// bar and the button of the ribbon are the same <see cref="CommandDefinition"/>. A pane that opens takes the keyboard, and a pane that closes gives it to the document. While the redact mode is
/// on its tab stands beside Marks, which waits for the end of the mode.
/// </summary>
internal sealed partial class PdfWindow
{
    private SideTabDefinition _marksTab = null!;
    private SideTabDefinition _redactTab = null!;

    // How often a pane was opened for the keyboard: a focus that was promised to the page before is not taken from it.
    private int _panesEntered;

    /// <summary>The index at the left window edge: Pages and Bookmarks.</summary>
    internal SideIndex LeftIndex { get; private set; } = null!;

    /// <summary>The index at the right window edge: Marks, and Redact while the active document is in that mode.</summary>
    internal SideIndex RightIndex { get; private set; } = null!;

    // The marks pane of the active document shows (the redact mode takes its place).
    private bool MarksPaneIsOpen => Workspace.Active is { } active && _marksOpen.Contains(active) && OpenRedact is null;

    private void CreateSides()
    {
        LeftIndex = new SideIndex { Side = PaneSide.Left, Tabs = [Tab(PdfStrings.PanePages, PdfCommandIds.PagesPane), Tab(PdfStrings.PaneOutline, PdfCommandIds.OutlinePane)] };
        _marksTab = Tab(PdfStrings.PaneMarks, PdfCommandIds.MarksPane);
        _redactTab = Tab(PdfStrings.PaneRedact, PdfCommandIds.RedactMode);
        RightIndex = new SideIndex { Side = PaneSide.Right, Tabs = [_marksTab] };

        SideTabDefinition Tab(string label, string id)
        {
            var command = _commandsById[id];
            return new SideTabDefinition(label, command.IconKey, command);
        }
    }

    // The tabs are made anew only when the mode of the active document is another one: a tab that stays keeps the keyboard.
    private void ShowRightTabs(bool redacting)
    {
        if (redacting != (RightIndex.Tabs.Count > 1))
        {
            RightIndex.Tabs = redacting ? [_marksTab, _redactTab] : [_marksTab];
        }
    }

    // The indexes, the headers and the footers of the panes ask their commands again.
    private void RefreshSides()
    {
        LeftIndex.RefreshStates();
        RightIndex.RefreshStates();
        NavigationPane.RefreshStates();
        CommentsPane.RefreshStates();
        (NavigationPane.Content as PagesPane)?.RefreshFooter();
        (CommentsPane.Content as RedactPane)?.RefreshFooter();
    }

    // The slot of a pane command; null for every other command.
    private Pane? PaneOf(string id) => id switch
    {
        PdfCommandIds.PagesPane or PdfCommandIds.OutlinePane => NavigationPane,
        PdfCommandIds.MarksPane => CommentsPane,
        _ => null,
    };

    // The commands Pages and Bookmarks: the pane that shows closes, the other one takes the slot.
    private void SwitchLeftPane(LeftPaneKind kind)
    {
        if (_leftPane == kind)
        {
            CloseLeftPane();
            LeaveForDocument();
        }
        else
        {
            ShowLeftPane(kind);
            EnterPane(NavigationPane);
        }
    }

    // The command Marks.
    private void SwitchMarksPane()
    {
        if (OpenRedact is not null)
        {
            return;
        }

        ToggleMarksPane();
        if (MarksPaneIsOpen)
        {
            EnterPane(CommentsPane);
        }
        else
        {
            LeaveForDocument();
        }
    }

    // A pane was opened: it takes the keyboard. A pane that has just come into the frame is laid out first, or nothing in it could take the focus. A running F6 navigation goes to it, so the
    // status bar never names the part the focus has left. The focus moves the way the user acted: a click leaves no ring.
    private void EnterPane(Pane host)
    {
        _panesEntered++;
        var method = _paneFocus?.LastInput ?? NavigationMethod.Tab;
        Frame.UpdateLayout();
        FocusPane(host, method);

        if (host.Content is OutlinePane { LoadTask.IsCompleted: false } bookmarks)
        {
            _ = GuardAsync(() => EnterBookmarksAsync(host, bookmarks, method));
        }
    }

    // The list of a navigation pane goes to the row it starts at in the same turn: it scrolls there by itself when it is first shown, and the first row would take the focus with it.
    private void FocusPane(Pane host, NavigationMethod method)
    {
        _paneFocus?.Follow(host);
        if (!host.IsKeyboardFocusWithin)
        {
            host.FocusFirst(method);
        }

        (host.Content as INavPane)?.EnterList(method);
    }

    // The bookmarks are still being read: the keyboard waits at the header of the pane and goes to the rows when they are there, unless the user went on meanwhile.
    private async Task EnterBookmarksAsync(Pane host, OutlinePane bookmarks, NavigationMethod method)
    {
        var waiting = FocusManager?.GetFocusedElement();
        await bookmarks.LoadTask;
        if (waiting is not null && ReferenceEquals(host.Content, bookmarks) && host.IsKeyboardFocusWithin && ReferenceEquals(FocusManager?.GetFocusedElement(), waiting))
        {
            Frame.UpdateLayout();
            FocusPane(host, method);
        }
    }

    // A pane closed under the keyboard, or the pointer is done in the status bar: the page takes the focus, also from a control that is still there, and a running F6 navigation goes on there.
    // A draft that is open on the page keeps it, and so does a control the user goes to meanwhile.
    private void LeaveForDocument()
    {
        if (Host.IsOpen || _startShown || ActiveView is not { } view || DocumentPane.IsKeyboardFocusWithin)
        {
            return;
        }

        var leaving = FocusManager?.GetFocusedElement();
        _paneFocus?.Follow(DocumentPane);
        view.Focus();

        // The click that asked for it may still give the focus to what was clicked: the page is asked once more when that is over.
        Dispatcher.UIThread.Post(
            () =>
            {
                var now = FocusManager?.GetFocusedElement();
                if (!Host.IsOpen && !_startShown && ReferenceEquals(view, ActiveView) && (now is null || ReferenceEquals(now, leaving)))
                {
                    view.Focus();
                }
            },
            DispatcherPriority.Input);
    }
}
