using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Raffica.Gallery;
using Raffica.Gallery.FrameDemo;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>
/// The band as a sheet (B1 spec 4.3 and 5, item 4; milestone 1.3.2, task 6): 6 px from the window edges and above the document, 92 high with a
/// 1 px sheet edge and radius 3; each group 8 px in from the top and 12 px from its sides, the name on the left of a 22 px row at the bottom
/// with a 20 px slot at its right end for the group digit and the corner arrow; a 1 px rule after every group (call 10).
/// </summary>
public sealed class RibbonBandTests
{
    private const double Inset = 6;

    private static (Window Window, AppFrame Frame, RibbonView Ribbon, Border Document) Show(RibbonDefinition definition, ThemeMode mode = ThemeMode.Light, bool compact = false)
    {
        var ribbon = new RibbonView { Definition = definition, IsCompact = compact };
        var document = new Border();
        var frame = new AppFrame { TitleBar = new Border(), TabRow = ribbon.TabRow, Band = ribbon.Band, Document = document, IsCompact = compact };
        var window = ControlHarness.Show(frame, mode);
        window.Width = 1400;
        window.Height = 600;
        ControlHarness.Settle(window);
        return (window, frame, ribbon, document);
    }

    private static Rect RectOf(Visual visual, Window window) => new(visual.TranslatePoint(default, window)!.Value, visual.Bounds.Size);

    private static StackPanel GroupsPanel(RibbonView ribbon) =>
        (StackPanel)ControlHarness.Part<ScrollViewer>(ribbon.Band, "PART_BandScroll").Content!;

    private static List<Control> Groups(RibbonView ribbon) =>
        GroupsPanel(ribbon).Children.Where(c => c.Classes.Contains("ribbon-group")).ToList();

    private static Control NameRow(Control group) => group.GetVisualDescendants().OfType<Control>().Single(c => c.Classes.Contains("ribbon-group-name"));

