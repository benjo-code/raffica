using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>
/// Tabs only (call 8 of milestone 1.3.2): the chevron at the end of the tab row hides the band; a tab then lets the band peek over the
/// document until a command runs, Esc, a click outside the band and the tab row, the focus leaving them or a resize.
/// </summary>
public sealed class RibbonTabsOnlyTests
{
    private sealed record Setup(Window Window, AppFrame Frame, RibbonView Ribbon, Border Document, TextBox Box);

    private static Setup Show(bool compact = false, double width = 1400)
    {
        var ribbon = new RibbonView { Definition = SampleRibbon.Create(), IsCompact = compact };
        var box = new TextBox { VerticalAlignment = VerticalAlignment.Bottom };
        var document = new Border { Background = Brushes.Transparent, Child = box };
        var frame = new AppFrame
        {
            TitleBar = new Border { Height = 10 },
            TabRow = ribbon.TabRow,
            Band = ribbon.Band,
            Document = document,
            IsCompact = compact,
        };
        var window = ControlHarness.Show(frame, ThemeMode.Light);
        window.Width = width;
        window.Height = 600;
        ControlHarness.Settle(window);
        return new Setup(window, frame, ribbon, document, box);
    }

    private static Setup ShowTabsOnly(bool compact = false, double width = 1400)
    {
        var setup = Show(compact, width);
        setup.Ribbon.IsTabsOnly = true;
        ControlHarness.Settle(setup.Window);
        return setup;
    }

    private static Button Chevron(RibbonView ribbon) => ControlHarness.Part<Button>(ribbon.TabRow, "PART_TabsOnly");

    private static Button Tab(RibbonView ribbon, string name) =>
        ribbon.TabRow.GetVisualDescendants().OfType<Button>().First(b => b.Tag is RibbonTabDefinition t && t.Name == name);

    private static Border BandRow(AppFrame frame) => ControlHarness.Part<Border>(frame, "PART_BandRow");

