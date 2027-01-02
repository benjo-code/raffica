using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>The tabs of the sheets under the cells, and the keys that go from sheet to sheet.</summary>
public sealed class SheetTabStripTests
{
    private const string OneRow = "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>";

    private static byte[] Sheets(params (string Name, string? State)[] sheets) =>
        sheets.Aggregate(new XlsxBuilder(), (builder, s) => builder.Sheet(OneRow, name: s.Name, state: s.State)).Build();

    private static byte[] Sheets(int count) => Sheets([.. Enumerable.Range(1, count).Select(i => ($"Sheet {i}", (string?)null))]);

    private static SheetTabStrip Strip(SheetsWindow window) => (SheetTabStrip)window.Workspace.Active!.View.SheetTabs!;

    private static List<SheetTab> TabsOf(SheetsWindow window) => [.. Strip(window).List.GetRealizedContainers().Cast<SheetTab>().OrderBy(t => t.Bounds.X)];

    private static string[] NamesOf(SheetsWindow window) => [.. TabsOf(window).Select(t => t.Model!.Name)];

    private static SheetTab TabOf(SheetsWindow window, string name) => TabsOf(window).Single(t => t.Model!.Name == name);

    private static string? Current(SheetsWindow window) => TabsOf(window).SingleOrDefault(t => t.IsSelected)?.Model!.Name;

    private static bool IsInView(SheetsWindow window, SheetTab tab)
    {
        var list = Strip(window).List;
        var left = tab.TranslatePoint(default, list)!.Value.X;
        return left > -0.5 && left + tab.Bounds.Width < list.Bounds.Width + 0.5;
    }

    private static bool IsCurrentInView(SheetsWindow window) => TabsOf(window).SingleOrDefault(t => t.IsSelected) is { } tab && IsInView(window, tab);

    // The scroll buttons come and go with a layout of their own.
    private static void Settle(SheetsWindow window)
    {
        Layout(window);
        Layout(window);
    }

    private static void Arrange(SheetsWindow window, double width, bool withNavigator)
    {
        window.Width = width;
        if (withNavigator)
        {
            window.RunCommand(SheetsCommandIds.Navigator);
        }

        Settle(window);
    }

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    // Two clicks at one place are a double click, which is for another name: a second one goes a few pixels beside.
    private static void ClickAt(SheetsWindow window, Control control, RawInputModifiers modifiers = RawInputModifiers.None, double dx = 0)
    {
        Layout(window);
        var at = control.TranslatePoint(new Point((control.Bounds.Width / 2) + dx, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left, modifiers);
        window.MouseUp(at, MouseButton.Left, modifiers);
        Layout(window);
    }

    private static async Task<SheetsWindow> OpenAsync(WindowFixture fixture, byte[] content, string name = "a.xlsx")
    {
        var window = await fixture.ShowWithAsync(fixture.NewFile(name, content));
        await WaitAsync(() => window.Workspace.Active!.Session.Outline.IsComplete);
        Layout(window);
        return window;
    }

    [AvaloniaFact]
    public async Task HiddenSheetsHaveNoTab()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(("one", null), ("two", "hidden"), ("three", "veryHidden"), ("four", null)));
        Assert.Equal(["one", "four"], NamesOf(window));
        Assert.Equal("one", Current(window));

        ClickAt(window, TabOf(window, "four"));
        Assert.Equal((Nth(3), "four"), (window.Workspace.Active!.ActiveSheet, Current(window)));

