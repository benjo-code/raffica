using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Platform;

/// <summary>The menu bar is plain objects of Avalonia, so its lines and their states are tested on every system.</summary>
public sealed class SheetsMacMenuTests
{
    private sealed class FakeWindow : ISheetsMenuWindow
    {
        public event Action? StatesChanged;

        public bool IsModal { get; set; }

        public IReadOnlyList<RecentFile> RecentFiles { get; set; } = [];

        /// <summary>The commands that are off.</summary>
        public HashSet<string> Off { get; } = [];

        public HashSet<string> On { get; } = [];

        public Dictionary<string, string> Chosen { get; } = [];

        public List<(string Id, string? Value)> Ran { get; } = [];

        public List<string> Did { get; } = [];

        public bool CanRun(string id, string? value = null) => !Off.Contains(id) && (value is null || !Off.Contains(id + value));

        public void RunCommand(string id, string? value = null) => Ran.Add((id, value));

        public bool IsOn(string id) => On.Contains(id);

        public string? ChosenOf(string id) => Chosen.GetValueOrDefault(id);

        public void OpenRecent(RecentFile file) => Did.Add(file.Path);

        public void Minimize() => Did.Add("minimize");

        public void ToggleWindowZoom() => Did.Add("zoom");

        public void BringAllToFront() => Did.Add("front");

        public void Tell() => StatesChanged?.Invoke();
    }

