using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Model;
using Raffica.Sheets.Panes;
using Raffica.Sheets.Settings;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Panes;

/// <summary>The navigator pane at the left of the cells.</summary>
public sealed class NavigatorPaneTests
{
    private const string OneRow = "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>";

    private static byte[] Content() => new XlsxBuilder()
        .Sheet(OneRow)
        .Sheet(OneRow, name: "Data")
        .Sheet(OneRow, name: "Secret", state: "hidden")
        .Workbook(after: "<definedNames><definedName name=\"Rate\">Data!$C$90:$D$91</definedName><definedName name=\"Tax\">0.19</definedName><definedName name=\"Old\" hidden=\"1\">Data!$A$1</definedName></definedNames>")
        .Build();

    private static async Task<SheetsWindow> OpenAsync(WindowFixture fixture, byte[]? content = null, string name = "a.xlsx")
    {
        var window = await fixture.ShowWithAsync(fixture.NewFile(name, content ?? Content()));
        await WaitAsync(() => window.Workspace.Active!.Session.Outline.IsComplete && window.Workspace.Active.View.Cells.IsFocused);
        return window;
    }

    private static void Toggle(SheetsWindow window)
    {
        window.RunCommand(SheetsCommandIds.Navigator);
        Layout(window);
    }

    private static async Task<(SheetsWindow Window, NavigatorPane Pane)> OpenWithPaneAsync(WindowFixture fixture, byte[]? content = null)
    {
        var window = await OpenAsync(fixture, content);
        Toggle(window);
        return (window, window.Navigator!);
    }

    /// <summary>What the pane lists, the headings in brackets.</summary>
    private static List<string> LinesOf(NavigatorPane pane) => [.. pane.List.Items.Select(i => i is NavigatorRow row ? row.Text : $"[{((NavigatorHeading)i!).Text}]")];

    private static string? Selected(NavigatorPane pane) => (pane.List.SelectedItem as NavigatorRow)?.Text;

    private static bool IsInView(NavigatorPane pane, string text) =>
        pane.List.GetRealizedContainers().SingleOrDefault(c => (pane.List.ItemFromContainer(c) as NavigatorRow)?.Text == text) is { } row
        && row.TranslatePoint(default, pane.List)!.Value.Y is var top && top > -0.5 && top + row.Bounds.Height < pane.List.Bounds.Height + 0.5;

    private static ListBoxItem RowOf(NavigatorPane pane, string text)
    {
        var index = pane.List.Items.ToList().FindIndex(i => (i as NavigatorRow)?.Text == text);
        Assert.True(index >= 0, "no such row");
        pane.List.ScrollIntoView(index);
        return (ListBoxItem)pane.List.ContainerFromIndex(index)!;
    }

    private static void ClickAt(SheetsWindow window, Control control)
    {
        Layout(window);
        var at = control.TranslatePoint(new Point(Math.Min(30, control.Bounds.Width / 2), control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Layout(window);
    }

    [AvaloniaFact]
    public async Task TheNavigatorIsNotMadeBeforeItIsShown()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture);
        Assert.Equal((null, null, null), (window.Navigator, window.NavigatorHost.Content, window.Frame.LeftPane));

        Toggle(window);
        Assert.Same(window.NavigatorHost, window.Frame.LeftPane);
        Assert.True(window.NavigatorHost.IsEffectivelyVisible);
        Assert.Equal(PaneMetrics.LeftWidth, window.NavigatorHost.Bounds.Width);
    }

    [AvaloniaFact]
    public async Task EverythingOfTheWorkbookIsListedUnderItsGroup()
    {
        using var fixture = new WindowFixture();
        var (_, pane) = await OpenWithPaneAsync(fixture);
        Assert.Equal(["[Sheets]", "Sheet1", "Data", "[Names]", "Rate", "Tax", "[Hidden]", "Secret", "Old"], LinesOf(pane));
        Assert.Null(pane.Footer);
    }

    [AvaloniaFact]
    public async Task ARowOfANameSelectsItsRange()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        var tab = window.Workspace.Active!;
        ClickAt(window, RowOf(pane, "Rate"));
        await WaitAsync(() => tab.View.Cells.Scene is not null);
        Layout(window);
        Assert.Equal((Nth(1), SheetKit.Range("C90:D91")), (tab.ActiveSheet, tab.View.Cells.Position.Selection.Primary));

