using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Xunit;
using static Raffica.WriteApp.Tests.Frame.WriteFrameHelpers;

namespace Raffica.WriteApp.Tests.Frame;

/// <summary>
/// Start while documents are open (call 2 of milestone 1.3.2): the File tab and the spine label show today's start view in the document slot; the tab row, the band, the panes, the
/// notification and the status bar leave, quick access hides and the chips stay with none current. Esc, a chip, Ctrl+Tab or an arriving document return.
/// </summary>
public sealed class WriteStartTests
{
    private static void AssertStart(WriteWindow window, int documents)
    {
        Assert.True(window.IsStartShown || documents == 0);
        Assert.Same(window.Start, window.Frame.Document);
        Assert.Null(window.Frame.TabRow);
        Assert.Null(window.Frame.Band);
        Assert.Null(window.Frame.StatusBar);
        Assert.Null(window.Frame.Notification);
        Assert.Null(window.Frame.LeftPane);
        Assert.Null(window.Frame.RightPane);
        Assert.False(window.Bar.ShowQuickAccess);
        Assert.Equal(documents, window.Bar.Tabs.Items.Count);
        Assert.Null(window.Bar.Tabs.Selected);
    }

    private static void AssertDocument(WriteWindow window, WriteTab active)
    {
        Assert.False(window.IsStartShown);
        Assert.Same(window.DocumentPane, window.Frame.Document);
        Assert.Same(window.Ribbon.TabRow, window.Frame.TabRow);
        Assert.Same(window.Ribbon.Band, window.Frame.Band);
        Assert.Same(window.Status, window.Frame.StatusBar);
        Assert.True(window.Bar.ShowQuickAccess);
        Assert.Same(active, window.Workspace.Active);
        Assert.Same(active.Tab, window.Bar.Tabs.Selected);
    }

    private static void PressKey(WriteWindow window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        WindowFixture.Pump();
    }

    private static void ClickChip(WriteWindow window, WriteTab tab)
    {
        Layout(window);
        var at = CentreOf(window, ChipOf(window, tab));
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        WindowFixture.Pump();
    }

    [AvaloniaTheory]
    [InlineData("file")]
    [InlineData("spine")]
    public async Task FileAndTheSpineShowStart(string way)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        window.RunCommand(Raffica.Write.Commands.WriteCommandIds.Outline);
        Layout(window);
        Assert.NotNull(window.Frame.LeftPane);

        Click(way == "file" ? window.Ribbon.FileTab! : window.Bar.Spine);
        Layout(window);

        AssertStart(window, 2);
        Assert.True(window.Bar.Tabs.IsEffectivelyVisible);
        Assert.All(tabs, t => Assert.True(ChipOf(window, t).IsEffectivelyVisible));
        Assert.All(tabs, t => Assert.False(ChipOf(window, t).IsSelected));