    private static IEnumerable<NativeMenuItem> ItemsOf(NativeMenu menu) => menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator && i.IsVisible);

    private static NativeMenuItem Item(NativeMenu menu, string header) => ItemsOf(menu).Single(i => i.Header == header);

    private static NativeMenu Menu(SheetsMacMenu menu, string header) => Item(menu.Menu, header).Menu!;

    private static bool IsEnabled(NativeMenuItem item) => item.Command?.CanExecute(null) ?? item.IsEnabled;

    private static SheetsMacMenu MenuOf(ISheetsMenuWindow? window, SheetsMenuPart part, Action? open = null)
    {
        var menu = new SheetsMacMenu(() => window, open ?? (() => { }), part);
        menu.Refresh();
        return menu;
    }

    /// <summary>The lines a user sees with a window in front: those of the application menu and of the menus of the window. A list is one line.</summary>
    private static List<(CatalogCommand Command, NativeMenuItem Item)> Lines()
    {
        var window = new FakeWindow();
        var lines = ItemsOf(MenuOf(window, SheetsMenuPart.App).Menu)
            .Concat(ItemsOf(MenuOf(window, SheetsMenuPart.Window).Menu).SelectMany(m => ItemsOf(m.Menu!)));
        var found = new List<(CatalogCommand, NativeMenuItem)>();
        foreach (var line in lines)
        {
            // What it runs says what it is.
            window.Ran.Clear();
            (line.Menu is { } list ? ItemsOf(list).First() : line).Command!.Execute(null);
            if (window.Ran is [var ran])
            {
                found.Add((SheetsCommandCatalog.Commands.Single(c => c.Id == ran.Id), line));
            }
        }

        return found;
    }

    [AvaloniaFact]
    public void EveryCommandIsInTheMenuOnce()
    {
        var ids = typeof(SheetsCommandIds).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!);
        Assert.Equal(ids.Order(StringComparer.Ordinal), Lines().Select(l => l.Command.Id).Order(StringComparer.Ordinal));
        Assert.Equal(["File", "Edit", "Data", "View", "Window"], ItemsOf(MenuOf(new FakeWindow(), SheetsMenuPart.Window).Menu).Select(i => i.Header));
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void TheMenuShowsTheShortcutOfTheCatalog(string language)
    {
        TestCulture.Use(language);
        foreach (var (command, item) in Lines())
        {
            Assert.Equal(command.Name, item.Header);
            Assert.Equal(command.Shortcut is not null, item.Gesture is not null);
            if (item.Gesture is { } gesture)
            {
                // The key of the menu is the one that the window reads as this command, and the one a tooltip shows.
                Assert.Equal(command.Id, SheetsCommandCatalog.Find(gesture.Key, gesture.KeyModifiers, KeyModifiers.Meta)?.Id);
                Assert.Equal(KeyNames.Parse(command.ShortcutFor(macOs: true)!.Text(macOs: true)), gesture);
            }
        }
    }

    [AvaloniaFact]
    public void TheMenuBelongsToTheWindow()
    {
        using var fixture = new WindowFixture();
        var (first, second) = (fixture.Show(), fixture.Show());
        var (ofFirst, ofSecond) = (SheetsMacMenu.Attach(first), SheetsMacMenu.Attach(second));
        Assert.Same(ofFirst.Menu, NativeMenu.GetMenu(first));
        Assert.Same(ofSecond.Menu, NativeMenu.GetMenu(second));

        // Each acts on its own window, whichever is in front.
        PretendWorkbook(second);
        Assert.False(IsEnabled(Item(Menu(ofFirst, "Data"), "Import bar")));
        Assert.True(IsEnabled(Item(Menu(ofSecond, "Data"), "Import bar")));
        Item(Menu(ofSecond, "Window"), "Minimize").Command!.Execute(null);
        Assert.Equal((WindowState.Normal, WindowState.Minimized), (first.WindowState, second.WindowState));

        // The application has only what goes on without a window. Its Open is there as long as the File menu of a window is not.
        var opened = 0;
        var app = MenuOf(null, SheetsMenuPart.App, () => opened++);
        Assert.Equal(["About Raffica Sheets", "Settings", "Open"], ItemsOf(app.Menu).Select(i => i.Header));
        Assert.Equal(["Open"], ItemsOf(app.Menu).Where(IsEnabled).Select(i => i.Header));
        Item(app.Menu, "Open").Command!.Execute(null);
        Assert.Equal(1, opened);
        Assert.DoesNotContain(ItemsOf(MenuOf(new FakeWindow(), SheetsMenuPart.App).Menu), i => i.Header == "Open");
    }

    // Avalonia takes the menu of the application once, between Initialize and OnFrameworkInitializationCompleted, and puts one of its own there when it finds none.
    [AvaloniaFact]
    public void TheMenuOfTheApplicationIsThereAfterInitialize()
    {
        using var fixture = new WindowFixture();
        var options = SheetsOptions.Parse(["--settings-file", fixture.SettingsFile, "--lang", "de", "--theme", "light"]);
        var app = new App(options, instance: null, isMacOs: true);
        app.Initialize();
        var menu = NativeMenu.GetMenu(app);
        Assert.NotNull(menu);
        Assert.Equal(["Über Raffica Sheets", "Einstellungen", "Öffnen"], ItemsOf(menu).Select(i => i.Header));

        // It is the menu bar of macOS, and a measurement has none.
        foreach (var other in new[] { new App(options, instance: null, isMacOs: false), new App(options with { MeasureSwitch = "--measure-startup" }, instance: null, isMacOs: true) })
        {
            other.Initialize();
            Assert.Null(NativeMenu.GetMenu(other));
        }
    }

    [AvaloniaFact]
    public void AListIsASubmenuWithTheChosenValueMarked()
    {
        var window = new FakeWindow { Chosen = { [SheetsCommandIds.CsvDecimalMark] = ".", [SheetsCommandIds.CsvColumnType] = "Date" } };
        var data = Menu(MenuOf(window, SheetsMenuPart.Window), "Data");
        Assert.Equal(["Semicolon", "Comma", "Tab", "Vertical bar"], ItemsOf(Item(data, "Separator").Menu!).Select(i => i.Header));
        Assert.Equal(["Text", "Number", "Date", "True or false"], ItemsOf(Item(data, "Column type").Menu!).Select(i => i.Header));
        var marks = ItemsOf(Item(data, "Decimal mark").Menu!).ToList();
        Assert.All(marks, m => Assert.Equal(MenuItemToggleType.Radio, m.ToggleType));
        Assert.Equal([true, false], marks.Select(m => m.IsChecked));
        Assert.Equal([false, false, true, false], ItemsOf(Item(data, "Column type").Menu!).Select(i => i.IsChecked));

        ItemsOf(Item(data, "Separator").Menu!).ElementAt(2).Command!.Execute(null);
        Assert.Equal([(SheetsCommandIds.CsvSeparator, "\t")], window.Ran);

        // A mark that separates the fields cannot be the decimal mark, and a list that is off has no value to choose.
        window.Chosen[SheetsCommandIds.CsvDecimalMark] = ",";
        window.Off.UnionWith([SheetsCommandIds.CsvDecimalMark + ".", SheetsCommandIds.CsvColumnType]);
        window.Tell();
        Assert.Equal([false, true], marks.Select(m => m.IsChecked));
        Assert.Equal([false, true], marks.Select(IsEnabled));
        Assert.True(Item(data, "Decimal mark").IsEnabled);
        Assert.False(Item(data, "Column type").IsEnabled);
        Assert.DoesNotContain(ItemsOf(Item(data, "Column type").Menu!), IsEnabled);
    }

    [AvaloniaFact]
    public void TheStatesFollowTheWindow()
    {
        var window = new FakeWindow();
        var menu = MenuOf(window, SheetsMenuPart.Window);
        var navigator = Item(Menu(menu, "View"), "Navigator");
        Assert.Equal((MenuItemToggleType.CheckBox, false), (navigator.ToggleType, navigator.IsChecked));
        window.On.Add(SheetsCommandIds.Navigator);
        window.Off.Add(SheetsCommandIds.ZoomIn);
        window.Tell();
        Assert.True(navigator.IsChecked);
        Assert.False(IsEnabled(Item(Menu(menu, "View"), "Zoom in")));
        Item(Menu(menu, "View"), "Zoom in").Command!.Execute(null);
        Assert.Empty(window.Ran);

        // A card that is open makes the window modal.
        window.RecentFiles = [new RecentFile("a.xlsx", "x", DateTimeOffset.UnixEpoch)];
        window.IsModal = true;
        window.Tell();
        var every = ItemsOf(menu.Menu).SelectMany(m => ItemsOf(m.Menu!)).SelectMany(i => i.Menu is { } sub ? ItemsOf(sub) : [i]).ToList();
        Assert.DoesNotContain(every, IsEnabled);
        every.ForEach(i => i.Command?.Execute(null));
        Assert.Empty(window.Ran);
        Assert.Empty(window.Did);
    }

    [AvaloniaFact]
    public void TheRecentFilesAreMadeAgainOnlyWhenTheyAreOthers()
    {
        var window = new FakeWindow();
        var menu = MenuOf(window, SheetsMenuPart.Window);
        var recent = Item(Menu(menu, "File"), "Open Recent").Menu!;
        Assert.False(IsEnabled(Assert.Single(ItemsOf(recent))));

        window.RecentFiles = [new RecentFile("a.xlsx", "x", DateTimeOffset.UnixEpoch), new RecentFile("b.csv", "x", DateTimeOffset.UnixEpoch)];
        window.Tell();
        var items = ItemsOf(recent).ToList();
        Assert.Equal(["a.xlsx", "b.csv"], items.Select(i => i.Header));
        window.Tell();
        Assert.Equal(items, ItemsOf(recent));
        items[1].Command!.Execute(null);
        Assert.Equal([Path.Combine("x", "b.csv")], window.Did);
    }

    // The menu in front of the window itself: what the keys do, the menu does.
    [AvaloniaFact]
    public async Task TheMenuOfTheWindowDoesWhatItsKeysDo()
    {
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.NewFile("old.xlsx"));
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv"), fixture.NewFile("b.xlsx"));
        var (a, b) = (window.Workspace.Tabs[0], window.Workspace.Tabs[1]);
        var menu = SheetsMacMenu.Attach(window);
        await WaitAsync(() => window.Start.Recent is not null);
        Assert.Contains(ItemsOf(Item(Menu(menu, "File"), "Open Recent").Menu!), i => i.Header == "old.xlsx");
        Assert.False(Item(Menu(menu, "Data"), "Separator").IsEnabled);

        window.Workspace.Select(a);
        Layout(window);
        var separators = ItemsOf(Item(Menu(menu, "Data"), "Separator").Menu!).ToList();
        Assert.Equal([true, false, false, false], separators.Select(i => i.IsChecked));
        separators[1].Command!.Execute(null);
        await WaitAsync(() => a.Session.Csv!.Format.Separator == ',' && separators[1].IsChecked);
        Assert.False(IsEnabled(ItemsOf(Item(Menu(menu, "Data"), "Decimal mark").Menu!).ElementAt(1)));

        // A command that acts on the workbook leaves Start first.
        window.ShowStart();
        Item(Menu(menu, "View"), "Navigator").Command!.Execute(null);
        Layout(window);
        Assert.Equal((false, true), (window.IsStartShown, window.NavigatorHost.IsOpen));
        Assert.True(Item(Menu(menu, "View"), "Navigator").IsChecked);

        // With the keyboard in a box its text is selected, not the cells.
        var selection = a.View.Cells.Position.Selection;
        window.Bar.Search.FocusAndSelect();
        var box = Assert.IsType<TextBox>(window.FocusManager!.GetFocusedElement(), exactMatch: false);
        box.Text = "zoom";
        Item(Menu(menu, "Edit"), "Select all").Command!.Execute(null);
        Assert.Equal(("zoom", selection), (box.SelectedText, a.View.Cells.Position.Selection));

        // A card stops the menu, and its end is told.
        window.RunCommand(SheetsCommandIds.Settings);
        Layout(window);
        Assert.False(IsEnabled(Item(Menu(menu, "File"), "Open")));
        window.Host.Close();
        Layout(window);

        // Close: the document of the chip that has the keyboard, the one on screen, and without one the window.
        var close = Item(Menu(menu, "File"), "Close tab");
        window.GetVisualDescendants().OfType<DocumentTabItem>().Single(i => ReferenceEquals(i.Model, b.Chip)).Focus(NavigationMethod.Tab);
        close.Command!.Execute(null);
        Pump();
        Assert.Equal([a], window.Workspace.Tabs);
        window.DocumentPane.FocusFirst(NavigationMethod.Unspecified);
        close.Command!.Execute(null);
        Pump();
        Assert.Empty(window.Workspace.Tabs);
        Assert.True(IsEnabled(close));
        close.Command!.Execute(null);
        Pump();
        Assert.True(window.IsClosing);
    }
}
