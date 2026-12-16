using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// One tab of a <see cref="SideIndex"/> (B1 spec 5.7): a pane's tab at the left or right window edge. It is an upright button 25 px wide that
/// draws the shared index outline (<see cref="IndexTabShape"/>, the cut corner at the top and the open side towards the pane) and holds a 15 px
/// icon above the name; only the name is turned (a <see cref="LayoutTransformControl"/>, -90 degrees at the left so it reads from the bottom to
/// the top, +90 degrees at the right), so the tab's hit test, its focus ring and its automation bounds are its own upright rectangle and its
/// automation name is the plain label. A tab is current while its command is on (<see cref="CommandDefinition.CheckedWhen"/>); a disabled tab
/// shows the command's reason as its tooltip, an enabled one needs none because the name is on show.
/// </summary>
public sealed class SideTab : Button
{
    /// <summary>The side of the window the tab hangs from; it decides the cut corner and the open side.</summary>
    public static readonly StyledProperty<IndexTabSide> SideProperty =
        AvaloniaProperty.Register<SideTab, IndexTabSide>(nameof(Side), IndexTabSide.Left);

    /// <summary>Creates the tab of <paramref name="definition"/> for the index on <paramref name="side"/>.</summary>
    public SideTab(SideTabDefinition definition, PaneSide side)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Definition = definition;
        var left = side == PaneSide.Left;
        SetCurrentValue(SideProperty, left ? IndexTabSide.Left : IndexTabSide.Right);
        Classes.Add(left ? "left" : "right");

        var name = new TextBlock { Text = definition.Label };
        name.Classes.Add("index-side");
        var icon = RibbonButton.CreateIcon(definition.IconKey, 15);
        var stack = new StackPanel { Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(icon);
        stack.Children.Add(new LayoutTransformControl
        {
            LayoutTransform = new RotateTransform(left ? -90 : 90),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = name,
        });
        Content = stack;
        AutomationProperties.SetName(this, definition.Label);
        RefreshState();
    }

    /// <summary>The tab and the command it runs.</summary>
    public SideTabDefinition Definition { get; }

    /// <summary>The side of the window the tab hangs from.</summary>
    public IndexTabSide Side => GetValue(SideProperty);

    /// <summary>Whether the tab's command is on, that is whether its pane is the one open at this edge (pseudo-class <c>:current</c>).</summary>
    public bool IsCurrent { get; private set; }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(SideTab);

    /// <summary>Runs the command as a click does (the selection pattern of assistive technology).</summary>
    internal void Activate()
    {
        if (IsEnabled)
        {
            RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(ClickEvent));
        }
    }

    /// <summary>Takes over the enabled and the checked state of the command; a disabled tab names the reason in its tooltip.</summary>
    internal void RefreshState()
    {
        var command = Definition.Command;
        var enabled = command.IsEnabled;
        IsEnabled = enabled;

        var current = command.IsChecked;
        if (current != IsCurrent)
        {
            IsCurrent = current;
            PseudoClasses.Set(":current", current);
            (ControlAutomationPeer.FromElement(this) as SideTabAutomationPeer)?.SelectionChanged(!current, current);
        }

        if (enabled)
        {
            if (ToolTip.GetTip(this) is not null)
            {
                ToolTip.SetTip(this, null);
            }
        }
        else if (ToolTip.GetTip(this) is TooltipContent tip)
        {
            tip.Description = command.CurrentDisabledReason;
        }
        else
        {
            ToolTip.SetTip(this, new TooltipContent { Title = Definition.Label, Description = command.CurrentDisabledReason });
            ToolTip.SetShowOnDisabled(this, true);
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new SideTabAutomationPeer(this);

    /// <summary>The tab as an automation tab item with the selection item pattern, so assistive technology hears which pane is open.</summary>
    private sealed class SideTabAutomationPeer(SideTab owner) : ControlAutomationPeer(owner), ISelectionItemProvider
    {
        public bool IsSelected => owner.IsCurrent;

        public ISelectionProvider? SelectionContainer => null;

        public void Select()
        {
            if (!owner.IsCurrent)
            {
                owner.Activate();
            }
        }

        public void AddToSelection() => Select();

        public void RemoveFromSelection()
        {
            if (owner.IsCurrent)
            {
                owner.Activate();
            }
        }

        public void SelectionChanged(bool oldValue, bool newValue) =>
            RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, oldValue, newValue);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
    }
}
