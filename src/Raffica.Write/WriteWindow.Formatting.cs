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

    private readonly Dictionary<WriteTab, FormattingPane> _formattingPanes = [];
    private Pane? _formattingHost;
    private RightPane _rightPane;

    /// <summary>The right slot of the frame; null until the formatting pane was asked for the first time (tests).</summary>
    internal Pane? FormattingHost => _formattingHost;

    /// <summary>Whether the formatting pane is on (the user asked for it and a document is open).</summary>
    internal bool IsFormattingOpen => _rightPane == RightPane.Formatting && _formattingHost is { IsOpen: true };

    /// <summary>The formatting pane of a tab, or null while none was made (tests).</summary>
    internal FormattingPane? FormattingOf(WriteTab tab) => _formattingPanes.GetValueOrDefault(tab);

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
        if (!Exists(pane))
        {
            throw new NotSupportedException("This pane does not exist yet.");
        }

        if (pane != RightPane.None && Workspace.Active is { } active && Tabs.Items.Count > 0 && ViewOf(active) is not null)
        {
            _ = RightPaneOf(pane, active);
        }

        _rightPane = pane;
        PlaceFormatting();
        FocusSlotOrView(pane != RightPane.None);
        RefreshCommandStates();
    }

    /// <summary>The command of a pane: a switch. Choosing the pane that is shown closes the slot.</summary>
    internal void ToggleRightPane(RightPane pane) => ShowRightPane(_rightPane == pane ? RightPane.None : pane);

    // Whether a pane of the slot exists: the comments pane comes with milestone 4.6b, and nothing may choose it until then.
    private static bool Exists(RightPane pane) => pane is RightPane.None or RightPane.Formatting or RightPane.Sections or RightPane.Revisions;

    // The pane of a tab for the choice.
    private IRightSlotPane RightPaneOf(RightPane pane, WriteTab tab) => pane switch
    {
        RightPane.Formatting => FormattingPaneOf(tab),
        RightPane.Sections => SectionsPaneOf(tab),
        RightPane.Revisions => RevisionsPaneOf(tab),
        _ => throw new NotSupportedException("This pane does not exist yet."),
    };

    private static string RightPaneTitle(RightPane pane) => pane switch
    {
        RightPane.Sections => WriteStrings.CmdSections,
        RightPane.Revisions => WriteStrings.RevisionsTitle,
        _ => WriteStrings.CmdFormatting,
    };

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
        IRightSlotPane? next = !show ? null : RightPaneOf(_rightPane, active!);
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

    private FormattingPane FormattingPaneOf(WriteTab tab)
    {
        if (!_formattingPanes.TryGetValue(tab, out var pane))
        {
            var actions = new FormattingPaneActions(
                _rules.Allows,
                _rules.ReasonFor,
                RunCommand,
                (scope, element) => ViewOf(tab)?.RemoveOverride(scope, element) ?? false);
            pane = new FormattingPane(tab, actions);
            _formattingPanes[tab] = pane;
        }

        return pane;
    }

    // A tab closed: its pane goes with it.
    private void ForgetFormatting(WriteTab tab)
    {
        if (_formattingPanes.Remove(tab, out var pane))
        {
            pane.Dispose();
        }

        ForgetSections(tab);
        ForgetRevisions(tab);
    }

    // The rules of the commands may have changed (a save began or ended, the selection moved): the pane of the active tab reads its buttons again, and once a save has ended it reads the selection.
    private void FormattingStatesChanged()
    {
        if (_rightPane == RightPane.Formatting && Workspace.Active is { } tab && _formattingPanes.TryGetValue(tab, out var pane))
        {
            pane.RefreshButtons();
        }
        else if (_rightPane == RightPane.Sections && Workspace.Active is { } active && _sectionsPanes.TryGetValue(active, out var sections))
        {
            sections.RefreshButtons();
        }
        else if (_rightPane == RightPane.Revisions && Workspace.Active is { } revisionsTab && _revisionsPanes.TryGetValue(revisionsTab, out var revisions))
        {
            revisions.RefreshButtons();
        }
    }

    private void FormattingSaveChanged()
    {
        if (_rightPane == RightPane.Formatting && Workspace.Active is { } tab && _formattingPanes.TryGetValue(tab, out var pane))
        {
            pane.RequestRefresh();
        }
        else if (_rightPane == RightPane.Sections && Workspace.Active is { } active && _sectionsPanes.TryGetValue(active, out var sections))
        {
            sections.RequestRefresh();
        }
        else if (_rightPane == RightPane.Revisions && Workspace.Active is { } revisionsTab && _revisionsPanes.TryGetValue(revisionsTab, out var revisions))
        {
            revisions.RequestRefresh();
        }
    }
}
