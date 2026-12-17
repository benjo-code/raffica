using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Core.Text;
using Raffica.Pdf.Annotating;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Documents;
using Raffica.Pdf.Organizing;
using Raffica.Pdf.Panes;
using Raffica.Pdf.Tests.Printing;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Frame;
using Xunit;
using static Raffica.Pdf.Tests.Frame.PdfFrameHelpers;

namespace Raffica.Pdf.Tests.Frame;

/// <summary>
/// The side indexes of the PDF window (B1 spec 5.7) and the panes they open: one tab per pane command, current while its pane is open; the header of a pane counts and closes, and the footer
/// holds the commands of a mode. The redact mode takes the right side with a tab of its own. A pane that closes gives the keyboard to the document.
/// </summary>
public sealed class PdfSideIndexTests
{
    private static readonly string[] s_left = [PdfCommandIds.PagesPane, PdfCommandIds.OutlinePane];
    private static readonly string[] s_right = [PdfCommandIds.MarksPane];

    private static async Task<PdfTab> OpenAsync(WindowFixture fixture, string name = "a.pdf", string file = "outline.pdf")
    {
        var window = fixture.Window;
        var tab = await window.Flow.OpenAsync(Copy(fixture, name, file)) ?? throw new InvalidOperationException(name + " did not open");
        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true, IsFocused: true });
        Layout(window);
        return tab;
    }

    private static Pane HostOf(PdfWindow window, string id) => s_left.Contains(id) ? window.NavigationPane : window.CommentsPane;

    private static Button FooterButton(PdfWindow window, string id) =>
        Assert.IsType<Control>(window.NavigationPane.Footer, exactMatch: false).GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == Command(window, id).Name);

    private static async Task<PdfTab> RedactingAsync(WindowFixture fixture)
    {
        var tab = await OpenAsync(fixture, file: "pages-marked.pdf");
        await fixture.Window.ToggleRedactAsync();
        Layout(fixture.Window);
        await PageHasFocusAsync(fixture.Window);
        Assert.True(tab.Redact.IsActive);
        return tab;
    }

    private static async Task<(PdfTab Tab, OrganizeList List)> OrganizingAsync(WindowFixture fixture)
    {
        var window = fixture.Window;
        var tab = await OpenAsync(fixture, file: "pages-marked.pdf");
        window.ToggleOrganize();
        await ViewFixture.WaitAsync(() => tab.OrganizeIfCreated is { IsActive: true });
        var pane = Assert.IsType<PagesPane>(window.NavigationPane.Content);
        await ViewFixture.WaitAsync(() => pane.Organize is { } list && list.ContainerOf(2) is not null);
        Layout(window);
        return (tab, pane.Organize!);
    }

    private static int[] Order(PdfTab tab) => [.. tab.Organize.Plan.Slots.Select(s => s.SourceIndex)];

    private static async Task PressCardAsync(PdfWindow window, string button)
    {
        await PrintHost.UntilAsync(() => window.Host.ActiveDialog is { } card && card.GetVisualDescendants().OfType<Button>().Any(b => b.Name == button));
        Click(PrintHost.Find<Button>(window.Host.ActiveDialog!, button));
    }

    [AvaloniaTheory]
    [InlineData("en", "Pages", "Bookmarks", "Marks")]
    [InlineData("de", "Seiten", "Lesezeichen", "Markierungen")]
    public async Task TheTabsAreTheTable(string language, params string[] names) => await InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);

        Assert.Equal(PaneSide.Left, window.LeftIndex.Side);
        Assert.Equal(PaneSide.Right, window.RightIndex.Side);
        Assert.Same(window.LeftIndex, window.Frame.LeftIndex);
        Assert.Same(window.RightIndex, window.Frame.RightIndex);
        Assert.Equal(s_left, window.LeftIndex.Tabs.Select(t => t.Command.Id));
        Assert.Equal(s_right, window.RightIndex.Tabs.Select(t => t.Command.Id));
        Assert.Equal(names, window.LeftIndex.Tabs.Concat(window.RightIndex.Tabs).Select(t => t.Label));

        // The pages pane is open from the start; from here on nothing is.
        Assert.True(TabOf(window, PdfCommandIds.PagesPane).IsCurrent);
        window.CloseLeftPane();
        foreach (var id in s_left.Concat(s_right))
        {
            var command = Command(window, id);
            var tab = TabOf(window, id);
            Assert.Equal(command.IconKey, tab.Definition.IconKey);
            Assert.True(tab.IsEnabled, id);
            Assert.True(command.IsToggle, id);
            Assert.False(tab.IsCurrent, id);
            Assert.False(command.IsChecked, id);

            // The command, run from anywhere, makes the tab current; run again it does not.
            command.Run!();
            Assert.True(command.IsChecked, id);
            Assert.True(tab.IsCurrent, id);
            command.Run!();
            Assert.False(command.IsChecked, id);
            Assert.False(tab.IsCurrent, id);
        }
    });

    [AvaloniaFact]
    public async Task TheIndexesLeaveWithTheLastDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        Assert.Null(window.Frame.LeftIndex);
        Assert.Null(window.Frame.RightIndex);
        var tab = await OpenAsync(fixture);
        Command(window, PdfCommandIds.MarksPane).Run!();
        Layout(window);
        Assert.True(window.CommentsPane.IsOpen);

        await window.Workspace.CloseAsync(tab);
        Layout(window);

        Assert.Null(window.Frame.LeftIndex);
        Assert.Null(window.Frame.RightIndex);
        Assert.Null(window.Frame.LeftPane);
        Assert.Null(window.Frame.RightPane);
        Assert.Null(window.NavigationPane.Content);
        Assert.Null(window.CommentsPane.Content);
        Assert.All(s_left.Concat(s_right), id => Assert.False(Command(window, id).IsEnabled));
    }

    [AvaloniaTheory]
    [InlineData(PdfCommandIds.PagesPane)]
    [InlineData(PdfCommandIds.OutlinePane)]
    [InlineData(PdfCommandIds.MarksPane)]
    public async Task TheCurrentTabClosesItsPane(string id)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        window.CloseLeftPane();
        var host = HostOf(window, id);

        ClickTab(window, id);
        Assert.True(TabOf(window, id).IsCurrent);
        Assert.True(host.IsOpen);
        Assert.True(host.IsKeyboardFocusWithin, "the pane has the keyboard");

        ClickTab(window, id);
        await PageHasFocusAsync(window);
        Assert.False(TabOf(window, id).IsCurrent);
        Assert.False(host.IsOpen);
        Assert.Null(host.Content);
    }

    [AvaloniaFact]
    public async Task OneTabOpensAnotherPaneOnItsSide()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.MarksPane);
        Assert.IsType<PagesPane>(window.NavigationPane.Content);

        ClickTab(window, PdfCommandIds.OutlinePane);

        Assert.IsType<OutlinePane>(window.NavigationPane.Content);
        Assert.False(TabOf(window, PdfCommandIds.PagesPane).IsCurrent);
        Assert.True(TabOf(window, PdfCommandIds.OutlinePane).IsCurrent);
        Assert.True(window.NavigationPane.IsKeyboardFocusWithin);

        // The other side keeps its pane.
        Assert.True(window.CommentsPane.IsOpen);
        Assert.True(TabOf(window, PdfCommandIds.MarksPane).IsCurrent);
    }

    [AvaloniaFact]
    public async Task ThePaneHeadersCountAndClose()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture);
        var pages = tab.Session.Document!.PageCount;
        window.CloseLeftPane();

        (string Id, string Title)[] panes = [(PdfCommandIds.PagesPane, "Pages"), (PdfCommandIds.OutlinePane, "Bookmarks"), (PdfCommandIds.MarksPane, "Marks")];
        foreach (var (id, title) in panes)
        {
            ClickTab(window, id);
            var host = HostOf(window, id);
            await ViewFixture.WaitAsync(() => host.Count is not null);
            Assert.Equal(title, host.Title);
            Assert.Null(host.Footer);
            Assert.Equal(
                host.Content switch
                {
                    OutlinePane outline => outline.RowCount,
                    MarksPane => 0,
                    _ => pages,
                },
                host.Count);
            Assert.Same(Command(window, id), host.CloseCommand);

            // The close button runs the command of the pane, with the name of the pane, and gives the keyboard to the document.
            var close = CloseButton(host);
            Assert.Equal(ShellStrings.PaneClose(title), AutomationProperties.GetName(close));
            PointerClick(window, close);
            Assert.False(host.IsOpen, id);
            Assert.False(Command(window, id).IsChecked, id);
            Assert.False(TabOf(window, id).IsCurrent, id);
            await PageHasFocusAsync(window);
        }
    }

    [AvaloniaFact]
    public async Task TheMarksCountFollowsTheFilter()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture, file: "annotations.pdf");
        ClickTab(window, PdfCommandIds.MarksPane);
        var pane = window.MarksOf(tab)!;
        await ViewFixture.WaitAsync(() => pane.Model.IsLoaded && window.CommentsPane.Count is > 0);

        foreach (var filter in Enum.GetValues<MarkFilter>())
        {
            pane.Filter.SelectedIndex = (int)filter;
            ViewFixture.Pump();
            Assert.Equal(pane.Model.Count(filter).Marks, window.CommentsPane.Count);
        }
    }

    [AvaloniaFact]
    public async Task TheBookmarksCountFollowsTheRows()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.OutlinePane);
        var pane = Assert.IsType<OutlinePane>(window.NavigationPane.Content);
        await pane.LoadTask;
        ViewFixture.Pump();
        var before = pane.RowCount;
        Assert.Equal(before, window.NavigationPane.Count);

        var chapter2 = Enumerable.Range(0, before).First(i => pane.RowTitle(i) == "Kapitel 2");
        Assert.True(pane.ContainerOf(chapter2)!.Focus(NavigationMethod.Tab));
        PressKey(window, PhysicalKey.ArrowRight);
        Assert.Equal(before + 1, window.NavigationPane.Count);
    }

    [AvaloniaFact]
    public async Task LeavingStartBringsBackTheIndexesAndPanes()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.OutlinePane);
        ClickTab(window, PdfCommandIds.MarksPane);

        window.ShowStart();
        Layout(window);
        Assert.Null(window.Frame.LeftIndex);
        Assert.Null(window.Frame.RightIndex);
        Assert.Null(window.Frame.LeftPane);
        Assert.Null(window.Frame.RightPane);

        window.HideStart();
        Layout(window);
        Assert.Same(window.LeftIndex, window.Frame.LeftIndex);
        Assert.Same(window.RightIndex, window.Frame.RightIndex);
        Assert.True(window.LeftIndex.IsEffectivelyVisible);
        Assert.True(window.RightIndex.IsEffectivelyVisible);
        Assert.IsType<OutlinePane>(window.NavigationPane.Content);
        Assert.Same(window.MarksOf(tab), window.CommentsPane.Content);
        Assert.True(TabOf(window, PdfCommandIds.OutlinePane).IsCurrent);
        Assert.True(TabOf(window, PdfCommandIds.MarksPane).IsCurrent);
    }

    // The pane of a command chosen over Start is hidden with Start and may be open already: the choice shows it and never closes what the user cannot see.
    [AvaloniaTheory]
    [InlineData(PdfCommandIds.PagesPane)]
    [InlineData(PdfCommandIds.OutlinePane)]
    [InlineData(PdfCommandIds.MarksPane)]
    public async Task APaneCommandChosenOverStartShowsItsPane(string id)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);

        // The second time the pane is open already.
        for (var i = 0; i < 2; i++)
        {
            window.ShowStart();
            Layout(window);
            window.ChooseFromSearch(Command(window, id));
            Layout(window);
            Assert.False(window.IsStartShown);
            Assert.True(HostOf(window, id).IsOpen);
            Assert.True(TabOf(window, id).IsCurrent);
        }
    }

    [AvaloniaFact]
    public async Task F6ReachesBothIndexesAndTheStatusBar()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.MarksPane);
        Assert.True(window.CommentsPane.IsKeyboardFocusWithin);

        // The walk begins after the pane that has the keyboard.
        (Control Stop, string Name)[] ring =
        [
            (window.RightIndex, ShellStrings.SideIndexRight),
            (window.Status, ShellStrings.PaneStatusBar),
            (window.LeftIndex, ShellStrings.SideIndexLeft),
            (window.NavigationPane, "Pages"),
            (window.DocumentPane, ShellStrings.PaneDocument),
            (window.CommentsPane, "Marks"),
        ];
        foreach (var (stop, name) in ring.Concat(ring))
        {
            PressKey(window, PhysicalKey.F6);
            Assert.True(stop.IsKeyboardFocusWithin, $"F6 reaches {name}");
            Assert.True(((IPaneStop)stop).IsPaneFocused, name);
            Assert.Equal(ShellStrings.FocusPane(name), window.Status.FocusPane);
        }
    }

    // A click in a pane is where F6 goes on, on a row that takes the keyboard and on the text of the pane that does not.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task F6GoesOnFromTheRightPaneThatWasClicked(bool onARow)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 100, 150, 120)).IsDone);
        Layout(window);
        var pane = Assert.IsType<RedactPane>(window.CommentsPane.Content);
        Control target = onARow ? pane.List.GetRealizedContainers().First(c => c.IsEnabled) : pane.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Hint");

        PointerClick(window, target);
        Assert.Equal(onARow, window.CommentsPane.IsKeyboardFocusWithin);
        PressKey(window, PhysicalKey.F6);
        Assert.True(window.RightIndex.IsKeyboardFocusWithin, $"{Focused(window)}");

        PointerClick(window, target);
        PressKey(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.ActiveView!.IsFocused, $"{Focused(window)}");
    }

    [AvaloniaFact]
    public async Task ThePlaceNamedByTheStatusBarFollowsAPaneOpenedAndClosedFromItsTab()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        window.CloseLeftPane();

        PressKey(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        PressKey(window, PhysicalKey.Enter);
        Layout(window);
        Assert.True(window.NavigationPane.IsKeyboardFocusWithin);
        Assert.Equal(ShellStrings.FocusPane("Pages"), window.Status.FocusPane);
        Assert.False(window.LeftIndex.IsPaneFocused);

        // Back to the tab and close: the document has the keyboard and the mark.
        PressKey(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        PressKey(window, PhysicalKey.Enter);
        await PageHasFocusAsync(window);
        Assert.False(window.NavigationPane.IsOpen);
        Assert.Equal(ShellStrings.FocusPane(ShellStrings.PaneDocument), window.Status.FocusPane);
        Assert.True(window.DocumentPane.IsPaneFocused);
    }

    [AvaloniaTheory]
    [InlineData(PdfCommandIds.PagesPane)]
    [InlineData(PdfCommandIds.MarksPane)]
    public async Task ATabChangeFromTheCloseButtonOfAPaneGivesTheKeyboardToTheDocument(string id)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var first = await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.MarksPane);
        await OpenAsync(fixture, "b.pdf");
        ClickTab(window, PdfCommandIds.MarksPane);
        var host = HostOf(window, id);
        Assert.True(CloseButton(host).Focus(NavigationMethod.Tab));

        window.Workspace.Select(first);
        await PageHasFocusAsync(window);
        Layout(window);
        Assert.True(window.ActiveView!.IsFocused);

        // Enter belongs to the document now and closes no pane.
        PressKey(window, PhysicalKey.Enter);
        Assert.True(host.IsOpen);
    }

    [AvaloniaFact]
    public async Task ATabChangeFromASideIndexGivesTheKeyboardToTheDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var first = await OpenAsync(fixture);
        await OpenAsync(fixture, "b.pdf");
        PressKey(window, PhysicalKey.F6);
        Assert.True(window.RightIndex.IsKeyboardFocusWithin);

        window.Workspace.Select(first);
        await PageHasFocusAsync(window);
        Layout(window);

        Assert.Equal(ShellStrings.FocusPane(ShellStrings.PaneDocument), window.Status.FocusPane);
        Assert.True(window.DocumentPane.IsPaneFocused);
    }

    [AvaloniaFact]
    public async Task FieldCodesSixAndSevenFocusPaneOrIndex()
    {
        using var fixture = WindowFixture.Create(keyTips: true);
        var window = fixture.Window;
        await OpenAsync(fixture);

        void Tap(PhysicalKey key)
        {
            window.ActiveView!.Focus();
            ViewFixture.Pump();
            window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
            window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
            Layout(window);
            Assert.Equal(window.NavigationPane.IsOpen ? null : "6", BadgeOn(window.LeftIndex));
            Assert.Equal(window.CommentsPane.IsOpen ? null : "7", BadgeOn(window.RightIndex));
            PressKey(window, key);
        }

        // The pages pane is open from the start, the marks pane is not.
        Tap(PhysicalKey.Digit6);
        Assert.True(window.NavigationPane.IsKeyboardFocusWithin);
        Tap(PhysicalKey.Digit7);
        Assert.True(window.RightIndex.IsKeyboardFocusWithin);

        ClickTab(window, PdfCommandIds.PagesPane);
        ClickTab(window, PdfCommandIds.MarksPane);
        Tap(PhysicalKey.Digit6);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        Tap(PhysicalKey.Digit7);
        Assert.True(window.CommentsPane.IsKeyboardFocusWithin);
    }

    // The code of a side stands at the top of its pane or index, over no text, icon or button, in both languages and with every pane of the side.
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task TheCodesOfTheSidesStandAtTheTopAndCoverNothing(string language) => await InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create(keyTips: true);
        var window = fixture.Window;
        await OpenAsync(fixture);

        void Check()
        {
            window.ActiveView!.Focus();
            ViewFixture.Pump();
            window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
            window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
            Layout(window);
            Assert.Empty(BadgeFit.FindOnSide(window, window.NavigationPane, window.LeftIndex));
            Assert.Empty(BadgeFit.FindOnSide(window, window.CommentsPane, window.RightIndex));
            PressKey(window, PhysicalKey.Escape);
        }

        Check();
        foreach (var definition in window.LeftIndex.Tabs.Concat(window.RightIndex.Tabs))
        {
            if (definition.Command.EnabledWhen?.Invoke() is false)
            {
                continue;
            }

            ClickTab(window, definition.Command.Id);
            Check();
        }
    });

    private static Control Focused(PdfWindow window) => Assert.IsType<Control>(window.FocusManager!.GetFocusedElement(), exactMatch: false);

    private static bool HasRing(Control control) => control.Classes.Contains(":focus-visible");

    // A pane that a click opens takes the keyboard without the ring; the next key that moves the focus shows it. Opened with the keyboard, the ring is there at once.
    [AvaloniaTheory]
    [InlineData(PdfCommandIds.PagesPane)]
    [InlineData(PdfCommandIds.OutlinePane)]
    [InlineData(PdfCommandIds.MarksPane)]
    public async Task APaneOpenedByAClickShowsNoRing(string id)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        window.CloseLeftPane();
        Layout(window);
        var pane = HostOf(window, id);

        ClickTab(window, id);
        await ReadAsync();
        Assert.False(HasRing(Focused(window)), Focused(window).ToString());
        PressKey(window, PhysicalKey.Tab);
        Assert.True(HasRing(Focused(window)), Focused(window).ToString());

        // With the keyboard: Enter on the tab, reached by F6.
        ClickTab(window, id);
        await PageHasFocusAsync(window);
        while (!TabOf(window, id).IsFocused)
        {
            PressKey(window, id == PdfCommandIds.OutlinePane && window.LeftIndex.IsKeyboardFocusWithin ? PhysicalKey.ArrowDown : PhysicalKey.F6);
        }

        PressKey(window, PhysicalKey.Enter);
        Layout(window);
        await ReadAsync();
        Assert.True(HasRing(Focused(window)), Focused(window).ToString());

        async Task ReadAsync()
        {
            Assert.True(pane.IsOpen);
            if (pane.Content is OutlinePane bookmarks)
            {
                await ViewFixture.WaitAsync(() => bookmarks.List.IsKeyboardFocusWithin);
            }

            Assert.True(pane.IsKeyboardFocusWithin);
        }
    }

    // The item of the status bar and the button of the ribbon are clicked, the shortcut is typed.
    [AvaloniaFact]
    public async Task TheRingFollowsTheWayAPaneWasOpenedElsewhere()
    {
        using var fixture = WindowFixture.Create(width: 1920);
        var window = fixture.Window;
        await OpenAsync(fixture);
        PointerClick(window, window.StatusItems.Marks);
        Assert.True(window.CommentsPane.IsKeyboardFocusWithin);
        Assert.False(HasRing(Focused(window)));
        PointerClick(window, window.StatusItems.Marks);
        await PageHasFocusAsync(window);

        window.Ribbon.ActiveTab = window.Ribbon.Definition!.Tabs.Single(t => t.Letter == "V");
        Layout(window);
        var button = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Single(b => b.Definition.Id == PdfCommandIds.OutlinePane);
        PointerClick(window, button);
        await ViewFixture.WaitAsync(() => window.NavigationPane.Content is OutlinePane { List.IsKeyboardFocusWithin: true });
        Assert.False(HasRing(Focused(window)));

        // The pages pane with its shortcut: the keyboard asked.
        PressKey(window, PhysicalKey.Digit1, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.IsType<PagesPane>(window.NavigationPane.Content);
        Assert.True(window.NavigationPane.IsKeyboardFocusWithin);
        Assert.True(HasRing(Focused(window)));
    }

    // The row the list starts at is the current page, whichever way the pane was opened.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePagesStartAtTheCurrentPage(bool byPointer)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture, file: "text-dense.pdf");
        window.CloseLeftPane();
        window.ActiveView!.GoToPage(3);
        Layout(window);

        if (byPointer)
        {
            ClickTab(window, PdfCommandIds.PagesPane);
        }
        else
        {
            PressKey(window, PhysicalKey.F6, RawInputModifiers.None);
            while (!TabOf(window, PdfCommandIds.PagesPane).IsFocused)
            {
                PressKey(window, PhysicalKey.F6);
            }

            PressKey(window, PhysicalKey.Enter);
            Layout(window);
        }

        var pane = Assert.IsType<PagesPane>(window.NavigationPane.Content);
        Assert.Equal(3, pane.List.SelectedIndex);
        Assert.Same(pane.ContainerOf(3), Focused(window));
        Assert.Equal(!byPointer, HasRing(Focused(window)));
    }

    // The ribbon's button is the same switch: it gives the keyboard to the pane it opens, and to the document when it closes it.
    [AvaloniaFact]
    public async Task TheRibbonCommandMovesTheKeyboardAsTheTabDoes()
    {
        using var fixture = WindowFixture.Create(width: 1920);
        var window = fixture.Window;
        await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.MarksPane);

        Command(window, PdfCommandIds.MarksPane).Run!();
        await PageHasFocusAsync(window);
        Assert.False(window.CommentsPane.IsOpen);
        Command(window, PdfCommandIds.OutlinePane).Run!();
        Layout(window);
        Assert.True(window.NavigationPane.IsKeyboardFocusWithin);
    }

    // The bookmarks are read once per document; opened before they are read, the pane takes the keyboard into its rows as soon as they are there.
    [AvaloniaFact]
    public async Task TheBookmarksTakeTheKeyboardWhenTheyAreRead()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.OutlinePane);
        var pane = Assert.IsType<OutlinePane>(window.NavigationPane.Content);
        await pane.LoadTask;
        await ViewFixture.WaitAsync(() => pane.List.IsKeyboardFocusWithin);
        PressKey(window, PhysicalKey.ArrowDown);
        Assert.Equal(1, pane.List.SelectedIndex);
    }

    [AvaloniaFact]
    public async Task ADocumentThatDoesNotOpenLeavesTheSidesAlone()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var broken = Path.Combine(fixture.Folder, "broken.pdf");
        File.WriteAllText(broken, "no pdf");
        Assert.Null(await window.Flow.OpenAsync(broken));
        ViewFixture.Pump();
        Assert.Null(window.Frame.LeftIndex);
        await PressCardAsync(window, "PART_Ok");

        var tab = await OpenAsync(fixture);
        ClickTab(window, PdfCommandIds.OutlinePane);
        Assert.Null(await window.Flow.OpenAsync(broken));
        ViewFixture.Pump();
        Assert.Same(tab, window.Workspace.Active);
        Assert.True(TabOf(window, PdfCommandIds.OutlinePane).IsCurrent);
    }

    // After an Apply the tab is made anew over the rewritten document: the panes, their counts and the tabs follow.
    [AvaloniaFact]
    public async Task ARebuiltTabBringsItsPanesBack()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture, file: "pages-marked.pdf");
        ClickTab(window, PdfCommandIds.MarksPane);
        var pages = window.NavigationPane.Content;
        var marks = window.CommentsPane.Content;

        window.RebuildTab(tab, 1);
        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true, IsFocused: true });
        Layout(window);

        Assert.NotSame(pages, window.NavigationPane.Content);
        Assert.NotSame(marks, window.CommentsPane.Content);
        Assert.Equal(6, window.NavigationPane.Count);
        Assert.True(TabOf(window, PdfCommandIds.PagesPane).IsCurrent);
        Assert.True(TabOf(window, PdfCommandIds.MarksPane).IsCurrent);
        await ViewFixture.WaitAsync(() => window.CommentsPane.Count is not null);
    }

    // ---- the redact mode ----

    [AvaloniaTheory]
    [InlineData("en", "Redact")]
    [InlineData("de", "Schwärzen")]
    public async Task TheRedactModeTakesTheRightSide(string language, string name) => await InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await OpenAsync(fixture, file: "pages-marked.pdf");
        ClickTab(window, PdfCommandIds.MarksPane);
        Assert.Equal(s_right, window.RightIndex.Tabs.Select(t => t.Command.Id));

        await window.ToggleRedactAsync();
        Layout(window);

        // Its own tab, current; the marks wait for the end of the mode.
        Assert.Equal([PdfCommandIds.MarksPane, PdfCommandIds.RedactMode], window.RightIndex.Tabs.Select(t => t.Command.Id));
        Assert.Equal(name, window.RightIndex.Tabs[1].Label);
        Assert.True(TabOf(window, PdfCommandIds.RedactMode).IsCurrent);
        var marks = TabOf(window, PdfCommandIds.MarksPane);
        Assert.False(marks.IsCurrent);
        Assert.False(marks.IsEnabled);
        var reason = Command(window, PdfCommandIds.MarksPane).CurrentDisabledReason;
        Assert.False(string.IsNullOrEmpty(reason));
        Assert.Equal(reason, Assert.IsType<TooltipContent>(ToolTip.GetTip(marks)).Description);
        Assert.True(ToolTip.GetShowOnDisabled(marks));
        Assert.Equal(reason, AutomationProperties.GetHelpText(marks));

        // The pane counts the marks and has no close button; its footer holds Apply, off with its reason until there is something to apply.
        var pane = Assert.IsType<RedactPane>(window.CommentsPane.Content);
        Assert.Equal(name, window.CommentsPane.Title);
        Assert.Null(window.CommentsPane.CloseCommand);
        Assert.DoesNotContain(window.CommentsPane.GetVisualDescendants().OfType<Button>(), b => b.Name == "PART_Close");
        Assert.Equal(0, window.CommentsPane.Count);
        Assert.True(Assert.IsType<Control>(window.CommentsPane.Footer, exactMatch: false).IsVisualAncestorOf(pane.ApplyButton));
        Assert.False(pane.ApplyButton.IsEnabled);
        Assert.Equal(PdfStrings.ReasonNothingMarkedToRedact, AutomationProperties.GetHelpText(pane.ApplyButton));
        Assert.True(ToolTip.GetShowOnDisabled(pane.ApplyButton));
        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 100, 150, 120)).IsDone);
        ViewFixture.Pump();
        Assert.Equal(1, window.CommentsPane.Count);
        Assert.True(pane.ApplyButton.IsEnabled);
        tab.Redact.Undo();
        ViewFixture.Pump();

        // The tab ends the mode, and the marks pane that was open before comes back.
        ClickTab(window, PdfCommandIds.RedactMode);
        await ViewFixture.WaitAsync(() => !tab.Redact.IsActive);
        Layout(window);
        Assert.Equal(s_right, window.RightIndex.Tabs.Select(t => t.Command.Id));
        Assert.Same(window.MarksOf(tab), window.CommentsPane.Content);
        Assert.Same(Command(window, PdfCommandIds.MarksPane), window.CommentsPane.CloseCommand);
        Assert.True(TabOf(window, PdfCommandIds.MarksPane).IsEnabled);
        Assert.Null(window.CommentsPane.Footer);
    });

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EndingTheRedactModeMovesTheFocusToMarks(bool byPointer)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        if (byPointer)
        {
            ClickTab(window, PdfCommandIds.RedactMode);
        }
        else
        {
            PressKey(window, PhysicalKey.F6);
            PressKey(window, PhysicalKey.F6);
            Assert.True(TabOf(window, PdfCommandIds.RedactMode).IsFocused, "the index gives the keyboard to its current tab");
            PressKey(window, PhysicalKey.Enter);
        }

        await ViewFixture.WaitAsync(() => !tab.Redact.IsActive);
        await ViewFixture.WaitAsync(() => TabOf(window, PdfCommandIds.MarksPane).IsFocused);
        Layout(window);
        Assert.True(TabOf(window, PdfCommandIds.MarksPane).IsFocused);
        Assert.Equal(byPointer ? null : ShellStrings.FocusPane(ShellStrings.SideIndexRight), window.Status.FocusPane);
    }

    [AvaloniaFact]
    public async Task TheRedactTabAsksAboutAPendingPlan()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 100, 150, 120)).IsDone);
        ViewFixture.Pump();

        // Cancel keeps the mode, its tab and the keyboard there.
        ClickTab(window, PdfCommandIds.RedactMode);
        await PressCardAsync(window, "PART_Cancel");
        Layout(window);
        Assert.True(tab.Redact.IsActive);
        Assert.True(TabOf(window, PdfCommandIds.RedactMode).IsCurrent);
        Assert.False(window.Host.IsOpen);

        // Discard ends it; the focus goes to Marks, also after the card.
        ClickTab(window, PdfCommandIds.RedactMode);
        await PressCardAsync(window, "PART_Discard");
        await ViewFixture.WaitAsync(() => !tab.Redact.IsActive);
        await ViewFixture.WaitAsync(() => TabOf(window, PdfCommandIds.MarksPane).IsFocused);
    }

    [AvaloniaFact]
    public async Task EndingTheRedactModeFromThePageKeepsTheKeyboardInTheDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);

        PressKey(window, PhysicalKey.Escape);
        await ViewFixture.WaitAsync(() => !tab.Redact.IsActive);
        Layout(window);

        Assert.True(window.ActiveView!.IsFocused);
        Assert.False(window.CommentsPane.IsOpen);
    }

    // Delete in the pane removes the selected marks; a footer button that has the focus must not take the key away from them.
    [AvaloniaFact]
    public async Task DeleteWorksOnTheMarksFromTheFooterOfTheRedactPane()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 100, 150, 120)).IsDone);
        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 200, 150, 220)).IsDone);
        tab.Redact.Selection.Set(tab.Redact.Plan.Marks.Take(1).Select(m => m.Id));
        ViewFixture.Pump();
        var pane = Assert.IsType<RedactPane>(window.CommentsPane.Content);
        Assert.True(pane.ApplyButton.Focus(NavigationMethod.Tab));

        PressKey(window, PhysicalKey.Delete);

        Assert.Single(tab.Redact.Plan.Marks);
        Assert.Equal(1, window.CommentsPane.Count);
    }

    // Deleting the last mark turns Apply off under the keyboard: it stays in the pane, on the first control there, never on the page behind it.
    [AvaloniaFact]
    public async Task ApplyThatTurnsOffKeepsTheKeyboardInTheRedactPane()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 100, 150, 120)).IsDone);
        tab.Redact.Selection.Set(tab.Redact.Plan.Marks.Select(m => m.Id));
        ViewFixture.Pump();
        var pane = Assert.IsType<RedactPane>(window.CommentsPane.Content);
        Assert.True(pane.ApplyButton.Focus(NavigationMethod.Tab));

        PressKey(window, PhysicalKey.Delete);
        await Task.Delay(100);
        Layout(window);

        Assert.Empty(tab.Redact.Plan.Marks);
        Assert.False(pane.ApplyButton.IsEnabled);
        Assert.Same(pane.LookToggle, Focused(window));
        Assert.True(HasRing(pane.LookToggle));
    }

    private static Guid MarkOf(Control row) => (Guid)row.DataContext!.GetType().GetProperty("Id")!.GetValue(row.DataContext)!;

    // Deleted in the list itself, the marks leave the keyboard in the pane as well: on the mark that moved up to the place, else on the last one, else on the first control, never on the page behind it.
    // The key held down takes no further mark: the next one has the keyboard and is not selected.
    [AvaloniaTheory]
    [InlineData(1, 0)]
    [InlineData(3, 0)]
    [InlineData(3, 2)]
    [InlineData(3, 3)]
    public async Task DeletingMarksInTheListKeepsTheKeyboardInTheRedactPane(int count, int which)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        for (var i = 0; i < count; i++)
        {
            Assert.True(tab.Redact.AddArea(i / 2, new PageRect(50, 100 + (100 * i), 150, 120 + (100 * i))).IsDone);
        }

        Layout(window);
        var pane = Assert.IsType<RedactPane>(window.CommentsPane.Content);
        var rows = pane.List.GetRealizedContainers().Where(c => c.IsEnabled).ToList();
        Assert.Equal(count, rows.Count);
        Assert.True(rows[Math.Min(which, count - 1)].Focus(NavigationMethod.Tab));
        if (which == count)
        {
            tab.Redact.Selection.Set(tab.Redact.Plan.Marks.Select(m => m.Id));
            ViewFixture.Pump();
        }
        else
        {
            PressKey(window, PhysicalKey.Space);
        }

        var ids = rows.Select(MarkOf).ToList();
        for (var i = 0; i < 3; i++)
        {
            PressKey(window, PhysicalKey.Delete);
            await Task.Delay(100);
            Layout(window);
        }

        var left = which == count ? 0 : count - 1;
        Assert.Equal(left, tab.Redact.Plan.Marks.Count);
        var focused = Focused(window);
        if (left == 0)
        {
            Assert.Same(pane.LookToggle, focused);
        }
        else
        {
            Assert.True(Assert.IsType<ListBoxItem>(focused).IsEnabled);
            Assert.Equal(ids[which == count - 1 ? which - 1 : which + 1], MarkOf(focused));
        }

        Assert.True(HasRing(focused));
    }

    // A change of the marks builds the list again: the row with the keyboard keeps it, and a ring only comes with the keyboard.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMarkAddedOrTakenAwayElsewhereLeavesTheKeyboardOnItsRow(bool clicked)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(tab.Redact.AddArea(i / 2, new PageRect(50, 150 + (50 * i), 150, 170 + (50 * i))).IsDone);
        }

        Layout(window);
        var pane = Assert.IsType<RedactPane>(window.CommentsPane.Content);
        var row = pane.List.GetRealizedContainers().Last(c => c.IsEnabled);
        var mark = MarkOf(row);
        if (clicked)
        {
            PointerClick(window, row);
        }
        else
        {
            Assert.True(row.Focus(NavigationMethod.Tab));
            PressKey(window, PhysicalKey.Space);
        }

        Assert.Equal((mark, !clicked), (MarkOf(Focused(window)), HasRing(Focused(window))));

        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 100, 150, 120)).IsDone);
        await Task.Delay(100);
        Layout(window);
        Assert.Equal((mark, !clicked), (MarkOf(Focused(window)), HasRing(Focused(window))));

        var first = pane.List.GetRealizedContainers().First(c => c.IsEnabled);
        Assert.True(tab.Redact.Delete(new HashSet<Guid> { MarkOf(first) }).IsDone);
        await Task.Delay(100);
        Layout(window);
        Assert.Equal((mark, !clicked), (MarkOf(Focused(window)), HasRing(Focused(window))));
    }

    // Apply can turn off for another reason while marks are there (a job runs): the keyboard goes to the first mark.
    [AvaloniaFact]
    public async Task ApplyThatTurnsOffWithMarksLeftGivesTheKeyboardToTheList()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await RedactingAsync(fixture);
        Assert.True(tab.Redact.AddArea(0, new PageRect(50, 100, 150, 120)).IsDone);
        Layout(window);
        var pane = Assert.IsType<RedactPane>(window.CommentsPane.Content);
        Assert.True(pane.ApplyButton.Focus(NavigationMethod.Tab));

        var apply = pane.ApplyCommand!()!;
        pane.ApplyCommand = () => apply with { EnabledWhen = () => false };
        pane.RefreshFooter();
        await ViewFixture.WaitAsync(() => pane.List.IsKeyboardFocusWithin);
        Assert.IsType<ListBoxItem>(Focused(window));
    }

    // A document in the redact mode beside one that is not: the right side follows the document that shows.
    [AvaloniaFact]
    public async Task TheRightSideFollowsTheDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var redacting = await RedactingAsync(fixture);
        var other = await OpenAsync(fixture, "b.pdf");
        Assert.Equal(s_right, window.RightIndex.Tabs.Select(t => t.Command.Id));
        Assert.True(TabOf(window, PdfCommandIds.MarksPane).IsEnabled);
        Assert.False(window.CommentsPane.IsOpen);

        window.Workspace.Select(redacting);
        Layout(window);
        Assert.Equal([PdfCommandIds.MarksPane, PdfCommandIds.RedactMode], window.RightIndex.Tabs.Select(t => t.Command.Id));
        Assert.IsType<RedactPane>(window.CommentsPane.Content);

        // Start hides it all, and it comes back as it was.
        window.ShowStart();
        Layout(window);
        Assert.Null(window.Frame.RightIndex);
        window.HideStart();
        Layout(window);
        Assert.True(TabOf(window, PdfCommandIds.RedactMode).IsCurrent);

        // The document closes: its tab and its pane go with it.
        await window.Workspace.CloseAsync(redacting);
        Layout(window);
        Assert.Same(other, window.Workspace.Active);
        Assert.Equal(s_right, window.RightIndex.Tabs.Select(t => t.Command.Id));
        Assert.Null(window.CommentsPane.Content);
        Assert.Null(window.CommentsPane.Footer);
    }

    // Neither the indexes nor the panes, the footer or the status bar hold a document that was closed.
    [AvaloniaFact]
    public async Task AClosedDocumentIsLetGo()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture, file: "pages-marked.pdf");
        var closed = await OpenUseAndCloseAsync(fixture);
        for (var i = 0; i < 100 && closed.IsAlive; i++)
        {
            SettleFrame(window);
            await Task.Delay(20);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(closed.IsAlive);
    }

    // A method of its own, so that no local of the test holds the tab.
    private static async Task<WeakReference> OpenUseAndCloseAsync(WindowFixture fixture)
    {
        var window = fixture.Window;
        var tab = await OpenAsync(fixture, "b.pdf", "annotations.pdf");
        window.CommandOf(PdfCommandIds.MarksPane)!.Run!();
        await ViewFixture.WaitAsync(() => window.MarksOf(tab) is { Model.IsLoaded: true });
        window.ToggleOrganize();
        await ViewFixture.WaitAsync(() => tab.OrganizeIfCreated is { IsActive: true });
        Layout(window);
        Assert.NotNull(window.NavigationPane.Footer);
        window.ToggleOrganize();
        await ViewFixture.WaitAsync(() => tab.OrganizeIfCreated is not { IsActive: true });
        await window.Workspace.CloseAsync(tab);
        Layout(window);
        return new WeakReference(tab);
    }

    // ---- the organize mode ----

    [AvaloniaFact]
    public async Task ThePagesFooterShowsInTheOrganizeModeOnly()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var (tab, _) = await OrganizingAsync(fixture);
        var pane = Assert.IsType<PagesPane>(window.NavigationPane.Content);

        var footer = Assert.IsType<Control>(window.NavigationPane.Footer, exactMatch: false);
        Assert.Contains(footer.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Page" && t.Classes.Contains("index-small"));
        string[] ids = [PdfCommandIds.RotateRight, PdfCommandIds.MovePagesUp, PdfCommandIds.MovePagesDown, PdfCommandIds.DeletePages];
        Assert.Equal(ids.Select(id => Command(window, id).Name), footer.GetVisualDescendants().OfType<Button>().Select(AutomationProperties.GetName));

        // Nothing is selected: every button is off and says why.
        tab.Organize.Selection.Clear();
        ViewFixture.Pump();
        foreach (var id in ids)
        {
            var button = FooterButton(window, id);
            Assert.False(button.IsEnabled, id);
            Assert.Equal(Command(window, id).CurrentDisabledReason, AutomationProperties.GetHelpText(button));
            Assert.True(ToolTip.GetShowOnDisabled(button), id);
        }

        tab.Organize.Selection.Select(1);
        ViewFixture.Pump();
        Assert.All(ids, id => Assert.True(FooterButton(window, id).IsEnabled, id));
        PointerClick(window, FooterButton(window, PdfCommandIds.RotateRight));
        Assert.Equal(90, tab.Organize.Plan.Slots[1].ExtraRotation);
        PointerClick(window, FooterButton(window, PdfCommandIds.MovePagesDown));
        Assert.Equal([0, 2, 1, 3, 4, 5], Order(tab));
        PointerClick(window, FooterButton(window, PdfCommandIds.MovePagesUp));
        Assert.Equal([0, 1, 2, 3, 4, 5], Order(tab));
        PointerClick(window, FooterButton(window, PdfCommandIds.DeletePages));
        Assert.Equal([0, 2, 3, 4, 5], Order(tab));
        Assert.Equal(5, window.NavigationPane.Count);

        // The bookmarks have none, and the end of the mode takes it away.
        window.ShowOutlinePane();
        Assert.Null(window.NavigationPane.Footer);
        window.ShowPagesPane();
        Assert.Same(footer, window.NavigationPane.Footer);
        while (tab.Organize.CanUndo)
        {
            tab.Organize.Undo();
        }

        ViewFixture.Pump();
        window.ToggleOrganize();
        await ViewFixture.WaitAsync(() => !tab.Organize.IsActive);
        ViewFixture.Pump();
        Assert.Same(pane, window.NavigationPane.Content);
        Assert.Null(window.NavigationPane.Footer);
        Assert.Equal(6, window.NavigationPane.Count);
    }

    [AvaloniaFact]
    public async Task ThePagesPaneMakesNoFooterBeforeTheOrganizeMode()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        await OpenAsync(fixture, file: "pages-marked.pdf");
        Assert.Null(window.NavigationPane.Footer);
        Assert.Equal(6, window.NavigationPane.Count);
        Assert.Null(Assert.IsType<PagesPane>(window.NavigationPane.Content).FooterIfCreated);
    }

    // After a click in the footer the keys of the organize list act on the selected pages as if the list had the keyboard, and on nothing else.
    [AvaloniaFact]
    public async Task TheKeysOfTheOrganizeListWorkFromTheFooter()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var (tab, _) = await OrganizingAsync(fixture);
        tab.Organize.Selection.Select(1);
        ViewFixture.Pump();
        var rotate = FooterButton(window, PdfCommandIds.RotateRight);
        PointerClick(window, rotate);
        Assert.True(rotate.IsFocused);
        Assert.Equal(90, tab.Organize.Plan.Slots[1].ExtraRotation);

        // Alt and an arrow move the page.
        PressKey(window, PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.Equal([0, 2, 1, 3, 4, 5], Order(tab));
        Assert.True(window.NavigationPane.IsKeyboardFocusWithin);

        // Space presses the button that has the focus.
        Assert.True(rotate.Focus(NavigationMethod.Tab));
        PressKey(window, PhysicalKey.Space);
        Assert.Equal(180, tab.Organize.Plan.Slots[2].ExtraRotation);

        // Ctrl+A selects the pages, not the text of the document behind them.
        Assert.True(rotate.Focus(NavigationMethod.Tab));
        PressKey(window, PhysicalKey.A, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        Assert.Equal(6, tab.Organize.Selection.Positions.Count);
        Assert.False(window.TextOf(tab)!.Selection.HasSelection);

        // Delete deletes the selected page.
        tab.Organize.Selection.Select(2);
        ViewFixture.Pump();
        Assert.True(rotate.Focus(NavigationMethod.Tab));
        PressKey(window, PhysicalKey.Delete);
        Assert.Equal([0, 2, 3, 4, 5], Order(tab));
        Assert.True(window.NavigationPane.IsKeyboardFocusWithin);
    }

    // From the header of the pane (its close button) only the keys that change nothing go to the list: who presses Delete on "Close" does not mean the selected pages.
    // Enter and Space stay with the button, and Copy copies no text of the document behind the pane.
    [AvaloniaFact]
    public async Task OnlyKeysThatChangeNothingGoFromTheHeaderToTheOrganizeList()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var (tab, _) = await OrganizingAsync(fixture);
        var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        var close = CloseButton(window.NavigationPane);
        Assert.True(close.Focus(NavigationMethod.Tab));

        PressKey(window, PhysicalKey.A, command);
        Assert.Equal(6, tab.Organize.Selection.Positions.Count);
        Assert.False(window.TextOf(tab)!.Selection.HasSelection);
        PressKey(window, PhysicalKey.C, command);
        Assert.True(close.IsFocused);

        tab.Organize.Selection.Select(1);
        ViewFixture.Pump();
        (PhysicalKey Key, RawInputModifiers Modifiers)[] changing =
        [
            (PhysicalKey.Delete, RawInputModifiers.None),
            (PhysicalKey.ArrowDown, RawInputModifiers.Alt),
            (PhysicalKey.ArrowUp, RawInputModifiers.Alt),
            (PhysicalKey.Home, RawInputModifiers.Alt),
            (PhysicalKey.End, RawInputModifiers.Alt),
            (PhysicalKey.BracketLeft, RawInputModifiers.None),
            (PhysicalKey.BracketRight, RawInputModifiers.None),
            (PhysicalKey.D, command),
        ];
        Assert.All(changing, k =>
        {
            PressKey(window, k.Key, k.Modifiers);
            Assert.Equal([0, 1, 2, 3, 4, 5], Order(tab));
            Assert.All(tab.Organize.Plan.Slots, slot => Assert.Equal(0, slot.ExtraRotation));
            Assert.Equal([1], tab.Organize.Selection.Positions);
            Assert.True(close.IsFocused);
        });

        PressKey(window, PhysicalKey.Space);
        Assert.False(window.NavigationPane.IsOpen);
    }

    // A button that turns off under the keyboard (its page is the last one now) gives the focus to the list, never to the document.
    [AvaloniaFact]
    public async Task AFooterButtonThatTurnsOffGivesTheKeyboardToTheList()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var (tab, list) = await OrganizingAsync(fixture);
        tab.Organize.Selection.Select(1);
        ViewFixture.Pump();
        var rotate = FooterButton(window, PdfCommandIds.RotateRight);
        PointerClick(window, rotate);
        Assert.True(rotate.IsFocused);

        // Nothing is selected any more: the four buttons are off.
        tab.Organize.Selection.Clear();
        ViewFixture.Pump();
        Assert.False(rotate.IsEnabled);
        await ViewFixture.WaitAsync(() => list.IsKeyboardFocusWithin);
    }
}
