using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Raffica.Gallery;
using Raffica.Gallery.FrameDemo;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Gallery;

public sealed class FrameDemoTests
{
    /// <summary>A frame demo window on a temporary settings file, in the given language (the previous cultures come back on dispose).</summary>
    private sealed class Demo : IDisposable
    {
        private readonly (CultureInfo Gallery, CultureInfo Shell) _previous = (GalleryStrings.Culture, ShellStrings.Culture);

        public Demo(string lang = "en", ShellSettings? stored = null, params string[] extra)
        {
            GalleryStrings.Culture = ShellStrings.Culture = CultureInfo.GetCultureInfo(lang);
            SettingsPath = Path.Combine(Path.GetTempPath(), "raffica-frame-demo-" + Guid.NewGuid().ToString("N") + ".json");
            if (stored is not null)
            {
                new SettingsStore(SettingsPath).Save(stored);
            }

            ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
            Window = new FrameDemoWindow(GalleryOptions.Parse(["--view", "frame", "--lang", lang, "--settings-file", SettingsPath, .. extra]));
            Window.Show();
            ControlHarness.Settle(Window);
        }

        public FrameDemoWindow Window { get; }

        public string SettingsPath { get; }

        public void Settle() => ControlHarness.Settle(Window);

        public void Click(Control control)
        {
            var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(at, MouseButton.Left);
            Window.MouseUp(at, MouseButton.Left);
            Settle();
        }

        public void CloseAllTabs()
        {
            while (Window.Tabs.Items.Count > 0)
            {
                var count = Window.Tabs.Items.Count;
                var view = Window.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().First();
                Click(ControlHarness.Part<Button>(view, "PART_Close"));
                Assert.True(Window.Tabs.Items.Count < count, "the tab did not close");
            }
        }

        public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Settle();
        }

        public void BareAlt()
        {
            Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
            Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
            Settle();
        }

        /// <summary>Types lower-case letters the way a keyboard does: key down, the text it types, key up.</summary>
        public void TypeLetters(string letters)
        {
            foreach (var c in letters)
            {
                var key = (PhysicalKey)((int)PhysicalKey.A + (c - 'a'));
                Window.KeyPressQwerty(key, RawInputModifiers.None);
                Window.KeyTextInput(c.ToString());
                Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            }

            Settle();
        }

        public void InputOnPage()
        {
            Window.InputTarget.Focus();
            Settle();
        }

        public Visual? Focused => (Visual?)Window.FocusManager!.GetFocusedElement();

        /// <summary>The side tab with the given name of an index.</summary>
        public static SideTab TabOf(SideIndex index, string name) =>
            ControlHarness.Descendants(index).OfType<SideTab>().Single(t => AutomationProperties.GetName(t) == name);

        public static List<SideTab> TabsOf(SideIndex index) => ControlHarness.Descendants(index).OfType<SideTab>().ToList();

