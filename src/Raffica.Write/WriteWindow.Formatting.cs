using Avalonia.Controls;
using Raffica.Shell.Frame;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Panes;

namespace Raffica.Write;

/// <summary>
/// The formatting pane of the window: the right slot of the frame with the pane of the active tab. As with the outline, nothing exists before the user asks for it (neither the slot
/// nor a pane, nor a timer or a read); each tab's pane is made on first use and kept until the tab closes.
/// </summary>
internal sealed partial class WriteWindow
{
    /// <summary>The width of the formatting pane in device-independent pixels.</summary>
    internal const double FormattingPaneWidth = 256;

    private RightPaneRegistry? _rightPanes;
    private Pane? _formattingHost;
    private RightPane _rightPane;

    // The panes of the right slot, made on the first choice of a pane (nothing exists before). A new pane is one Register line here and its own file with the factory and its window accessors.
    private RightPaneRegistry RightPanes => _rightPanes ??= BuildRightPanes();

    private RightPaneRegistry BuildRightPanes()
    {
        var registry = new RightPaneRegistry();
        registry.Register(RightPane.Formatting, () => WriteStrings.CmdFormatting, CreateFormattingPane);
        registry.Register(RightPane.Sections, () => WriteStrings.CmdSections, CreateSectionsPane);
        registry.Register(RightPane.Revisions, () => WriteStrings.RevisionsTitle, CreateRevisionsPane);

        // RightPane.Comments is not registered until milestone 4.6b: a pane that is not registered does not exist, and choosing it throws NotSupportedException before anything changes.
        return registry;
    }

    /// <summary>The right slot of the frame; null until the formatting pane was asked for the first time (tests).</summary>
    internal Pane? FormattingHost => _formattingHost;

    /// <summary>Whether the formatting pane is on (the user asked for it and a document is open).</summary>
    internal bool IsFormattingOpen => _rightPane == RightPane.Formatting && _formattingHost is { IsOpen: true };

    /// <summary>The formatting pane of a tab, or null while none was made (tests).</summary>
    internal FormattingPane? FormattingOf(WriteTab tab) => _rightPanes?.Find<FormattingPane>(RightPane.Formatting, tab);

    // The command of the pane: a switch. Opening it puts the focus in the pane (and closes the Sections pane, which has the same slot); closing it gives the focus back to the document.
    private void ToggleFormatting() => ToggleRightPane(RightPane.Formatting);

    /// <summary>The pane in the right slot, <see cref="RightPane.None"/> while the user wants none.</summary>
    internal RightPane Current => _rightPane;

    /// <summary>
    /// Puts one pane in the slot (and closes the one that had it), gives it the focus, and refreshes the commands; <see cref="RightPane.None"/> closes the slot and gives the focus back to the document. A pane that does not
    /// exist (<see cref="RightPane.Comments"/> until milestone 4.6b) throws <see cref="NotSupportedException"/> before anything changes, and so does a pane that cannot be built: the choice is made only after the pane of
    /// the active tab exists, so a failure never leaves a choice that no placement can fulfil.
    /// </summary>
    internal void ShowRightPane(RightPane pane)
    {
        if (!RightPanes.Exists(pane))
        {
            throw new NotSupportedException("This pane does not exist yet.");
        }

        if (pane != RightPane.None && Workspace.Active is { } active && Tabs.Items.Count > 0 && ViewOf(active) is not null)
        {
            _ = RightPanes.PaneOf(pane, active);
        }

        _rightPane = pane;
        PlaceFormatting();
        FocusSlotOrView(pane != RightPane.None);
        RefreshCommandStates();
    }

    /// <summary>The command of a pane: a switch. Choosing the pane that is shown closes the slot.</summary>
    internal void ToggleRightPane(RightPane pane) => ShowRightPane(_rightPane == pane ? RightPane.None : pane);

    // The title of the slot for a choice; the closed slot keeps the formatting pane's.
    private string RightPaneTitle(RightPane pane) => RightPanes.TitleOf(pane) ?? WriteStrings.CmdFormatting;

    // Opening a pane of the slot puts the focus in the pane that fills it; closing gives it back to the document.
    private void FocusSlotOrView(bool opened)
    {
        if (opened && _formattingHost?.Content is IRightSlotPane pane)
        {
            pane.FocusContent();
        }
        else
        {
            FocusActiveView();
        }
    }

    // Puts the pane of the active tab into the slot, the formatting pane or the Sections pane, whichever the user asked for last (the slot and the pane are made when first needed); no tab or no wish: the slot is closed.
    private void PlaceFormatting()
    {
        if (_formattingHost is null && _rightPane == RightPane.None)
        {
            return;
        }

        if (_formattingHost is null)
        {
            // F6 and Shift+F6 run through the panes and the document (the slot joins the ring after the document, when it is first needed).
            _formattingHost = new Pane { Title = WriteStrings.CmdFormatting, Width = FormattingPaneWidth, IsOpen = false };
            MarkKeyTip(_formattingHost, RightPaneKeyTip);
            _paneFocus.Insert(int.MaxValue, _formattingHost);
        }

        var host = _formattingHost;
        var active = Workspace.Active;
        var show = _rightPane != RightPane.None && active is not null && Tabs.Items.Count > 0 && ViewOf(active) is not null;
        var focusWasInside = host.IsKeyboardFocusWithin;
        var before = host.Content as IRightSlotPane;
        IRightSlotPane? next = !show ? null : RightPanes.PaneOf(_rightPane, active!);
        if (before is not null && !ReferenceEquals(before, next))
        {
            before.Hidden();
        }

        host.IsOpen = show;
        host.Title = RightPaneTitle(_rightPane);
        host.Content = next;
        next?.Shown();
        Frame.RightPane = Tabs.Items.Count > 0 ? host : null;
        if (focusWasInside && (!show || !ReferenceEquals(before, next)))
        {
            FocusActiveView();
        }
    }

    private FormattingPane CreateFormattingPane(WriteTab tab)
    {
        var actions = new FormattingPaneActions(
            _rules.Allows,
            _rules.ReasonFor,
            RunCommand,
            (scope, element) => ViewOf(tab)?.RemoveOverride(scope, element) ?? false);
        return new FormattingPane(tab, actions);
    }

    // A tab closed: every pane of the slot goes with it.
    private void ForgetRightPanes(WriteTab tab) => _rightPanes?.Forget(tab);

    // The pane the user chose, in the active tab, if it was made (this never makes one).
    private IRightSlotPane? ActiveRightPane() =>
        _rightPane != RightPane.None && Workspace.Active is { } tab ? _rightPanes?.Find(_rightPane, tab) : null;

    // The rules of the commands may have changed (a save began or ended, the selection moved): the pane of the active tab reads its buttons again, and once a save has ended it reads the selection.
    private void FormattingStatesChanged() => ActiveRightPane()?.RefreshButtons();

    private void FormattingSaveChanged() => ActiveRightPane()?.RequestRefresh();
}