        // The workspace keeps its active document behind Start; File and the spine do nothing while Start shows.
        Assert.Same(tabs[1], window.Workspace.Active);
        Click(window.Bar.Spine);
        AssertStart(window, 2);
    }

    [AvaloniaFact]
    public async Task EscOrAChipReturns()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");

        window.ShowStart();
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tabs[1]);

        // A click on the chip that was current returns to it (no chip is current on Start, so any click is a choice).
        window.ShowStart();
        AssertStart(window, 2);
        ClickChip(window, tabs[1]);
        AssertDocument(window, tabs[1]);

        // A click on another chip returns to that document.
        window.ShowStart();
        ClickChip(window, tabs[0]);
        AssertDocument(window, tabs[0]);
    }

    [AvaloniaTheory]
    [InlineData("tile")]
    [InlineData("drop")]
    [InlineData("recent")]
    [InlineData("handover")]
    [InlineData("plus")]
    [InlineData("open again")]
    public async Task StartGivesWayToAnArrivingDocument(string way)
    {
        using var fixture = new WindowFixture();
        var arriving = fixture.Copy(WindowFixture.Poi, "arriving.docx");
        var window = fixture.Show();
        var first = (await OpenCopiesAsync(fixture, window, "a.docx"))[0];
        window.ShowStart();
        AssertStart(window, 1);

        switch (way)
        {
            case "tile":
                window.FilePicker = () => Task.FromResult<IReadOnlyList<string>>([arriving]);
                Click(window.Start.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("start-tile")));
                break;
            case "drop":
                // A drop opens its files through OpenFilesAsync (OnDrop, OpenDroppedAsync).
                await window.OpenFilesAsync([arriving]);
                break;
            case "recent":
                _ = await window.OpenRecentAsync(new RecentFile(Path.GetFileName(arriving), Path.GetDirectoryName(arriving)!, DateTimeOffset.UtcNow));
                break;
            case "handover":
                await Task.Run(() => window.OnHandover([arriving]), TestContext.Current.CancellationToken);
                break;
            case "plus":
                Click(window.Bar.Tabs.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_New"));
                break;
            default:
                // The document that is open already, opened again: it is selected, and Start gives way to it.
                await window.OpenFilesAsync([first.Path!]);
                break;
        }

        await WindowFixture.WaitAsync(() => !window.IsStartShown && window.Workspace.Active is { } active && (way == "open again" ? ReferenceEquals(active, first) : !ReferenceEquals(active, first)));
        AssertDocument(window, window.Workspace.Active!);
    }

    [AvaloniaFact]
    public async Task ClosingTheLastDocumentOnStartKeepsStart()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        window.ShowStart();

        // Closing a document while Start shows keeps Start, with no chip current.
        Click(ChipOf(window, tabs[1]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        AssertStart(window, 1);

        // Closing the last one keeps Start, now without chips.
        Click(ChipOf(window, tabs[0]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
        AssertStart(window, 0);
        Assert.False(window.IsStartShown);
    }

    // A key that acts on the document behind Start (Ctrl++ zooms the view here) leaves Start first, as a choice in the command search does: the zoom changes the view that shows.
    [AvaloniaFact]
    public async Task AKeyThatActsOnTheDocumentLeavesStartFirst()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = (await OpenCopiesAsync(fixture, window, "a.docx"))[0];
        var view = window.ActiveView!;
        var zoom = view.Zoom;

        window.ShowStart();
        AssertStart(window, 1);
        bool? startAtZoom = null;
        view.ViewChanged += () => startAtZoom ??= view.Zoom != zoom ? window.IsStartShown : null;
        PressKey(window, PhysicalKey.Equal, RawInputModifiers.Control);

        AssertDocument(window, tab);
        Assert.True(view.Zoom > zoom);
        Assert.False(startAtZoom, "Start was gone before the zoom changed the view");
    }

    // A key that acts on the window (Ctrl+O opens a file, here none is chosen) keeps Start.
    [AvaloniaFact]
    public async Task AKeyThatActsOnTheWindowKeepsStart()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        _ = await OpenCopiesAsync(fixture, window, "a.docx");
        var asked = 0;
        window.FilePicker = () =>
        {
            asked++;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };

        window.ShowStart();
        PressKey(window, PhysicalKey.O, RawInputModifiers.Control);
        await WindowFixture.WaitAsync(() => asked == 1);

        AssertStart(window, 1);
    }

    // The macOS menu runs a command as its key does: Zoom in leaves Start first; so does Close tab (⌘W) when no chip has the focus, so its question shows the document.
    [AvaloniaTheory]
    [InlineData("zoom")]
    [InlineData("close")]
    public async Task TheMacMenuLeavesStartForACommandOfTheDocument(string item)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        var view = window.ActiveView!;
        var zoom = view.Zoom;
        var menu = new Raffica.Write.Platform.MacOS.WriteMacMenu(() => window, () => Task.CompletedTask, Raffica.Write.Platform.MacOS.WriteMenuPart.Window);
        menu.Refresh();

        window.ShowStart();
        var header = item == "zoom" ? WriteStrings.CmdZoomIn : WriteStrings.MenuCloseTab;
        var entry = MenuItems(menu.Menu).First(i => i.Header == header);
        Assert.True(entry.Command!.CanExecute(null));
        entry.Command.Execute(null);
        WindowFixture.Pump();

        if (item == "zoom")
        {
            AssertDocument(window, tabs[1]);
            Assert.True(view.Zoom > zoom);
        }
        else
        {
            await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
            AssertDocument(window, tabs[0]);
        }

        static IEnumerable<NativeMenuItem> MenuItems(NativeMenu menu) =>
            menu.Items.OfType<NativeMenuItem>().SelectMany(i => i.Menu is { } inner ? MenuItems(inner).Prepend(i) : [i]);
    }

    [AvaloniaFact]
    public async Task CtrlTabOnStartReturns()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        window.ShowStart();

        PressKey(window, PhysicalKey.Tab, RawInputModifiers.Control);

        AssertDocument(window, tabs[0]);
    }

    // The B1 Start (milestone 1.3.4, task 5): what Start asks of the Write app.

    private sealed class FakePlaces(params StartPlace[] places) : IStartPlaces
    {
        public Task<IReadOnlyList<StartPlace>> ResolveAsync() => Task.FromResult<IReadOnlyList<StartPlace>>(places);
    }

    private static List<Button> ButtonsIn(Visual root, string cls) =>
        [.. root.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains(cls))];

    private static Button? RowNamed(WriteWindow window, string name) =>
        ButtonsIn(window.Start, "start-row").FirstOrDefault(b => AutomationProperties.GetName(b) == name);

    private static async Task<Button> RowAsync(WriteWindow window, string name)
    {
        await WindowFixture.WaitAsync(() => RowNamed(window, name) is not null);
        return RowNamed(window, name)!;
    }

    private static List<Button> ActsOf(Button row) =>
        [.. row.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("start-file")).GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("start-act"))];

    private static void Raise(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
    }

    // Opens the menu of a row through its More button and runs one item (0 Open, 1 Pin, 2 Open folder, 3 Remove from the list); the item runs after the menu has closed.
    private static void RunFromMenu(WriteWindow window, Button row, int item)
    {
        Raise(ActsOf(row)[^1]);
        var menu = window.Start.OpenMenu;
        Assert.NotNull(menu);
        menu.Items.OfType<MenuItem>().ElementAt(item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Hide();
        WindowFixture.Pump();
    }

    private static Button NavItemNamed(WriteWindow window, string name) =>
        ButtonsIn(window.Start, "start-nav-item").Single(b => AutomationProperties.GetName(b) == name);

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task TheBlankTileMakesANewDocumentAndShowsCtrlN(string language)
    {
        await InLanguageAsync(language, async () =>
        {
            using var fixture = new WindowFixture();
            var window = fixture.Show();

            // One tile, named as the shell says, and the one command of "+" and Ctrl+N: its hint is that command's shortcut.
            var tile = Assert.Single(ButtonsIn(window.Start, "start-tile"));
            Assert.Equal(ShellStrings.StartBlankDocument, AutomationProperties.GetName(tile));
            var definition = Assert.Single(window.Start.Tiles);
            Assert.Equal(WriteCommandIds.New, definition.Command.Id);
            var hint = Assert.Single(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("start-hint"));
            Assert.Equal(KeyNames.Format(definition.Command.Shortcut!, ShellStrings.Culture), hint.Text);
            Assert.Contains("N", hint.Text);

            Raise(tile);
            await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);

            // An untitled document in a tab, and Start has given way to it.
            Assert.Null(window.Workspace.Active!.Path);
            await WindowFixture.WaitAsync(() => !window.IsStartShown && ReferenceEquals(window.Frame.Document, window.DocumentPane));
        });
    }

    [AvaloniaFact]
    public async Task OpenRunsTheOpenCommand()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var calls = 0;
        window.FilePicker = () =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<string>>([WindowFixture.Poi]);
        };

        Assert.Equal(WriteCommandIds.Open, window.Start.OpenCommand!.Id);
        Raise(window.Start.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Open"));
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);

        Assert.Equal(1, calls);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task ALocationOpensThePickerInItsFolder(string language)
    {
        await InLanguageAsync(language, async () =>
        {
            using var fixture = new WindowFixture();
            var documents = Path.Combine(fixture.Folder, "Documents");
            fixture.BeforeShow = w => w.Start.Places = new FakePlaces(new StartPlace(StartPlaceKind.Documents, documents));
            var window = fixture.Show();
            string? asked = null;
            window.OpenInFolderPicker = folder =>
            {
                asked = folder;
                return Task.FromResult<IReadOnlyList<string>>([WindowFixture.Poi]);
            };

            Raise(NavItemNamed(window, ShellStrings.StartDocuments));
            await WindowFixture.WaitAsync(() => asked is not null);

            // The picker starts there and the files it returns are opened; it filters nothing.
            Assert.Equal(documents, asked);
            await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        });
    }

    [AvaloniaFact]
    public async Task AFolderOfRecentFilesOpensThePickerThere()
    {
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.Copy(WindowFixture.Poi, "one.docx"), fixture.Copy(WindowFixture.Poi, "two.docx"));
        fixture.BeforeShow = w => w.Start.Places = new FakePlaces();
        var window = fixture.Show();
        string? asked = null;
        window.OpenInFolderPicker = folder =>
        {
            asked = folder;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };

        await WindowFixture.WaitAsync(() => ButtonsIn(window.Start, "start-nav-item").Any(b => AutomationProperties.GetHelpText(b) == fixture.Folder));
        Raise(ButtonsIn(window.Start, "start-nav-item").First(b => AutomationProperties.GetHelpText(b) == fixture.Folder));
        await WindowFixture.WaitAsync(() => asked is not null);

        Assert.Equal(fixture.Folder, asked);
        Assert.Empty(window.Workspace.Tabs);
    }

    // Settings and About are window commands: they keep Start.
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task SettingsAndAboutKeepStart(string language)
    {
        await InLanguageAsync(language, async () =>
        {
            using var fixture = new WindowFixture();
            var window = fixture.Show();
            _ = await OpenCopiesAsync(fixture, window, "a.docx");
            window.ShowStart();
            Layout(window);
            Assert.Equal(WriteCommandIds.Settings, window.Start.SettingsCommand!.Id);
            Assert.Equal(WriteCommandIds.About, window.Start.AboutCommand!.Id);

            // Both icons resolved to a geometry: a key that names no resource leaves the icon empty without a word.
            foreach (var command in new[] { window.Start.SettingsCommand, window.Start.AboutCommand })
            {
                var icon = NavItemNamed(window, command.Name).GetVisualDescendants().OfType<StrokeIcon>().Single();
                Assert.NotNull(icon.Data);
            }

            Raise(NavItemNamed(window, window.Start.SettingsCommand.Name));
            Assert.True(window.Host.IsOpen);
            AssertStart(window, 1);
            window.Host.Close();
            WindowFixture.Pump();

            Raise(NavItemNamed(window, window.Start.AboutCommand.Name));
            await WindowFixture.WaitAsync(() => window.Host.IsOpen);
            AssertStart(window, 1);
            Assert.True(window.IsStartShown);
        });
    }

    [AvaloniaFact]
    public async Task ARowOpensItsFileAndLeavesStart()
    {
        using var fixture = new WindowFixture();
        var other = fixture.Copy(WindowFixture.Poi, "other.docx");
        fixture.SeedRecent(other);
        var window = fixture.Show(null, fixture.Copy(WindowFixture.Poi, "first.docx"));
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        await window.LoadRecentAsync();
        window.ShowStart();
        AssertStart(window, 1);

        Raise(await RowAsync(window, "other.docx"));

        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 2 && !window.IsStartShown);
        Assert.Equal("other.docx", window.Workspace.Active!.Title);
        AssertDocument(window, window.Workspace.Active);
    }

    [AvaloniaFact]
    public async Task PinningIsSavedAndSurvivesARestart()
    {
        using var fixture = new WindowFixture();
        var a = fixture.Copy(WindowFixture.Poi, "a.docx");
        var b = fixture.Copy(WindowFixture.Poi, "b.docx");
        fixture.SeedRecent(a, b);
        var first = fixture.Show();
        var row = await RowAsync(first, "a.docx");

        Raise(ActsOf(row)[0]);

        Assert.True(first.Recent.ForStartView().Single(f => f.Name == "a.docx").Pinned);
        await first.Recent.FlushAsync();
        first.Close();
        WindowFixture.Pump();

        // A second window on the same settings file lists the pin, in the Pinned group, and the pin button of the row says Unpin.
        var second = fixture.Show();
        var again = await RowAsync(second, "a.docx");
        Assert.True(second.Start.Recent!.Single(f => f.Name == "a.docx").Pinned);
        Assert.False(second.Start.Recent!.Single(f => f.Name == "b.docx").Pinned);
        Assert.Equal(ShellStrings.StartUnpin("a.docx"), AutomationProperties.GetName(ActsOf(again)[0]));
        Assert.Contains(second.Start.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("start-group-name") && t.Text == ShellStrings.StartGroupPinned);
    }

    [AvaloniaFact]
    public async Task RemoveTakesTheEntryOutOfTheList()
    {
        using var fixture = new WindowFixture();
        var keep = fixture.Copy(WindowFixture.Poi, "keep.docx");
        var gone = fixture.Copy(WindowFixture.Poi, "gone.docx");
        fixture.SeedRecent(keep, gone);
        var window = fixture.Show();

        RunFromMenu(window, await RowAsync(window, "gone.docx"), 3);

        await WindowFixture.WaitAsync(() => RowNamed(window, "gone.docx") is null);
        Assert.Equal(["keep.docx"], window.Recent.ForStartView().Select(f => f.Name).ToArray());

        // Only the list changes: the file is not touched.
        Assert.True(File.Exists(gone));
        Assert.False(window.Host.IsOpen);
    }

    [AvaloniaFact]
    public async Task OpenFolderLaunchesTheFolder()
    {
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.Copy(WindowFixture.Poi, "here.docx"));
        var window = fixture.Show();
        var launched = new List<string>();
        window.FolderOpener = folder =>
        {
            launched.Add(folder);
            return Task.FromResult(true);
        };

        RunFromMenu(window, await RowAsync(window, "here.docx"), 2);
        await WindowFixture.WaitAsync(() => launched.Count == 1);

        Assert.Equal([fixture.Folder], launched);
        Assert.Single(window.Recent.ForStartView());
        Assert.False(window.Host.IsOpen);
    }

    // A folder that is gone is answered as a file that is gone: the open error card and the entry leaves the list. The window's own opener checks the folder off the UI thread and never starts the file manager for a missing one.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenFolderOfAMissingFolderReportsAndRemoves(bool throughTheSeam)
    {
        using var fixture = new WindowFixture();
        var missing = Path.Combine(fixture.Folder, "vanished", "lost.docx");
        fixture.SeedRecent(missing);
        var window = fixture.Show();
        if (throughTheSeam)
        {
            window.FolderOpener = _ => Task.FromResult(false);
        }

        RunFromMenu(window, await RowAsync(window, "lost.docx"), 2);
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);

        Assert.Contains(WindowFixture.CardTexts(window), t => t.Contains("lost.docx", StringComparison.Ordinal));
        Assert.Empty(window.Recent.ForStartView());
        await WindowFixture.WaitAsync(() => RowNamed(window, "lost.docx") is null);
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoStartTableWork()
    {
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.Copy(WindowFixture.Poi, "one.docx"), fixture.Copy(WindowFixture.Poi, "two.docx"));
        var window = fixture.Show(null, WindowFixture.Thesis);
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        await window.LoadRecentAsync();
        await WindowFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true });
        WindowFixture.Pump();

        // The list has loaded and Start has a list, but its file table, its folders and its places were never asked for: Start was never shown with a list.
        Assert.NotNull(window.Start.Recent);
        Assert.Equal(0, window.Start.FilesBuildCount);
        Assert.Equal(0, window.Start.RowBuildCount);
        Assert.False(window.Start.PlacesResolved);

        // File makes them.
        window.ShowStart();
        await WindowFixture.WaitAsync(() => window.Start.FilesBuildCount == 1 && window.Start.RowBuildCount >= 1);
        Assert.NotNull(RowNamed(window, "one.docx"));
    }

    [AvaloniaFact]
    public async Task TheStartOfAWindowWithoutFilesListsTheFiles()
    {
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.Copy(WindowFixture.Poi, "one.docx"), fixture.Copy(WindowFixture.Poi, "two.docx"), fixture.Copy(WindowFixture.Poi, "three.docx"));
        fixture.BeforeShow = w => w.Start.Places = new FakePlaces();
        var window = fixture.Show();

        await WindowFixture.WaitAsync(() => ButtonsIn(window.Start, "start-row").Count == 3);
        Assert.Equal(1, window.Start.FilesBuildCount);

        // Newest first, one group (all opened now), and the folder of the files in the left column.
        Assert.Equal(["three.docx", "two.docx", "one.docx"], ButtonsIn(window.Start, "start-row").Select(b => AutomationProperties.GetName(b)!).ToArray());
        Assert.Contains(window.Start.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("start-group-name") && t.Text == ShellStrings.StartGroupToday);
        Assert.Contains(ButtonsIn(window.Start, "start-nav-item"), b => AutomationProperties.GetHelpText(b) == fixture.Folder);
    }

    [AvaloniaFact]
    public async Task ShowingStartFocusesTheBlankTile()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        _ = await OpenCopiesAsync(fixture, window, "a.docx");
        await WindowFixture.AtRestAsync(window);

        window.ShowStart();

        await WindowFixture.WaitAsync(() => window.FocusManager?.GetFocusedElement() is Button { } focused && focused.Classes.Contains("start-tile"));
        Assert.Equal(ShellStrings.StartBlankDocument, AutomationProperties.GetName((Button)window.FocusManager!.GetFocusedElement()!));
    }
}