        public List<Button> Tiles() =>
            Window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("start-tile")).ToList();

        public void Dispose()
        {
            Window.Close();
            GalleryStrings.Culture = _previous.Gallery;
            ShellStrings.Culture = _previous.Shell;
            File.Delete(SettingsPath);
        }
    }

    [AvaloniaFact]
    public void OpensWithEveryFramePartPresent()
    {
        using var demo = new Demo();
        var window = demo.Window;
        var frame = window.Frame;

        Assert.Equal(36, frame.TitleBar!.Bounds.Height, 0.01);
        Assert.Equal(32, frame.TabRow!.Bounds.Height, 0.01);
        Assert.Equal(92, ControlHarness.Part<Border>(frame, "PART_BandRow").Bounds.Height, 0.01);
        Assert.Equal(26, frame.StatusBar!.Bounds.Height, 0.01);
        Assert.Equal(3, window.Tabs.Items.Count);
        Assert.NotNull(frame.LeftPane);
        Assert.NotNull(frame.RightPane);
        Assert.NotNull(frame.Document);
        Assert.Equal(["Home", "Insert", "Review", "View"], window.Ribbon.Definition!.Tabs.Select(t => t.Name));
        Assert.Same(window.Ribbon.TabRow, frame.TabRow);
        Assert.Same(window.Ribbon.Band, frame.Band);
        Assert.True(window.InputTarget.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TheDrawnTitleBarOwnsTheWindowChrome()
    {
        using var demo = new Demo();

        if (!OperatingSystem.IsMacOS())
        {
            Assert.Equal(WindowDecorations.BorderOnly, demo.Window.WindowDecorations);
            Assert.Equal(3, demo.Window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("caption-button")));
        }

        // The spine label is an input area of the bar, not a drag area.
        var spine = Assert.IsType<TitleBar>(demo.Window.Frame.TitleBar).Spine;
        Assert.Equal(WindowDecorationsElementRole.User, WindowDecorationProperties.GetElementRole(spine));
    }

    [AvaloniaTheory]
    [InlineData("en", "Raffica Gallery: start page", "Ran: ")]
    [InlineData("de", "Raffica Gallery: Startseite", "Ausgeführt: ")]
    public void TheTitleBarShowsTheSpineLabelAndThreeQuickAccessButtons(string lang, string name, string ranPrefix)
    {
        using var demo = new Demo(lang);
        var bar = Assert.IsType<TitleBar>(demo.Window.Frame.TitleBar);

        Assert.Equal(SuiteWord.Write, bar.Spine.Word);
        Assert.Equal(name, bar.Spine.AppName);
        Assert.Equal(name, AutomationProperties.GetName(bar.Spine));
        Assert.Equal(92, bar.Spine.Bounds.Width, 0.01);
        Assert.True(bar.Spine.IsEffectivelyVisible);

        // The three quick-access buttons are the commands of the History group of Home: the very same instances the ribbon holds.
        var history = demo.Window.Ribbon.Definition!.Tabs.Single(t => t.Letter == "H").Groups[0].Commands;
        Assert.Equal(3, history.Count);
        Assert.Equal(history.Count, bar.QuickAccess.Commands.Count);
        for (var i = 0; i < history.Count; i++)
        {
            Assert.Same(history[i], bar.QuickAccess.Commands[i]);
        }

        var buttons = bar.QuickAccess.GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(3, buttons.Count);
        Assert.All(buttons, b =>
        {
            Assert.True(b.IsEffectivelyVisible);
            Assert.Equal(28, b.Bounds.Width, 0.01);
        });
        Assert.Equal(history.Select(c => c.Name), buttons.Select(AutomationProperties.GetName));

        // A button runs its command (the notification names it).
        demo.Click(buttons[1]);
        Assert.Equal(ranPrefix + history[1].Name, Assert.IsType<NotificationBar>(demo.Window.Frame.Notification).Message);
    }

    [AvaloniaTheory]
    [InlineData("en", "File")]
    [InlineData("de", "Datei")]
    public void TheFileTabIsTheFirstTabOfTheRowAndShowsStart(string lang, string name)
    {
        using var demo = new Demo(lang);
        var ribbon = demo.Window.Ribbon;

        Assert.Equal(name, ribbon.FileTabName);
        var file = Assert.IsAssignableFrom<Button>(ribbon.FileTab);
        Assert.True(file.IsEffectivelyVisible);
        Assert.Equal(name, AutomationProperties.GetName(file));
        Assert.DoesNotContain(ribbon.Definition!.Tabs, t => t.Name == name);

        // It is left of the first command tab.
        var home = ribbon.TabRow.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == ribbon.Definition.Tabs[0].Name);
        Assert.True(file.TranslatePoint(default, demo.Window)!.Value.X < home.TranslatePoint(default, demo.Window)!.Value.X);

        // A click shows Start in the document slot and the title bar drops the quick access; the chips stay.
        demo.Click(file);
        Assert.IsType<StartView>(demo.Window.Frame.Document);
        Assert.False(((TitleBar)demo.Window.Frame.TitleBar!).ShowQuickAccess);
        Assert.Equal(3, demo.Window.Tabs.Items.Count);

        // Another chip brings the document back.
        demo.Window.Tabs.Selected = demo.Window.Tabs.Items[1];
        demo.Settle();
        Assert.IsNotType<StartView>(demo.Window.Frame.Document);
        Assert.True(((TitleBar)demo.Window.Frame.TitleBar!).ShowQuickAccess);
        Assert.NotNull(demo.Window.Frame.TabRow);
    }

    [AvaloniaFact]
    public void TheSpineLabelShowsStartToo()
    {
        using var demo = new Demo();

        demo.Click(((TitleBar)demo.Window.Frame.TitleBar!).Spine);

        Assert.IsType<StartView>(demo.Window.Frame.Document);
    }

    [AvaloniaFact]
    public void TheBandHasACornerArrowThatRunsItsCommandAndTheTabRowTheTabsOnlyChevron()
    {
        using var demo = new Demo();
        var home = demo.Window.Ribbon.Definition!.Tabs.Single(t => t.Letter == "H");
        var group = Assert.Single(home.Groups, g => g.Launcher is not null);
        Assert.Contains(group.Launcher, group.Commands);

        var launcher = Assert.Single(demo.Window.Ribbon.Band.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("ribbon-launcher"));
        Assert.True(launcher.IsEffectivelyVisible);
        Assert.Equal(18, launcher.Bounds.Width, 0.01);
        Assert.Equal(18, launcher.Bounds.Height, 0.01);

        demo.Click(launcher);
        Assert.Equal("Ran: " + group.Launcher!.Name, Assert.IsType<NotificationBar>(demo.Window.Frame.Notification).Message);

        var chevron = ControlHarness.Part<Button>(demo.Window.Ribbon.TabRow, "PART_TabsOnly");
        Assert.True(chevron.IsEffectivelyVisible);
        demo.Click(chevron);
        Assert.True(demo.Window.Ribbon.IsTabsOnly);
        Assert.True(new SettingsStore(demo.SettingsPath).Load().TabsOnly);
    }

    [AvaloniaFact]
    public void TheStoredTabsOnlySettingStartsWithoutTheBand()
    {
        using var demo = new Demo(stored: new ShellSettings(TabsOnly: true));

        Assert.True(demo.Window.Ribbon.IsTabsOnly);
    }

    [AvaloniaFact]
    public void CompactOptionGivesA40pxBand()
    {
        using var demo = new Demo(extra: "--compact");

        Assert.Equal(40, ControlHarness.Part<Border>(demo.Window.Frame, "PART_BandRow").Bounds.Height, 0.01);
        Assert.True(demo.Window.Frame.IsCompact);
        Assert.True(demo.Window.Ribbon.IsCompact);
    }

    [AvaloniaFact]
    public void TheStoredCompactSettingStartsCompactToo()
    {
        using var demo = new Demo(stored: new ShellSettings(CompactCommandBar: true));

        Assert.Equal(40, ControlHarness.Part<Border>(demo.Window.Frame, "PART_BandRow").Bounds.Height, 0.01);
        Assert.True(demo.Window.Ribbon.IsCompact);
    }

    [AvaloniaFact]
    public void ClosingTheLastTabShowsTheStartView()
    {
        using var demo = new Demo();
        var frame = demo.Window.Frame;
        Assert.IsNotType<StartView>(frame.Document);

        demo.CloseAllTabs();

        var start = Assert.IsType<StartView>(frame.Document);
        Assert.True(start.IsEffectivelyVisible);

        // The start view sits right under the title bar: the tab row and the band are gone, not blank.
        Assert.Equal(36, start.TranslatePoint(new Point(0, 0), demo.Window)!.Value.Y, 0.01);
        Assert.Null(frame.StatusBar);
        Assert.Null(frame.LeftPane);
        Assert.Null(frame.RightPane);
        Assert.False(demo.Window.NavigationPane.IsOpen);
        Assert.False(demo.Window.DocumentPane.IsOpen);
        Assert.Single(demo.Tiles());

        // The "+" of the title bar opens a document again: the frame is back.
        demo.Click(ControlHarness.Part<Button>(demo.Window.Tabs, "PART_New"));
        Assert.IsNotType<StartView>(frame.Document);
        Assert.NotNull(frame.StatusBar);
        Assert.Equal(26, frame.StatusBar!.Bounds.Height, 0.01);
        Assert.Single(demo.Window.Tabs.Items);
    }

    [AvaloniaFact]
    public void ClosingTheLastTabMovesTheKeyboardFocusIntoTheStartView()
    {
        using var demo = new Demo();
        demo.InputOnPage();

        demo.CloseAllTabs();

        // The tab that held the focus is gone: the first tile takes it, so Tab / Enter work at once.
        Assert.IsType<StartView>(demo.Window.Frame.Document);
        Assert.Same(demo.Tiles()[0], demo.Focused);
    }

    [AvaloniaTheory]
    [InlineData("en", 0, "Requested: new Write document")]
    [InlineData("de", 0, "Angefordert: neues Write-Dokument")]
    public void StartTileRecordsItsRequest(string lang, int tile, string expected)
    {
        using var demo = new Demo(lang);
        demo.CloseAllTabs();

        demo.Click(demo.Tiles()[tile]);

        var bar = Assert.IsType<NotificationBar>(demo.Window.Frame.Notification);
        Assert.Equal(expected, bar.Message);
        Assert.True(bar.IsEffectivelyVisible);

        // Nothing was opened.
        Assert.Empty(demo.Window.Tabs.Items);
        Assert.IsType<StartView>(demo.Window.Frame.Document);
    }

    [AvaloniaFact]
    public void BrowseAndRecentRowsRecordTheirRequestToo()
    {
        using var demo = new Demo();
        demo.CloseAllTabs();

        demo.Click(ControlHarness.Part<Button>(demo.Window, "PART_Open"));
        Assert.Equal("Requested: file dialog", Assert.IsType<NotificationBar>(demo.Window.Frame.Notification).Message);

        var row = demo.Window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("start-row"));
        demo.Click(row);
        Assert.Equal("Requested: open Quarterly report.docx", Assert.IsType<NotificationBar>(demo.Window.Frame.Notification).Message);
        Assert.Empty(demo.Window.Tabs.Items);
    }

    [AvaloniaFact]
    public void RecentFilesCarryTheLocalOffsetSoTheirDatesAreLocal()
    {
        var recent = DemoStart.Recent();

        Assert.NotEmpty(recent);
        Assert.All(recent, file => Assert.Equal(DateTimeOffset.Now.Offset, file.Modified.Offset));
    }

    private static string Requested(Demo demo) => Assert.IsType<NotificationBar>(demo.Window.Frame.Notification).Message!;

    private static List<Button> NavItems(Visual root) =>
        [.. root.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("start-nav-item") && b.IsEffectivelyVisible)];

    private static Button NavItem(Demo demo, string name) =>
        NavItems(demo.Window).Single(b => AutomationProperties.GetName(b) == name);

    private static Button StartRow(Demo demo, string name) =>
        demo.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("start-row") && AutomationProperties.GetName(b) == name);

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void StartShowsTheB1Parts(string lang)
    {
        using var demo = new Demo(lang);
        demo.CloseAllTabs();
        var start = Assert.IsType<StartView>(demo.Window.Frame.Document);
        demo.Settle();

        // Open with the keycap of its shortcut, the Blank tile with its hint, Settings and About at the bottom.
        var open = ControlHarness.Part<Button>(start, "PART_Open");
        Assert.Equal(ShellStrings.StartOpen, AutomationProperties.GetName(open));
        Assert.Equal(KeyNames.Format("Ctrl+O", ShellStrings.Culture), ControlHarness.Part<TextBlock>(start, "PART_OpenKeycap").Text);
        var tile = Assert.Single(demo.Tiles());
        Assert.Equal(ShellStrings.StartBlankDocument, AutomationProperties.GetName(tile));
        Assert.Contains(KeyNames.Format("Ctrl+N", ShellStrings.Culture), tile.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.NotNull(NavItem(demo, ShellStrings.SettingsTitle));
        Assert.NotNull(NavItem(demo, GalleryStrings.StartAbout));

        // The three locations, then three folders of the recent files with their counts.
        Assert.Contains(NavItems(start), b => AutomationProperties.GetName(b) == ShellStrings.StartDocuments);
        Assert.Contains(NavItems(start), b => AutomationProperties.GetName(b) == ShellStrings.StartDesktop);
        Assert.Contains(NavItems(start), b => AutomationProperties.GetName(b) == ShellStrings.StartDownloads);
        var folders = NavItems(start).Where(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Classes.Contains("start-count"))).ToList();
        Assert.Equal(3, folders.Count);
        Assert.All(folders, f => Assert.Equal("3", f.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("start-count")).Text));

        // The Files table holds the three groups, pinned files first.
        var groups = start.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("start-group-name")).Select(t => t.Text).ToList();
        Assert.Equal([ShellStrings.StartGroupPinned, ShellStrings.StartGroupToday, ShellStrings.StartGroupEarlier], groups);
        Assert.Equal(9, start.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("start-row")));
    }

    [AvaloniaFact]
    public void TheDemoListHasTwoPinnedTwoTodayAndFiveEarlierFiles()
    {
        var recent = DemoStart.Recent();
        var today = DateTimeOffset.Now.Date;

        Assert.Equal(9, recent.Count);
        Assert.Equal(2, recent.Count(f => f.Pinned));
        Assert.Equal(2, recent.Count(f => !f.Pinned && f.Modified.Date == today));
        Assert.Equal(5, recent.Count(f => !f.Pinned && f.Modified.Date < today));
        Assert.Equal(recent.Count, recent.Select(f => f.Path).Distinct().Count());
    }

    [AvaloniaFact]
    public void TheDemoPlacesAreTheThreeFoldersAndTheFilesLieUnderThem()
    {
        var places = DemoStart.Places.ResolveAsync().GetAwaiter().GetResult();

        Assert.Equal([StartPlaceKind.Documents, StartPlaceKind.Desktop, StartPlaceKind.Downloads], places.Select(p => p.Kind));
        var recent = DemoStart.Recent();
        Assert.All(recent, f => Assert.True(places.Any(p => f.Folder.StartsWith(p.Path, StringComparison.Ordinal)), f.Folder));
    }

    [AvaloniaFact]
    public void ARowClickAPinTheMenuAndALocationRecordTheirRequestInStart()
    {
        using var demo = new Demo();
        demo.CloseAllTabs();
        var name = DemoStart.Recent().First(f => !f.Pinned).Name;

        demo.Click(StartRow(demo, name));
        Assert.Equal(GalleryStrings.RequestedOpen(name), Requested(demo));

        var pin = StartRow(demo, name).GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("start-file")).GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("start-act"));
        demo.Click(pin);
        Assert.Equal(GalleryStrings.RequestedPin(name), Requested(demo));

        // The demo does what the app would: the file is pinned now, so it stands in the Pinned group and its pin takes it back.
        var pinned = StartRow(demo, name).GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("start-file")).GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("start-act"));
        Assert.Contains("pinned", pinned.Classes);

        demo.Click(NavItem(demo, ShellStrings.StartDocuments));
        var documents = DemoStart.Places.ResolveAsync().GetAwaiter().GetResult().First(p => p.Kind == StartPlaceKind.Documents).Path;
        Assert.Equal(GalleryStrings.RequestedOpenIn(documents), Requested(demo));
        Assert.Empty(demo.Window.Tabs.Items);
    }

    [AvaloniaFact]
    public void TheFilterNarrowsTheRowsOfStart()
    {
        using var demo = new Demo();
        demo.CloseAllTabs();
        var rows = () => demo.Window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("start-row"));
        Assert.Equal(9, rows());

        var filter = demo.Window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Classes.Contains("start-filter"));
        filter.Text = DemoStart.Recent()[0].Name[..5].ToLowerInvariant();
        demo.Settle();

        Assert.InRange(rows(), 1, 8);
        filter.Text = "zzzz-nothing";
        demo.Settle();
        Assert.Equal(0, rows());
    }

    [AvaloniaFact]
    public void SettingsAndAboutOfStartRunTheirCommands()
    {
        using var demo = new Demo();
        demo.CloseAllTabs();

        demo.Click(NavItem(demo, GalleryStrings.StartAbout));
        Assert.Equal(GalleryStrings.RanCommand(GalleryStrings.StartAbout), Requested(demo));

        demo.Click(NavItem(demo, ShellStrings.SettingsTitle));
        Assert.True(demo.Window.Host.IsOpen);
    }

    [AvaloniaFact]
    public void TheStatusBarHasNoSpellingItem()
    {
        using var demo = new Demo();

        var items = demo.Window.Status.Leading.OfType<StatusItem>().ToList();
        Assert.Equal(3, items.Count);
        Assert.DoesNotContain(items, i => i.Command?.Id == "status.spelling");
        Assert.DoesNotContain(items, i => i.IconKey == "Raffica.Icon.SpellCheck");
        Assert.DoesNotContain(items, i => string.Equals(i.Text, GalleryStrings.CmdSpelling, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void CompactWithIndexesAndPanesKeepsEveryPart()
    {
        using var demo = new Demo(extra: "--compact");
        var window = demo.Window;
        var frame = window.Frame;
        Assert.True(window.NavigationPane.IsOpen);
        Assert.True(window.CommentsPane.IsOpen);

        // The chrome above the document is 166 in the full bar and 114 in the compact one: 36 + 32 + 40 + 6.
        var document = window.DocumentPane;
        Assert.Equal(40, ControlHarness.Part<Border>(frame, "PART_BandRow").Bounds.Height, 0.01);
        Assert.Equal(114, document.TranslatePoint(default, window)!.Value.Y, 0.01);

        // Every part is shown, below the chrome and above the status bar, and the five columns neither overlap nor leave the window.
        Control[] columns = [window.LeftIndex, window.NavigationPane, document, window.CommentsPane, window.RightIndex];
        var rects = new List<Rect>();
        foreach (var part in columns)
        {
            Assert.True(part.IsEffectivelyVisible);
            Assert.True(part.Bounds.Width > 0 && part.Bounds.Height > 0);
            var at = part.TranslatePoint(default, window)!.Value;
            rects.Add(new Rect(at, part.Bounds.Size));
            Assert.Equal(114, at.Y, 0.01);
        }

        for (var i = 1; i < rects.Count; i++)
        {
            Assert.True(rects[i - 1].Right <= rects[i].X + 0.01, $"column {i - 1} overlaps column {i}");
        }

        Assert.True(rects[^1].Right <= window.Bounds.Width + 0.01);
        var status = window.Status.TranslatePoint(default, window)!.Value;
        Assert.All(rects, r => Assert.True(r.Bottom <= status.Y + 0.01));
        Assert.Equal(26, window.Status.Bounds.Height, 0.01);
        Assert.Equal(window.ClientSize.Height, status.Y + window.Status.Bounds.Height, 0.01);

        // The title bar, the tab row and the band stand on top of each other without a gap or an overlap.
        Assert.Equal(36, frame.TitleBar!.Bounds.Height, 0.01);
        Assert.Equal(36, frame.TabRow!.TranslatePoint(default, window)!.Value.Y, 0.01);
        Assert.Equal(32, frame.TabRow!.Bounds.Height, 0.01);
        Assert.Equal(68, ControlHarness.Part<Border>(frame, "PART_BandRow").TranslatePoint(default, window)!.Value.Y, 0.01);
        Assert.Equal(3, window.Tabs.Items.Count);
        Assert.NotEmpty(ControlHarness.Descendants(window.LeftIndex).OfType<SideTab>());
        Assert.NotEmpty(ControlHarness.Descendants(window.RightIndex).OfType<SideTab>());
    }

    [AvaloniaFact]
    public void RunningACommandRaisesTheNotification()
    {
        using var demo = new Demo();
        var bold = demo.Window.Ribbon.Definition!.Tabs.Single(t => t.Name == "Home").Groups.SelectMany(g => g.Commands).Single(c => c.Id == "bold");

        bold.Run!();

        Assert.Equal("Ran: Bold", Assert.IsType<NotificationBar>(demo.Window.Frame.Notification).Message);
    }

    [AvaloniaFact]
    public void CtrlKFocusesTheSearchField()
    {
        using var demo = new Demo();
        demo.Window.InputTarget.Focus();
        demo.Settle();

        demo.Window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control);
        demo.Settle();

        var focused = (Visual)demo.Window.FocusManager!.GetFocusedElement()!;
        Assert.True(demo.Window.TitleSearch.IsVisualAncestorOf(focused));
    }

    [AvaloniaFact]
    public void CtrlKDoesNotLeaveAnOpenDialog()
    {
        using var demo = new Demo();
        demo.Window.OpenSettings();
        demo.Settle();
        Assert.True(demo.Window.Host.IsOpen);
        var before = demo.Focused;

        demo.Press(PhysicalKey.K, RawInputModifiers.Control);

        Assert.False(demo.Window.TitleSearch.IsVisualAncestorOf(demo.Focused));
        Assert.Same(before, demo.Focused);
        Assert.True(demo.Window.Host.IsOpen);
    }

    [AvaloniaTheory]
    [InlineData("f6")]
    [InlineData("ctrlk")]
    [InlineData("dialog")]
    public void MovingTheFocusEndsTheFieldCodeModeSoLettersAreTyped(string how)
    {
        using var demo = new Demo();
        var window = demo.Window;
        var home = window.Ribbon.ActiveTab;
        window.InputTarget.Focus();
        demo.Settle();

        demo.BareAlt();
        Assert.True(window.Ribbon.ShowFieldCodes);
        switch (how)
        {
            case "f6":
                // Shift+F6 goes from the page to the left pane and ends the mode; Alt and F6 go back to the document page with its text box.
                demo.Press(PhysicalKey.F6, RawInputModifiers.Shift);
                Assert.True(window.NavigationPane.IsPaneFocused);
                Assert.False(window.Ribbon.ShowFieldCodes);
                demo.BareAlt();
                Assert.True(window.Ribbon.ShowFieldCodes);
                demo.Press(PhysicalKey.F6);
                break;
            case "ctrlk":
                demo.Press(PhysicalKey.K, RawInputModifiers.Control);
                break;
            default:
                window.OpenSettings();
                demo.Settle();
                break;
        }

        Assert.False(window.Ribbon.ShowFieldCodes);
        Assert.Null(window.Status.Hint);
        Assert.Empty(window.GetVisualDescendants().OfType<FieldCodeBadge>());

        // The letters are ordinary characters in whatever has the focus, and no ribbon tab changes.
        demo.TypeLetters("nr");
        Assert.Same(home, window.Ribbon.ActiveTab);
        switch (how)
        {
            case "f6":
                Assert.Equal("nr", window.InputTarget.Text?[^2..]);
                break;
            case "ctrlk":
                Assert.True(window.TitleSearch.IsVisualAncestorOf(demo.Focused));
                Assert.Equal("nr", window.TitleSearch.GetVisualDescendants().OfType<TextBox>().Single().Text);
                break;
            default:
                Assert.True(window.Host.IsOpen);
                break;
        }
    }

    [AvaloniaFact]
    public void F6WalksTheIndexesThePanesTheDocumentAndTheStatusBarAndMarksThem()
    {
        using var demo = new Demo();
        var window = demo.Window;
        IPaneStop[] ring = [window.LeftIndex, window.NavigationPane, window.DocumentPane, window.CommentsPane, window.RightIndex, window.Status];

        var visited = new List<int>();
        for (var i = 0; i < ring.Length; i++)
        {
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            demo.Settle();
            visited.Add(Array.FindIndex(ring, s => s.IsPaneFocused));
        }

        Assert.Equal([0, 1, 2, 3, 4, 5], visited);
        Assert.Equal(ShellStrings.FocusPane(ShellStrings.PaneStatusBar), window.Status.FocusPane);

        // The ring wraps, and a closed pane leaves it.
        window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
        demo.Settle();
        Assert.True(window.LeftIndex.IsPaneFocused);
        demo.Click(Demo.TabOf(window.LeftIndex, "Outline"));
        Assert.False(window.NavigationPane.IsOpen);

        // The click ended the navigation: it goes on from the index that was clicked, and the closed pane is passed over.
        window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
        demo.Settle();
        Assert.False(window.NavigationPane.IsPaneFocused);
        Assert.True(window.DocumentPane.IsPaneFocused);
    }

    [AvaloniaFact]
    public void TheAltFieldCodesWorkAndThePanesCarryTheirCodes()
    {
        using var demo = new Demo();
        Assert.Equal("6", FieldCodeBadge.GetCode(demo.Window.NavigationPane));
        Assert.Equal("7", FieldCodeBadge.GetCode(demo.Window.CommentsPane));
        Assert.Equal("Q", FieldCodeBadge.GetCode(demo.Window.TitleSearch));

        demo.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
        demo.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        demo.Settle();

        Assert.True(demo.Window.Ribbon.ShowFieldCodes);
        Assert.Equal(ShellStrings.FieldCodeHint, demo.Window.Status.Hint);
    }

    [AvaloniaTheory]
    [InlineData("en", "Outline", "Pages", "Comments", "Changes")]
    [InlineData("de", "Gliederung", "Seiten", "Kommentare", "Änderungen")]
    public void BothSideIndexesStandAtTheWindowEdgesWithTheTabsOfTheirPanes(string lang, string outline, string pages, string comments, string changes)
    {
        using var demo = new Demo(lang);
        var window = demo.Window;
        var frame = window.Frame;

        Assert.Same(window.LeftIndex, frame.LeftIndex);
        Assert.Same(window.RightIndex, frame.RightIndex);
        Assert.Equal(PaneSide.Left, window.LeftIndex.Side);
        Assert.Equal(PaneSide.Right, window.RightIndex.Side);
        Assert.Equal(28, window.LeftIndex.Bounds.Width, 0.01);
        Assert.Equal(28, window.RightIndex.Bounds.Width, 0.01);
        Assert.Equal(0, window.LeftIndex.TranslatePoint(default, window)!.Value.X, 0.01);
        Assert.Equal(window.Bounds.Width, window.RightIndex.TranslatePoint(new Point(window.RightIndex.Bounds.Width, 0), window)!.Value.X, 0.01);

        // The panes stand next to their index, 232 and 300 wide.
        Assert.Equal(28, window.NavigationPane.TranslatePoint(default, window)!.Value.X, 0.01);
        Assert.Equal(232, window.NavigationPane.Bounds.Width, 0.01);
        Assert.Equal(300, window.CommentsPane.Bounds.Width, 0.01);
        Assert.Equal(window.RightIndex.TranslatePoint(default, window)!.Value.X, window.CommentsPane.TranslatePoint(new Point(300, 0), window)!.Value.X, 0.01);

        Assert.Equal([outline, pages], Demo.TabsOf(window.LeftIndex).Select(AutomationProperties.GetName));
        Assert.Equal([comments, changes], Demo.TabsOf(window.RightIndex).Select(AutomationProperties.GetName));
        Assert.All(Demo.TabsOf(window.LeftIndex).Concat(Demo.TabsOf(window.RightIndex)), t =>
        {
            Assert.Equal(25, t.Bounds.Width, 0.01);
            Assert.True(t.IsEffectivelyVisible);
        });

        // The pane that is open is the current tab of its side.
        Assert.Equal([true, false], Demo.TabsOf(window.LeftIndex).Select(t => t.IsCurrent));
        Assert.Equal([true, false], Demo.TabsOf(window.RightIndex).Select(t => t.IsCurrent));
    }

    [AvaloniaFact]
    public void AnOpenPaneOnEachSideShowsItsCountItsRowsAndItsFooter()
    {
        using var demo = new Demo();
        var window = demo.Window;

        foreach (var (pane, title, count) in new[] { (window.NavigationPane, "Outline", 4), (window.CommentsPane, "Comments", 2) })
        {
            Assert.True(pane.IsOpen);
            Assert.Equal(title, pane.Title);
            var sheet = Assert.IsAssignableFrom<IPaneSheet>(pane.Content);
            Assert.Equal(count, sheet.Count);
            Assert.Equal(count, pane.Count);
            Assert.Equal(count.ToString(CultureInfo.CurrentCulture), ControlHarness.Part<TextBlock>(pane, "PART_CountText").Text);
            Assert.NotNull(pane.Footer);
            Assert.Equal(38, ControlHarness.Part<Border>(pane, "PART_Header").Bounds.Height, 0.01);
            Assert.Equal(38, ControlHarness.Part<Border>(pane, "PART_Footer").Bounds.Height, 0.01);
            Assert.True(ControlHarness.Part<Border>(pane, "PART_Footer").IsEffectivelyVisible);
            Assert.Equal($"{title}, {count}", ControlAutomationPeer.CreatePeerForElement(pane).GetName());
        }

        // The outline is a list of rows of 28 and its footer has the four heading buttons; the comments footer is the composer.
        var rows = window.NavigationPane.GetVisualDescendants().OfType<ListBoxItem>().ToList();
        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.Equal(28, r.Bounds.Height, 0.01));
        Assert.Equal(4, window.NavigationPane.Footer!.GetVisualDescendants().OfType<Button>().Count());
        Assert.NotNull(window.CommentsPane.Footer!.GetVisualDescendants().OfType<TextBox>().SingleOrDefault());
    }

    [AvaloniaFact]
    public void ATabRunsTheCommandOfItsPaneAndTheCurrentTabClosesIt()
    {
        using var demo = new Demo();
        var window = demo.Window;

        // Another tab of the side swaps the pane: title, count and footer follow, the tabs show which one is current.
        demo.Click(Demo.TabOf(window.LeftIndex, "Pages"));
        Assert.True(window.NavigationPane.IsOpen);
        Assert.Equal("Pages", window.NavigationPane.Title);
        Assert.NotNull(window.NavigationPane.Count);
        Assert.Null(window.NavigationPane.Footer);
        Assert.False(ControlHarness.Part<Border>(window.NavigationPane, "PART_Footer").IsVisible);
        Assert.Equal([false, true], Demo.TabsOf(window.LeftIndex).Select(t => t.IsCurrent));

        // The current tab closes the pane and the slot with it; no tab is current then.
        demo.Click(Demo.TabOf(window.LeftIndex, "Pages"));
        Assert.False(window.NavigationPane.IsOpen);
        Assert.False(window.Frame.IsLeftPaneShown);
        Assert.All(Demo.TabsOf(window.LeftIndex), t => Assert.False(t.IsCurrent));
        Assert.All(Demo.TabsOf(window.LeftIndex), t => Assert.True(t.IsEffectivelyVisible));

        // The header's close button runs the command of the pane that is open, as its tab does.
        demo.Click(Demo.TabOf(window.RightIndex, "Changes"));
        Assert.Equal("Changes", window.CommentsPane.Title);
        Assert.Equal([false, true], Demo.TabsOf(window.RightIndex).Select(t => t.IsCurrent));
        demo.Click(ControlHarness.Part<Button>(window.CommentsPane, "PART_Close"));
        Assert.False(window.CommentsPane.IsOpen);
        Assert.All(Demo.TabsOf(window.RightIndex), t => Assert.False(t.IsCurrent));
    }

    [AvaloniaFact]
    public void TheTabsRunTheVeryCommandsOfThePanesGroupOfTheViewTab()
    {
        using var demo = new Demo();
        var window = demo.Window;
        var view = window.Ribbon.Definition!.Tabs.Single(t => t.Letter == "W").Groups.SelectMany(g => g.Commands).Where(c => c.Id.StartsWith("pane.", StringComparison.Ordinal)).ToList();

        var tabs = window.LeftIndex.Tabs.Concat(window.RightIndex.Tabs).ToList();
        Assert.Equal(4, tabs.Count);
        Assert.Equal(view.Select(c => c.Id), tabs.Select(t => t.Command.Id));
        for (var i = 0; i < tabs.Count; i++)
        {
            Assert.Same(view[i], tabs[i].Command);
        }

        // Running the command from the ribbon does what the tab does, and the tab follows.
        view[1].Run!();
        demo.Settle();
        Assert.Equal("Pages", window.NavigationPane.Title);
        Assert.True(Demo.TabOf(window.LeftIndex, "Pages").IsCurrent);
        Assert.True(view[1].IsChecked);
        Assert.False(view[0].IsChecked);
    }

    [AvaloniaFact]
    public void TheStatusBarHasAnItemThatActsASwitchTrailingItemsAndTheZoomCluster()
    {
        using var demo = new Demo();
        var window = demo.Window;
        var bar = window.Status;
        Assert.Equal(26, bar.Bounds.Height, 0.01);

        // Leading: items with a command, as text.
        var leading = bar.Leading.OfType<StatusItem>().ToList();
        Assert.NotEmpty(leading);
        Assert.Equal("Page 1 of 3", leading[0].Text);
        Assert.All(leading, i => Assert.NotNull(i.Command));
        demo.Click(leading[1]);
        Assert.Equal("Ran: " + leading[1].Command!.Name, Assert.IsType<NotificationBar>(window.Frame.Notification).Message);

        // The page item runs the outline command: it opens the pane that is closed, and closes it again.
        demo.Click(Demo.TabOf(window.LeftIndex, "Outline"));
        Assert.False(window.NavigationPane.IsOpen);
        demo.Click(leading[0]);
        Assert.True(window.NavigationPane.IsOpen);
        Assert.Equal("Outline", window.NavigationPane.Title);

        // The open pane is shown by its tab; the information stays plain.
        Assert.True(leading[0].Command!.IsChecked);
        Assert.All(leading, i => Assert.DoesNotContain("checked", i.Classes));

        // Trailing: the two buttons of a view switch stand together; the one on is the page view.
        var switches = bar.Trailing.OfType<StatusItem>().Where(i => i.Classes.Contains("switch")).ToList();
        Assert.Equal(2, switches.Count);
        Assert.Equal([26, 26], switches.Select(i => i.Bounds.Width));
        Assert.Equal([20, 20], switches.Select(i => i.Bounds.Height));
        Assert.Equal(["Page view", "Writing view"], switches.Select(AutomationProperties.GetName));
        Assert.Equal([true, false], switches.Select(i => i.Classes.Contains("checked")));
        demo.Click(switches[1]);
        Assert.Equal([false, true], switches.Select(i => i.Classes.Contains("checked")));

        // The zoom cluster: the value opens the menu of the app's three commands, and a choice sets the zoom.
        var value = ControlHarness.Part<StatusItem>(bar, "PART_ZoomValue");
        Assert.Equal("100%", value.Text);
        demo.Click(value);
        Assert.Equal(["Actual size", "Fit width", "Fit page"], bar.ZoomMenu!.Items.OfType<MenuItem>().Select(i => i.Header));
        bar.ZoomMenu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == "Fit width").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        demo.Settle();
        Assert.NotEqual("100%", bar.ZoomText);
        Assert.Equal(bar.ZoomText, value.Text);
    }

    [AvaloniaFact]
    public void StartShowsNoIndexAndTheDocumentBringsTheIndexesAndPanesBack()
    {
        using var demo = new Demo();
        var window = demo.Window;
        demo.Click(Demo.TabOf(window.RightIndex, "Changes"));
        demo.Click(Demo.TabOf(window.LeftIndex, "Pages"));

        demo.Click(((TitleBar)window.Frame.TitleBar!).Spine);
        Assert.Null(window.Frame.LeftIndex);
        Assert.Null(window.Frame.RightIndex);
        Assert.Null(window.Frame.StatusBar);

        window.Tabs.Selected = window.Tabs.Items[1];
        demo.Settle();
        Assert.Same(window.LeftIndex, window.Frame.LeftIndex);
        Assert.Same(window.RightIndex, window.Frame.RightIndex);
        Assert.True(window.NavigationPane.IsOpen);
        Assert.Equal("Pages", window.NavigationPane.Title);
        Assert.Equal("Changes", window.CommentsPane.Title);
        Assert.True(window.LeftIndex.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TheSideFieldCodesFocusTheIndexWhileThePaneIsClosed()
    {
        using var demo = new Demo();
        var window = demo.Window;
        demo.Click(Demo.TabOf(window.LeftIndex, "Outline"));
        Assert.False(window.NavigationPane.IsOpen);
        window.InputTarget.Focus();
        demo.Settle();

        demo.BareAlt();
        Assert.Equal("6", FieldCodeBadge.GetCode(window.LeftIndex));
        window.KeyPressQwerty(PhysicalKey.Digit6, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Digit6, RawInputModifiers.None);
        demo.Settle();

        Assert.True(window.LeftIndex.IsPaneFocused);
        Assert.True(window.LeftIndex.IsVisualAncestorOf(demo.Focused));
    }

    [AvaloniaTheory]
    [InlineData("q")]
    [InlineData("6")]
    [InlineData("7")]
    public void QSixAndSevenWorkInTheDemo(string code)
    {
        using var demo = new Demo();
        var window = demo.Window;
        window.InputTarget.Focus();
        demo.Settle();

        demo.BareAlt();
        Assert.True(window.Ribbon.ShowFieldCodes);
        var badges = window.GetVisualDescendants().OfType<FieldCodeBadge>().Select(b => b.Text).ToList();
        Assert.Contains(code.ToUpperInvariant(), badges);

        window.KeyPressQwerty(code == "q" ? PhysicalKey.Q : code == "6" ? PhysicalKey.Digit6 : PhysicalKey.Digit7, RawInputModifiers.None);
        window.KeyReleaseQwerty(code == "q" ? PhysicalKey.Q : code == "6" ? PhysicalKey.Digit6 : PhysicalKey.Digit7, RawInputModifiers.None);
        demo.Settle();

        Assert.False(window.Ribbon.ShowFieldCodes);
        Assert.Empty(window.GetVisualDescendants().OfType<FieldCodeBadge>());
        var target = code switch
        {
            "q" => window.TitleSearch,
            "6" => (Control)window.NavigationPane,
            _ => window.CommentsPane,
        };
        Assert.True(target.IsVisualAncestorOf(demo.Focused));
        if (code != "q")
        {
            Assert.True(code == "6" ? window.NavigationPane.IsPaneFocused : window.CommentsPane.IsPaneFocused);
        }
    }

    [AvaloniaFact]
    public void NoPaneBadgesInTheStartView()
    {
        using var demo = new Demo();
        demo.CloseAllTabs();
        demo.BareAlt();

        // The start view has no ribbon and no panes: nothing starts the mode, so there is nothing to show.
        Assert.False(demo.Window.Ribbon.ShowFieldCodes);
        Assert.Empty(demo.Window.GetVisualDescendants().OfType<FieldCodeBadge>());
        Assert.Null(demo.Window.Status.Hint);
    }

    [AvaloniaFact]
    public void TheFrameDemoWindowIsAtLeast1024PixelsWide()
    {
        using var demo = new Demo();

        Assert.Equal(1024, demo.Window.MinWidth);
    }

    [AvaloniaFact]
    public void CompactStaysInSyncBetweenFrameAndRibbon()
    {
        using var demo = new Demo();

        demo.Window.SetCompact(true);
        demo.Settle();
        Assert.True(demo.Window.Frame.IsCompact);
        Assert.True(demo.Window.Ribbon.IsCompact);
        Assert.Equal(40, ControlHarness.Part<Border>(demo.Window.Frame, "PART_BandRow").Bounds.Height, 0.01);

        demo.Window.SetCompact(false);
        demo.Settle();
        Assert.False(demo.Window.Frame.IsCompact);
        Assert.False(demo.Window.Ribbon.IsCompact);
        Assert.Equal(92, ControlHarness.Part<Border>(demo.Window.Frame, "PART_BandRow").Bounds.Height, 0.01);
    }

    [AvaloniaFact]
    public void SettingsOkAppliesThemeNowAndStoresTheLanguageForTheNextStart()
    {
        using var demo = new Demo("en");
        var window = demo.Window;
        var app = Application.Current!;

        window.OpenSettings();
        demo.Settle();
        Assert.True(window.Host.IsOpen);
        ControlHarness.Part<SegmentedControl>(window, "PART_Theme").SelectedIndex = 1;
        ControlHarness.Part<SelectBox>(window, "PART_Language").SelectedIndex = 0;
        ControlHarness.Part<CheckBox>(window, "PART_Compact").IsChecked = true;
        ControlHarness.Part<CheckBox>(window, "PART_Autosave").IsChecked = false;
        demo.Settle();
        demo.Click(ControlHarness.Part<Button>(window, "PART_Ok"));

        // Theme and compact bar apply now; the language only waits in the file.
        Assert.False(window.Host.IsOpen);
        Assert.Equal(ThemeVariant.Dark, app.ActualThemeVariant);
        Assert.Equal(40, ControlHarness.Part<Border>(window.Frame, "PART_BandRow").Bounds.Height, 0.01);
        Assert.True(window.Ribbon.IsCompact);
        Assert.Equal("en", ShellStrings.Culture.TwoLetterISOLanguageName);
        Assert.Equal("en", GalleryStrings.Culture.TwoLetterISOLanguageName);

        var stored = new SettingsStore(demo.SettingsPath).Load();
        Assert.Equal(new ShellSettings(ThemeMode.Dark, "de", true, false), stored);

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
    }

    [AvaloniaFact]
    public void SettingsCancelChangesAndStoresNothing()
    {
        using var demo = new Demo("en");

        demo.Window.OpenSettings();
        demo.Settle();
        ControlHarness.Part<CheckBox>(demo.Window, "PART_Compact").IsChecked = true;
        demo.Click(ControlHarness.Part<Button>(demo.Window, "PART_Cancel"));

        Assert.False(demo.Window.Host.IsOpen);
        Assert.Equal(92, ControlHarness.Part<Border>(demo.Window.Frame, "PART_BandRow").Bounds.Height, 0.01);
        Assert.False(File.Exists(demo.SettingsPath));
    }

    [AvaloniaFact]
    public void NoUserSettingsAreReadWithSettingsFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "raffica-explicit-" + Guid.NewGuid().ToString("N") + ".json");

        Assert.Equal(path, FrameDemoSettings.StorePath(GalleryOptions.Parse(["--view", "frame", "--settings-file", path])));
        Assert.Equal(path, FrameDemoSettings.StorePath(GalleryOptions.Parse(["--view", "frame", "--settings-file", path, "--measure-startup"])));

        // A measurement run without a settings file touches no file at all.
        var measured = FrameDemoSettings.Open(GalleryOptions.Parse(["--view", "frame", "--measure-startup"]));
        Assert.Null(measured.Store);
        Assert.Equal(new ShellSettings(), measured.Settings);

        // The profile of the user is only the location of an ordinary run.
        Assert.Equal(SettingsStore.DefaultPath("gallery"), FrameDemoSettings.StorePath(GalleryOptions.Parse(["--view", "frame"])));

        // An explicit file is read and nothing else.
        new SettingsStore(path).Save(new ShellSettings(Language: "de"));
        try
        {
            Assert.Equal("de", FrameDemoSettings.Open(GalleryOptions.Parse(["--view", "frame", "--settings-file", path])).Settings.Language);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void StartUsesTheStoredLanguageUnlessLangIsGiven()
    {
        var german = new ShellSettings(Language: "de");
        var english = new ShellSettings(Language: "en");
        var none = new ShellSettings();
        var system = Languages.Resolve(null, CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;

        // --lang wins over the stored setting, the stored setting over the operating system.
        Assert.Equal("en", FrameDemoSettings.ResolveLanguage(GalleryOptions.Parse(["--view", "frame", "--lang", "en"]), german));
        Assert.Equal("de", FrameDemoSettings.ResolveLanguage(GalleryOptions.Parse(["--view", "frame", "--lang", "de"]), english));
        Assert.Equal("de", FrameDemoSettings.ResolveLanguage(GalleryOptions.Parse(["--view", "frame"]), german));
        Assert.Equal("en", FrameDemoSettings.ResolveLanguage(GalleryOptions.Parse(["--view", "frame"]), english));
        Assert.Equal(system, FrameDemoSettings.ResolveLanguage(GalleryOptions.Parse(["--view", "frame"]), none));
    }

    [AvaloniaFact]
    public void StartUsesTheStoredThemeUnlessThemeIsGiven()
    {
        var dark = new ShellSettings(Theme: ThemeMode.Dark);

        Assert.Equal(ThemeMode.Dark, FrameDemoSettings.ResolveTheme(GalleryOptions.Parse(["--view", "frame"]), dark));
        Assert.Equal(ThemeMode.Light, FrameDemoSettings.ResolveTheme(GalleryOptions.Parse(["--view", "frame", "--theme", "light"]), dark));
    }

    [AvaloniaFact]
    public void EveryDemoCommandHasANameAndAUniqueCodePerTab()
    {
        foreach (var lang in new[] { "en", "de" })
        {
            using var demo = new Demo(lang);
            var ribbon = demo.Window.Ribbon.Definition!;

            ribbon.Validate();
            foreach (var tab in ribbon.Tabs)
            {
                foreach (var command in tab.Groups.SelectMany(g => g.Commands).SelectMany(Flatten))
                {
                    Assert.False(string.IsNullOrWhiteSpace(command.Name), $"{lang}/{tab.Name}/{command.Id}: no name");
                    Assert.StartsWith("Raffica.Icon.", command.IconKey);
                    Assert.True(Application.Current!.TryGetResource(command.IconKey, null, out _), $"{command.IconKey}: no such icon");
                }
            }
        }
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void EveryDemoCommandIsReachableThroughItsFieldCode(string lang)
    {
        using var demo = new Demo(lang);
        var ribbon = demo.Window.Ribbon.Definition!;
        var session = new FieldCodeSession(ribbon);
        var run = new List<string>();
        session.CommandRun += command => run.Add(command.Id);

        var reached = 0;
        foreach (var tab in ribbon.Tabs)
        {
            foreach (var command in tab.Groups.SelectMany(g => g.Commands))
            {
                // Each walk starts from a fresh Alt: tab letter, then the code of the command (and of the menu item).
                var paths = command.Items is { } items
                    ? items.Select(item => (Typed: command.FieldCode + item.FieldCode, Expected: item.Id))
                    : [(Typed: command.FieldCode, Expected: command.Id)];
                foreach (var (typed, expected) in paths)
                {
                    run.Clear();
                    session.F10();
                    foreach (var c in tab.Letter + typed)
                    {
                        session.Type(c);
                    }

                    Assert.True(run.SequenceEqual([expected]), $"{lang}/{tab.Name}: '{tab.Letter}{typed}' ran [{string.Join(",", run)}], expected {expected}");
                    Assert.Equal(FieldCodeStage.Off, session.Stage);
                    reached++;
                }
            }
        }

        Assert.True(reached >= 50, $"only {reached} commands were walked");
    }

    [AvaloniaFact]
    public void TheGermanRibbonHasRealGermanNamesAsLongAsTheSpecShows()
    {
        using var demo = new Demo("de");
        var ribbon = demo.Window.Ribbon.Definition!;
        var names = ribbon.Tabs.SelectMany(t => t.Groups.SelectMany(g => g.Commands)).SelectMany(Flatten).Select(c => c.Name).ToList();

        Assert.Equal(["Start", "Einfügen", "Überprüfen", "Ansicht"], ribbon.Tabs.Select(t => t.Name));
        Assert.Contains("Endgültig anwenden", names);
        Assert.Contains("Kompakte Befehlsleiste", names);
        Assert.True(names.Max(n => n.Length) >= "Kompakte Befehlsleiste".Length);

        // The same ribbon in English differs in nearly every name: nothing was left untranslated.
        using var english = new Demo("en");
        var englishNames = english.Window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups.SelectMany(g => g.Commands)).SelectMany(Flatten).Select(c => c.Name).ToList();
        Assert.Equal(englishNames.Count, names.Count);
        Assert.True(names.Zip(englishNames).Count(p => p.First == p.Second) <= 6);
    }

    [AvaloniaFact]
    public void TheRibbonHasMenuCommandsCompactPlacementsAndADestructiveGroup()
    {
        using var demo = new Demo();
        var tabs = demo.Window.Ribbon.Definition!.Tabs;
        var commands = tabs.SelectMany(t => t.Groups.SelectMany(g => g.Commands)).ToList();

        Assert.Contains(commands, c => c.Items is { Count: > 0 });
        Assert.Contains(commands, c => c.Compact == CompactPlacement.Inline);
        Assert.Contains(commands, c => c.Compact == CompactPlacement.Overflow);
        Assert.Contains(tabs.SelectMany(t => t.Groups), g => g.Destructive);
    }

    [AvaloniaFact]
    public void AutomationNamesExistOnEveryControlOfTheFrame()
    {
        using var demo = new Demo();
        Assert.Empty(AutomationNameTests.Unnamed(demo.Window));

        demo.Window.OpenSettings();
        demo.Settle();
        Assert.Empty(AutomationNameTests.Unnamed(demo.Window));
        demo.Window.Host.Close();

        demo.CloseAllTabs();
        Assert.IsType<StartView>(demo.Window.Frame.Document);
        Assert.Empty(AutomationNameTests.Unnamed(demo.Window));
    }

    [AvaloniaFact]
    public void TheInputTargetIsTheTextBoxOfTheDocumentPage()
    {
        using var demo = new Demo();

        Assert.Equal("InputTarget", demo.Window.InputTarget.Name);
        Assert.True(demo.Window.DocumentPane.IsVisualAncestorOf(demo.Window.InputTarget));
        Assert.True(demo.Window.InputTarget.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void TheDocumentParagraphIsSetInCarlito()
    {
        using var demo = new Demo();

        var blocks = demo.Window.DocumentPane.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text?.StartsWith("The third quarter", StringComparison.Ordinal) == true).ToList();
        Assert.Single(blocks);
        Assert.Equal("Carlito", blocks[0].FontFamily.Name);
    }

    private static IEnumerable<CommandDefinition> Flatten(CommandDefinition command) =>
        command.Items is null ? [command] : [command, .. command.Items.SelectMany(Flatten)];
}
