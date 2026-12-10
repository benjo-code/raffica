using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class RibbonViewTests
{
    internal static (Window Window, AppFrame Frame, RibbonView Ribbon) Show(ThemeMode mode = ThemeMode.Light, bool compact = false)
    {
        var ribbon = new RibbonView { Definition = SampleRibbon.Create(), IsCompact = compact };
        var frame = new AppFrame { TabRow = ribbon.TabRow, Band = ribbon.Band, IsCompact = compact };
        var window = ControlHarness.Show(frame, mode);
        window.Width = 1400;
        ControlHarness.Settle(window);
        return (window, frame, ribbon);
    }

    internal static IEnumerable<RibbonButton> Buttons(RibbonView ribbon) =>
        ControlHarness.Descendants(ribbon.Band).OfType<RibbonButton>();

    internal static RibbonButton ButtonFor(RibbonView ribbon, string id) =>
        Buttons(ribbon).First(b => b.Definition.Id == id);

    private static Button TabButton(RibbonView ribbon, string name) =>
        ribbon.TabRow.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == name);

    internal static IndexTabShape Shape(Control tab, IndexTabPart part) =>
        tab.GetVisualDescendants().OfType<IndexTabShape>().Single(s => s.Part == part);

    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        ControlHarness.Settle(window);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheTabsAreIndexTabsInTheIndexFace(ThemeMode mode)
    {
        var (_, _, ribbon) = Show(mode);
        var active = TabButton(ribbon, "Home");
        var other = TabButton(ribbon, "Insert");

        foreach (var tab in new[] { active, other })
        {
            Assert.Equal("Barlow Semi Condensed", tab.FontFamily.FamilyNames[0]);
            Assert.Equal(16, tab.FontSize);
            Assert.Equal(29, tab.Bounds.Height, 0.01);
            Assert.Equal(14, tab.Padding.Left);
            Assert.Equal(17, tab.Padding.Right);
        }

        Assert.Equal(FontWeight.SemiBold, active.FontWeight);
        ControlHarness.AssertToken("Raffica.Brush.Ink", active.Foreground, "current tab text");
        Assert.Equal(FontWeight.Medium, other.FontWeight);
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", other.Foreground, "tab text");

        // The current tab: the sheet fill, the sheet edge on its left, clipped and right sides and a 2 px accent line along its top (call 11).
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", Shape(active, IndexTabPart.Fill).Fill, "current tab fill");
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", Shape(active, IndexTabPart.Edge).Stroke, "current tab edge");
        Assert.Equal(1, Shape(active, IndexTabPart.Edge).StrokeThickness);
        var top = Shape(active, IndexTabPart.Top);
        ControlHarness.AssertToken("Raffica.Brush.Ink", top.Stroke, "current tab top line");
        Assert.Equal(2, top.StrokeThickness);
        Assert.True(top.IsEffectivelyVisible);

        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(Shape(other, IndexTabPart.Fill).Fill));
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(Shape(other, IndexTabPart.Edge).Stroke));
        Assert.False(Shape(other, IndexTabPart.Top).IsEffectivelyVisible);

        // The ink rule under the row is gone: the current tab joins the band instead.
        Assert.DoesNotContain(ribbon.TabRow.GetVisualDescendants().OfType<Control>(), c => c.Name == "PART_TabRule" || c.Classes.Contains("ribbon-tabrule"));
    }

    [AvaloniaFact]
    public void ATabUnderThePointerTakesTheBoardHover()
    {
        var (window, _, ribbon) = Show();
        var other = TabButton(ribbon, "Insert");
        var active = TabButton(ribbon, "Home");

        window.MouseMove(other.TranslatePoint(new Point(other.Bounds.Width / 2, other.Bounds.Height / 2), window)!.Value);
        ControlHarness.Settle(window);

        ControlHarness.AssertToken("Raffica.Brush.Surface.DeskHover", Shape(other, IndexTabPart.Fill).Fill, "tab hover");
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", other.Foreground, "tab text under the pointer");

        window.MouseMove(active.TranslatePoint(new Point(active.Bounds.Width / 2, active.Bounds.Height / 2), window)!.Value);
        ControlHarness.Settle(window);

        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", Shape(active, IndexTabPart.Fill).Fill, "the current tab keeps the sheet under the pointer");
        ControlHarness.AssertToken("Raffica.Brush.Ink", active.Foreground, "the current tab keeps its text under the pointer");
    }

    [AvaloniaFact]
    public void TheCurrentTabIsJoinedToTheBand()
    {
        // The geometry half; the render (Surface.Band, not Edge.Sheet, at the band's top edge under the tab) follows with the sheet edge of the band (Task 6).
        var (window, frame, ribbon) = Show();
        var active = TabButton(ribbon, "Home");
        var bandRow = ControlHarness.Part<Border>(frame, "PART_BandRow");
        var tabRow = ControlHarness.Part<Border>(frame, "PART_TabRowRow");

        var bandTop = bandRow.TranslatePoint(default, window)!.Value.Y;
        var tabBottom = active.TranslatePoint(new Point(0, active.Bounds.Height), window)!.Value.Y;
        Assert.Equal(bandTop + 1, tabBottom, 0.01);
        Assert.Equal(tabRow.TranslatePoint(new Point(0, tabRow.Bounds.Height), window)!.Value.Y, bandTop, 0.01);
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", active.Background, "current tab fill");
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", Shape(active, IndexTabPart.Fill).Fill, "current tab fill shape");

        // The tab row is drawn above the band row, so the pixel the tab reaches into the band covers the band.
        Assert.True(tabRow.ZIndex > bandRow.ZIndex, $"tab row z {tabRow.ZIndex}, band row z {bandRow.ZIndex}");
    }

    [AvaloniaTheory]
    [InlineData("en", "File")]
    [InlineData("de", "Datei")]
    public void TheFileTabComesFirstAndRaisesFileRequested(string language, string name)
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo(language);
        var ribbon = new RibbonView { Definition = SampleRibbon.Create(), FileTabName = ShellStrings.RibbonFile };
        var frame = new AppFrame { TabRow = ribbon.TabRow, Band = ribbon.Band };
        var window = ControlHarness.Show(frame, ThemeMode.Light);
        window.Width = 1400;
        ControlHarness.Settle(window);
        var requested = 0;
        ribbon.FileRequested += () => requested++;

        var file = ribbon.TabRow.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("file"));
        Assert.Equal(name, AutomationProperties.GetName(file));
        Assert.Equal(name, file.Content);
        var home = ribbon.TabRow.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Tag, ribbon.Definition!.Tabs[0]));
        Assert.True(file.TranslatePoint(default, window)!.Value.X < home.TranslatePoint(default, window)!.Value.X, "File comes first");
        Assert.Equal(home.Bounds.Height, file.Bounds.Height, 0.01);
        ControlHarness.AssertToken("Raffica.Brush.Ink", file.Foreground, "File text");
        Assert.Equal(FontWeight.SemiBold, file.FontWeight);
        Assert.Equal("Barlow Semi Condensed", file.FontFamily.FamilyNames[0]);
        Assert.Equal(16, file.FontSize);
        Assert.True(file.IsTabStop);

        var peer = ControlAutomationPeer.CreatePeerForElement(file);
        Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
        Assert.False(peer is ISelectionItemProvider, "File is not a selection item");
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(Shape(file, IndexTabPart.Fill).Fill));
        Assert.False(Shape(file, IndexTabPart.Top).IsEffectivelyVisible);

        var active = ribbon.ActiveTab;
        Click(window, file);

        Assert.Equal(1, requested);
        Assert.Same(active, ribbon.ActiveTab);
        Assert.DoesNotContain("active", file.Classes);
        Assert.Equal(1, ribbon.TabRow.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("active")));

        // No name, no File tab.
        ribbon.FileTabName = null;
        ControlHarness.Settle(window);
        Assert.DoesNotContain(ribbon.TabRow.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("file"));
    }

    [AvaloniaFact]
    public void FileIsTheFirstStopOfTheTabRowForTheKeyboardAndForAutomation()
    {
        var before = new Button { Content = "Before" };
        var ribbon = new RibbonView { Definition = SampleRibbon.Create(), FileTabName = "File" };
        var frame = new AppFrame { TitleBar = before, TabRow = ribbon.TabRow, Band = ribbon.Band };
        var window = ControlHarness.Show(frame, ThemeMode.Light);
        window.Width = 1400;
        ControlHarness.Settle(window);

        AssertFileFirst("at start");

        // Removed and added again, File is still first.
        ribbon.FileTabName = null;
        ControlHarness.Settle(window);
        ribbon.FileTabName = "File";
        ControlHarness.Settle(window);
        AssertFileFirst("after a remove and a re-add");

        void AssertFileFirst(string when)
        {
            var file = ribbon.FileTab!;
            var home = TabButton(ribbon, "Home");

            ControlHarness.KeyboardFocus(window, before);
            Press(window, PhysicalKey.Tab);
            Assert.True(ReferenceEquals(file, window.FocusManager!.GetFocusedElement()), $"Tab from before the row reaches File first ({when})");
            Press(window, PhysicalKey.Tab);
            Assert.True(ReferenceEquals(home, window.FocusManager!.GetFocusedElement()), $"the next Tab reaches Home ({when})");

            var children = ControlAutomationPeer.CreatePeerForElement(ribbon.TabRow).GetChildren();
            Assert.Same(ControlAutomationPeer.CreatePeerForElement(file), children[0]);
        }
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        ControlHarness.Settle(window);
    }

    [AvaloniaFact]
    public void SwitchingTabsShowsItsGroups()
    {
        var (window, _, ribbon) = Show();
        Assert.Contains(Buttons(ribbon), b => b.Definition.Id == "bold");
        Assert.DoesNotContain(Buttons(ribbon), b => b.Definition.Id == "picture");

        Click(window, TabButton(ribbon, "Insert"));

        Assert.Same(ribbon.Definition!.Tabs[1], ribbon.ActiveTab);
        Assert.Contains(Buttons(ribbon), b => b.Definition.Id == "picture");
        Assert.DoesNotContain(Buttons(ribbon), b => b.Definition.Id == "bold");
        Assert.Contains("active", TabButton(ribbon, "Insert").Classes);
        Assert.DoesNotContain("active", TabButton(ribbon, "Home").Classes);
        Assert.False(Shape(TabButton(ribbon, "Home"), IndexTabPart.Top).IsEffectivelyVisible);
        Assert.True(Shape(TabButton(ribbon, "Insert"), IndexTabPart.Top).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void LargeTileIs60HighAndAtLeast54Wide()
    {
        var (window, frame, ribbon) = Show();
        foreach (var id in new[] { "paste", "find", "clearfmt" })
        {
            var tile = ButtonFor(ribbon, id);
            Assert.Equal(60, tile.Bounds.Height, 0.01);
            Assert.True(tile.Bounds.Width >= 54, $"{id} is {tile.Bounds.Width} wide");
        }

        Assert.True(ButtonFor(ribbon, "paste").TranslatePoint(default, window)!.Value.X < ButtonFor(ribbon, "cut").TranslatePoint(default, window)!.Value.X, "the large command comes first");
        Assert.Equal(92, ControlHarness.Part<Border>(frame, "PART_BandRow").Bounds.Height, 0.5);
    }

    [AvaloniaFact]
    public void SmallButtonIs28High()
    {
        var (_, _, ribbon) = Show();
        foreach (var id in new[] { "bold", "cut", "undo" })
        {
            var button = ButtonFor(ribbon, id);
            Assert.Equal(28, button.Bounds.Height, 0.01);
            Assert.True(button.Bounds.Width >= 24);
        }
    }

    [AvaloniaFact]
    public void OnlyTheDestructiveGroupHasARule()
    {
        var (window, _, ribbon) = Show();
        int Rules() => ControlHarness.Descendants(ribbon.Band).OfType<Border>().Count(b => b.Classes.Contains("ribbon-rule"));

        Assert.Equal(1, Rules());
        var rule = ControlHarness.Descendants(ribbon.Band).OfType<Border>().First(b => b.Classes.Contains("ribbon-rule"));
        Assert.Equal(1, rule.Bounds.Width, 0.01);
        var ruleX = rule.TranslatePoint(default, window)!.Value.X;
        var clearX = ButtonFor(ribbon, "clearfmt").TranslatePoint(default, window)!.Value.X;
        Assert.True(ruleX < clearX, "the rule sits before the destructive group");

        Click(window, TabButton(ribbon, "Review"));
        Assert.Equal(0, Rules());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryCommandHasAnAutomationName(bool compact)
    {
        var (window, _, ribbon) = Show(compact: compact);
        foreach (var tab in ribbon.Definition!.Tabs)
        {
            ribbon.ActiveTab = tab;
            ControlHarness.Settle(window);
            var buttons = ControlHarness.Descendants(ribbon.Band).OfType<Button>().ToList();
            Assert.NotEmpty(buttons);
            foreach (var button in buttons)
            {
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)), $"a button in {tab.Name} has no name");
                if (button is RibbonButton ribbonButton)
                {
                    Assert.Equal(ribbonButton.Definition.Name, AutomationProperties.GetName(button));
                }
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void GroupLabelsAreSentenceCaseIndexFace13pxSemiBoldSecondary(ThemeMode mode)
    {
        var (_, _, ribbon) = Show(mode);
        var labels = ControlHarness.Descendants(ribbon.Band).OfType<TextBlock>().Where(t => t.Classes.Contains("ribbon-group-label")).ToList();

        Assert.Equal(ribbon.ActiveTab!.Groups.Select(g => g.Label), labels.Select(l => l.Text));
        foreach (var label in labels)
        {
            Assert.Equal(13, label.FontSize);
            Assert.Equal(FontWeight.SemiBold, label.FontWeight);
            Assert.Equal("Barlow Semi Condensed", label.FontFamily.FamilyNames[0]);
            ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", label.Foreground, "group label (owner's decision 6: never the primary text colour)");
            Assert.Equal(label.Text![..1].ToUpperInvariant() + label.Text[1..].ToLowerInvariant(), label.Text);
        }
    }

    [AvaloniaFact]
    public void MenuCommandOpensItsItems()
    {
        var (window, _, ribbon) = Show();
        var paste = ButtonFor(ribbon, "paste");
        var flyout = Assert.IsType<MenuFlyout>(paste.Flyout);
        Assert.Equal(["Keep source formatting", "Keep text only"], flyout.Items.OfType<MenuItem>().Select(i => i.Header));

        Click(window, paste);

        Assert.True(flyout.IsOpen);
    }

    [AvaloniaFact]
    public void CommandInvokedRaisesWithTheCommand()
    {
        var (window, _, ribbon) = Show();
        var raised = new List<CommandDefinition>();
        ribbon.CommandInvoked += raised.Add;

        Click(window, ButtonFor(ribbon, "bold"));
        Assert.Equal(["bold"], raised.Select(c => c.Id));

        raised.Clear();
        var item = Assert.IsType<MenuFlyout>(ButtonFor(ribbon, "paste").Flyout).Items.OfType<MenuItem>().First();
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["paste.keep"], raised.Select(c => c.Id));
    }

    [AvaloniaFact]
    public void KeyboardFocusStaysOnTheTabAfterSwitching()
    {
        var (window, _, ribbon) = Show();
        var insert = TabButton(ribbon, "Insert");
        ControlHarness.KeyboardFocus(window, insert);
        Assert.True(insert.IsFocused);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        ControlHarness.Settle(window);

        Assert.Same(ribbon.Definition!.Tabs[1], ribbon.ActiveTab);
        Assert.Same(insert, TabButton(ribbon, "Insert"));
        Assert.True(insert.IsFocused);
        Assert.True(insert.IsEffectivelyVisible);
        Assert.Contains("active", insert.Classes);

        ribbon.IsCompact = true;
        ControlHarness.Settle(window);
        Assert.Same(insert, TabButton(ribbon, "Insert"));
        Assert.True(insert.IsFocused);
    }

    [AvaloniaFact]
    public void ReplacingTheDefinitionRebuildsOnceAndResetsTheActiveTab()
    {
        var (window, _, ribbon) = Show();
        ribbon.ActiveTab = ribbon.Definition!.Tabs[2];
        ControlHarness.Settle(window);

        var fresh = SampleRibbon.Create();
        ribbon.Definition = fresh;
        ControlHarness.Settle(window);

        Assert.Same(fresh.Tabs[0], ribbon.ActiveTab);
        Assert.Contains(Buttons(ribbon), b => b.Definition.Id == "bold");
        Assert.Equal(1, ribbon.TabRow.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("active")));
    }

    [AvaloniaFact]
    public void TheGroupLabelsOfATabSitOnOneBottomRow()
    {
        var (window, _, ribbon) = Show();
        foreach (var tab in ribbon.Definition!.Tabs)
        {
            ribbon.ActiveTab = tab;
            ControlHarness.Settle(window);
            var labels = ControlHarness.Descendants(ribbon.Band).OfType<TextBlock>().Where(t => t.Classes.Contains("ribbon-group-label")).ToList();
            Assert.Equal(tab.Groups.Count, labels.Count);
            var tops = labels.Select(l => l.TranslatePoint(default, window)!.Value.Y).ToList();
            var bottoms = labels.Select((l, i) => tops[i] + l.Bounds.Height).ToList();
            Assert.True(tops.Max() - tops.Min() < 0.5, $"{tab.Name}: the labels sit at different heights: {string.Join(", ", tops.Select(t => $"{t:F1}"))}");
            Assert.True(bottoms.Max() - bottoms.Min() < 0.5, $"{tab.Name}: the labels end at different heights");
        }
    }
}
