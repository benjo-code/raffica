using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class StartViewTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "start-view-tests");
    private static readonly string Docs = Path.Combine(Root, "Documents");
    private static readonly string Desk = Path.Combine(Root, "Desktop");
    private static readonly string Down = Path.Combine(Root, "Downloads");
    private static readonly string Garden = Path.Combine(Docs, "Garden");
    private static readonly string Other = Path.Combine(Root, "Other");

    private static readonly StartPlace[] AllPlaces =
    [
        new(StartPlaceKind.Documents, Docs),
        new(StartPlaceKind.Desktop, Desk),
        new(StartPlaceKind.Downloads, Down),
    ];

    // a.docx is pinned; b.docx and the two in the documents are from today; c.docx is from this year, d.pdf from last year.
    private static readonly RecentFile[] Files =
    [
        new("a.docx", Docs, Now.AddHours(-1), Pinned: true),
        new("b.docx", Garden, Now.AddHours(-2)),
        new("e.docx", Docs, Now.AddHours(-3)),
        new("c.docx", Desk, Now.AddDays(-3)),
        new("d.pdf", Other, Now.AddDays(-400)),
    ];

    private readonly CultureInfo _previous = ShellStrings.Culture;

    public StartViewTests() => ShellStrings.Culture = CultureInfo.GetCultureInfo("en");

    public void Dispose() => ShellStrings.Culture = _previous;

    private sealed class FakePlaces(params StartPlace[] places) : IStartPlaces
    {
        public int Asked { get; private set; }

        public Task<IReadOnlyList<StartPlace>> ResolveAsync()
        {
            Asked++;
            return Task.FromResult<IReadOnlyList<StartPlace>>(places);
        }
    }

    // A command that counts its runs and can be turned off with a reason.
    private sealed class Probe(string id, string name, string? shortcut)
    {
        public int Runs { get; private set; }

        public bool Enabled { get; set; } = true;

        public CommandDefinition Command => field ??= new CommandDefinition(
            id, name, "Raffica.Icon.File", "X", () => Runs++, Shortcut: shortcut, EnabledWhen: () => Enabled, DisabledReason: () => "Not now");
    }

    private static StartView NewView(IReadOnlyList<RecentFile>? recent, IStartPlaces? places, Probe? open = null, Probe? tile = null) => new()
    {
        Places = places ?? new FakePlaces(AllPlaces),
        Clock = () => Now,
        Zone = TimeZoneInfo.Utc,
        OpenCommand = (open ?? new Probe("open", "Open file", "Ctrl+O")).Command,
        Tiles = [new StartTile("Blank document", (tile ?? new Probe("new", "New document", "Ctrl+N")).Command)],
        Recent = recent,
    };

    private static (Window Window, StartView View) Show(
        IReadOnlyList<RecentFile>? recent = null,
        IStartPlaces? places = null,
        double width = 1280,
        double height = 800,
        ThemeMode mode = ThemeMode.Light,
        Probe? open = null,
        Probe? tile = null)
    {
        var view = NewView(recent ?? Files, places, open, tile);
        var window = ControlHarness.Show(view, mode);
        window.Width = width;
        window.Height = height;
        ControlHarness.Settle(window);
        return (window, view);
    }

    private static List<Button> Buttons(Visual root, string cls) =>
        [.. root.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains(cls) && b.IsEffectivelyVisible)];

    private static List<Button> Rows(StartView view) => Buttons(view, "start-row");

    private static Button Row(StartView view, string name) => Rows(view).Single(r => AutomationProperties.GetName(r) == name);

    private static Border RowOf(Button open) => open.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("start-file"));

    private static Button PinOf(Button open) =>
        RowOf(open).GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("start-act"));

    private static Button MoreOf(Button open) =>
        RowOf(open).GetVisualDescendants().OfType<Button>().Last(b => b.Classes.Contains("start-act"));

    private static Button NavItem(StartView view, string name) =>
        Buttons(view, "start-nav-item").Single(b => AutomationProperties.GetName(b) == name);

    private static void Click(Window window, Control control, MouseButton button = MouseButton.Left)
    {
        ControlHarness.SettleFrame(window);
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, button);
        window.MouseUp(at, button);
        ControlHarness.Settle(window);
    }

    private static void Press(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, modifiers, physical, null);
        ControlHarness.Settle(window);
    }

    private static object? Focused(Window window) => window.FocusManager!.GetFocusedElement();

    private static List<string?> Headers(MenuFlyout menu) => [.. menu.Items.OfType<MenuItem>().Select(i => i.Header as string)];

    private static Point At(Control control, Visual relativeTo) => control.TranslatePoint(default, relativeTo)!.Value;

    [AvaloniaFact]
    public void ThePartsStandAtTheirPlaces()
    {
        var (_, view) = Show();
        var nav = ControlHarness.Part<Border>(view, "PART_Nav");
        Assert.Equal(232, nav.Bounds.Width, 0.01);
        Assert.Equal(new Point(6, 6), At(nav, view));

        Assert.Equal(34, ControlHarness.Part<Button>(view, "PART_Open").Bounds.Height, 0.01);
        var items = Buttons(view, "start-nav-item");
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Equal(32, i.Bounds.Height, 0.01));

        // The sheet is 6 px from the top (the title bar of an app), from the left column and from the right edge, and reaches the bottom.
        var sheet = ControlHarness.Part<Border>(view, "PART_Sheet");
        Assert.Equal(new Point(6 + 232 + 6, 6), At(sheet, view));
        Assert.Equal(view.Bounds.Width - 6, At(sheet, view).X + sheet.Bounds.Width, 0.01);
        Assert.Equal(view.Bounds.Height, At(sheet, view).Y + sheet.Bounds.Height, 0.01);

        // Padded 26 at the top and 36 at the sides, inside its 1 px edge.
        Assert.Equal(new Point(1 + 36, 1 + 26), At(ControlHarness.Part<TextBlock>(view, "PART_NewHeading"), sheet));

        var tile = Buttons(view, "start-tile").Single();
        Assert.Equal(148, tile.Bounds.Width, 0.01);
        var preview = tile.GetVisualDescendants().OfType<Panel>().Single(p => p.Classes.Contains("start-preview"));
        Assert.Equal(new Size(128, 166), preview.Bounds.Size);
        // The preview stands under the heading: the tile's padding is outside the column.
        Assert.Equal(At(ControlHarness.Part<TextBlock>(view, "PART_NewHeading"), view).X, At(preview, view).X, 0.01);

        // Open: the 18 px icon, 9 px, the label.
        var openIcon = ControlHarness.Part<Border>(view, "PART_OpenIcon");
        Assert.Equal(18, openIcon.Bounds.Width, 0.01);
        Assert.Equal(9, At(ControlHarness.Part<TextBlock>(view, "PART_OpenLabel"), view).X - (At(openIcon, view).X + openIcon.Bounds.Width), 0.01);

        // Files: the heading and the filter on one line, 8 above the heads of the table.
        var filter = view.GetVisualDescendants().OfType<TextBox>().Single();
        var top = filter.GetVisualParent<Grid>()!;
        var heads = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("start-heads"));
        Assert.Equal(8, At(heads, view).Y - (At(top, view).Y + top.Bounds.Height), 0.01);
        Assert.Equal(28, heads.Bounds.Height, 0.01);

        var rows = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("start-file")).ToList();
        Assert.Equal(Files.Length, rows.Count);
        Assert.All(rows, r => Assert.Equal(36, r.Bounds.Height, 0.01));
    }

    [AvaloniaTheory]
    [InlineData("en", "Open")]
    [InlineData("de", "Öffnen")]
    public void TheOpenButtonRunsItsCommandAndShowsItsShortcut(string lang, string label)
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo(lang);
        var open = new Probe("open", "Open file", "Ctrl+O");
        var (window, view) = Show(open: open);
        var button = ControlHarness.Part<Button>(view, "PART_Open");
        var keycap = KeyNames.Format("Ctrl+O", ShellStrings.Culture);

        Assert.Equal(label, ControlHarness.Part<TextBlock>(view, "PART_OpenLabel").Text);
        Assert.Equal(label, AutomationProperties.GetName(button));
        Assert.Equal(keycap, ControlHarness.Part<TextBlock>(view, "PART_OpenKeycap").Text);
        Assert.True(ControlHarness.Part<Border>(view, "PART_OpenKeycapBox").IsVisible);
        Assert.Equal(keycap, AutomationProperties.GetAcceleratorKey(button));
        if (lang == "de" && !OperatingSystem.IsMacOS())
        {
            Assert.Equal("Strg+O", keycap);
        }

        Click(window, button);
        Assert.Equal(1, open.Runs);

        // A command that cannot run is off, with its reason.
        open.Enabled = false;
        view.RefreshStates();
        Assert.False(button.IsEnabled);
        Assert.Equal("Not now", AutomationProperties.GetHelpText(button));

        // No command: no button.
        view.OpenCommand = null;
        Assert.False(button.IsVisible);
    }

    [AvaloniaFact]
    public void ATileRunsItsCommandAndShowsItsShortcut()
    {
        var tileCommand = new Probe("new", "New document", "Ctrl+N");
        var (window, view) = Show(tile: tileCommand);
        var tile = Buttons(view, "start-tile").Single();
        var texts = tile.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        var shortcut = KeyNames.Format("Ctrl+N", ShellStrings.Culture);

        Assert.Equal(["Blank document", shortcut], texts);
        Assert.Equal("Blank document", AutomationProperties.GetName(tile));
        Assert.Equal(shortcut, AutomationProperties.GetAcceleratorKey(tile));

        Click(window, tile);
        Assert.Equal(1, tileCommand.Runs);

        tileCommand.Enabled = false;
        view.RefreshStates();
        Assert.False(tile.IsEnabled);
        Click(window, tile);
        Assert.Equal(1, tileCommand.Runs);
    }

    [AvaloniaFact]
    public void NoTilesNoNewSection()
    {
        var (window, view) = Show();
        Assert.True(ControlHarness.Part<Control>(view, "PART_New").IsVisible);

        view.Tiles = [];
        ControlHarness.Settle(window);

        Assert.False(ControlHarness.Part<Control>(view, "PART_New").IsVisible);
        Assert.Empty(Buttons(view, "start-tile"));
    }

    [AvaloniaFact]
    public void SettingsAndAboutRunTheirCommands()
    {
        var settings = new Probe("settings", "Settings", null);
        var about = new Probe("about", "About Raffica Write", null);
        var (window, view) = Show();
        view.SettingsCommand = settings.Command;
        view.AboutCommand = about.Command;
        ControlHarness.Settle(window);

        var end = ControlHarness.Part<StackPanel>(view, "PART_NavEnd").Children.OfType<Button>().ToList();
        Assert.Equal(["Settings", "About Raffica Write"], end.Select(b => AutomationProperties.GetName(b)));
        Assert.Equal(
            ["Settings", "About Raffica Write"],
            end.Select(b => b.GetVisualDescendants().OfType<TextBlock>().First().Text));

        Click(window, end[0]);
        Click(window, end[1]);
        Assert.Equal((1, 1), (settings.Runs, about.Runs));

        about.Enabled = false;
        view.RefreshStates();
        Assert.False(end[1].IsEnabled);
    }

    [AvaloniaFact]
    public void ALocationRaisesOpenInWithItsFolder()
    {
        var (window, view) = Show();
        var asked = new List<string>();
        view.OpenInRequested += asked.Add;

        Click(window, NavItem(view, "Desktop"));
        Click(window, NavItem(view, "Downloads"));

        Assert.Equal([Desk, Down], asked);
        Assert.Equal(Docs, AutomationProperties.GetHelpText(NavItem(view, "Documents")));
    }

    [AvaloniaFact]
    public void AnUnresolvedPlaceIsLeftOut()
    {
        var (_, view) = Show(places: new FakePlaces(AllPlaces[0], AllPlaces[1]));
        Assert.True(NavItem(view, "Documents").IsVisible);
        Assert.True(NavItem(view, "Desktop").IsVisible);
        Assert.DoesNotContain(Buttons(view, "start-nav-item"), b => AutomationProperties.GetName(b) == "Downloads");

        // No place at all: no heading either.
        var (_, none) = Show(places: new FakePlaces());
        Assert.False(ControlHarness.Part<TextBlock>(none, "PART_LocationsHeading").IsVisible);
        Assert.DoesNotContain(ControlHarness.Part<StackPanel>(none, "PART_Locations").Children.OfType<Button>(), b => b.IsVisible);

        // Before the list has loaded the places are not asked for; the first click on a location asks and then opens it.
        var places = new FakePlaces(AllPlaces);
        var view2 = NewView(recent: null, places);
        var window = ControlHarness.Show(view2, ThemeMode.Light);
        var asked = new List<string>();
        view2.OpenInRequested += asked.Add;
        Assert.Equal(0, places.Asked);
        Assert.False(view2.PlacesResolved);

        Click(window, NavItem(view2, "Documents"));
        Assert.Equal(1, places.Asked);
        Assert.Equal([Docs], asked);
    }

    // The places arrive when the test says so.
    private sealed class LatePlaces : IStartPlaces
    {
        private readonly TaskCompletionSource<IReadOnlyList<StartPlace>> _answer = new();

        public Task<IReadOnlyList<StartPlace>> ResolveAsync() => _answer.Task;

        public void Arrive() => _answer.SetResult(AllPlaces);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALocationClickedBeforeThePlacesArriveOpensOnlyWhileStartIsOnShow(bool stillShown)
    {
        var places = new LatePlaces();
        var view = NewView(recent: null, places);
        var window = ControlHarness.Show(view, ThemeMode.Light);
        var asked = new List<string>();
        view.OpenInRequested += asked.Add;

        Click(window, NavItem(view, "Documents"));
        Assert.Empty(asked);

        if (!stillShown)
        {
            view.IsVisible = false;
        }

        places.Arrive();
        ControlHarness.Settle(window);

        Assert.Equal(stillShown ? [Docs] : [], asked);
    }

    [AvaloniaFact]
    public void ALocationClickedBeforeThePlacesArriveIsDroppedWhenTheViewLeavesTheTree()
    {
        var places = new LatePlaces();
        var view = NewView(recent: null, places);
        var window = ControlHarness.Show(view, ThemeMode.Light);
        var asked = new List<string>();
        view.OpenInRequested += asked.Add;

        Click(window, NavItem(view, "Documents"));
        window.Content = null;
        ControlHarness.Settle(window);
        window.Content = view;
        ControlHarness.Settle(window);
        places.Arrive();
        ControlHarness.Settle(window);

        Assert.Empty(asked);
    }

    [AvaloniaFact]
    public void TheFoldersOfRecentFilesShowTheirCounts()
    {
        var (window, view) = Show();
        var asked = new List<string>();
        view.OpenInRequested += asked.Add;
        var folders = ControlHarness.Part<StackPanel>(view, "PART_Folders").Children.OfType<Button>().ToList();

        // Documents holds two entries and comes first; the others one each, newest first.
        Assert.Equal(
            ["Documents (2)", "Garden (1)", "Desktop (1)", "Other (1)"],
            folders.Select(b => AutomationProperties.GetName(b)));
        var counts = folders[0].GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("start-count")).Select(t => t.Text);
        Assert.Equal(["2"], counts);
        Assert.True(ControlHarness.Part<TextBlock>(view, "PART_FoldersHeading").IsVisible);
        Assert.Equal(ShellStrings.StartRecentFolders, ControlHarness.Part<TextBlock>(view, "PART_FoldersHeading").Text);
        Assert.True(ControlHarness.Part<Control>(view, "PART_FoldersRule").IsVisible);

        Click(window, folders[1]);
        Assert.Equal([Garden], asked);

        // With no files the heading and the rule go with the folders.
        view.Recent = [];
        ControlHarness.Settle(window);
        Assert.Empty(ControlHarness.Part<StackPanel>(view, "PART_Folders").Children);
        Assert.False(ControlHarness.Part<TextBlock>(view, "PART_FoldersHeading").IsVisible);
        Assert.False(ControlHarness.Part<Control>(view, "PART_FoldersRule").IsVisible);
    }

    [AvaloniaFact]
    public void ThePinButtonPinsAndUnpins()
    {
        var (window, view) = Show();
        var requests = new List<(string, bool)>();
        view.PinRequested += (file, pin) => requests.Add((file.Name, pin));

        var pinA = PinOf(Row(view, "a.docx"));
        var pinB = PinOf(Row(view, "b.docx"));
        Assert.Equal("Unpin a.docx", AutomationProperties.GetName(pinA));
        Assert.Equal("Pin b.docx", AutomationProperties.GetName(pinB));
        Assert.False(pinA.IsTabStop);
        Assert.Contains("pinned", pinA.Classes);
        Assert.DoesNotContain("pinned", pinB.Classes);

        Click(window, pinA);
        Click(window, pinB);
        Assert.Equal([("a.docx", false), ("b.docx", true)], requests);

        // The app pins: the rows follow the list, and the pin of the pinned file is filled.
        view.Recent = [.. Files.Select(f => f.Name == "b.docx" ? f with { Pinned = true } : f)];
        ControlHarness.Settle(window);
        var pinned = PinOf(Row(view, "b.docx"));
        Assert.Equal("Unpin b.docx", AutomationProperties.GetName(pinned));
        Assert.NotNull(pinned.GetVisualDescendants().OfType<StrokeIcon>().Single().Fill);

        ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
        view.Recent = [.. Files];
        ControlHarness.Settle(window);
        Assert.Equal("a.docx nicht mehr anheften", AutomationProperties.GetName(PinOf(Row(view, "a.docx"))));
        Assert.Equal("b.docx anheften", AutomationProperties.GetName(PinOf(Row(view, "b.docx"))));
    }

    [AvaloniaFact]
    public void TheTwentyFirstPinIsDisabledWithItsReason()
    {
        var files = Enumerable.Range(1, StartView.MaxPinned)
            .Select(i => new RecentFile($"p{i}.docx", Docs, Now.AddMinutes(-i), Pinned: true))
            .Append(new RecentFile("free.docx", Docs, Now.AddDays(-1)))
            .ToList();
        var (window, view) = Show(files);
        var requests = 0;
        view.PinRequested += (_, _) => requests++;

        var pin = PinOf(Row(view, "free.docx"));
        Assert.False(pin.IsEnabled);
        Assert.Equal(ShellStrings.StartPinLimit, AutomationProperties.GetHelpText(pin));
        Click(window, pin);
        Assert.Equal(0, requests);

        // Unpinning is never refused, and the menu says the same as the button.
        Assert.True(PinOf(Row(view, "p1.docx")).IsEnabled);
        Row(view, "free.docx").Focus(NavigationMethod.Tab);
        Press(window, Key.Apps, PhysicalKey.ContextMenu);
        var pinItem = view.OpenMenu!.Items.OfType<MenuItem>().ElementAt(1);
        Assert.Equal(ShellStrings.StartMenuPin, pinItem.Header);
        Assert.False(pinItem.IsEnabled);
        Assert.Equal(ShellStrings.StartPinLimit, AutomationProperties.GetHelpText(pinItem));
        Assert.Equal("At most 20 files can be pinned.", ShellStrings.StartPinLimit);
    }

    [AvaloniaFact]
    public void TheMoreMenuHasOpenPinOpenFolderRemove()
    {
        var (window, view) = Show();
        var opened = new List<string>();
        var pins = new List<(string, bool)>();
        var folders = new List<string>();
        var removed = new List<string>();
        view.OpenRequested += f => opened.Add(f.Name);
        view.PinRequested += (f, p) => pins.Add((f.Name, p));
        view.OpenFolderRequested += f => folders.Add(f.Name);
        view.RemoveRequested += f => removed.Add(f.Name);
        Assert.Equal(0, view.MenusMade);

        // More: below the button.
        var b = Row(view, "b.docx");
        Assert.Equal("More for b.docx", AutomationProperties.GetName(MoreOf(b)));
        Assert.False(MoreOf(b).IsTabStop);
        Click(window, MoreOf(b));
        var menu = view.OpenMenu;
        Assert.NotNull(menu);
        Assert.Equal(1, view.MenusMade);
        Assert.Equal(["Open", "Pin", "Open folder", "Remove from the list"], Headers(menu!));

        var items = menu!.Items.OfType<MenuItem>().ToList();
        foreach (var item in items)
        {
            if (view.OpenMenu is null)
            {
                Click(window, MoreOf(Row(view, "b.docx")));
            }

            item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            view.OpenMenu?.Hide();
            ControlHarness.Settle(window);
        }

        Assert.Equal(["b.docx"], opened);
        Assert.Equal([("b.docx", true)], pins);
        Assert.Equal(["b.docx"], folders);
        Assert.Equal(["b.docx"], removed);
        Assert.Equal(1, view.MenusMade);

        // The Menu key and Shift+F10 on the row, and a right click on it.
        var a = Row(view, "a.docx");
        a.Focus(NavigationMethod.Tab);
        Press(window, Key.Apps, PhysicalKey.ContextMenu);
        Assert.Equal(["Open", "Unpin", "Open folder", "Remove from the list"], Headers(view.OpenMenu!));
        Assert.Equal(2, view.MenusMade);
        Press(window, Key.Escape, PhysicalKey.Escape);
        Assert.Null(view.OpenMenu);

        Press(window, Key.F10, PhysicalKey.F10, RawInputModifiers.Shift);
        Assert.NotNull(view.OpenMenu);
        Assert.Equal(2, view.MenusMade);
        Press(window, Key.Escape, PhysicalKey.Escape);

        Click(window, Row(view, "c.docx"), MouseButton.Right);
        Assert.NotNull(view.OpenMenu);
        Assert.Equal(3, view.MenusMade);
        Press(window, Key.Escape, PhysicalKey.Escape);
        Assert.Same(Row(view, "c.docx"), Focused(window));

        Click(window, MoreOf(Row(view, "c.docx")));

        // A rebuild of the rows closes the menu.
        view.Recent = [.. Files];
        ControlHarness.Settle(window);
        Assert.Null(view.OpenMenu);
    }

    [AvaloniaFact]
    public void NothingOfTheFilesPartIsBuiltBeforeItIsShownAndLoaded()
    {
        // Not loaded: nothing.
        var places = new FakePlaces(AllPlaces);
        var view = NewView(recent: null, places);
        var window = ControlHarness.Show(view, ThemeMode.Light);
        ControlHarness.Settle(window);
        Assert.Equal((0, 0, false), (view.FilesBuildCount, view.RowBuildCount, view.PlacesResolved));
        Assert.Equal(0, places.Asked);
        Assert.Null(ControlHarness.Part<ContentControl>(view, "PART_Files").Content);

        // Loaded but detached: nothing.
        window.Content = null;
        view.Recent = Files;
        ControlHarness.Settle(window);
        Assert.Equal((0, 0, false), (view.FilesBuildCount, view.RowBuildCount, view.PlacesResolved));

        // Hidden: nothing either.
        view.IsVisible = false;
        window.Content = view;
        ControlHarness.Settle(window);
        Assert.Equal((0, 0, false), (view.FilesBuildCount, view.RowBuildCount, view.PlacesResolved));

        // Shown and loaded: one build, one dispatcher turn later.
        view.IsVisible = true;
        Assert.Equal(0, view.FilesBuildCount);
        ControlHarness.Settle(window);
        Assert.Equal((1, 1, true), (view.FilesBuildCount, view.RowBuildCount, view.PlacesResolved));
        Assert.Equal(1, places.Asked);
        Assert.Equal(Files.Length, Rows(view).Count);

        // Attached again: still one.
        window.Content = null;
        ControlHarness.Settle(window);
        window.Content = view;
        ControlHarness.Settle(window);
        Assert.Equal(1, view.FilesBuildCount);
        Assert.Equal(1, places.Asked);
    }

    [AvaloniaTheory]
    [InlineData("en", "Files you open appear here.")]
    [InlineData("de", "Hier erscheinen die Dateien, die Sie öffnen.")]
    public void EmptyListShowsOneLine(string lang, string line)
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo(lang);
        var (window, view) = Show(recent: []);
        var texts = VisibleTexts(view);

        Assert.Contains(line, texts);
        Assert.Empty(Rows(view));
        Assert.DoesNotContain(ShellStrings.StartColumnName, texts);
        Assert.False(view.GetVisualDescendants().OfType<TextBox>().Single().IsVisible);

        view.Recent = Files;
        ControlHarness.Settle(window);
        Assert.DoesNotContain(line, VisibleTexts(view));
        Assert.Equal(Files.Length, Rows(view).Count);
    }

    private static List<string?> VisibleTexts(Visual root) =>
        [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];

    [AvaloniaFact]
    public void TheFilterNarrowsTheRows()
    {
        var (window, view) = Show();
        var filter = view.GetVisualDescendants().OfType<TextBox>().Single();
        Assert.Equal("Filter by name or folder", AutomationProperties.GetName(filter));
        Assert.Equal("Filter by name or folder", filter.PlaceholderText);

        // A folder text matches as it is shown ("Documents › Garden").
        filter.Text = "garden";
        ControlHarness.Settle(window);
        Assert.Equal(["b.docx"], Rows(view).Select(r => AutomationProperties.GetName(r)));

        filter.Text = "DOCX";
        ControlHarness.Settle(window);
        Assert.Equal(["a.docx", "b.docx", "e.docx", "c.docx"], Rows(view).Select(r => AutomationProperties.GetName(r)));

        filter.Text = "nothing like this";
        ControlHarness.Settle(window);
        Assert.Empty(Rows(view));
        Assert.Contains("No file matches the filter.", VisibleTexts(view));

        // Esc clears the filter first; with it empty, Esc is not taken.
        filter.Focus(NavigationMethod.Tab);
        var reached = 0;
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                reached++;
            }
        };
        Press(window, Key.Escape, PhysicalKey.Escape);
        Assert.Equal(string.Empty, filter.Text);
        Assert.Equal(Files.Length, Rows(view).Count);
        Assert.Equal(0, reached);
        Press(window, Key.Escape, PhysicalKey.Escape);
        Assert.Equal(1, reached);
    }

    [AvaloniaFact]
    public void TheGroupsAndDatesFollowTheClock()
    {
        var (_, view) = Show();
        var groups = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("start-group-name")).Select(t => t.Text);
        Assert.Equal(["Pinned", "Today", "Earlier"], groups);

        var row = Row(view, "b.docx");
        var texts = row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Equal(["b.docx", "Documents › Garden", Now.AddHours(-2).ToString("t", CultureInfo.GetCultureInfo("en"))], texts);
    }

    [AvaloniaFact]
    public void TheKeyboardRunsThroughEveryPart()
    {
        var settings = new Probe("settings", "Settings", null);
        var (window, view) = Show();
        view.SettingsCommand = settings.Command;
        var opened = new List<string>();
        view.OpenRequested += f => opened.Add(f.Name);
        ControlHarness.Settle(window);

        // Tab: Open, the left column (one stop), the tile, the filter, the table (one stop).
        var open = ControlHarness.Part<Button>(view, "PART_Open");
        ControlHarness.KeyboardFocus(window, open);
        Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Same(NavItem(view, "Documents"), Focused(window));

        // The arrows in the left column.
        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(NavItem(view, "Desktop"), Focused(window));
        Press(window, Key.End, PhysicalKey.End);
        Assert.Same(NavItem(view, "Settings"), Focused(window));
        Press(window, Key.Home, PhysicalKey.Home);
        Assert.Same(NavItem(view, "Documents"), Focused(window));

        Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Same(Buttons(view, "start-tile").Single(), Focused(window));
        Press(window, Key.Tab, PhysicalKey.Tab);
        var filter = view.GetVisualDescendants().OfType<TextBox>().Single();
        Assert.Same(filter, Focused(window));
        Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Same(Row(view, "a.docx"), Focused(window));

        // The arrows in the table; Up on the first row goes back to the filter, Down there to the table.
        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(Row(view, "b.docx"), Focused(window));
        Press(window, Key.End, PhysicalKey.End);
        Assert.Same(Row(view, "d.pdf"), Focused(window));
        Press(window, Key.Home, PhysicalKey.Home);
        Assert.Same(Row(view, "a.docx"), Focused(window));
        Press(window, Key.Up, PhysicalKey.ArrowUp);
        Assert.Same(filter, Focused(window));
        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(Row(view, "a.docx"), Focused(window));

        // Enter opens; the table is one stop, so Tab leaves it.
        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Press(window, Key.Enter, PhysicalKey.Enter);
        Assert.Equal(["b.docx"], opened);
        Press(window, Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(filter, Focused(window));
    }

    [AvaloniaFact]
    public void ARebuildKeepsTheFocusedFile()
    {
        var (window, view) = Show();
        ControlHarness.KeyboardFocus(window, Row(view, "e.docx"));

        // e.docx moves up when it is opened again: the keyboard goes with it.
        view.Recent = [Files[2] with { Modified = Now }, Files[0], Files[1], Files[3], Files[4]];
        ControlHarness.Settle(window);

        Assert.Same(Row(view, "e.docx"), Focused(window));
        Assert.Equal(2, view.RowBuildCount);
    }

    [AvaloniaFact]
    public void RemovingTheFocusedRowFocusesItsNeighbour()
    {
        var (window, view) = Show();
        view.RemoveRequested += file => view.Recent = [.. view.Recent!.Where(f => f != file)];
        ControlHarness.KeyboardFocus(window, Row(view, "b.docx"));

        Press(window, Key.Apps, PhysicalKey.ContextMenu);
        var remove = view.OpenMenu!.Items.OfType<MenuItem>().Last();
        remove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        view.OpenMenu?.Hide();
        ControlHarness.Settle(window);

        Assert.DoesNotContain(Rows(view), r => AutomationProperties.GetName(r) == "b.docx");
        Assert.Same(Row(view, "e.docx"), Focused(window));

        // The last row: the one above it.
        ControlHarness.KeyboardFocus(window, Row(view, "d.pdf"));
        Press(window, Key.Apps, PhysicalKey.ContextMenu);
        view.OpenMenu!.Items.OfType<MenuItem>().Last().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        view.OpenMenu?.Hide();
        ControlHarness.Settle(window);
        Assert.Same(Row(view, "c.docx"), Focused(window));
    }

    [AvaloniaFact]
    public void FocusFirstTakesTheFirstTileElseOpen()
    {
        var (window, view) = Show();
        Assert.True(view.FocusFirst());
        Assert.Same(Buttons(view, "start-tile").Single(), Focused(window));

        view.Tiles = [];
        Assert.True(view.FocusFirst());
        Assert.Same(ControlHarness.Part<Button>(view, "PART_Open"), Focused(window));

        view.OpenCommand = null;
        Assert.False(view.FocusFirst());
    }

    [AvaloniaFact]
    public void EveryPartHasAnAutomationName()
    {
        var (_, view) = Show();
        var nav = ControlHarness.Part<Border>(view, "PART_Nav");
        Assert.Equal("Start", AutomationProperties.GetName(nav));
        Assert.Equal(AutomationLandmarkType.Navigation, AutomationProperties.GetLandmarkType(nav));

        var table = (Control)Row(view, "a.docx").GetVisualParent()!.GetVisualParent()!.GetVisualParent()!;
        Assert.Equal("Files", AutomationProperties.GetName(table));
        Assert.Equal(AutomationControlType.List, ControlAutomationPeer.CreatePeerForElement(table).GetAutomationControlType());

        foreach (var file in Files)
        {
            var row = Row(view, file.Name);
            var peer = ControlAutomationPeer.CreatePeerForElement(row);
            Assert.Equal(AutomationControlType.ListItem, peer.GetAutomationControlType());
            Assert.Equal(file.Name, peer.GetName());
            var help = AutomationProperties.GetHelpText(row)!;
            Assert.Contains(file.Folder, help, StringComparison.Ordinal);
            Assert.Equal(file.Pinned, help.Contains("Pinned", StringComparison.Ordinal));
        }

        Assert.Contains(Row(view, "b.docx").GetVisualDescendants().OfType<TextBlock>().Last().Text!, AutomationProperties.GetHelpText(Row(view, "b.docx"))!, StringComparison.Ordinal);

        var named = view.GetVisualDescendants().OfType<Button>().Concat<Control>(view.GetVisualDescendants().OfType<TextBox>()).Where(c => c.IsEffectivelyVisible);
        Assert.All(named, c => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)), c.GetType().Name));
    }

    // Review focus 1: 50 entries with long names and deep folders at 800 px in German.
    [AvaloniaFact]
    public void TheFilesTableFitsAn800WindowInGerman()
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
        var files = Enumerable.Range(1, 50)
            .Select(i => new RecentFile(
                $"Quartalsbericht der Abteilung Forschung und Entwicklung {i:00} mit Anhängen.docx",
                Path.Combine(Docs, "Projekte", $"Kunde mit einem recht langen Namen {i}", "Verträge und Angebote", "2026", "Entwürfe"),
                Now.AddHours(-i),
                Pinned: i <= 3))
            .ToList();
        var (window, view) = Show(files, width: 800, height: 600);
        var sheet = ControlHarness.Part<Border>(view, "PART_Sheet");
        Assert.Equal(50, Rows(view).Count);

        // The heads show whole.
        var heads = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("start-head")).ToList();
        Assert.Equal(["Name", "Ordner", "Zuletzt geöffnet"], heads.Select(h => h.Text));
        Assert.All(heads, h => Assert.True(NaturalWidth(h) <= h.Bounds.Width + 0.5, $"{h.Text} is cut"));

        // Nothing overlaps, the cells keep their 10 px on each side, names and folders end in an ellipsis, the date and the actions keep their width.
        Assert.Empty(RowCellProblems(view));
        foreach (var row in view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("start-file")))
        {
            var (name, folder, date, actions) = Cells(row);
            Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
            Assert.Equal(TextTrimming.CharacterEllipsis, folder.TextTrimming);
            Assert.True(NaturalWidth(name) > name.Bounds.Width, $"{name.Text} is not trimmed");
            Assert.True(NaturalWidth(folder) > folder.Bounds.Width, $"{folder.Text} is not trimmed");
            Assert.True(NaturalWidth(date) <= date.Bounds.Width + 0.5, $"{date.Text} is cut");
            Assert.Equal(128 - 20, date.Bounds.Width, 0.5);
            Assert.Equal(26 + 4 + 26, actions.Bounds.Width, 0.5);
            Assert.All(actions.Children.OfType<Button>(), b => Assert.Equal(new Size(26, 26), b.Bounds.Size));
        }

        // The focused row keeps its Pin and More visible, inside the sheet.
        var focused = Rows(view)[10];
        ControlHarness.KeyboardFocus(window, focused);
        var right = At(sheet, view).X + sheet.Bounds.Width - 1 - 36;
        foreach (var act in new[] { PinOf(focused), MoreOf(focused) })
        {
            Assert.Equal(1, act.Opacity);
            Assert.True(At(act, view).X + act.Bounds.Width <= right + 0.5, "an action reaches beyond the sheet");
        }

        Assert.True(view.GetVisualDescendants().OfType<TextBox>().Single().Bounds.Width >= 270 - 0.5);
    }

    private static double NaturalWidth(TextBlock block)
    {
        var probe = new TextBlock
        {
            Text = block.Text,
            FontFamily = block.FontFamily,
            FontSize = block.FontSize,
            FontWeight = block.FontWeight,
            FontFeatures = block.FontFeatures,
            LetterSpacing = block.LetterSpacing,
        };
        probe.Measure(Size.Infinity);
        return probe.DesiredSize.Width;
    }

    private static (TextBlock Name, TextBlock Folder, TextBlock Date, StackPanel Actions) Cells(Border row)
    {
        var texts = row.GetVisualDescendants().OfType<TextBlock>().ToList();
        return (
            texts.Single(t => t.Classes.Contains("start-name")),
            texts.Single(t => t.Classes.Contains("start-folder")),
            texts.Single(t => t.Classes.Contains("index-figure")),
            row.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("start-actions")));
    }

    /// <summary>The rows whose cells overlap or touch: name, folder, date and actions each keep 10 px on both sides (the board's padding 0, 10), so 20 px stand between two of them.</summary>
    internal static IReadOnlyList<string> RowCellProblems(StartView view)
    {
        var problems = new List<string>();
        foreach (var row in view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("start-file")))
        {
            var (name, folder, date, actions) = Cells(row);
            var cells = new Control[] { name, folder, date, actions };
            for (var i = 0; i + 1 < cells.Length; i++)
            {
                var end = At(cells[i], view).X + cells[i].Bounds.Width;
                var next = At(cells[i + 1], view).X;
                if (next - end < 20 - 0.5)
                {
                    problems.Add($"{name.Text}: cell {i} ends at {end:0.#}, cell {i + 1} starts at {next:0.#}");
                }
            }

            if (At(name, view).X - At(row, view).X < 10 + 18 + 10 - 0.5)
            {
                problems.Add($"{name.Text}: the name does not stand behind the icon");
            }
        }

        return problems;
    }

    [AvaloniaFact]
    public void AFocusedRowShowsTheHoverAndItsActions()
    {
        var (window, view) = Show();
        var row = Row(view, "b.docx");
        Assert.Equal(0, PinOf(row).Opacity);
        Assert.NotEqual(ControlHarness.Token("Raffica.Brush.State.Hover"), ControlHarness.ColorOf(RowOf(row).Background));

        ControlHarness.KeyboardFocus(window, row);

        ControlHarness.AssertToken("Raffica.Brush.State.Hover", RowOf(row).Background, "focused row");
        Assert.Equal(1, PinOf(row).Opacity);
        Assert.Equal(1, MoreOf(row).Opacity);
    }

    [AvaloniaFact]
    public void RowsAreNotRebuiltWhileStartIsDetached()
    {
        var (window, view) = Show();
        Assert.Equal(1, view.RowBuildCount);

        // Start goes behind a document: changes of the list wait.
        window.Content = null;
        ControlHarness.Settle(window);
        view.Recent = [.. Files.Skip(1)];
        view.Recent = [.. Files.Skip(2)];
        ControlHarness.Settle(window);
        Assert.Equal(1, view.RowBuildCount);

        // Hidden counts as away too.
        view.IsVisible = false;
        window.Content = view;
        ControlHarness.Settle(window);
        view.Recent = [.. Files.Skip(3)];
        ControlHarness.Settle(window);
        Assert.Equal(1, view.RowBuildCount);

        // Shown again: exactly one rebuild, with the list of now and its folders.
        view.IsVisible = true;
        ControlHarness.Settle(window);
        Assert.Equal(2, view.RowBuildCount);
        Assert.Equal(["c.docx", "d.pdf"], Rows(view).Select(r => AutomationProperties.GetName(r)));
        Assert.Equal(2, ControlHarness.Part<StackPanel>(view, "PART_Folders").Children.Count);

        // Nothing waits: another show builds nothing.
        window.Content = null;
        ControlHarness.Settle(window);
        window.Content = view;
        ControlHarness.Settle(window);
        Assert.Equal(2, view.RowBuildCount);
        Assert.Equal(1, view.FilesBuildCount);
    }

    [AvaloniaFact]
    public void RemovingTheLastFileFocusesTheFirstTileAndClearsTheFilter()
    {
        var (window, view) = Show([Files[1]]);
        view.RemoveRequested += file => view.Recent = [.. view.Recent!.Where(f => f != file)];
        var filter = view.GetVisualDescendants().OfType<TextBox>().Single();
        filter.Text = "b.";
        ControlHarness.Settle(window);
        ControlHarness.KeyboardFocus(window, Row(view, "b.docx"));

        Press(window, Key.Apps, PhysicalKey.ContextMenu);
        view.OpenMenu!.Items.OfType<MenuItem>().Last().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        view.OpenMenu?.Hide();
        ControlHarness.Settle(window);

        Assert.Empty(Rows(view));
        Assert.False(filter.IsVisible);
        Assert.Equal(string.Empty, filter.Text ?? string.Empty);
        Assert.Same(Buttons(view, "start-tile").Single(), Focused(window));

        // A new file shows again under an empty filter.
        view.Recent = [Files[3]];
        ControlHarness.Settle(window);
        Assert.Equal(["c.docx"], Rows(view).Select(r => AutomationProperties.GetName(r)));
    }

    // A source of places that fails (a platform error, any exception of a custom source, at once or later) leaves the locations out and breaks nothing.
    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AFailingPlaceSourceLeavesTheLocationsOut(bool external, bool later)
    {
        Exception error = external ? new PlatformError() : new FormatException("custom");
        var source = new FailingPlaces(error, later);
        var (window, view) = Show(places: source);
        source.Fail();
        ControlHarness.Settle(window);

        Assert.True(view.PlacesResolved);
        Assert.False(ControlHarness.Part<TextBlock>(view, "PART_LocationsHeading").IsVisible);
        Assert.Equal(Files.Length, Rows(view).Count);
        Assert.Equal(Garden, Row(view, "b.docx").GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("start-folder")).Text);
    }

    // What a platform look-up throws (COMException and its relatives); the reserved base type itself may not be made.
    private sealed class PlatformError() : System.Runtime.InteropServices.ExternalException("no shell");

    private sealed class FailingPlaces(Exception error, bool later) : IStartPlaces
    {
        private readonly TaskCompletionSource<IReadOnlyList<StartPlace>> _later = new();

        public Task<IReadOnlyList<StartPlace>> ResolveAsync() => later ? _later.Task : Task.FromException<IReadOnlyList<StartPlace>>(error);

        public void Fail() => _later.TrySetException(error);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void ThePreviewIsPaperInBothThemes(ThemeMode mode)
    {
        var (_, view) = Show(mode: mode);
        var page = view.GetVisualDescendants().OfType<IndexTabShape>().Single(s => s.Classes.Contains("start-page"));

        ControlHarness.AssertToken("Raffica.Brush.Surface.Paper", page.Fill, "paper");
        Assert.Equal(Colors.White, ControlHarness.ColorOf(page.Fill));
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", page.Stroke, "edge");
        Assert.Equal(14, page.Clip);
        var caret = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("start-caret"));
        Assert.Equal(ControlHarness.Token("Raffica.Brush.Brand"), ControlHarness.ColorOf(caret.Background));
        Assert.Equal(new Size(1.5, 13), caret.Bounds.Size);
    }

    [AvaloniaFact]
    public void DateTextFollowsTheGivenCulture()
    {
        var file = new RecentFile("Quarterly report.docx", Docs, new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal("03.11.2026", file.DateText(CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal("11/3/2026", file.DateText(CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("03/11/2026", file.DateText(CultureInfo.GetCultureInfo("en-GB")));
    }

    [AvaloniaFact]
    public void HasNoStatusBarAndNoShadow()
    {
        var (_, view) = Show();
        Assert.Empty(view.GetVisualDescendants().OfType<StatusBar>());
        Assert.False(ControlHarness.HasShadow(view));
    }
}
