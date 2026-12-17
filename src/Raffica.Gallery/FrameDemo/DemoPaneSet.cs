using Raffica.Shell.Frame;

namespace Raffica.Gallery.FrameDemo;

/// <summary>
/// The four panes of the frame demo and what shows them: a <see cref="SideIndex"/> and a <see cref="Pane"/> at each side, and the four commands the tabs
/// of the indexes run (<see cref="Commands"/>, in the order of <see cref="DemoPane"/>). One pane of a side is open at a time: a command opens its pane,
/// or closes it when it is the open one, and the close button of the pane's header runs the same command. The sheets of the panes are made the first
/// time they are shown.
/// </summary>
internal sealed class DemoPaneSet
{
    private readonly Action<string> _ran;
    private readonly Action _refreshed;
    private readonly Dictionary<DemoPane, DemoPaneSheet> _sheets = [];
    private DemoPane? _leftOpen = DemoPane.Outline;
    private DemoPane? _rightOpen = DemoPane.Comments;
    private bool _hidden;

    /// <param name="ran">Called with the name of an action a pane's buttons ran.</param>
    /// <param name="refreshed">Called after a pane opened or closed, for the commands of the window to ask their state again.</param>
    public DemoPaneSet(Action<string> ran, Action refreshed)
    {
        _ran = ran;
        _refreshed = refreshed;
        Commands = DemoRibbon.PaneCommands(IsOpen, Toggle);
        LeftPane = new Pane { Width = PaneMetrics.LeftWidth };
        RightPane = new Pane { Width = PaneMetrics.RightWidth };
        LeftIndex = new SideIndex { Side = PaneSide.Left, Tabs = [Tab(DemoPane.Outline), Tab(DemoPane.Pages)] };
        RightIndex = new SideIndex { Side = PaneSide.Right, Tabs = [Tab(DemoPane.Comments), Tab(DemoPane.Changes)] };
        Show(left: true);
        Show(left: false);
    }

    /// <summary>The four pane commands, in the order of <see cref="DemoPane"/>.</summary>
    public IReadOnlyList<CommandDefinition> Commands { get; }

    /// <summary>The index at the left window edge.</summary>
    public SideIndex LeftIndex { get; }

    /// <summary>The index at the right window edge.</summary>
    public SideIndex RightIndex { get; }

    /// <summary>The pane of the left side: the outline or the pages.</summary>
    public Pane LeftPane { get; }

    /// <summary>The pane of the right side: the comments or the changes.</summary>
    public Pane RightPane { get; }

    /// <summary>Whether both panes are shut while the window shows something that has no panes (Start); each side remembers its pane.</summary>
    public bool IsHidden
    {
        get => _hidden;
        set
        {
            _hidden = value;
            Show(left: true);
            Show(left: false);
        }
    }

    /// <summary>Asks the indexes and the panes for the state of their commands again.</summary>
    public void RefreshStates()
    {
        LeftIndex.RefreshStates();
        RightIndex.RefreshStates();
        LeftPane.RefreshStates();
        RightPane.RefreshStates();
    }

    private static bool IsLeft(DemoPane pane) => pane is DemoPane.Outline or DemoPane.Pages;

    private SideTabDefinition Tab(DemoPane pane)
    {
        var command = Commands[(int)pane];
        return new SideTabDefinition(command.Name, command.IconKey, command);
    }

    private bool IsOpen(DemoPane pane) => (IsLeft(pane) ? _leftOpen : _rightOpen) == pane;

    private void Toggle(DemoPane pane)
    {
        var left = IsLeft(pane);
        var next = IsOpen(pane) ? (DemoPane?)null : pane;
        if (left)
        {
            _leftOpen = next;
        }
        else
        {
            _rightOpen = next;
        }

        Show(left);
        RefreshStates();
        _refreshed();
    }

    // Puts the pane that is open at a side into its slot, or shuts the slot.
    private void Show(bool left)
    {
        var slot = left ? LeftPane : RightPane;
        if ((left ? _leftOpen : _rightOpen) is not { } open || _hidden)
        {
            slot.IsOpen = false;
            return;
        }

        var command = Commands[(int)open];
        if (!_sheets.TryGetValue(open, out var sheet))
        {
            _sheets[open] = sheet = DemoPanes.Create(open, _ran);
        }

        slot.Title = command.Name;
        slot.CloseCommand = command;
        slot.Content = sheet;
        slot.IsOpen = true;
    }
}
