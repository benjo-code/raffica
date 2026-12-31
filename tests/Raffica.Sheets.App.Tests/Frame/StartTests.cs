using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Frame;

public sealed class StartTests
{
    private static List<Button> Buttons(SheetsWindow window, string cls) =>
        [.. window.Start.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains(cls))];

    private static async Task<Button> RowAsync(SheetsWindow window, string name)
    {
        Button? Find() => Buttons(window, "start-row").FirstOrDefault(b => AutomationProperties.GetName(b) == name);
        await WaitAsync(() => Find() is not null);
        return Find()!;
    }

    private static void RunFromMenu(SheetsWindow window, Button row, int item)
    {
        Click(row.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("start-file")).GetVisualDescendants().OfType<Button>().Last(b => b.Classes.Contains("start-act")));
        var menu = window.Start.OpenMenu!;
        menu.Items.OfType<MenuItem>().ElementAt(item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Hide();
        Pump();
    }

    private sealed class Places(params StartPlace[] places) : IStartPlaces
    {
        public Task<IReadOnlyList<StartPlace>> ResolveAsync() => Task.FromResult<IReadOnlyList<StartPlace>>(places);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task StartShowsOpenRecentFilesAndTheTileOfANewWorkbook(string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.NewFile("budget.xlsx"), fixture.NewFile("export.csv"));
        var window = fixture.Show();
        _ = await RowAsync(window, "budget.xlsx");
        _ = await RowAsync(window, "export.csv");

        Assert.True(window.IsStartShown);
        Assert.Same(window.Start, window.Frame.Document);
        Assert.Equal(SheetsStrings.StartBlankWorkbook, AutomationProperties.GetName(Assert.Single(Buttons(window, "start-tile"))));
        Assert.Contains(window.Start.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == ShellStrings.StartNew);
        foreach (var name in new[] { SheetsStrings.CmdOpen, SheetsStrings.CmdSettings, SheetsStrings.CmdAbout })
        {
            Assert.Contains(window.Start.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == name && b.IsEffectivelyEnabled);
        }

        // Ribbon, side index and status bar belong to a document.
        Assert.Null(window.Frame.TabRow);
        Assert.Null(window.Frame.Band);
        Assert.Null(window.Frame.LeftIndex);
        Assert.Null(window.Frame.StatusBar);
    }

    [AvaloniaFact]
    public async Task PlusMakesANewWorkbookAndAsksForNoFile()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var asked = 0;
        window.FilePicker = _ =>
        {
            asked++;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };
        var plus = Named<Button>(window.Bar, "PART_New");
        Assert.Equal("New workbook", AutomationProperties.GetName(plus));

        Click(plus);
        await WaitAsync(() => window.Workspace.Tabs.Count == 1);
        Assert.Equal((0, false, null), (asked, window.IsStartShown, window.Workspace.Active!.Path));
        Assert.Empty(fixture.Arrived);
    }

    [AvaloniaFact]
    public async Task ARecentFileOpensAndItsMenuPinsOpensTheFolderAndRemoves()
    {
        using var fixture = new WindowFixture();
        var (a, b) = (fixture.NewFile("a.xlsx"), fixture.NewFile("b.xlsx"));
        fixture.SeedRecent(a, b);
        var window = fixture.Show();

        Click(await RowAsync(window, "a.xlsx"));
        Assert.Equal([a], fixture.Arrived);
        await WaitAsync(() => !window.IsStartShown);
        window.ShowStart();
        Layout(window);

        RunFromMenu(window, await RowAsync(window, "a.xlsx"), 1);
        await WaitAsync(() => window.Start.Recent!.Single(r => r.Path == a).Pinned);

        RunFromMenu(window, await RowAsync(window, "b.xlsx"), 2);
        Assert.Equal([fixture.Folder], fixture.Folders);
        Assert.Equal(2, window.Start.Recent!.Count);

        RunFromMenu(window, await RowAsync(window, "b.xlsx"), 3);
        await WaitAsync(() => window.Start.Recent!.Count == 1);
    }

    [AvaloniaFact]
    public async Task AFileWhoseFolderIsGoneLeavesTheList()
    {
        using var fixture = new WindowFixture();
        fixture.SeedRecent(Path.Combine(fixture.Folder, "gone", "c.xlsx"));
        var window = fixture.Show();
        RunFromMenu(window, await RowAsync(window, "c.xlsx"), 2);
        await WaitAsync(() => window.Start.Recent!.Count == 0);
        Assert.True(window.Host.IsOpen, "the user is told why the file is no longer there");
    }

    [AvaloniaFact]
    public async Task ALocationOfStartOpensThePickerThere()
    {
        using var fixture = new WindowFixture();
        fixture.BeforeShow = w => w.Start.Places = new Places(new StartPlace(StartPlaceKind.Documents, fixture.Folder));
        var window = fixture.Show();
        var folders = new List<string?>();
        window.FilePicker = folder =>
        {
            folders.Add(folder);
            return Task.FromResult<IReadOnlyList<string>>([]);
        };
        Click(window.Start.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == ShellStrings.StartDocuments));
        await WaitAsync(() => folders.Count == 1);
        Assert.Equal([fixture.Folder], folders);
    }

    [AvaloniaTheory]
    [InlineData("file")]
    [InlineData("spine")]
    public void FileAndTheSpineShowStart(string way)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.HideStart();
        Layout(window);
        Assert.False(window.IsStartShown);
        Assert.Same(window.DocumentPane, window.Frame.Document);
        Assert.Same(window.Ribbon.Band, window.Frame.Band);

        Click(way == "file" ? window.Ribbon.FileTab! : window.Bar.Spine);

        Assert.True(window.IsStartShown);
        Assert.Null(window.Frame.Band);
        Assert.Null(window.Bar.Tabs.Selected);
    }

    [AvaloniaFact]
    public void EscLeavesStartOnlyForAnOpenDocument()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        Press(window, PhysicalKey.Escape);
        Assert.True(window.IsStartShown);

        window.Bar.Tabs.Items.Add(new DocumentTab("a.xlsx"));
        Pump();
        window.Bar.Search.FocusAndSelect();
        Press(window, PhysicalKey.Escape);
        Assert.True(window.IsStartShown, "the search field has its own Esc");

        window.Start.FocusFirst();
        Press(window, PhysicalKey.Escape);
        Assert.False(window.IsStartShown);
    }

    [AvaloniaFact]
    public void ACommandOfTheWorkbookLeavesStartBeforeItRuns()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        PretendWorkbook(window);
        bool? startAtRun = null;
        window.Actions[SheetsCommandIds.ZoomIn] = _ => startAtRun = window.IsStartShown;
        Press(window, PhysicalKey.Equal, RawInputModifiers.Control);
        Assert.False(startAtRun);
        Assert.False(window.IsStartShown);

        // One that acts on the window keeps Start.
        window.ShowStart();
        window.FilePicker = _ => Task.FromResult<IReadOnlyList<string>>([]);
        Press(window, PhysicalKey.O, RawInputModifiers.Control);
        Assert.True(window.IsStartShown);
    }
}
