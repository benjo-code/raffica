using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The side index (milestone 1.3.3): rotated index tabs that stand for the panes of one side of the window.</summary>
public sealed class SideIndexTests
{
    private sealed class State
    {
        public string Current { get; set; } = "outline";

        public bool CommentsEnabled { get; set; } = true;

        public List<string> Ran { get; } = [];
    }

    private static IReadOnlyList<SideTabDefinition> Tabs(State state) =>
    [
        new("Outline", "Raffica.Icon.Save", new CommandDefinition("view.outline", "Outline", "Raffica.Icon.Save", "8", () => state.Ran.Add("outline"), CheckedWhen: () => state.Current == "outline")),
        new("Comments", "Raffica.Icon.Undo", new CommandDefinition("comment.pane", "Comments", "Raffica.Icon.Undo", "9", () => state.Ran.Add("comments"), CheckedWhen: () => state.Current == "comments", EnabledWhen: () => state.CommentsEnabled, DisabledReason: () => "There is no comment pane here.")),
        new("Changes", "Raffica.Icon.Redo", new CommandDefinition("review.revisionsPane", "Changes", "Raffica.Icon.Redo", "0", () => state.Ran.Add("changes"), CheckedWhen: () => state.Current == "changes")),
    ];

    private static (Window Window, SideIndex Index, State State, List<CommandDefinition> Invoked) Show(PaneSide side = PaneSide.Left, ThemeMode mode = ThemeMode.Light, string current = "outline")
    {
        var state = new State { Current = current };
        var index = new SideIndex { Side = side, Tabs = Tabs(state), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Height = 300 };
        var invoked = new List<CommandDefinition>();
        index.CommandInvoked += invoked.Add;
        var window = ControlHarness.Show(index, mode);
        index.RefreshStates();
        ControlHarness.Settle(window);
        return (window, index, state, invoked);
    }

    private static List<SideTab> TabsOf(SideIndex index) => ControlHarness.Descendants(index).OfType<SideTab>().ToList();

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    [AvaloniaTheory]
    [InlineData(PaneSide.Left)]
    [InlineData(PaneSide.Right)]
    public void TabsStandAtTheirPlaces(PaneSide side)
    {
        var (_, index, _, _) = Show(side);

        Assert.Equal(28, index.Bounds.Width, 0.01);
        var tabs = TabsOf(index);
        Assert.Equal(3, tabs.Count);
        double? previousBottom = null;
        foreach (var tab in tabs)
        {
            Assert.Equal(25, tab.Bounds.Width, 0.01);
            var origin = tab.TranslatePoint(default, index)!.Value;
            if (previousBottom is null)
            {
                Assert.Equal(6, origin.Y, 0.01);
            }
            else
            {
                Assert.Equal(previousBottom.Value + 2, origin.Y, 0.01);
            }

            // The tab reaches 1 px over the edge that the pane stands at.
            Assert.Equal(side == PaneSide.Right ? -1 : 4, origin.X, 0.01);
            Assert.Equal(side == PaneSide.Right ? 24 : 29, origin.X + tab.Bounds.Width, 0.01);
            previousBottom = origin.Y + tab.Bounds.Height;
        }
    }

