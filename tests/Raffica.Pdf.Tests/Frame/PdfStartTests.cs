using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Pdf.Annotating;
using Raffica.Pdf.Documents;
using Raffica.Pdf.Panes;
using Raffica.Pdf.Tests.Redacting;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Pdf.Tests.Frame.PdfFrameHelpers;
using RecentFiles = Raffica.Core.Settings.RecentFiles;
using RecentFilesStore = Raffica.Core.Settings.RecentFilesStore;

namespace Raffica.Pdf.Tests.Frame;

/// <summary>
/// Start while documents are open (call 2 of milestone 1.3.2), as in Write: the File tab and the spine label show today's start view in the document slot; the tab row, the band, the panes,
/// the notification and the status bar leave, quick access hides and the chips stay with none current. Esc, a chip, Ctrl+Tab or an arriving document return; a mode of the document waits behind Start.
/// </summary>
public sealed class PdfStartTests
{
    private static void AssertStart(PdfWindow window, int documents)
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

    private static void AssertDocument(PdfWindow window, PdfTab active)
    {
        Assert.False(window.IsStartShown);
        Assert.Same(window.DocumentPane, window.Frame.Document);
        Assert.Same(window.Ribbon.TabRow, window.Frame.TabRow);
        Assert.Same(window.Ribbon.Band, window.Frame.Band);
        Assert.Same(window.Status, window.Frame.StatusBar);
        Assert.Same(window.NavigationPane, window.Frame.LeftPane);
        Assert.Same(window.CommentsPane, window.Frame.RightPane);
        Assert.True(window.Bar.ShowQuickAccess);
        Assert.Same(active, window.Workspace.Active);
        Assert.Same(active.Tab, window.Bar.Tabs.Selected);
        Assert.Same(window.ViewOf(active), window.DocumentPane.Content);
    }

    [AvaloniaTheory]
    [InlineData("file")]
    [InlineData("spine")]
    public async Task FileAndTheSpineShowStart(string way)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        window.ShowSearchBar();
        PdfRibbonLayoutTests.Layout(window);
        Assert.NotNull(window.ShownSearchBar);

        Click(way == "file" ? window.Ribbon.FileTab! : window.Bar.Spine);
        PdfRibbonLayoutTests.Layout(window);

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
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");

