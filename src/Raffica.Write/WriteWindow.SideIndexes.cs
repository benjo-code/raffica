using Avalonia.Input;
using Raffica.Shell.Frame;
using Raffica.Write.Commands;
using Raffica.Write.Panes;

namespace Raffica.Write;

/// <summary>
/// The sides of the window: the side index at each window edge with one tab per pane, and the slot beside it that its pane stands in. A tab, the close button of a pane and the command of the
/// ribbon are the same <see cref="CommandDefinition"/>, so nothing opens or closes a pane by another path. The tabs ask their commands only (which pane is wanted, whether a document is open),
/// never the document, and the slots stay outside the frame until a pane was asked for.
/// </summary>
internal sealed partial class WriteWindow
{
    /// <summary>The index at the left window edge: Outline.</summary>
    internal SideIndex LeftIndex { get; private set; } = null!;

    /// <summary>The index at the right window edge: Comments, Changes, Sections and Formatting.</summary>
    internal SideIndex RightIndex { get; private set; } = null!;

    // Both indexes and both slots, once, before the F6 ring and the key tips are made from them.
    private void CreateSides()
    {
        LeftIndex = new SideIndex { Side = PaneSide.Left, Tabs = [Tab(WriteStrings.PaneOutline, WriteCommandIds.Outline)] };
        RightIndex = new SideIndex
        {
            Side = PaneSide.Right,
            Tabs =
            [
                Tab(WriteStrings.CommentsTitle, WriteCommandIds.CommentPane),
                Tab(WriteStrings.RevisionsTitle, WriteCommandIds.RevisionsPane),
                Tab(WriteStrings.CmdSections, WriteCommandIds.SectionsPane),
                Tab(WriteStrings.CmdFormatting, WriteCommandIds.FormattingPane),
            ],
        };
        OutlineHost = new Pane { Title = WriteStrings.PaneOutline, Width = PaneMetrics.LeftWidth, IsOpen = false, CloseCommand = DefinitionOf(WriteCommandIds.Outline) };
        OutlineHost.GotFocus += (_, _) => (OutlineHost.Content as OutlinePane)?.Engage();
        FormattingHost = new Pane { Title = WriteStrings.CmdFormatting, Width = PaneMetrics.RightWidth, IsOpen = false };

        SideTabDefinition Tab(string label, string id)
        {
            var command = DefinitionOf(id);
            return new SideTabDefinition(label, command.IconKey, command);
        }
    }

    // The switch that opened a pane of the right slot closes it again; null for no pane.
    private CommandDefinition? CloseCommandOf(RightPane pane) => pane switch
    {
        RightPane.Formatting => DefinitionOf(WriteCommandIds.FormattingPane),
        RightPane.Sections => DefinitionOf(WriteCommandIds.SectionsPane),
        RightPane.Revisions => DefinitionOf(WriteCommandIds.RevisionsPane),
        RightPane.Comments => DefinitionOf(WriteCommandIds.CommentPane),
        _ => null,
    };

    // A pane was opened: it takes the keyboard. A pane that has just come into the frame is laid out first, or nothing in it could take the focus. A running F6 navigation goes to it
    // (opened from a side tab by the keyboard), so the status bar never names the part the focus has left. The content takes the focus the way the user acted: a click leaves no ring.
    private void EnterPane(Pane host, Action<NavigationMethod> focusContent)
    {
        Frame.UpdateLayout();
        _paneFocus.Follow(host);
        focusContent(_paneFocus.LastInput);
    }

    // A pane closed or changed under the keyboard, another tab was chosen, or the pointer is done in the status bar: the document takes the focus, also from a control that is still there
    // (the close button of a pane), and a running F6 navigation goes on there. The navigation goes to the first control of the document, which is the find box while the find bar is open: the page takes
    // the keyboard from it at once. A control the user goes to meanwhile keeps the focus.
    private void LeaveForDocument()
    {
        _paneFocus.Follow(DocumentPane);
        if (_paneFocus.IsNavigating)
        {
            ActiveView?.Focus();
        }

        // The control that closed may have taken the focus with it: then the window stands for it.
        FocusActiveView(leaving: FocusedElement() ?? this);
    }
}