    [AvaloniaFact]
    public void ATabIsPaddedTwelveAboveTheIconAndElevenBelowTheName()
    {
        var (_, index, _, _) = Show();

        var tab = TabsOf(index)[0];
        var icon = ControlHarness.Descendants(tab).OfType<StrokeIcon>().Single();
        var rotated = ControlHarness.Descendants(tab).OfType<LayoutTransformControl>().Single();
        Assert.Equal(15, icon.Size);
        var iconTop = icon.TranslatePoint(default, tab)!.Value.Y;
        var nameTop = rotated.TranslatePoint(default, tab)!.Value.Y;
        Assert.Equal(12, iconTop, 0.01);
        Assert.Equal(iconTop + 15 + 7, nameTop, 0.01);
        Assert.Equal(tab.Bounds.Height - 11, nameTop + rotated.Bounds.Height, 0.01);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheCurrentTabIsTheCommandsCheckedState(ThemeMode mode)
    {
        var (window, index, state, _) = Show(PaneSide.Left, mode);
        var tabs = TabsOf(index);

        Assert.True(tabs[0].IsCurrent);
        Assert.True(((IPseudoClasses)tabs[0].Classes).Contains(":current"));
        Assert.False(tabs[1].IsCurrent);
        Assert.False(tabs[2].IsCurrent);

        var current = tabs[0];
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", current.Background);
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", current.BorderBrush);
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", current.Foreground);
        var line = ControlHarness.Part<IndexTabShape>(current, "PART_Top");
        Assert.True(line.IsVisible);
        Assert.Equal(2, line.StrokeThickness);
        ControlHarness.AssertToken("Raffica.Brush.Ink", line.Stroke);
        var icon = ControlHarness.Descendants(current).OfType<StrokeIcon>().Single();
        ControlHarness.AssertToken("Raffica.Brush.Ink", icon.EffectiveStroke);
        var name = ControlHarness.Descendants(current).OfType<TextBlock>().Single();
        Assert.Equal(FontWeight.Medium, name.FontWeight);
        Assert.Equal(14, name.FontSize);

        // A tab at rest has the board's text colour and no sheet.
        var rest = tabs[2];
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", rest.Foreground);
        Assert.False(ControlHarness.Part<IndexTabShape>(rest, "PART_Top").IsVisible);
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(rest.Background));
        Assert.Equal(FontWeight.Medium, ControlHarness.Descendants(rest).OfType<TextBlock>().Single().FontWeight);

        state.Current = "changes";
        index.RefreshStates();
        ControlHarness.Settle(window);

        Assert.False(tabs[0].IsCurrent);
        Assert.True(tabs[2].IsCurrent);
        Assert.False(((IPseudoClasses)tabs[0].Classes).Contains(":current"));
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", tabs[2].Background);
        Assert.True(ControlHarness.Part<IndexTabShape>(tabs[2], "PART_Top").IsVisible);
        Assert.False(ControlHarness.Part<IndexTabShape>(tabs[0], "PART_Top").IsVisible);
    }