        // The pointer is done with the tab: the arrow keys belong to the cells again, also after a click on the tab that is current.
        Assert.True(window.Workspace.Active.View.Cells.IsFocused);
        ClickAt(window, TabOf(window, "four"), dx: 8);
        Assert.True(window.Workspace.Active.View.Cells.IsFocused);
    }

    // A list takes a selection away with Ctrl, and a reader can ask for the same. A sheet stays on screen, so its tab stays the current one.
    [AvaloniaFact]
    public async Task TheCurrentTabCannotBeDeselected()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(("one", null), ("two", null), ("three", null)));
        var tab = window.Workspace.Active!;
        ClickAt(window, TabOf(window, "two"));
        ClickAt(window, TabOf(window, "two"), RawInputModifiers.Control);
        Assert.Equal((Nth(1), "two", true), (tab.ActiveSheet, Current(window), tab.View.Cells.IsFocused));

        TabOf(window, "two").Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Space, RawInputModifiers.Control);
        Layout(window);
        Assert.Equal((Nth(1), "two"), (tab.ActiveSheet, Current(window)));

        ControlAutomationPeer.CreatePeerForElement(TabOf(window, "two")).GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
        Layout(window);
        Assert.Equal((Nth(1), "two"), (tab.ActiveSheet, Current(window)));

        // With Ctrl another tab is chosen as without it.
        ClickAt(window, TabOf(window, "three"), RawInputModifiers.Control);
        Assert.Equal((Nth(2), "three"), (tab.ActiveSheet, Current(window)));
    }

    [AvaloniaFact]
    public async Task TheArrowKeysGoOnFromATabThatWasScrolledAway()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(300));
        var strip = Strip(window);
        TabOf(window, "Sheet 5").Focus(NavigationMethod.Tab);
        while (TabsOf(window).Any(t => t.Model!.Name == "Sheet 6"))
        {
            Click(strip.Forward);
            Layout(window);
        }

        Press(window, PhysicalKey.ArrowRight);
        Layout(window);
        Assert.Equal("Sheet 6", (window.FocusManager!.GetFocusedElement() as SheetTab)?.Model!.Name);
        Assert.True(IsInView(window, TabOf(window, "Sheet 6")));
    }

    // With less room the current tab stays in view, but not when the user had scrolled it away.
    [AvaloniaFact]
    public async Task TheCurrentTabStaysInViewWhenTheRoomShrinks()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(30));
        var tab = window.Workspace.Active!;
        var last = TabsOf(window).Last(t => IsInView(window, t)).Model!;
        tab.ShowSheet(last.Sheet);
        Layout(window);
        Assert.True(IsInView(window, TabOf(window, last.Name)));

        window.RunCommand(SheetsCommandIds.Navigator);
        Layout(window);
        Layout(window);
        Assert.Contains(TabsOf(window), t => t.Model == last && IsInView(window, t));
        window.Width = 800;
        Layout(window);
        Layout(window);
        Assert.Contains(TabsOf(window), t => t.Model == last && IsInView(window, t));

        var strip = Strip(window);
        while (strip.Back.IsEnabled)
        {
            Click(strip.Back);
            Layout(window);
        }

        window.Width = 780;
        Layout(window);
        Layout(window);
        Assert.False(strip.Back.IsEnabled);
    }

    // Clicked, the tab is current already when the strip hears of the sheet.
    [AvaloniaFact]
    public async Task ATabThatWasClickedAfterScrollingStaysInViewWhenTheRoomShrinks()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(30));
        var strip = Strip(window);
        for (var i = 0; i < 12; i++)
        {
            Click(strip.Forward);
            Layout(window);
        }

        Assert.DoesNotContain(TabsOf(window), t => t.IsSelected && IsInView(window, t));
        var last = TabsOf(window).Last(t => IsInView(window, t));
        var name = last.Model!.Name;
        ClickAt(window, last);
        Assert.Equal(name, Current(window));

        window.RunCommand(SheetsCommandIds.Navigator);
        Settle(window);
        Assert.True(IsCurrentInView(window));
        window.Width = 800;
        Settle(window);
        Assert.Equal((name, true), (Current(window), IsCurrentInView(window)));
    }

    [AvaloniaTheory]
    [InlineData(1280, false)]
    [InlineData(1280, true)]
    [InlineData(800, false)]
    [InlineData(800, true)]
    public async Task EachSheetOnTheWayToTheLastOneAndBackHasItsTabInView(double width, bool withNavigator)
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets([.. Enumerable.Range(1, 30).Select(i => ($"S{i}", (string?)null))]));
        Arrange(window, width, withNavigator);
        var tab = window.Workspace.Active!;
        foreach (var (key, step, end) in new[] { (PhysicalKey.PageDown, 1, 29), (PhysicalKey.PageUp, -1, 0) })
        {
            while (tab.ActiveSheet != Nth(end))
            {
                var sheet = NumberOf(tab.ActiveSheet) + step;
                Press(window, key, RawInputModifiers.Control);
                Settle(window);
                Assert.Equal((Nth(sheet), $"S{sheet + 1}", true), (tab.ActiveSheet, Current(window), IsCurrentInView(window)));
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(1280, false)]
    [InlineData(1280, true)]
    [InlineData(800, false)]
    [InlineData(800, true)]
    public async Task ASheetFarAwayHasItsTabInView(double width, bool withNavigator)
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets([.. Enumerable.Range(1, 300).Select(i => (i % 3 == 0 ? $"A_much_longer_name_{i}" : $"S{i}", (string?)null))]));
        Arrange(window, width, withNavigator);
        var tab = window.Workspace.Active!;
        foreach (var sheet in new[] { 300, 1, 299, 150, 298, 2 })
        {
            window.RunCommand(SheetsCommandIds.GoTo);
            Pump();
            window.KeyTextInput($"{tab.Session.Outline.Sheets[sheet - 1].Name}!A1");
            Press(window, PhysicalKey.Enter);
            Settle(window);
            Assert.Equal((Nth(sheet - 1), true), (tab.ActiveSheet, IsCurrentInView(window)));
        }
    }

    // However little room there is, the strip comes to rest, and the current tab fills it when it cannot be wholly in view.
    [AvaloniaFact]
    public async Task AStripNarrowerThanATabComesToRest()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets([.. Enumerable.Range(1, 30).Select(i => (i % 2 == 0 ? $"A_much_longer_name_{i}" : $"S{i}", (string?)null))]));
        var (strip, tab) = (Strip(window), window.Workspace.Active!);
        var events = 0;
        strip.List.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => events++);
        foreach (var width in new[] { 400, 1, 30, 50, 60.3, 77.7, 100.1, 47.5, 300.4, 10, 400 })
        {
            events = 0;
            strip.Width = width;
            Settle(window);
            AssertRest("the width");
            foreach (var sheet in new[] { 0, 29, 28, 1, 15 })
            {
                events = 0;
                tab.ShowSheet(Nth(sheet));
                Settle(window);
                AssertRest($"sheet {sheet}");
            }

            void AssertRest(string after)
            {
                Assert.InRange(events, 0, 10);
                var room = strip.List.Bounds.Width;
                if (room > 1)
                {
                    var current = TabsOf(window).Single(t => t.IsSelected);
                    var left = current.TranslatePoint(default, strip.List)!.Value.X;
                    var shown = Math.Min(left + current.Bounds.Width, room) - Math.Max(left, 0);
                    Assert.True(shown > Math.Min(current.Bounds.Width, room) - 0.5, $"after {after} in a strip of {width}: {shown} of {current.Bounds.Width} in {room}");
                }
            }
        }
    }

    // The window gets smaller while another file is on screen.
    [AvaloniaFact]
    public async Task TheCurrentTabIsInViewWhenItsFileComesBackToLessRoom()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(30));
        window.Workspace.Active!.ShowSheet(TabsOf(window).Last(t => IsInView(window, t)).Model!.Sheet);
        Settle(window);
        var first = window.Workspace.Active!;
        await window.Flow.OpenAsync(fixture.NewFile("b.xlsx"));
        Settle(window);
        Assert.NotSame(first, window.Workspace.Active);
        window.Width = 800;
        Settle(window);
        window.Workspace.Select(first);
        Settle(window);
        Assert.Same(first, window.Workspace.Active);
        Assert.True(IsCurrentInView(window));
    }

    // Such a name is no text at all: the tab, its row in the navigator and what is read out have the place of the sheet instead.
    [AvaloniaTheory]
    [InlineData("en", "Sheet 2")]
    [InlineData("de", "Blatt 2")]
    public async Task ASheetWithoutAReadableNameIsCalledByItsPlace(string language, string expected)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(("one", null), ("\u202E\u200F\u200B ", null)));
        Assert.Equal(["one", expected], NamesOf(window));
        Assert.Equal(expected, ControlAutomationPeer.CreatePeerForElement(TabsOf(window)[1]).GetName());
        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal(expected, window.Workspace.Active!.View.Cells.Announcer.Last);
        window.RunCommand(SheetsCommandIds.Navigator);
        Assert.Contains(expected, window.Navigator!.List.Items.OfType<Sheets.Panes.NavigatorRow>().Select(r => r.Text));
    }

    // A text file and a workbook of one sheet have their tab too: it says what is shown.
    [AvaloniaFact]
    public async Task EveryFileHasAStrip()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, SampleFiles.Records(3), "a.csv");
        Assert.Single(TabsOf(window));
        var strip = Strip(window);
        var tab = window.Workspace.Active!;
        await tab.ReopenCsvAsync(tab.Session.Csv!.Options with { Separator = ',' });
        Layout(window);
        Assert.Same(strip, Strip(window));
        Assert.NotNull(Current(window));
    }

    [AvaloniaFact]
    public async Task EachSheetKeepsItsPosition()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, SampleFiles.Workbook(500, 500));
        var cells = window.Workspace.Active!.View.Cells;
        cells.GoTo(SheetKit.Range("C300:D301"));
        cells.ZoomTo(150);
        Layout(window);
        var left = cells.Position;

        ClickAt(window, TabOf(window, "Sheet2"));
        Assert.Equal((SheetKit.Cell("A1"), 100, 0.0), (cells.Position.Selection.Input, cells.Position.Zoom, cells.Position.ScrollY));
        Assert.Equal("100%", window.Status.ZoomText);
        ClickAt(window, TabOf(window, "Sheet1"));
        Assert.Equal((left.Selection.Primary, 150, left.ScrollY), (cells.Position.Selection.Primary, cells.Position.Zoom, cells.Position.ScrollY));
        Assert.True(left.ScrollY > 0);
    }

    [AvaloniaFact]
    public async Task TheSheetKeysStopAtTheEnds()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(("one", null), ("two", "hidden"), ("three", null), ("four", null)));
        var (previous, next) = (CommandOf(window, SheetsCommandIds.PreviousSheet), CommandOf(window, SheetsCommandIds.NextSheet));
        var tab = window.Workspace.Active!;
        Assert.Equal((false, "This is the first sheet."), (previous.IsEnabled, previous.CurrentDisabledReason));
        Assert.True(next.IsEnabled);

        var went = new List<int>();
        foreach (var key in new[] { PhysicalKey.PageUp, PhysicalKey.PageDown, PhysicalKey.PageDown, PhysicalKey.PageDown, PhysicalKey.PageUp })
        {
            Press(window, key, RawInputModifiers.Control);
            went.Add(NumberOf(tab.ActiveSheet));
            if (went.Count == 4)
            {
                Assert.Equal((false, "This is the last sheet."), (next.IsEnabled, next.CurrentDisabledReason));
            }
        }

        Assert.Equal([0, 2, 3, 3, 2], went);
        Assert.Equal("three", Current(window));
        Assert.True(tab.View.Cells.IsFocused);
        Assert.Null(window.Status.Message);
    }

    [AvaloniaTheory]
    [InlineData("en", "Charts are not shown yet.")]
    [InlineData("de", "Diagramme werden noch nicht angezeigt.")]
    public async Task AChartSheetSaysThatItIsNotShown(string language, string expected)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        Assert.Equal(["a", "b"], NamesOf(window));
        ClickAt(window, TabOf(window, "b"));
        var view = window.Workspace.Active!.View;
        Assert.Equal((expected, "b", expected), (view.Statement, Current(window), AutomationProperties.GetHelpText(view.Cells)));

        Press(window, PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.Equal((null, "a"), (view.Statement, Current(window)));
    }

    // Its only sheet of cells is hidden: nothing is current until the chart sheet is chosen.
    [AvaloniaFact]
    public async Task AWorkbookWithoutASheetOfCellsShowsANote()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, SampleFiles.WithChartSheet("hidden"));
        var tab = window.Workspace.Active!;
        Assert.Equal((SheetsStrings.NoSheetOfCells, SheetId.None), (tab.View.Statement, tab.ActiveSheet));
        Assert.Equal(["b"], NamesOf(window));
        Assert.Null(Current(window));
        var previous = CommandOf(window, SheetsCommandIds.PreviousSheet);
        Assert.Equal((false, SheetsStrings.NoSheetOfCells), (previous.IsEnabled, previous.CurrentDisabledReason));

        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal((Nth(1), "b", SheetsStrings.ChartNotShown), (tab.ActiveSheet, Current(window), tab.View.Statement));
        Assert.Equal("This is the last sheet.", CommandOf(window, SheetsCommandIds.NextSheet).CurrentDisabledReason);
    }

    [AvaloniaFact]
    public async Task ThreeHundredSheetsStayReachable()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(300));
        var (strip, tab) = (Strip(window), window.Workspace.Active!);
        Assert.InRange(TabsOf(window).Count, 5, 60);
        Assert.True(strip.Back.IsEffectivelyVisible);
        Assert.Equal((false, true), (strip.Back.IsEnabled, strip.Forward.IsEnabled));

        // With the buttons: each press brings the next tab.
        var hidden = Enumerable.Range(1, 300).Select(i => $"Sheet {i}").First(n => !NamesOf(window).Contains(n) || !IsInView(window, TabOf(window, n)));
        Click(strip.Forward);
        Layout(window);
        Assert.True(IsInView(window, TabOf(window, hidden)));
        Assert.Equal((true, Nth(0)), (strip.Back.IsEnabled, tab.ActiveSheet));
        Click(strip.Back);
        Layout(window);
        Assert.True(IsInView(window, TabOf(window, "Sheet 1")));
        Assert.False(strip.Back.IsEnabled);

        // With the keys of the strip.
        TabOf(window, "Sheet 1").Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.End);
        Layout(window);
        Assert.True(TabOf(window, "Sheet 300").IsFocused);
        Assert.True(IsInView(window, TabOf(window, "Sheet 300")));
        Assert.Equal((Nth(0), false, true), (tab.ActiveSheet, strip.Forward.IsEnabled, strip.Back.IsEnabled));
        Press(window, PhysicalKey.Enter);
        Layout(window);
        Assert.Equal((Nth(299), "Sheet 300", true), (tab.ActiveSheet, Current(window), tab.View.Cells.IsFocused));

        // Another way to a sheet brings its tab into view.
        tab.ShowSheet(Nth(150));
        Layout(window);
        Assert.Equal("Sheet 151", Current(window));
        Assert.True(IsInView(window, TabOf(window, "Sheet 151")));
        Assert.InRange(TabsOf(window).Count, 5, 60);
    }

    [AvaloniaFact]
    public async Task TheScrollButtonsAreThereOnlyWhenTheTabsDoNotFit()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(12));
        var strip = Strip(window);
        Assert.False(strip.Back.IsEffectivelyVisible);
        window.Width = 800;
        Layout(window);
        Layout(window);
        Assert.True(strip.Back.IsEffectivelyVisible);
        window.Width = 1280;
        Layout(window);
        Layout(window);
        Assert.False(strip.Back.IsEffectivelyVisible);
        Assert.Equal(12, TabsOf(window).Count);
    }

    [AvaloniaFact]
    public async Task TheStripIsOneTabStopWithArrowsBetweenTheTabs()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(("one", null), ("two", null), ("three", null)));
        var tab = window.Workspace.Active!;
        tab.ShowSheet(Nth(1));
        Layout(window);

        // The strip stands right in front of the status bar.
        Press(window, PhysicalKey.F6);
        Assert.True(window.Status.IsVisualAncestorOf((Visual)window.FocusManager!.GetFocusedElement()!));
        Press(window, PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.True(TabOf(window, "two").IsFocused);

        foreach (var (key, expected) in new[]
        {
            (PhysicalKey.ArrowRight, "three"), (PhysicalKey.ArrowRight, "three"), (PhysicalKey.Home, "one"), (PhysicalKey.ArrowLeft, "one"), (PhysicalKey.End, "three"), (PhysicalKey.ArrowLeft, "two"),
            (PhysicalKey.ArrowLeft, "one"),
        })
        {
            Press(window, key);
            Assert.True(TabOf(window, expected).IsFocused, $"{key} did not go to {expected}");
        }

        // They only move the keyboard; Space and Enter choose.
        Assert.Equal(Nth(1), tab.ActiveSheet);
        Press(window, PhysicalKey.Space);
        Assert.Equal((Nth(0), true), (tab.ActiveSheet, tab.View.Cells.IsFocused));

        TabOf(window, "two").Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Tab);
        Assert.False(Strip(window).IsKeyboardFocusWithin);
    }

    [AvaloniaTheory]
    [InlineData("en", "Sheets")]
    [InlineData("de", "Blätter")]
    public async Task AScreenReaderHearsATabListAndTheSheetItIsOn(string language, string name)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, Sheets(("one", null), ("two", null)));
        var list = ControlAutomationPeer.CreatePeerForElement(Strip(window).List);
        Assert.Equal((AutomationControlType.Tab, name), (list.GetAutomationControlType(), list.GetName()));
        var two = ControlAutomationPeer.CreatePeerForElement(TabOf(window, "two"));
        Assert.Equal((AutomationControlType.TabItem, "two"), (two.GetAutomationControlType(), two.GetName()));
        Assert.False(two.GetProvider<ISelectionItemProvider>()!.IsSelected);
        two.GetProvider<ISelectionItemProvider>()!.Select();
        Pump();
        Assert.Equal(Nth(1), window.Workspace.Active!.ActiveSheet);
        Assert.True(two.GetProvider<ISelectionItemProvider>()!.IsSelected);
    }

    // The keyboard stays in the cells, so nothing else would tell where Ctrl+PageDown went.
    [AvaloniaFact]
    public async Task TheSheetTheUserGoesToIsReadOut()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        var announcer = window.Workspace.Active!.View.Cells.Announcer;
        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal("b. Charts are not shown yet.", announcer.Last);
        Press(window, PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.Equal((2, "a"), (announcer.Count, announcer.Last));
    }

    [AvaloniaFact]
    public async Task ANameIsShownInOneLineAndALongOneIsCut()
    {
        using var fixture = new WindowFixture();
        var longName = string.Concat(Enumerable.Repeat("long ", 100));
        var window = await OpenAsync(fixture, Sheets(("a\u202Eb\u2066c", null), ("short", null), (longName, null)));
        var tabs = TabsOf(window);
        Assert.Equal("abc", tabs[0].Label!.Text);
        Assert.Equal("abc", ControlAutomationPeer.CreatePeerForElement(tabs[0]).GetName());
        Assert.InRange(tabs[2].Bounds.Width, 150, 300);
        Assert.Equal(tabs[0].Bounds.Height, tabs[2].Bounds.Height);
        Assert.Equal((false, true), (tabs[1].IsCut, tabs[2].IsCut));
        Assert.StartsWith("long long", (string)ToolTip.GetTip(tabs[2])!, StringComparison.Ordinal);
    }

    // The worker says something after each step: the tabs that stand there are not made again for it.
    [AvaloniaFact]
    public async Task TheTabsStayWhileTheRestIsRead()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest, heldSheet: 1);
        const string RightToLeft = "<sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"/></sheetViews>";
        var content = new XlsxBuilder().Sheet(OneRow).Sheet(OneRow, before: RightToLeft).Sheet(OneRow).Build();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", content));
        var (strip, tabs, changes) = (Strip(window), TabsOf(window), 0);
        Assert.Equal((3, 1), (tabs.Count, strip.BuildCount));
        window.Workspace.Active!.Changed += () => changes++;
        rest.Set();
        await WaitAsync(() => window.Workspace.Active!.Session.Outline.IsComplete && changes > 0);
        Layout(window);
        Assert.Equal(1, strip.BuildCount);
        Assert.Equal(tabs, TabsOf(window));
    }
}