    private static TextBlock NameOf(Control group) => group.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("ribbon-group-label"));

    private static Control SlotOf(Control group) => group.GetVisualDescendants().OfType<Control>().Single(c => c.Classes.Contains("ribbon-group-slot"));

    private static IEnumerable<Button> Launchers(RibbonView ribbon) =>
        ribbon.Band.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("ribbon-launcher"));

    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        ControlHarness.Settle(window);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        ControlHarness.Settle(window);
    }

    // A ribbon whose Font group has a corner arrow that runs the Formatting pane command of View; the command can be switched off.
    private sealed class LauncherRibbon
    {
        public LauncherRibbon()
        {
            Pane = new CommandDefinition("pane", "Formatting pane", "Raffica.Icon.PanelRight", "FP", Run: () => Runs++, EnabledWhen: () => Enabled, DisabledReason: () => "No document is open.");
            var size = new CommandDefinition("size", "Font size", "Raffica.Icon.ALargeSmall", "FS", Picker: new PickerDefinition(() => [new PickerItem("11", "11")], _ => { }, Width: 56));
            var home = new RibbonTabDefinition("Home", "H",
            [
                new RibbonGroupDefinition("Clipboard", "1",
                [
                    new CommandDefinition("paste", "Paste", "Raffica.Icon.ClipboardPaste", "V", Size: CommandSize.Large),
                    new CommandDefinition("cut", "Cut", "Raffica.Icon.Scissors", "X"),
                    new CommandDefinition("copy", "Copy", "Raffica.Icon.Copy", "C"),
                ]),
                new RibbonGroupDefinition("Font", "2",
                [
                    size,
                    new CommandDefinition("bold", "Bold", "Raffica.Icon.Bold", "B", IconOnly: true),
                    new CommandDefinition("italic", "Italic", "Raffica.Icon.Italic", "I", IconOnly: true),
                ], Launcher: Pane),
                new RibbonGroupDefinition("Find", "3",
                [
                    new CommandDefinition("find", "Find", "Raffica.Icon.Search", "FD"),
                ]),
            ]);
            var view = new RibbonTabDefinition("View", "W", [new RibbonGroupDefinition("Panes", "1", [Pane])]);
            Definition = new RibbonDefinition([home, view]);
            Definition.Validate();
        }

        public CommandDefinition Pane { get; }

        public RibbonDefinition Definition { get; }

        public bool Enabled { get; set; } = true;

        public int Runs { get; private set; }
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheBandIsASheet(ThemeMode mode)
    {
        var (window, frame, _, document) = Show(SampleRibbon.Create(), mode);
        var sheet = ControlHarness.Part<Border>(frame, "PART_BandRow");
        var rect = RectOf(sheet, window);

        Assert.Equal(Inset, rect.Left, 0.01);
        Assert.Equal(window.Bounds.Width - Inset, rect.Right, 0.01);
        Assert.Equal(92, rect.Height, 0.01);
        Assert.Equal(new Thickness(1), sheet.BorderThickness);
        Assert.Equal(new CornerRadius(3), sheet.CornerRadius);
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", sheet.BorderBrush, "band edge");
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", sheet.Background, "band fill");
        Assert.True(sheet.ClipToBounds, "the band clips its content to its rounded edge");

        // The board shows through 6 px between the band and the document.
        Assert.Equal(rect.Bottom + Inset, RectOf(document, window).Top, 0.01);
        Assert.Equal(36 + 32 + 92 + 6, RectOf(document, window).Top, 0.01);

        frame.IsCompact = true;
        ControlHarness.Settle(window);
        Assert.Equal(40, sheet.Bounds.Height, 0.01);
        Assert.Equal(36 + 32 + 40 + 6, RectOf(document, window).Top, 0.01);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheCurrentTabCoversTheEdgeOfTheBandWhereItJoinsIt(ThemeMode mode)
    {
        // The render half of RibbonViewTests.TheCurrentTabIsJoinedToTheBand: under the current tab the band's top edge is the sheet fill, beside it the sheet edge.
        var (window, frame, ribbon, _) = Show(SampleRibbon.Create(), mode);
        var home = ribbon.TabRow.GetVisualDescendants().OfType<RibbonTabButton>().Single(t => ReferenceEquals(t.Tab, ribbon.ActiveTab));
        var bandTop = (int)Math.Round(RectOf(ControlHarness.Part<Border>(frame, "PART_BandRow"), window).Top);
        var tab = RectOf(home, window);

        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(frame);

        AssertPixel(bitmap, (int)tab.Center.X, bandTop, ControlHarness.Token("Raffica.Brush.Surface.Band"), "under the current tab");
        AssertPixel(bitmap, (int)window.Bounds.Width - 60, bandTop, ControlHarness.Token("Raffica.Brush.Edge.Sheet"), "beside the tabs");
        AssertPixel(bitmap, (int)tab.Right + 20, bandTop, ControlHarness.Token("Raffica.Brush.Edge.Sheet"), "right of the current tab");
    }

    private static void AssertPixel(RenderTargetBitmap bitmap, int x, int y, Color expected, string where)
    {
        var bytes = new byte[4];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(x, y, 1, 1), handle.AddrOfPinnedObject(), 4, 4);
        }
        finally
        {
            handle.Free();
        }

        // The render target's byte order follows the platform: BGRA on Windows and Linux, RGBA on macOS.
        var actual = bitmap.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? Color.FromRgb(bytes[0], bytes[1], bytes[2])
            : Color.FromRgb(bytes[2], bytes[1], bytes[0]);
        Assert.True(
            Math.Abs(actual.R - expected.R) <= 2 && Math.Abs(actual.G - expected.G) <= 2 && Math.Abs(actual.B - expected.B) <= 2,
            $"{where} ({x}, {y}): expected {expected}, drawn {actual}");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBandIsCompactWhenTheSheetIsNarrowerThanTheFullBand(bool tabsOnly)
    {
        // The sheet takes 6 px of board and its 1 px edge on each side: a window 7 px wider than the full band is still too narrow for it,
        // also while tabs only hides the band and the tab row carries the decision.
        var (window, _, ribbon, _) = Show(SampleRibbon.Create());
        var full = GroupsPanel(ribbon).DesiredSize.Width;
        Assert.False(ribbon.IsEffectivelyCompact);
        ribbon.IsTabsOnly = tabsOnly;
        ControlHarness.Settle(window);

        window.Width = Math.Ceiling(full) + 7;
        ControlHarness.Settle(window);
        ControlHarness.Settle(window);
        Assert.True(ribbon.IsEffectivelyCompact, $"a {window.Width} px window holds a {window.Width - 14} px sheet, the full band needs {full:F1}");

        window.Width = Math.Ceiling(full) + 15;
        ControlHarness.Settle(window);
        ControlHarness.Settle(window);
        Assert.False(ribbon.IsEffectivelyCompact, $"a {window.Width} px window holds the full band of {full:F1} px");
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void GroupNamesStandLeft(ThemeMode mode)
    {
        var (window, _, ribbon, _) = Show(SampleRibbon.Create(), mode);
        var groups = Groups(ribbon);
        Assert.Equal(ribbon.ActiveTab!.Groups.Count, groups.Count);
        var inner = RectOf(ribbon.Band, window);

        foreach (var group in groups)
        {
            var box = RectOf(group, window);
            var name = NameOf(group);
            var row = RectOf(NameRow(group), window);

            Assert.Equal(box.Left + 12, RectOf(name, window).Left, 0.01);
            Assert.Equal(22, row.Height, 0.01);
            Assert.Equal(inner.Bottom, row.Bottom, 0.01);
            Assert.Equal(box.Bottom, row.Bottom, 0.01);
            Assert.Equal(inner.Top, box.Top, 0.01);
            Assert.Equal(inner.Height, box.Height, 0.01);
            Assert.True(Math.Abs(RectOf(name, window).Center.Y - row.Center.Y) < 1, $"{name.Text} is centred in its row");

            Assert.Equal("Barlow Semi Condensed", name.FontFamily.FamilyNames[0]);
            Assert.Equal(13, name.FontSize);
            Assert.Equal(FontWeight.SemiBold, name.FontWeight);
            ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", name.Foreground, "group name");
        }
    }

    [AvaloniaFact]
    public void ARuleFollowsEveryGroup()
    {
        var (window, _, ribbon, _) = Show(SampleRibbon.Create());
        foreach (var tab in ribbon.Definition!.Tabs)
        {
            ribbon.ActiveTab = tab;
            ControlHarness.Settle(window);
            var children = GroupsPanel(ribbon).Children;

            Assert.Equal(tab.Groups.Count * 2, children.Count);
            for (var i = 0; i < tab.Groups.Count; i++)
            {
                Assert.Contains("ribbon-group", children[2 * i].Classes);
                var rule = Assert.IsType<Border>(children[(2 * i) + 1]);
                Assert.Contains("ribbon-rule", rule.Classes);
                Assert.Equal(1, rule.Bounds.Width, 0.01);
                Assert.Equal(ribbon.Band.Bounds.Height, rule.Bounds.Height, 0.01);
                Assert.Equal(90, rule.Bounds.Height, 0.01);
                Assert.Equal(RectOf(children[2 * i], window).Right, RectOf(rule, window).Left, 0.01);
                ControlHarness.AssertToken("Raffica.Brush.Rule", rule.Background, $"rule after {tab.Groups[i].Label}");
            }
        }
    }

    [AvaloniaFact]
    public void TilesButtonsAndPickersSitOnTheTwoRows()
    {
        var ribbon = new LauncherRibbon();
        var (window, _, view, _) = Show(ribbon.Definition);
        var band = RectOf(view.Band, window);
        var buttons = view.Band.GetVisualDescendants().OfType<RibbonButton>().ToDictionary(b => b.Definition.Id);
        var picker = view.Band.GetVisualDescendants().OfType<RibbonPicker>().Single();

        var paste = RectOf(buttons["paste"], window);
        Assert.Equal(60, paste.Height, 0.01);
        Assert.True(paste.Width >= 54, $"the tile is {paste.Width} wide");
        Assert.Equal(band.Top + 8, paste.Top, 0.01);

        var cut = RectOf(buttons["cut"], window);
        var copy = RectOf(buttons["copy"], window);
        Assert.Equal(28, cut.Height, 0.01);
        Assert.Equal(28, copy.Height, 0.01);
        Assert.Equal(band.Top + 8, cut.Top, 0.01);
        Assert.Equal(cut.Bottom + 4, copy.Top, 0.01);

        var size = RectOf(picker, window);
        Assert.Equal(28, size.Height, 0.01);
        Assert.Equal(band.Top + 8, size.Top, 0.01);
        Assert.Equal(size.Bottom + 4, RectOf(buttons["bold"], window).Top, 0.01);
        Assert.Equal(28, RectOf(buttons["bold"], window).Height, 0.01);
    }

    [AvaloniaFact]
    public void ALauncherOpensWhatItsCommandOpens()
    {
        var sample = new LauncherRibbon();
        var (window, _, ribbon, _) = Show(sample.Definition);
        var invoked = new List<CommandDefinition>();
        ribbon.CommandInvoked += invoked.Add;

        var launcher = Assert.Single(Launchers(ribbon));
        var font = Groups(ribbon)[1];
        Assert.True(font.IsVisualAncestorOf(launcher), "the arrow belongs to the Font group");

        // 18 px at the right end of the name row, centred in it.
        var box = RectOf(launcher, window);
        var row = RectOf(NameRow(font), window);
        Assert.Equal(18, box.Width, 0.01);
        Assert.Equal(18, box.Height, 0.01);
        Assert.Equal(row.Right, box.Right, 0.01);
        Assert.Equal(row.Center.Y, box.Center.Y, 0.01);

        // Named and explained like its command, a click runs it.
        Assert.Equal(sample.Pane.Name, AutomationProperties.GetName(launcher));
        Assert.Equal(sample.Pane.Name, Assert.IsType<TooltipContent>(ToolTip.GetTip(launcher)).Title);
        Click(window, launcher);
        Assert.Equal(1, sample.Runs);
        Assert.Same(sample.Pane, Assert.Single(invoked));

        // Disabled with its command, with the command's reason.
        sample.Enabled = false;
        ribbon.RefreshCommandStates();
        ControlHarness.Settle(window);
        Assert.False(launcher.IsEnabled);
        Assert.Equal("No document is open.", Assert.IsType<TooltipContent>(ToolTip.GetTip(launcher)).Description);
        Assert.True(ToolTip.GetShowOnDisabled(launcher));
        sample.Enabled = true;
        ribbon.RefreshCommandStates();
        ControlHarness.Settle(window);
        Assert.True(launcher.IsEnabled);

        // Tab reaches it after the group's last command, and leaves it for the next group.
        var italic = RibbonViewTests.ButtonFor(ribbon, "italic");
        ControlHarness.KeyboardFocus(window, italic);
        Press(window, PhysicalKey.Tab);
        Assert.Same(launcher, window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.Tab);
        Assert.Same(RibbonViewTests.ButtonFor(ribbon, "find"), window.FocusManager!.GetFocusedElement());

        // The other groups have none.
        Assert.DoesNotContain(Groups(ribbon)[0].GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("ribbon-launcher"));
    }

    [AvaloniaFact]
    public void NoLauncherInTheCompactBand()
    {
        var sample = new LauncherRibbon();
        var (window, _, ribbon, _) = Show(sample.Definition, compact: true);
        Assert.True(ribbon.IsEffectivelyCompact);
        Assert.Empty(Launchers(ribbon));

        ribbon.IsCompact = false;
        ControlHarness.Settle(window);
        Assert.Single(Launchers(ribbon));
    }

    [AvaloniaFact]
    public void TheGroupDigitStandsInTheSlotAndTheArrowGivesWay()
    {
        var (window, _, ribbon, _) = Show(SampleRibbon.Create());
        var launcher = Assert.Single(Launchers(ribbon));
        Assert.True(launcher.IsEffectivelyVisible);

        ribbon.ShowFieldCodes = true;
        ribbon.FieldCodeTabLetter = "H";
        ControlHarness.Settle(window);

        Assert.False(launcher.IsEffectivelyVisible, "the arrow hides while the digits show");
        foreach (var group in Groups(ribbon))
        {
            var slot = RectOf(SlotOf(group), window);
            Assert.Equal(20, slot.Width, 0.01);
            Assert.True(slot.Left >= RectOf(NameOf(group), window).Right + 4 - 0.5, $"{NameOf(group).Text}: the slot stands 4 px or more after the name");
            Assert.Equal(RectOf(NameRow(group), window).Right, slot.Right, 0.01);
        }

        var offenders = BadgeFit.Find(window, ribbon.Band);
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));

        ribbon.ShowFieldCodes = false;
        ribbon.FieldCodeTabLetter = null;
        ControlHarness.Settle(window);
        Assert.True(launcher.IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void TheGroupIsWideEnoughForItsName(string language)
    {
        var previous = (GalleryStrings.Culture, ShellStrings.Culture);
        var settings = Path.Combine(Path.GetTempPath(), "raffica-band-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            GalleryStrings.Culture = ShellStrings.Culture = CultureInfo.GetCultureInfo(language);
            ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
            var window = new FrameDemoWindow(GalleryOptions.Parse(["--view", "frame", "--lang", language, "--settings-file", settings])) { Width = 2600, Height = 700 };
            window.Show();
            ControlHarness.Settle(window);
            var checkedGroups = 0;
            foreach (var tab in window.Ribbon.Definition!.Tabs)
            {
                window.Ribbon.ActiveTab = tab;
                ControlHarness.Settle(window);
                Assert.False(window.Ribbon.IsEffectivelyCompact, $"{tab.Name} is compact at 2600 px");
                foreach (var group in Groups(window.Ribbon))
                {
                    var box = RectOf(group, window);
                    var name = RectOf(NameOf(group), window);
                    Assert.True(name.Width + 4 + 20 <= box.Width - 24 + 0.5, $"{tab.Name}/{NameOf(group).Text}: the name ({name.Width:F1}) and its slot do not fit the group ({box.Width:F1})");
                    Assert.True(RectOf(SlotOf(group), window).Right <= box.Right - 12 + 0.5, $"{tab.Name}/{NameOf(group).Text}: the slot leaves the group");
                    checkedGroups++;
                }
            }

            Assert.True(checkedGroups > 5, $"only {checkedGroups} groups were checked");
            window.Close();
        }
        finally
        {
            (GalleryStrings.Culture, ShellStrings.Culture) = previous;
            File.Delete(settings);
        }
    }
}