    [AvaloniaFact]
    public void AHoveredTabTakesTheDeskHover()
    {
        var (window, index, _, _) = Show();
        var tab = TabsOf(index)[2];
        var center = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), window)!.Value;

        window.MouseMove(center);
        ControlHarness.Settle(window);

        ControlHarness.AssertToken("Raffica.Brush.Surface.DeskHover", tab.Background);
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", tab.Foreground);
    }

    [AvaloniaTheory]
    [InlineData(PaneSide.Left)]
    [InlineData(PaneSide.Right)]
    public void ARotatedTabIsHitAndFocusedAtItsOwnBounds(PaneSide side)
    {
        var (window, index, _, _) = Show(side);
        var tab = TabsOf(index)[1];
        Assert.Null(tab.RenderTransform);
        Assert.Null(index.RenderTransform);

        var center = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), window)!.Value;
        ControlHarness.SettleFrame(window);
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(center));
        Assert.Same(tab, hit.FindAncestorOfType<SideTab>(includeSelf: true));

        // Just inside its upright rectangle, in the padding above the icon, is still the tab (a rotated hit box would miss it).
        var corner = tab.TranslatePoint(new Point(tab.Bounds.Width - 2, tab.Bounds.Height - 2), window)!.Value;
        Assert.Same(tab, ((Visual)window.InputHitTest(corner)!).FindAncestorOfType<SideTab>(includeSelf: true));

        ControlHarness.KeyboardFocus(window, tab);
        Assert.True(tab.IsFocused);
        var layer = AdornerLayer.GetAdornerLayer(tab)!;
        var ring = Assert.Single(layer.Children.OfType<Border>());
        Assert.Same(tab, AdornerLayer.GetAdornedElement(ring));
        var ringOrigin = ring.TranslatePoint(default, layer)!.Value;
        var tabOrigin = tab.TranslatePoint(default, layer)!.Value;
        Assert.Equal(tabOrigin.X - 4, ringOrigin.X, 0.01);
        Assert.Equal(tabOrigin.Y - 4, ringOrigin.Y, 0.01);
        Assert.Equal(tab.Bounds.Width + 8, ring.Bounds.Width, 0.01);
        Assert.Equal(tab.Bounds.Height + 8, ring.Bounds.Height, 0.01);

        var peer = ControlAutomationPeer.CreatePeerForElement(tab);
        Assert.Equal(25, peer.GetBoundingRectangle().Width, 0.01);
        Assert.Equal(tab.Bounds.Height, peer.GetBoundingRectangle().Height, 0.01);
    }

    [AvaloniaTheory]
    [InlineData(PaneSide.Left, -90)]
    [InlineData(PaneSide.Right, 90)]
    public void TheTabsReadInOrderUnrotated(PaneSide side, double angle)
    {
        var (window, index, state, _) = Show(side, current: "comments");

        var peer = ControlAutomationPeer.CreatePeerForElement(index);
        Assert.Equal(AutomationControlType.Tab, peer.GetAutomationControlType());
        Assert.Equal(side == PaneSide.Left ? ShellStrings.SideIndexLeft : ShellStrings.SideIndexRight, peer.GetName());
        Assert.Equal(side == PaneSide.Left ? "Panes on the left" : "Panes on the right", peer.GetName());

        var children = ControlChildren(peer);
        Assert.Equal(["Outline", "Comments", "Changes"], children.Select(c => c.GetName()));
        Assert.All(children, c => Assert.Equal(AutomationControlType.TabItem, c.GetAutomationControlType()));
        var selected = children.Select(c => Assert.IsAssignableFrom<ISelectionItemProvider>(c).IsSelected).ToList();
        Assert.Equal([false, true, false], selected);

        foreach (var tab in TabsOf(index))
        {
            var rotated = ControlHarness.Descendants(tab).OfType<LayoutTransformControl>().Single();
            Assert.Equal(angle, Assert.IsType<RotateTransform>(rotated.LayoutTransform).Angle);
            Assert.Equal(tab.Definition.Label, AutomationProperties.GetName(tab));
        }

        // The selection follows the command's state.
        state.Current = "outline";
        index.RefreshStates();
        Assert.Equal([true, false, false], children.Select(c => ((ISelectionItemProvider)c).IsSelected));

        // Read the tree top down first (a walk from the root repairs stale parents), then ask each tab for its parent: the nearest control element above a tab is the index.
        AssertTabsBelongToTheIndex(peer, ["Outline", "Comments", "Changes"]);

        // Replacing the tabs while the tree has been read leaves the new tabs under the index too, and nothing of the old ones in its children.
        index.Tabs = Tabs(state).Take(2).ToList();
        ControlHarness.Settle(window);
        AssertTabsBelongToTheIndex(peer, ["Outline", "Comments"]);
    }

    // The control view of an element: its children, with the peers that are not control elements (the template's panel) looked through.
    private static List<AutomationPeer> ControlChildren(AutomationPeer peer)
    {
        var found = new List<AutomationPeer>();
        foreach (var child in peer.GetChildren())
        {
            if (child.IsControlElement())
            {
                found.Add(child);
            }
            else
            {
                found.AddRange(ControlChildren(child));
            }
        }

        return found;
    }

    private static void AssertTabsBelongToTheIndex(AutomationPeer indexPeer, string[] names)
    {
        var children = ControlChildren(indexPeer);
        foreach (var child in children)
        {
            _ = ControlChildren(child);
        }

        Assert.Equal(names, children.Select(c => c.GetName()));
        Assert.All(children, c => Assert.Equal(AutomationControlType.TabItem, c.GetAutomationControlType()));
        foreach (var child in children)
        {
            var parent = child.GetParent();
            while (parent is not null && !parent.IsControlElement())
            {
                parent = parent.GetParent();
            }

            Assert.Same(indexPeer, parent);
        }
    }

    [AvaloniaFact]
    public void TheIndexIsOneTabStop()
    {
        var state = new State { Current = "comments" };
        var index = new SideIndex { Side = PaneSide.Left, Tabs = Tabs(state) };
        var before = new Button { Content = "Before" };
        var after = new Button { Content = "After" };
        var column = new StackPanel { Children = { before, index, after } };
        var window = ControlHarness.Show(column, ThemeMode.Light);
        index.RefreshStates();
        ControlHarness.Settle(window);
        var tabs = TabsOf(index);

        before.Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Tab);
        Assert.Same(tabs[1], window.FocusManager!.GetFocusedElement());

        Press(window, PhysicalKey.ArrowDown);
        Assert.Same(tabs[2], window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.ArrowDown);
        Assert.Same(tabs[2], window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.ArrowUp);
        Assert.Same(tabs[1], window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.Home);
        Assert.Same(tabs[0], window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.End);
        Assert.Same(tabs[2], window.FocusManager!.GetFocusedElement());

        // Tab leaves the index in both directions, whichever tab holds the focus.
        Press(window, PhysicalKey.Tab);
        Assert.Same(after, window.FocusManager!.GetFocusedElement());
        after.Focus(NavigationMethod.Tab);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Contains(window.FocusManager!.GetFocusedElement(), tabs);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(before, window.FocusManager!.GetFocusedElement());
    }

    [AvaloniaFact]
    public void TabEntersOnTheFirstTabWhenNoneIsCurrent()
    {
        var state = new State { Current = "none" };
        var index = new SideIndex { Side = PaneSide.Right, Tabs = Tabs(state) };
        var before = new Button { Content = "Before" };
        var window = ControlHarness.Show(new StackPanel { Children = { before, index } }, ThemeMode.Light);
        index.RefreshStates();
        ControlHarness.Settle(window);

        before.Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Tab);

        Assert.Same(TabsOf(index)[0], window.FocusManager!.GetFocusedElement());
    }

    [AvaloniaFact]
    public void ArrowKeysSkipADisabledTab()
    {
        var (window, index, state, _) = Show();
        state.CommentsEnabled = false;
        index.RefreshStates();
        var tabs = TabsOf(index);
        ControlHarness.KeyboardFocus(window, tabs[0]);

        Press(window, PhysicalKey.ArrowDown);

        Assert.Same(tabs[2], window.FocusManager!.GetFocusedElement());
    }

    [AvaloniaFact]
    public void FocusFirstTakesTheCurrentTabElseTheFirstEnabledOne()
    {
        var (window, index, state, _) = Show(current: "changes");

        Assert.True(index.FocusFirst());
        Assert.Same(TabsOf(index)[2], window.FocusManager!.GetFocusedElement());

        state.Current = "none";
        state.CommentsEnabled = true;
        index.RefreshStates();
        Assert.True(index.FocusFirst());
        Assert.Same(TabsOf(index)[0], window.FocusManager!.GetFocusedElement());
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public void EnterRunsTheCommandAndRaisesCommandInvoked(PhysicalKey key)
    {
        var (window, index, state, invoked) = Show();
        var tabs = TabsOf(index);
        ControlHarness.KeyboardFocus(window, tabs[2]);

        Press(window, key);

        Assert.Equal(["changes"], state.Ran);
        Assert.Equal(["review.revisionsPane"], invoked.Select(c => c.Id));
    }

    [AvaloniaFact]
    public void AClickRunsTheCommandOfTheCurrentTabToo()
    {
        var (window, index, state, invoked) = Show();
        var tab = TabsOf(index)[0];
        var center = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), window)!.Value;

        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);

        Assert.Equal(["outline"], state.Ran);
        Assert.Equal(["view.outline"], invoked.Select(c => c.Id));
    }

    [AvaloniaFact]
    public void ADisabledTabShowsItsReason()
    {
        var (_, index, state, invoked) = Show();
        var tabs = TabsOf(index);
        Assert.Null(ToolTip.GetTip(tabs[1]));

        state.CommentsEnabled = false;
        index.RefreshStates();

        Assert.False(tabs[1].IsEnabled);
        Assert.True(ToolTip.GetShowOnDisabled(tabs[1]));
        var tip = Assert.IsType<TooltipContent>(ToolTip.GetTip(tabs[1]));
        Assert.Equal("Comments", tip.Title);
        Assert.Equal("There is no comment pane here.", tip.Description);
        Assert.Equal("There is no comment pane here.", AutomationProperties.GetHelpText(tabs[1]));
        Assert.Empty(invoked);

        state.CommentsEnabled = true;
        index.RefreshStates();

        Assert.True(tabs[1].IsEnabled);
        Assert.Null(ToolTip.GetTip(tabs[1]));
        Assert.Equal(string.Empty, AutomationProperties.GetHelpText(tabs[1]));
    }

    [AvaloniaFact]
    public void AnIndexWithNoTabsIsNotAvailable()
    {
        var index = new SideIndex { Side = PaneSide.Right };

        var item = Assert.IsAssignableFrom<IPaneItem>(index);
        Assert.False(item.IsAvailable);
        Assert.False(index.FocusFirst());
        Assert.Equal("Panes on the right", item.Name);

        // With tabs it is a stop as soon as it is on screen.
        var state = new State();
        index.Tabs = Tabs(state);
        Assert.False(item.IsAvailable);
        var window = ControlHarness.Show(index, ThemeMode.Light);
        Assert.True(item.IsAvailable);

        index.IsVisible = false;
        ControlHarness.Settle(window);
        Assert.False(item.IsAvailable);
        index.IsVisible = true;
        ControlHarness.Settle(window);
        Assert.True(item.IsAvailable);

        index.Tabs = [];
        Assert.False(item.IsAvailable);
    }

    [AvaloniaFact]
    public void ReplacingTheTabsBuildsThemAgain()
    {
        var (window, index, state, _) = Show();
        Assert.Equal(3, TabsOf(index).Count);

        index.Tabs = Tabs(state).Take(2).ToList();
        ControlHarness.Settle(window);

        Assert.Equal(["Outline", "Comments"], TabsOf(index).Select(t => t.Definition.Label));
    }
}