        // The keyboard follows, and the place is read out as every place somebody goes to.
        Assert.True(tab.View.Cells.IsFocused);
        Assert.Contains("C90", tab.View.Cells.Announcer.Last, StringComparison.Ordinal);
        Assert.Null(window.Status.Message);
    }

    // A row of a sheet does what its tab does: the sheet stands where it was left.
    [AvaloniaFact]
    public async Task ARowOfASheetShowsItWhereItWasLeft()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        var tab = window.Workspace.Active!;
        tab.View.Cells.GoTo(SheetKit.Range("D7"));
        ClickAt(window, RowOf(pane, "Data"));
        Assert.Equal((Nth(1), SheetKit.Cell("A1")), (tab.ActiveSheet, tab.View.Cells.Position.Selection.Input));
        Assert.Equal("Data", tab.View.Cells.Announcer.Last);
        ClickAt(window, RowOf(pane, "Sheet1"));
        Assert.Equal((Nth(0), SheetKit.Cell("D7")), (tab.ActiveSheet, tab.View.Cells.Position.Selection.Input));
    }

    // Whatever way leads to another sheet, its row is the marked one.
    [AvaloniaFact]
    public async Task TheRowOfTheSheetOnScreenIsMarked()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture, Enumerable.Range(1, 60).Aggregate(new XlsxBuilder(), (b, _) => b.Sheet(OneRow)).Build());
        var tab = window.Workspace.Active!;
        var announcer = tab.View.Cells.Announcer;
        ClickAt(window, RowOf(pane, "Sheet3"));
        Assert.Equal((Nth(2), "Sheet3"), (tab.ActiveSheet, Selected(pane)));

        // The keys, once with the keyboard in the cells and once with it in the list.
        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal((Nth(4), "Sheet5", true), (tab.ActiveSheet, Selected(pane), tab.View.Cells.IsFocused));
        var said = announcer.Count;
        RowOf(pane, "Sheet5").Focus();
        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Layout(window);
        Assert.Equal((Nth(5), "Sheet6", said + 1, "Sheet6"), (tab.ActiveSheet, Selected(pane), announcer.Count, announcer.Last));
        Assert.True(RowOf(pane, "Sheet6").IsFocused);

        // The name box, to a sheet whose row is far below.
        window.RunCommand(SheetsCommandIds.GoTo);
        window.KeyTextInput("Sheet55!B2");
        Press(window, PhysicalKey.Enter);
        Layout(window);
        Assert.Equal((Nth(54), "Sheet55"), (tab.ActiveSheet, Selected(pane)));
        Assert.True(IsInView(pane, "Sheet55"));

        // A tab of the strip.
        ClickAt(window, ((Sheets.Bars.SheetTabStrip)tab.View.SheetTabs!).List.ContainerFromIndex(53)!);
        Assert.Equal((Nth(53), "Sheet54"), (tab.ActiveSheet, Selected(pane)));

        // Opened again it is at the sheet on screen, wherever the keys were in the list.
        RowOf(pane, "Sheet2").Focus();
        pane.List.SelectedIndex = 2;
        Toggle(window);
        Press(window, PhysicalKey.PageUp, RawInputModifiers.Control);
        Toggle(window);
        Layout(window);
        Assert.Equal((Nth(52), "Sheet53", true), (tab.ActiveSheet, Selected(pane), RowOf(pane, "Sheet53").IsFocused));
        pane.List.SelectedIndex = 2;
        Toggle(window);
        Toggle(window);
        Assert.Equal("Sheet53", Selected(pane));
    }

    // The row somebody chose stays marked, also when it leads to another sheet.
    [AvaloniaFact]
    public async Task ARowThatWasChosenStaysMarked()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        ClickAt(window, RowOf(pane, "Rate"));
        await WaitAsync(() => window.Workspace.Active!.View.Cells.Scene is not null);
        Layout(window);
        Assert.Equal((Nth(1), "Rate"), (window.Workspace.Active!.ActiveSheet, Selected(pane)));
        Press(window, PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.Equal((Nth(0), "Sheet1"), (window.Workspace.Active.ActiveSheet, Selected(pane)));
        Press(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal((Nth(1), "Data"), (window.Workspace.Active.ActiveSheet, Selected(pane)));
    }

    [AvaloniaFact]
    public async Task AnotherFileMarksItsOwnSheet()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        window.Workspace.Active!.ShowSheet(Nth(1));
        await window.OpenFilesAsync([fixture.NewFile("b.xlsx", Content())]);
        Layout(window);
        Assert.Equal((Nth(0), "Sheet1"), (window.Workspace.Active!.ActiveSheet, Selected(pane)));
        window.Workspace.Select(window.Workspace.Tabs[0]);
        Layout(window);
        Assert.Equal((Nth(1), "Data"), (window.Workspace.Active.ActiveSheet, Selected(pane)));

        // Of this one no sheet is on screen.
        await window.OpenFilesAsync([fixture.NewFile("c.xlsx", SampleFiles.WithChartSheet("hidden"))]);
        Layout(window);
        Assert.Equal((SheetId.None, null), (window.Workspace.Active.ActiveSheet, Selected(pane)));
    }

    // Nothing of a file outlives it, whether the pane is open or was closed before.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRowsLeaveWithTheLastFile(bool isOpen)
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        if (!isOpen)
        {
            Toggle(window);
        }

        window.Workspace.Close(window.Workspace.Active!);
        Layout(window);
        Assert.Empty(LinesOf(pane));
        await window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        if (!isOpen)
        {
            Toggle(window);
        }

        Layout(window);
        Assert.Equal(["[Sheets]", "Sheet1"], LinesOf(pane));
        Assert.Equal("Sheet1", Selected(pane));
    }

    // The name box says the same of the same place.
    [AvaloniaFact]
    public async Task AnEntryOnAHiddenSheetSaysSo()
    {
        using var fixture = new WindowFixture();
        var content = new XlsxBuilder().Sheet(OneRow).Sheet(OneRow, name: "Secret", state: "hidden")
            .Workbook(after: "<definedNames><definedName name=\"Rate\">Secret!$A$1</definedName></definedNames>").Build();
        var (window, pane) = await OpenWithPaneAsync(fixture, content);
        ClickAt(window, RowOf(pane, "Rate"));
        const string Reason = "That sheet is hidden, so it is not shown.";
        Assert.Equal((Reason, Reason), (window.Status.Message, AutomationProperties.GetHelpText(RowOf(pane, "Rate"))));
    }

    [AvaloniaFact]
    public async Task HiddenSheetsAreListedAndCannotBeOpened()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        var tab = window.Workspace.Active!;
        foreach (var (text, reason) in new[]
        {
            ("Secret", "This is hidden in the workbook, so it is not shown."),
            ("Old", "This is hidden in the workbook, so it is not shown."),
            ("Tax", "There are no cells to show for this entry."),
        })
        {
            window.Status.Message = null;
            var row = RowOf(pane, text);
            Assert.Equal(reason, AutomationProperties.GetHelpText(row));
            ClickAt(window, row);
            Assert.Equal((Nth(0), reason), (tab.ActiveSheet, window.Status.Message));

            // The keyboard stays with the row, for another one.
            Assert.True(pane.List.IsKeyboardFocusWithin);
        }

        // What is chosen next takes the words away.
        ClickAt(window, RowOf(pane, "Data"));
        Assert.Equal((Nth(1), null), (tab.ActiveSheet, window.Status.Message));
    }

    [AvaloniaFact]
    public async Task TheKeysMoveOverTheHeadingsAndEnterChooses()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        Assert.True(pane.List.IsKeyboardFocusWithin);
        foreach (var (key, expected) in new[]
        {
            (PhysicalKey.Home, "Sheet1"), (PhysicalKey.ArrowUp, "Sheet1"), (PhysicalKey.ArrowDown, "Data"), (PhysicalKey.ArrowDown, "Rate"), (PhysicalKey.End, "Old"), (PhysicalKey.ArrowDown, "Old"),
            (PhysicalKey.ArrowUp, "Secret"), (PhysicalKey.ArrowUp, "Tax"), (PhysicalKey.ArrowUp, "Rate"),
        })
        {
            Press(window, key);
            Assert.Equal(expected, (pane.List.SelectedItem as NavigatorRow)?.Text);
            Assert.True(RowOf(pane, expected).IsFocused, $"{key} did not move the keyboard to {expected}");
        }

        Assert.Equal(Nth(0), window.Workspace.Active!.ActiveSheet);
        Press(window, PhysicalKey.Enter);
        Layout(window);
        Assert.Equal(Nth(1), window.Workspace.Active.ActiveSheet);
        Assert.True(window.Workspace.Active.View.Cells.IsFocused);
    }

    [AvaloniaFact]
    public async Task ThePaneOpensAtTheSheetOnScreen()
    {
        using var fixture = new WindowFixture();
        var window = await OpenAsync(fixture);
        window.Workspace.Active!.ShowSheet(Nth(1));
        Toggle(window);
        Assert.True(RowOf(window.Navigator!, "Data").IsFocused);
    }

    [AvaloniaFact]
    public async Task RowsAreNotRebuiltWhileThePaneIsClosed()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest, heldSheet: 1);
        var content = new XlsxBuilder().Sheet(OneRow).Sheet(OneRow, after: "<drawing r:id=\"rId1\"/>").Build();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", content));
        Toggle(window);
        var pane = window.Navigator!;
        Assert.Equal((1, "The rest of the file is still being read."), (pane.BuildCount, (pane.Footer as TextBlock)?.Text));
        Toggle(window);
        Assert.False(window.NavigatorHost.IsOpen);

        var changes = 0;
        window.Workspace.Active!.Changed += () => changes++;
        rest.Set();
        await WaitAsync(() => window.Workspace.Active!.Session.Outline.IsComplete && !window.Workspace.Active.IsReading && changes > 0);
        window.Workspace.Active.ShowSheet(Nth(1));
        Assert.Equal((1, 1), (pane.BuildCount, pane.ReadCount));

        // Open again it shows what came meanwhile, and asks for the rows once.
        Toggle(window);
        Assert.Same(pane, window.Navigator);
        Assert.Equal((2, null), (pane.BuildCount, pane.Footer));
        Assert.Contains("[Drawings]", LinesOf(pane));

        // The same rows again, in another sheet: they stay.
        window.Workspace.Active.ShowSheet(Nth(0));
        Layout(window);
        Assert.Equal((2, 2), (pane.BuildCount, pane.ReadCount));

        // Behind Start nobody sees it either.
        window.ShowStart();
        Assert.Null(window.Frame.LeftPane);
        window.HideStart();
        Layout(window);
        Assert.Same(window.NavigatorHost, window.Frame.LeftPane);
        Assert.Equal(2, pane.BuildCount);
    }

    // A sheet that cannot be read leaves the outline incomplete for good, and nobody is to wait for it.
    [AvaloniaFact]
    public async Task ASheetThatCannotBeReadEndsTheReading()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.BrokenBehind(-3, 5_000)));
        await WaitAsync(() => window.Host.IsOpen);
        window.Host.Close();
        Layout(window);
        Toggle(window);
        Assert.False(window.Workspace.Active!.Session.Outline.IsComplete);
        Assert.Null(window.Navigator!.Footer);
    }

    [AvaloniaFact]
    public async Task TheSelectedRowStaysWhenMoreIsRead()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest, heldSheet: 1);
        var content = new XlsxBuilder().Sheet(OneRow).Sheet(OneRow, after: "<drawing r:id=\"rId1\"/>").Build();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", content));
        Toggle(window);
        var pane = window.Navigator!;
        Press(window, PhysicalKey.End);
        Assert.Equal("Sheet2", (pane.List.SelectedItem as NavigatorRow)?.Text);
        rest.Set();
        await WaitAsync(() => pane.BuildCount == 2);
        Layout(window);
        Assert.Equal(("Sheet2", NavigatorGroup.Sheets), ((pane.List.SelectedItem as NavigatorRow)?.Text, (pane.List.SelectedItem as NavigatorRow)?.Group));
        Assert.True(RowOf(pane, "Sheet2").IsFocused);
    }

    [AvaloniaFact]
    public async Task EachFileHasItsOwnRows()
    {
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        await window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Layout(window);
        Assert.Equal(["[Sheets]", "Sheet1"], LinesOf(pane));
        window.Workspace.Select(window.Workspace.Tabs[0]);
        Layout(window);
        Assert.Contains("Rate", LinesOf(pane));
        Assert.True(window.NavigatorHost.IsOpen);

        window.Workspace.Close(window.Workspace.Tabs[0]);
        window.Workspace.Close(window.Workspace.Tabs[0]);
        Layout(window);
        Assert.True(window.IsStartShown);
        Assert.False(window.NavigatorHost.IsOpen);
    }

    [AvaloniaFact]
    public async Task TheKeyboardGoesIntoThePaneAndBackToTheCells()
    {
        using var fixture = new WindowFixture { KeyTips = true };
        var window = await OpenAsync(fixture);
        var cells = window.Workspace.Active!.View.Cells;
        var side = window.LeftIndex.GetVisualDescendants().OfType<SideTab>().Single();
        Assert.Equal((false, "6", string.Empty), (side.IsCurrent, FieldCodeBadge.GetCode(window.LeftIndex), AutomationProperties.GetHelpText(side)));

        ClickAt(window, side);
        Assert.True(side.IsCurrent);
        Assert.True(window.Navigator!.List.IsKeyboardFocusWithin);
        Assert.Equal((null, "6"), (FieldCodeBadge.GetCode(window.LeftIndex), FieldCodeBadge.GetCode(window.NavigatorHost)));

        // Round the window: the index, the pane, the document, the status bar.
        window.LeftIndex.FocusFirst();
        foreach (var part in new Control[] { window.NavigatorHost, window.DocumentPane, window.Status, window.LeftIndex })
        {
            Press(window, PhysicalKey.F6);
            Assert.True(part.IsVisualAncestorOf((Visual)window.FocusManager!.GetFocusedElement()!), $"F6 did not go to {part.GetType().Name}");
        }

        cells.Focus();
        window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        Pump();
        Press(window, PhysicalKey.Digit6);
        Assert.True(window.NavigatorHost.IsKeyboardFocusWithin);

        // The close button of the pane runs the same command.
        Click(Named<Button>(window.NavigatorHost, "PART_Close"));
        Layout(window);
        Assert.False(window.NavigatorHost.IsOpen);
        Assert.False(side.IsCurrent);
        Assert.True(cells.IsFocused);
    }

    [AvaloniaFact]
    public async Task TheNavigatorIsOpenAgainInTheNextRun()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenWithPaneAsync(fixture);
        Assert.True(new SheetsSettingsStore(fixture.SettingsFile).App.ShowNavigator);
        window.Close();
        Pump();

        var next = fixture.Show();
        Assert.Null(next.Navigator);
        await next.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Layout(next);
        Assert.True(next.NavigatorHost.IsEffectivelyVisible);
        await WaitAsync(() => next.Workspace.Active!.View.Cells.IsFocused);
        Toggle(next);
        Assert.False(new SheetsSettingsStore(fixture.SettingsFile).App.ShowNavigator);
    }

    [AvaloniaTheory]
    [InlineData("en", "Navigator", "Sheets", "Names", "Hidden")]
    [InlineData("de", "Navigator", "Blätter", "Namen", "Ausgeblendet")]
    public async Task TheTabsHaveShortNamesInBothLanguages(string language, string name, params string[] groups)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, pane) = await OpenWithPaneAsync(fixture);
        var side = Assert.Single(window.LeftIndex.Tabs);
        Assert.Equal((name, name), (side.Label, window.NavigatorHost.Title));
        Assert.Equal(groups.Select(g => $"[{g}]"), LinesOf(pane).Where(l => l.StartsWith('[')));
        Assert.Equal(name, ControlAutomationPeer.CreatePeerForElement(pane.List).GetName());

        // A reader hears what a row is and where it leads.
        Assert.Equal("Rate, Data!$C$90:$D$91", ControlAutomationPeer.CreatePeerForElement(RowOf(pane, "Rate")).GetName());
    }
}