    private static double Top(Window window, Visual visual) => visual.TranslatePoint(default, window)!.Value.Y;

    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        ClickAt(window, centre);
    }

    private static void ClickAt(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        ControlHarness.Settle(window);
    }

    private static void Escape(Window window)
    {
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        ControlHarness.Settle(window);
    }

    private static Setup Peeking(bool compact = false, double width = 1400)
    {
        var setup = ShowTabsOnly(compact, width);
        Click(setup.Window, Tab(setup.Ribbon, "Insert"));
        Assert.True(setup.Ribbon.IsPeeking);
        return setup;
    }

    [AvaloniaFact]
    public void TheChevronSwitchesTabsOnlyAndSaysWhatItDoes()
    {
        var s = Show();
        var raised = new List<bool>();
        s.Ribbon.TabsOnlyChanged += raised.Add;
        var chevron = Chevron(s.Ribbon);

        Assert.Equal(ShellStrings.RibbonTabsOnly, AutomationProperties.GetName(chevron));
        Assert.True(chevron.IsTabStop);
        Assert.True(chevron.Focusable);
        Assert.Equal(24, chevron.Bounds.Width, 0.01);
        Assert.Equal(24, chevron.Bounds.Height, 0.01);
        var tabs = s.Ribbon.TabRow.GetVisualDescendants().OfType<Button>().Where(b => b.Tag is RibbonTabDefinition).ToList();
        Assert.True(chevron.TranslatePoint(default, s.Window)!.Value.X > tabs.Max(t => t.TranslatePoint(new Point(t.Bounds.Width, 0), s.Window)!.Value.X), "the chevron stands after the tabs");
        Assert.Equal(s.Window.Bounds.Width - 8, chevron.TranslatePoint(new Point(chevron.Bounds.Width, 0), s.Window)!.Value.X, 0.5);

        Click(s.Window, chevron);

        Assert.True(s.Ribbon.IsTabsOnly);
        Assert.True(s.Frame.IsTabsOnly);
        Assert.Equal([true], raised);
        Assert.Equal(ShellStrings.RibbonShowBand, AutomationProperties.GetName(chevron));

        Click(s.Window, chevron);

        Assert.False(s.Ribbon.IsTabsOnly);
        Assert.False(s.Frame.IsTabsOnly);
        Assert.Equal([true, false], raised);
        Assert.Equal(ShellStrings.RibbonTabsOnly, AutomationProperties.GetName(chevron));
    }

    [AvaloniaFact]
    public void TheChevronSpeaksGerman()
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
        var s = Show();

        Assert.Equal("Nur die Registerkarten anzeigen", AutomationProperties.GetName(Chevron(s.Ribbon)));
        s.Ribbon.IsTabsOnly = true;
        ControlHarness.Settle(s.Window);
        Assert.Equal("Befehlsleiste anzeigen", AutomationProperties.GetName(Chevron(s.Ribbon)));
    }

    [AvaloniaFact]
    public void SettingTabsOnlyFromTheAppRaisesNoEvent()
    {
        var s = Show();
        var raised = 0;
        s.Ribbon.TabsOnlyChanged += _ => raised++;

        s.Ribbon.IsTabsOnly = true;
        ControlHarness.Settle(s.Window);

        Assert.Equal(0, raised);
        Assert.True(s.Frame.IsTabsOnly);
    }

    [AvaloniaFact]
    public void WithTabsOnlyTheBandRowIsGoneAndNoTabLooksCurrent()
    {
        var s = Show();
        var tabRowBottom = Top(s.Window, s.Ribbon.TabRow) + s.Ribbon.TabRow.Bounds.Height;
        Assert.Equal(tabRowBottom + 92 + 6, Top(s.Window, s.Document), 0.5);

        s.Ribbon.IsTabsOnly = true;
        ControlHarness.Settle(s.Window);

        Assert.False(BandRow(s.Frame).IsEffectivelyVisible);
        Assert.Equal(tabRowBottom, Top(s.Window, s.Document), 0.5);
        Assert.False(s.Ribbon.IsPeeking);

        var home = Tab(s.Ribbon, "Home");
        Assert.Contains("active", home.Classes);
        ControlHarness.AssertToken("Raffica.Brush.Ink", home.Foreground, "the active tab keeps its accent text");
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(RibbonViewTests.Shape(home, IndexTabPart.Fill).Fill));
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(RibbonViewTests.Shape(home, IndexTabPart.Edge).Stroke));
        Assert.False(RibbonViewTests.Shape(home, IndexTabPart.Top).IsEffectivelyVisible);

        s.Ribbon.IsTabsOnly = false;
        ControlHarness.Settle(s.Window);
        Assert.True(BandRow(s.Frame).IsEffectivelyVisible);
        Assert.Equal(tabRowBottom + 92 + 6, Top(s.Window, s.Document), 0.5);
        Assert.True(RibbonViewTests.Shape(home, IndexTabPart.Top).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void AClickOnATabPeeksTheBandOverTheDocument()
    {
        var s = ShowTabsOnly();
        var documentTop = Top(s.Window, s.Document);
        var documentHeight = s.Document.Bounds.Height;

        Click(s.Window, Tab(s.Ribbon, "Insert"));

        Assert.True(s.Ribbon.IsPeeking);
        Assert.True(s.Frame.IsBandPeeking);
        Assert.Same(s.Ribbon.Definition!.Tabs[1], s.Ribbon.ActiveTab);
        var band = BandRow(s.Frame);
        Assert.True(band.IsEffectivelyVisible);
        Assert.Equal(92, band.Bounds.Height, 0.5);
        Assert.Equal(documentTop, Top(s.Window, band), 0.5);
        Assert.Equal(documentTop, Top(s.Window, s.Document), 0.5);
        Assert.Equal(documentHeight, s.Document.Bounds.Height, 0.5);
        Assert.True(band.ZIndex > s.Document.ZIndex && band.ZIndex > ControlHarness.Part<ContentPresenter>(s.Frame, "PART_Document").ZIndex, "the band lies over the document");
        Assert.Contains(RibbonViewTests.Buttons(s.Ribbon), b => b.Definition.Id == "picture" && b.IsEffectivelyVisible);

        // While the band peeks, its tab is joined to it again.
        Assert.True(RibbonViewTests.Shape(Tab(s.Ribbon, "Insert"), IndexTabPart.Top).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TheTabOfThePeekEndsItAndAnotherTabMovesIt()
    {
        var s = Peeking();

        Click(s.Window, Tab(s.Ribbon, "Review"));
        Assert.True(s.Ribbon.IsPeeking);
        Assert.Same(s.Ribbon.Definition!.Tabs[2], s.Ribbon.ActiveTab);

        Click(s.Window, Tab(s.Ribbon, "Review"));
        Assert.False(s.Ribbon.IsPeeking);
        Assert.False(BandRow(s.Frame).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void ThePeekEndsWhenACommandRuns()
    {
        var s = Peeking();
        var picture = RibbonViewTests.ButtonFor(s.Ribbon, "picture");

        Click(s.Window, picture);

        Assert.False(s.Ribbon.IsPeeking);
        Assert.False(s.Frame.IsBandPeeking);
        Assert.False(BandRow(s.Frame).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void EscEndsThePeek()
    {
        var s = Peeking();

        Escape(s.Window);

        Assert.False(s.Ribbon.IsPeeking);
        Assert.False(BandRow(s.Frame).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void EscWithTheFocusInTheBandEndsThePeekAndGivesTheFocusToTheTab()
    {
        var s = Peeking();
        ControlHarness.KeyboardFocus(s.Window, RibbonViewTests.ButtonFor(s.Ribbon, "picture"));
        Assert.True(s.Ribbon.IsPeeking);

        Escape(s.Window);

        Assert.False(s.Ribbon.IsPeeking);
        Assert.True(Tab(s.Ribbon, "Insert").IsFocused);
        Assert.Contains(":focus-visible", Tab(s.Ribbon, "Insert").Classes);
    }

    // A command clicked in the band ends the peek: the focus goes back to the tab as a click puts it, with no keyboard ring.
    [AvaloniaFact]
    public void ACommandClickedInThePeekGivesTheFocusToTheTabWithoutARing()
    {
        var s = Peeking();
        var picture = RibbonViewTests.ButtonFor(s.Ribbon, "picture");

        Click(s.Window, picture);

        Assert.False(s.Ribbon.IsPeeking);
        var insert = Tab(s.Ribbon, "Insert");
        Assert.True(insert.IsFocused);
        Assert.DoesNotContain(":focus-visible", insert.Classes);
    }

    [AvaloniaFact]
    public void AClickOnTheDocumentEndsThePeek()
    {
        var s = Peeking();

        // Below the band, on the bare document.
        var band = BandRow(s.Frame);
        ClickAt(s.Window, new Point(s.Window.Bounds.Width / 2, Top(s.Window, band) + band.Bounds.Height + 40));

        Assert.False(s.Ribbon.IsPeeking);
    }

    [AvaloniaFact]
    public void AClickInTheBandKeepsThePeek()
    {
        var s = Peeking();
        var band = BandRow(s.Frame);

        // On the band itself, between the groups (no command runs).
        ClickAt(s.Window, new Point(s.Window.Bounds.Width - 20, Top(s.Window, band) + 4));

        Assert.True(s.Ribbon.IsPeeking);
    }

    [AvaloniaFact]
    public void FocusLeavingTheBandAndTheTabRowEndsThePeek()
    {
        var s = Peeking();
        ControlHarness.KeyboardFocus(s.Window, RibbonViewTests.ButtonFor(s.Ribbon, "picture"));
        Assert.True(s.Ribbon.IsPeeking);
        ControlHarness.KeyboardFocus(s.Window, Tab(s.Ribbon, "Home"));
        Assert.True(s.Ribbon.IsPeeking);
        ControlHarness.KeyboardFocus(s.Window, Chevron(s.Ribbon));
        Assert.True(s.Ribbon.IsPeeking);

        ControlHarness.KeyboardFocus(s.Window, s.Box);

        Assert.False(s.Ribbon.IsPeeking);
    }

    [AvaloniaFact]
    public void AResizeEndsThePeek()
    {
        var s = Peeking();
        Assert.False(s.Ribbon.IsEffectivelyCompact);

        s.Window.Width = 420;
        ControlHarness.Settle(s.Window);
        ControlHarness.Settle(s.Window);

        Assert.False(s.Ribbon.IsPeeking);
        Assert.False(s.Frame.IsBandPeeking);

        // The next peek follows the new width: the window is too narrow for the full band.
        Click(s.Window, Tab(s.Ribbon, "Home"));
        ControlHarness.Settle(s.Window);
        Assert.True(s.Ribbon.IsPeeking);
        Assert.True(s.Ribbon.IsEffectivelyCompact);
        Assert.Equal(40, BandRow(s.Frame).Bounds.Height, 0.5);

        s.Window.Width = 1400;
        ControlHarness.Settle(s.Window);
        ControlHarness.Settle(s.Window);
        Assert.False(s.Ribbon.IsPeeking);

        // While the band is out of the window, the width still decides: it is right before the next peek, not only after its first layout.
        Assert.False(s.Ribbon.IsEffectivelyCompact);
        Assert.False(s.Frame.IsAutoCompact);
        s.Window.Width = 420;
        ControlHarness.Settle(s.Window);
        Assert.True(s.Ribbon.IsEffectivelyCompact);
        Assert.True(s.Frame.IsAutoCompact);
        s.Window.Width = 1400;
        ControlHarness.Settle(s.Window);
        Assert.False(s.Ribbon.IsEffectivelyCompact);

        Click(s.Window, Tab(s.Ribbon, "Home"));
        ControlHarness.Settle(s.Window);
        Assert.True(s.Ribbon.IsPeeking);
        Assert.False(s.Ribbon.IsEffectivelyCompact);
        Assert.Equal(92, BandRow(s.Frame).Bounds.Height, 0.5);
    }

    [AvaloniaFact]
    public void CompactOnOrOffAndANewDefinitionEndThePeek()
    {
        var s = Peeking();
        s.Ribbon.IsCompact = true;
        ControlHarness.Settle(s.Window);
        Assert.False(s.Ribbon.IsPeeking);
        Assert.True(s.Ribbon.IsEffectivelyCompact);

        Click(s.Window, Tab(s.Ribbon, "Insert"));
        Assert.True(s.Ribbon.IsPeeking);
        s.Ribbon.IsCompact = false;
        ControlHarness.Settle(s.Window);
        Assert.False(s.Ribbon.IsPeeking);
        Assert.False(s.Ribbon.IsEffectivelyCompact);

        // A language switch is a new definition.
        Click(s.Window, Tab(s.Ribbon, "Insert"));
        Assert.True(s.Ribbon.IsPeeking);
        s.Ribbon.Definition = SampleRibbon.Create();
        ControlHarness.Settle(s.Window);
        Assert.False(s.Ribbon.IsPeeking);
        Assert.False(s.Frame.IsBandPeeking);
    }

    [AvaloniaFact]
    public void CompactAppliesInsideThePeek()
    {
        var s = ShowTabsOnly(compact: true);
        var documentTop = Top(s.Window, s.Document);

        Click(s.Window, Tab(s.Ribbon, "Home"));

        Assert.True(s.Ribbon.IsPeeking);
        Assert.True(s.Ribbon.IsEffectivelyCompact);
        Assert.Contains("compact", s.Ribbon.Band.Classes);
        Assert.Equal(40, BandRow(s.Frame).Bounds.Height, 0.5);
        Assert.Equal(documentTop, Top(s.Window, BandRow(s.Frame)), 0.5);
        Assert.Equal(documentTop, Top(s.Window, s.Document), 0.5);
    }

    [AvaloniaFact]
    public void TurningTabsOnlyOffEndsThePeekAndPutsTheBandBackInItsRow()
    {
        var s = Peeking();
        var tabRowBottom = Top(s.Window, s.Ribbon.TabRow) + s.Ribbon.TabRow.Bounds.Height;

        s.Ribbon.IsTabsOnly = false;
        ControlHarness.Settle(s.Window);

        Assert.False(s.Ribbon.IsPeeking);
        Assert.False(s.Frame.IsBandPeeking);
        Assert.Equal(tabRowBottom, Top(s.Window, BandRow(s.Frame)), 0.5);
        Assert.Equal(tabRowBottom + 92 + 6, Top(s.Window, s.Document), 0.5);
    }

    [AvaloniaFact]
    public void PeekAndEndPeekFromCode()
    {
        var s = ShowTabsOnly();

        s.Ribbon.Peek();
        ControlHarness.Settle(s.Window);
        Assert.True(s.Ribbon.IsPeeking);
        Assert.True(BandRow(s.Frame).IsEffectivelyVisible);

        s.Ribbon.EndPeek();
        ControlHarness.Settle(s.Window);
        Assert.False(s.Ribbon.IsPeeking);

        // Without tabs only there is nothing to peek: the band is shown anyway.
        s.Ribbon.IsTabsOnly = false;
        s.Ribbon.Peek();
        Assert.False(s.Ribbon.IsPeeking);
    }

    [AvaloniaFact]
    public void AHeldBandIsReleasedByAPeek()
    {
        var ribbon = new RibbonView { Definition = SampleRibbon.Create(), IsTabsOnly = true };
        ribbon.HoldBand();
        var frame = new AppFrame { TabRow = ribbon.TabRow, Band = ribbon.Band, Document = new Border() };
        var window = ControlHarness.Show(frame, ThemeMode.Light);
        window.Width = 1400;
        ControlHarness.Settle(window);
        Assert.True(frame.IsTabsOnly);

        ribbon.Peek();
        ControlHarness.Settle(window);

        Assert.False(ribbon.IsBandHeld);
        Assert.Contains(RibbonViewTests.Buttons(ribbon), b => b.Definition.Id == "bold" && b.IsEffectivelyVisible);
    }
}