        // The find bar and the pages pane leave with Start and come back with the document.
        window.ShowSearchBar();
        var bar = window.ShownSearchBar;
        Assert.NotNull(bar);
        window.ShowStart();
        AssertStart(window, 2);
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tabs[1]);
        Assert.Same(bar, window.ShownSearchBar);
        Assert.Same(window.SearchOf(tabs[1]), bar.Session);
        Assert.True(window.NavigationPane.IsOpen);
        window.CloseSearchBar();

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
    [InlineData("open")]
    [InlineData("drop")]
    [InlineData("recent")]
    [InlineData("handover")]
    [InlineData("plus")]
    [InlineData("open again")]
    public async Task StartGivesWayToAnArrivingDocument(string way)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var arriving = Copy(fixture, "arriving.pdf");
        var first = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        window.ShowStart();
        AssertStart(window, 1);

        switch (way)
        {
            case "open":
                window.FilePicker = () => Task.FromResult<IReadOnlyList<string>>([arriving]);
                Click(window.Start.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Open"));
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
                // The PDF app has no new document: "+" opens a file (call 4).
                window.FilePicker = () => Task.FromResult<IReadOnlyList<string>>([arriving]);
                Click(Plus(window));
                break;
            default:
                // The document that is open already, opened again: it is selected, and Start gives way to it.
                await window.OpenFilesAsync([first.Path!]);
                break;
        }

        await ViewFixture.WaitAsync(() => !window.IsStartShown && window.Workspace.Active is { } active && (way == "open again" ? ReferenceEquals(active, first) : !ReferenceEquals(active, first)));
        AssertDocument(window, window.Workspace.Active!);
    }

    [AvaloniaFact]
    public async Task ClosingTheLastDocumentOnStartKeepsStart()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        window.ShowStart();

        // Closing a document while Start shows keeps Start, with no chip current.
        Click(ChipOf(window, tabs[1]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        AssertStart(window, 1);

        // Closing the last one keeps Start, now without chips.
        Click(ChipOf(window, tabs[0]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
        AssertStart(window, 0);
        Assert.False(window.IsStartShown);
    }

    [AvaloniaFact]
    public async Task CtrlTabOnStartReturns()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        window.ShowStart();

        PressKey(window, PhysicalKey.Tab, RawInputModifiers.Control);

        AssertDocument(window, tabs[0]);
    }

    [AvaloniaFact]
    public async Task ACommandChosenFromTheSearchLeavesStartFirst()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf");
        window.ShowStart();

        // The command acts on the active document, so Start gives way to it (as in Write).
        window.ChooseFromSearch(window.CommandOf(Raffica.Pdf.Commands.PdfCommandIds.PagesPane)!);

        AssertDocument(window, tabs[0]);
    }

    // A key that acts on the document behind Start (Ctrl+Z here) leaves Start first, as a choice in the command search does: the undo acts on the document that shows.
    [AvaloniaFact]
    public async Task AKeyThatActsOnTheDocumentLeavesStartFirst()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        await MarkAsync(window, tab);

        window.ShowStart();
        AssertStart(window, 1);
        bool? startAtUndo = null;
        tab.Annotations.StateChanged += () => startAtUndo ??= window.IsStartShown;
        PressKey(window, PhysicalKey.Z, RawInputModifiers.Control);
        await ViewFixture.WaitAsync(() => !tab.Annotations.CanUndo);

        AssertDocument(window, tab);
        Assert.False(startAtUndo, "Start was gone before the undo changed the document");
    }

    // A key that acts on the window (Ctrl+O opens a file, here none is chosen) keeps Start.
    [AvaloniaFact]
    public async Task AKeyThatActsOnTheWindowKeepsStart()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        _ = await OpenCopiesAsync(fixture, "a.pdf");
        var asked = 0;
        window.FilePicker = () =>
        {
            asked++;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };

        window.ShowStart();
        PressKey(window, PhysicalKey.O, RawInputModifiers.Control);
        await ViewFixture.WaitAsync(() => asked == 1);

        AssertStart(window, 1);
    }

    // The macOS menu runs the command as its key does: Undo leaves Start first.
    [AvaloniaFact]
    public async Task TheMacMenuLeavesStartForACommandOfTheDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        await MarkAsync(window, tab);
        var binder = new Raffica.Pdf.Platform.MacOS.MacMenuBinder(() => window, () => Task.CompletedTask);
        binder.Refresh();

        window.ShowStart();
        MenuItemOf(binder, Raffica.Pdf.Commands.PdfCommandIds.Undo).Command!.Execute(null);
        await ViewFixture.WaitAsync(() => !tab.Annotations.CanUndo);

        AssertDocument(window, tab);
    }

    private static async Task MarkAsync(PdfWindow window, PdfTab tab)
    {
        await ViewFixture.WaitAsync(() => window.AnnotateAllowedOf(tab) is not null);
        await tab.Annotations.Editor.ApplyMarkupAsync(0, Raffica.Core.Annotations.AnnotationKind.Highlight, [new Raffica.Core.Text.PageRect(10, 10, 100, 30)], new Raffica.Core.Annotations.AnnotationColor(255, 255, 0), null, null);
        await tab.Annotations.FlushAsync();
        ViewFixture.Pump();
        Assert.True(tab.Annotations.CanUndo);
    }

    private static NativeMenuItem MenuItemOf(Raffica.Pdf.Platform.MacOS.MacMenuBinder binder, string id)
    {
        var name = Raffica.Pdf.Commands.PdfCommandCatalog.Commands.Single(c => c.Id == id).Name;
        return Items(binder.Menu).First(i => i.Header is string text && text == name);

        static IEnumerable<NativeMenuItem> Items(NativeMenu menu) =>
            menu.Items.OfType<NativeMenuItem>().SelectMany(i => i.Menu is { } inner ? Items(inner).Prepend(i) : [i]);
    }

    // A result of the search that acts on the page view (go to page N, an outline entry) leaves Start first, so the page it goes to is the one that shows.
    [AvaloniaTheory]
    [InlineData("goto")]
    [InlineData("outline")]
    public async Task AResultOfTheSearchThatGoesToAPageLeavesStartFirst(string kind)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await window.Flow.OpenAsync(Copy(fixture, "o.pdf", "outline.pdf")) ?? throw new InvalidOperationException("o.pdf did not open");
        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true } && window.OutlineOf(tab)?.Flat is not null);
        var palette = window.TitleSearch.ExtraResults!;
        Assert.Equal(0, window.ViewOf(tab)!.CurrentPage);

        window.ShowStart();
        AssertStart(window, 1);
        var entry = kind == "goto"
            ? Assert.Single(palette("2"), e => e.Group == PdfStrings.PaletteGroupGoTo)
            : Assert.Single(palette("Abschnitt 1.1"), e => e.Group == PdfStrings.PaletteGroupOutline);
        entry.Run();
        ViewFixture.Pump();

        AssertDocument(window, tab);
        Assert.Equal(1, window.ViewOf(tab)!.CurrentPage);
    }

    [AvaloniaFact]
    public async Task StartWaitsForTheOrganizeMode()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        window.ToggleOrganize();
        await ViewFixture.WaitAsync(() => tab.OrganizeIfCreated is { IsActive: true });
        tab.Organize.Selection.Set(tab.Session.Document!.PageCount, [0]);
        Assert.True(tab.Organize.Rotate(90).IsDone);
        var plan = tab.Organize.Plan;
        var version = tab.Organize.Version;
        Assert.False(plan.IsIdentity);

        // Start shown during a plan keeps the plan: nothing ends, applies or discards it, and no card asks.
        Click(window.Ribbon.FileTab!);
        AssertStart(window, 1);
        Assert.Null(window.Host.ActiveDialog);
        Assert.True(tab.OrganizeIfCreated!.IsActive);
        Assert.Same(plan, tab.Organize.Plan);
        Assert.Equal(version, tab.Organize.Version);

        // Returning shows it unchanged: the organize list in the pages pane.
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tab);
        Assert.True(tab.Organize.IsActive);
        Assert.Same(plan, tab.Organize.Plan);
        Assert.Equal(version, tab.Organize.Version);
        Assert.NotNull(Assert.IsType<PagesPane>(window.NavigationPane.Content).Organize);
        Assert.True(window.NavigationPane.IsOpen);
    }

    [AvaloniaFact]
    public async Task StartWaitsForTheRedactMode()
    {
        using var rig = await RedactUiRig.OpenAsync("redact-covered.pdf");
        var window = rig.Window;
        await rig.EnterModeAsync();
        Assert.True(await rig.MarkTermAsync("Zephyrstraße 17") > 0);
        var plan = rig.Session.Plan;
        var version = rig.Session.Version;

        // Start shown during a redaction plan keeps the plan; the pane of the mode leaves with the right slot.
        Click(window.Bar.Spine);
        AssertStart(window, 1);
        Assert.Null(window.Host.ActiveDialog);
        Assert.True(rig.Session.IsActive);
        Assert.Same(plan, rig.Session.Plan);
        Assert.Equal(version, rig.Session.Version);

        // Returning shows the plan unchanged in the pane of the mode.
        ClickChip(window, rig.Tab);
        AssertDocument(window, rig.Tab);
        Assert.True(rig.Session.IsActive);
        Assert.Same(plan, rig.Session.Plan);
        Assert.Equal(version, rig.Session.Version);
        Assert.True(window.CommentsPane.IsOpen);
        Assert.Same(window.RedactOf(rig.Tab)!.Pane, window.CommentsPane.Content);
    }

    [AvaloniaFact]
    public async Task StartKeepsTheAnnotateTool()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        window.Tools.Choose(AnnotateTool.Highlight);
        Assert.Equal(AnnotateTool.Highlight, window.Tools.Tool);

        // Esc on Start returns to the document; it does not end the tool (Esc ends the tool only from the document).
        window.ShowStart();
        Assert.Equal(AnnotateTool.Highlight, window.Tools.Tool);
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tab);
        Assert.Equal(AnnotateTool.Highlight, window.Tools.Tool);
    }

    // The B1 Start (milestone 1.3.4, task 6): what Start asks of the PDF app. Raffica PDF makes no document, so the sheet has no New section and Open is the entry.

    private sealed class FakePlaces(params StartPlace[] places) : IStartPlaces
    {
        public Task<IReadOnlyList<StartPlace>> ResolveAsync() => Task.FromResult<IReadOnlyList<StartPlace>>(places);
    }

    // The recent list of a window the fixture makes: copies of a test file in the settings folder, oldest first (the last is the newest), some of them pinned.
    private static string[] Seed(string folder, string[] names, string[]? pinned = null)
    {
        var files = new RecentFiles();
        var paths = new List<string>();
        foreach (var name in names)
        {
            var path = Path.Combine(folder, name);
            File.Copy(TestData.Pdf("pages-marked.pdf"), path, overwrite: true);
            paths.Add(path);
            files.Touch(path, DateTimeOffset.UtcNow);
        }

        foreach (var name in pinned ?? [])
        {
            Assert.True(files.SetPinned(Path.Combine(folder, name), true));
        }

        Assert.True(new RecentFilesStore(Path.Combine(folder, "recent.json")).TrySave(files));
        return [.. paths];
    }

    private static List<Button> ButtonsIn(Visual root, string cls) =>
        [.. root.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains(cls))];

    private static Button? RowNamed(PdfWindow window, string name) =>
        ButtonsIn(window.Start, "start-row").FirstOrDefault(b => AutomationProperties.GetName(b) == name);

    private static async Task<Button> RowAsync(PdfWindow window, string name)
    {
        await ViewFixture.WaitAsync(() => RowNamed(window, name) is not null);
        return RowNamed(window, name)!;
    }

    private static List<Button> ActsOf(Button row) =>
        [.. row.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("start-file")).GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("start-act"))];

    private static void Raise(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ViewFixture.Pump();
    }

    // Opens the menu of a row through its More button and runs one item by its header (the item runs after the menu has closed).
    private static void RunFromMenu(PdfWindow window, Button row, string header)
    {
        Raise(ActsOf(row)[^1]);
        var menu = window.Start.OpenMenu;
        Assert.NotNull(menu);
        menu.Items.OfType<MenuItem>().Single(i => i.Header as string == header).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Hide();
        ViewFixture.Pump();
    }

    private static Button NavItemNamed(PdfWindow window, string name) =>
        ButtonsIn(window.Start, "start-nav-item").Single(b => AutomationProperties.GetName(b) == name);

    private static Button OpenButton(PdfWindow window) => window.Start.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Open");

    private static List<string> CardTexts(PdfWindow window) =>
        [.. window.Host.ActiveDialog!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    [AvaloniaFact]
    public async Task TheSheetHasNoNewSectionAndStartsWithFiles()
    {
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["one.pdf", "two.pdf"]));
        var window = fixture.Window;
        await fixture.LoadRecentAsync();
        await ViewFixture.WaitAsync(() => ButtonsIn(window.Start, "start-row").Count == 2);

        // No tile and no heading "New": Raffica PDF makes no document.
        Assert.Empty(window.Start.Tiles);
        Assert.Empty(ButtonsIn(window.Start, "start-tile"));
        Assert.DoesNotContain(window.Start.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == ShellStrings.StartNew);

        // The sheet starts with the Files part: its heading comes first.
        var heading = window.Start.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("heading-view") && t.IsEffectivelyVisible);
        Assert.Equal(ShellStrings.StartFiles, heading.Text);

        // The other frame parts stay away on Start.
        Assert.Null(window.Frame.StatusBar);
        Assert.Null(window.Frame.TabRow);
        Assert.Null(window.Frame.Band);
        Assert.Null(window.Frame.LeftPane);
        Assert.Null(window.Frame.RightPane);
    }

    [AvaloniaFact]
    public async Task ShowingStartFocusesOpen()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        _ = await OpenCopiesAsync(fixture, "a.pdf");

        window.ShowStart();

        await ViewFixture.WaitAsync(() => window.FocusManager?.GetFocusedElement() is Button { Name: "PART_Open" });
        Assert.Equal(ShellStrings.StartOpen, AutomationProperties.GetName((Button)window.FocusManager!.GetFocusedElement()!));
    }

    [AvaloniaFact]
    public async Task OpenRunsTheOpenCommand()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var calls = 0;
        var gate = new TaskCompletionSource<IReadOnlyList<string>>();
        window.FilePicker = () =>
        {
            calls++;
            return gate.Task;
        };

        // The button runs the catalog's Open command, whose shortcut is the keycap.
        Assert.Same(Command(window, Raffica.Pdf.Commands.PdfCommandIds.Open), window.Start.OpenCommand);
        Raise(OpenButton(window));
        Assert.Equal(1, calls);

        // A second request while the picker is showing does nothing.
        Raise(OpenButton(window));
        Assert.Equal(1, calls);
        gate.SetResult([]);
        ViewFixture.Pump();

        // Ctrl+O is the same command.
        window.FilePicker = () =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };
        PressKey(window, PhysicalKey.O, RawInputModifiers.Control);
        await ViewFixture.WaitAsync(() => calls == 2);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task ALocationOpensThePickerInItsFolder(string language)
    {
        await InLanguageAsync(language, async () =>
        {
            using var fixture = WindowFixture.Create(show: false);
            var window = fixture.Window;
            var documents = Path.Combine(fixture.Folder, "Documents");
            window.Start.Places = new FakePlaces(new StartPlace(StartPlaceKind.Documents, documents));
            window.Show();
            ViewFixture.Pump();
            await fixture.LoadRecentAsync();
            string? asked = null;
            window.OpenInFolderPicker = folder =>
            {
                asked = folder;
                return Task.FromResult<IReadOnlyList<string>>([TestData.Pdf("pages-marked.pdf")]);
            };

            await ViewFixture.WaitAsync(() => ButtonsIn(window.Start, "start-nav-item").Any(b => AutomationProperties.GetName(b) == ShellStrings.StartDocuments));
            Raise(NavItemNamed(window, ShellStrings.StartDocuments));
            await ViewFixture.WaitAsync(() => asked is not null);

            // The picker starts there and the files it returns are opened; it filters nothing.
            Assert.Equal(documents, asked);
            await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        });
    }

    [AvaloniaFact]
    public async Task AFolderOfRecentFilesOpensThePickerThere()
    {
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["one.pdf", "two.pdf"]), show: false);
        var window = fixture.Window;
        window.Start.Places = new FakePlaces();
        window.Show();
        ViewFixture.Pump();
        await fixture.LoadRecentAsync();
        string? asked = null;
        window.OpenInFolderPicker = folder =>
        {
            asked = folder;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };

        await ViewFixture.WaitAsync(() => ButtonsIn(window.Start, "start-nav-item").Any(b => AutomationProperties.GetHelpText(b) == fixture.Folder));
        Raise(ButtonsIn(window.Start, "start-nav-item").First(b => AutomationProperties.GetHelpText(b) == fixture.Folder));
        await ViewFixture.WaitAsync(() => asked is not null);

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
            using var fixture = WindowFixture.Create();
            var window = fixture.Window;
            _ = await OpenCopiesAsync(fixture, "a.pdf");
            window.ShowStart();
            PdfRibbonLayoutTests.Layout(window);
            Assert.Same(Command(window, Raffica.Pdf.Commands.PdfCommandIds.Settings), window.Start.SettingsCommand);
            Assert.Equal(Raffica.Pdf.Commands.PdfCommandIds.About, window.Start.AboutCommand!.Id);
            Assert.Equal(PdfStrings.CmdSettings, window.Start.SettingsCommand!.Name);
            Assert.Equal(PdfStrings.CmdAbout, window.Start.AboutCommand.Name);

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
            ViewFixture.Pump();

            Raise(NavItemNamed(window, window.Start.AboutCommand.Name));
            await ViewFixture.WaitAsync(() => window.Host.IsOpen);
            AssertStart(window, 1);
            Assert.True(window.IsStartShown);
        });
    }

    [AvaloniaFact]
    public async Task ARowOpensItsFileAndLeavesStart()
    {
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["other.pdf"]));
        var window = fixture.Window;
        await fixture.LoadRecentAsync();
        _ = await OpenCopiesAsync(fixture, "first.pdf");
        window.ShowStart();
        AssertStart(window, 1);

        Raise(await RowAsync(window, "other.pdf"));

        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 2 && !window.IsStartShown);
        Assert.Equal("other.pdf", window.Workspace.Active!.Title);
        AssertDocument(window, window.Workspace.Active);
    }

    // A file that is gone is reported and leaves the list when its row is opened (the PDF app's rule: only a file that is gone, `PdfOpenError.FileNotFound`).
    [AvaloniaFact]
    public async Task ARowOfAFileThatIsGoneReportsAndLeavesTheList()
    {
        using var fixture = WindowFixture.Create(folder =>
        {
            var paths = Seed(folder, ["keep.pdf", "vanishing.pdf"]);
            File.Delete(paths[1]);
        });
        var window = fixture.Window;
        await fixture.LoadRecentAsync();

        Raise(await RowAsync(window, "vanishing.pdf"));
        await ViewFixture.WaitAsync(() => window.Host.IsOpen);
        Assert.Contains(CardTexts(window), t => t.Contains("vanishing.pdf", StringComparison.Ordinal));

        await ViewFixture.WaitAsync(() => RowNamed(window, "vanishing.pdf") is null);
        Assert.Equal(["keep.pdf"], window.Recent.ForStartView().Select(f => f.Name).ToArray());
    }

    [AvaloniaFact]
    public async Task PinningIsSavedAndSurvivesARestart()
    {
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["a.pdf", "b.pdf"]));
        var first = fixture.Window;
        await fixture.LoadRecentAsync();
        var row = await RowAsync(first, "a.pdf");

        Raise(ActsOf(row)[0]);

        Assert.True(first.Recent.ForStartView().Single(f => f.Name == "a.pdf").Pinned);
        await first.Recent.FlushAsync();

        // A second window on the same settings folder lists the pin, in the Pinned group, and the pin button of the row says Unpin.
        using var restarted = WindowFixture.Create(folder => File.Copy(fixture.RecentPath, Path.Combine(folder, "recent.json")));
        var second = restarted.Window;
        await restarted.LoadRecentAsync();
        var again = await RowAsync(second, "a.pdf");
        Assert.True(second.Start.Recent!.Single(f => f.Name == "a.pdf").Pinned);
        Assert.False(second.Start.Recent!.Single(f => f.Name == "b.pdf").Pinned);
        Assert.Equal(ShellStrings.StartUnpin("a.pdf"), AutomationProperties.GetName(ActsOf(again)[0]));
        Assert.Contains(second.Start.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("start-group-name") && t.Text == ShellStrings.StartGroupPinned);
    }

    [AvaloniaFact]
    public async Task RemoveTakesTheEntryOutOfTheList()
    {
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["keep.pdf", "gone.pdf"]));
        var window = fixture.Window;
        await fixture.LoadRecentAsync();

        RunFromMenu(window, await RowAsync(window, "gone.pdf"), ShellStrings.StartMenuRemove);

        await ViewFixture.WaitAsync(() => RowNamed(window, "gone.pdf") is null);
        Assert.Equal(["keep.pdf"], window.Recent.ForStartView().Select(f => f.Name).ToArray());

        // Only the list changes: the file is not touched.
        Assert.True(File.Exists(Path.Combine(fixture.Folder, "gone.pdf")));
        Assert.False(window.Host.IsOpen);
    }

    [AvaloniaFact]
    public async Task OpenFolderLaunchesTheFolder()
    {
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["here.pdf"]));
        var window = fixture.Window;
        await fixture.LoadRecentAsync();
        var launched = new List<string>();
        window.FolderOpener = folder =>
        {
            launched.Add(folder);
            return Task.FromResult(true);
        };

        RunFromMenu(window, await RowAsync(window, "here.pdf"), ShellStrings.StartMenuOpenFolder);
        await ViewFixture.WaitAsync(() => launched.Count == 1);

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
        using var fixture = WindowFixture.Create(folder =>
        {
            var files = new RecentFiles();
            files.Touch(Path.Combine(folder, "vanished", "lost.pdf"), DateTimeOffset.UtcNow);
            Assert.True(new RecentFilesStore(Path.Combine(folder, "recent.json")).TrySave(files));
        });
        var window = fixture.Window;
        await fixture.LoadRecentAsync();
        if (throughTheSeam)
        {
            window.FolderOpener = _ => Task.FromResult(false);
        }

        RunFromMenu(window, await RowAsync(window, "lost.pdf"), ShellStrings.StartMenuOpenFolder);
        await ViewFixture.WaitAsync(() => window.Host.IsOpen);

        Assert.Contains(CardTexts(window), t => t.Contains("lost.pdf", StringComparison.Ordinal));
        Assert.Empty(window.Recent.ForStartView());
        await ViewFixture.WaitAsync(() => RowNamed(window, "lost.pdf") is null);
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoStartTableWork()
    {
        // A window with a file at start: the tab arrives before Start is ever shown with a list.
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["one.pdf", "two.pdf"]), file: TestData.Pdf("pages-marked.pdf"));
        var window = fixture.Window;
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1 && window.ActiveView is { FirstSharpPageShown: true });
        await fixture.LoadRecentAsync();
        ViewFixture.Pump();

        // The list has loaded and Start has a list, but its file table, its folders and its places were never asked for: Start was never shown with a list.
        Assert.NotNull(window.Start.Recent);
        Assert.Equal(0, window.Start.FilesBuildCount);
        Assert.Equal(0, window.Start.RowBuildCount);
        Assert.False(window.Start.PlacesResolved);

        // File makes them.
        window.ShowStart();
        await ViewFixture.WaitAsync(() => window.Start.FilesBuildCount == 1 && window.Start.RowBuildCount >= 1);
        Assert.NotNull(RowNamed(window, "one.pdf"));
    }

    [AvaloniaFact]
    public async Task TheStartOfAWindowWithoutFilesListsTheFiles()
    {
        using var fixture = WindowFixture.Create(folder => Seed(folder, ["one.pdf", "two.pdf", "three.pdf"]), show: false);
        var window = fixture.Window;
        window.Start.Places = new FakePlaces();
        window.Show();
        ViewFixture.Pump();
        await fixture.LoadRecentAsync();

        await ViewFixture.WaitAsync(() => ButtonsIn(window.Start, "start-row").Count == 3);
        Assert.Equal(1, window.Start.FilesBuildCount);

        // Newest first, one group (all opened now), and the folder of the files in the left column.
        Assert.Equal(["three.pdf", "two.pdf", "one.pdf"], ButtonsIn(window.Start, "start-row").Select(b => AutomationProperties.GetName(b)!).ToArray());
        Assert.Contains(window.Start.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("start-group-name") && t.Text == ShellStrings.StartGroupToday);
        Assert.Contains(ButtonsIn(window.Start, "start-nav-item"), b => AutomationProperties.GetHelpText(b) == fixture.Folder);
    }
}
