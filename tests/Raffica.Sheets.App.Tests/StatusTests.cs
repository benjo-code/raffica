using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests;

/// <summary>The figures of the selection and the zoom in the status bar.</summary>
public sealed class StatusTests
{
    private const string AllOfSix = "Average: 10.5|Count: 7|Min: 1|Max: 32|Sum: 63";

    /// <summary>The columns of Docs/sheets-excel-check.md, "The status bar": a heading and 1, 2, 4, 8, 16, 32, a hundred and ten thousand times as much beside them.</summary>
    private static byte[] Powers(string fourth = "", string before = "", string? inRowFour = null, string inRowNine = "")
    {
        var rows = string.Concat(Enumerable.Range(0, 6).Select(i =>
        {
            var (row, value) = (i + 2, 1 << i);
            var first = inRowFour is not null && row == 4 ? inRowFour : $"<c r=\"A{row}\"><v>{value}</v></c>";
            return $"<row r=\"{row}\"{(row == 4 ? fourth : null)}>{first}<c r=\"B{row}\"><v>{value * 100}</v></c><c r=\"C{row}\"><v>{value * 10_000}</v></c></row>";
        }));
        return new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Heading</t></is></c></row>" + rows + $"<row r=\"9\">{inRowNine}</row>", before).Build();
    }

    private static async Task<(SheetsWindow Window, GridView Cells)> OpenAsync(WindowFixture fixture, byte[] content, string name = "a.xlsx", bool isRead = true)
    {
        if (fixture.BeforeShow is null)
        {
            fixture.HoldBack(static _ => null);
        }

        var window = await fixture.ShowWithAsync(fixture.NewFile(name, content));
        var cells = window.Workspace.Active!.View.Cells;
        cells.MacOsKeys = false;
        await WaitAsync(() => cells.Scene is { } scene && (!isRead || scene.Sheet.IsComplete));
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        return (window, cells);
    }

    private static string Shown(SheetsWindow window) => string.Join('|', window.Figures.Where(f => f.IsVisible).Select(f => f.Text));

    private static async Task ShowsAsync(SheetsWindow window, string expected)
    {
        for (var i = 0; i < 100 && Shown(window) != expected; i++)
        {
            await Task.Delay(25, TestContext.Current.CancellationToken);
            Pump();
        }

        Assert.Equal(expected, Shown(window));
    }

    private static void GoTo(GridView cells, string range)
    {
        cells.GoTo(SheetKit.Range(range));
        Pump();
    }

    // Drags from one row of the first column to another.
    private static void Drag(SheetsWindow window, GridView cells, int from, int to, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var (first, last) = (Row(from), Row(to));
        window.MouseDown(first, MouseButton.Left, modifiers);
        window.MouseMove(last, modifiers | RawInputModifiers.LeftMouseButton);
        window.MouseUp(last, MouseButton.Left, modifiers);
        Pump();

        Point Row(int row) => cells.TranslatePoint(new Point(60, SheetKit.Top + ((row - 0.5) * SheetKit.Row)), window)!.Value;
    }

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    // ---- the figures ----

    [AvaloniaTheory]
    [InlineData("A1:A7", "", "", AllOfSix)]
    [InlineData("A1:A7", " hidden=\"1\"", "", "Average: 11.8|Count: 6|Min: 1|Max: 32|Sum: 59")]
    [InlineData("A2:C7", "", "<cols><col min=\"2\" max=\"2\" width=\"9\" hidden=\"1\" customWidth=\"1\"/></cols>", "Average: 35353.5|Count: 18|Min: 1|Max: 320000|Sum: 636363")]
    [InlineData("B1:B1048576", "", "", "Average: 1050|Count: 6|Min: 100|Max: 3200|Sum: 6300")]
    public async Task TheStatusBarShowsWhatExcelShows(string range, string fourthRow, string columns, string expected)
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Powers(fourthRow, columns));
        window.Width = 1600;
        GoTo(cells, range);
        await ShowsAsync(window, expected);
    }

    [AvaloniaFact]
    public async Task RangesThatOverlapCountOnce()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Powers());
        Drag(window, cells, 2, 5);
        Drag(window, cells, 4, 7, RawInputModifiers.Control);
        Assert.Equal([SheetKit.Range("A2:A5")], cells.Position.Selection.Others);
        await ShowsAsync(window, "Average: 10.5|Count: 6|Min: 1|Max: 32|Sum: 63");
    }

    [AvaloniaTheory]
    [InlineData("<c r=\"A4\" t=\"e\"><v>#N/A</v></c>", "", "A1:A7", "Count: 7")]
    [InlineData("<c r=\"A4\" t=\"e\"><v>#N/A</v></c>", "", "A4:B4", "Count: 2")]
    [InlineData("<c r=\"A4\"><v>1.7E+308</v></c>", "<c r=\"A9\"><v>1.7E+308</v></c>", "A4:A9", "Count: 5")]
    public Task OneErrorLeavesTheCountAlone(string fourth, string ninth, string range, string expected) => ShowsForGoodAsync(fourth, ninth, range, expected);

    [AvaloniaTheory]
    [InlineData("<c r=\"A4\"><v>4</v></c>", "", "A4:A4", "")]
    [InlineData("<c r=\"A4\"><v>4</v></c>", "", "D1:F9", "")]
    [InlineData("<c r=\"A4\" t=\"inlineStr\"><is><t>x</t></is></c>", "", "A4:A4", "")]
    [InlineData("<c r=\"A4\"><v>4</v></c>", "<c r=\"A9\" t=\"inlineStr\"><is><t>x</t></is></c><c r=\"B9\" t=\"b\"><v>1</v></c>", "A9:C9", "Count: 2")]
    public Task OneCellAndEmptyCellsShowNothingAndTextsTheirCount(string fourth, string ninth, string range, string expected) => ShowsForGoodAsync(fourth, ninth, range, expected);

    private static async Task ShowsForGoodAsync(string fourth, string ninth, string range, string expected)
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Powers(inRowFour: fourth, inRowNine: ninth));
        GoTo(cells, "A5:A7");
        await ShowsAsync(window, "Average: 18.66666667|Count: 3|Min: 8|Max: 32|Sum: 56");
        GoTo(cells, range);
        await ShowsAsync(window, expected);

        // Also a while later.
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal((expected, null), (Shown(window), window.Status.Context));
    }

    [AvaloniaFact]
    public async Task TheNumbersFollowTheSystemAndTheWordsTheLanguage()
    {
        TestCulture.Use("de");
        using var fixture = new WindowFixture();
        fixture.BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) =>
            WorkbookSession.OpenAsync(path, isCsv, csv, CultureInfo.GetCultureInfo("de-DE"), new DateOnly(2026, 12, 25), token);
        var (window, cells) = await OpenAsync(fixture, Powers());
        window.Width = 1600;
        GoTo(cells, "A2:C7");
        await ShowsAsync(window, "Mittelwert: 35353,5|Anzahl: 18|Min: 1|Max: 320000|Summe: 636363");
    }

    [AvaloniaFact]
    public async Task AColumnOfAMillionRowsDoesNotBlockTheUiThread()
    {
        const int Rows = 1_000_000;
        using var fixture = new WindowFixture();
        using var first = new ManualResetEventSlim();
        var ui = Environment.CurrentManagedThreadId;
        var runs = new List<(int Thread, CancellationToken Token)>();
        fixture.HoldBack(static _ => null);
        fixture.BeforeShow += window => window.CalculateStats = (sheet, selection, token) =>
        {
            int run;
            lock (runs)
            {
                run = runs.Count;
                runs.Add((Environment.CurrentManagedThreadId, token));
            }

            if (run == 0)
            {
                first.Wait(token);
            }

            return SelectionStats.Of(sheet, selection, token);
        };
        var (window, cells) = await OpenAsync(fixture, Encoding.ASCII.GetBytes("n\n" + string.Concat(Enumerable.Repeat("2\n", Rows - 1))), "a.csv");
        window.Width = 1600;
        Press(window, PhysicalKey.Space, RawInputModifiers.Control);
        Assert.Equal(CellRefRows, cells.Position.Selection.Primary.Last.Row + 1);
        await WaitAsync(() => Runs() == 1);

        // The first run is still at it: the cells move, and the next question ends it.
        Assert.DoesNotContain("2", Shown(window));
        Press(window, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.Equal(1, cells.Position.Selection.Primary.Last.Col);
        await ShowsAsync(window, "Average: 2|Count: 1,000,000|Min: 2|Max: 2|Sum: 1999998");
        Assert.True(runs[0].Token.IsCancellationRequested);
        Assert.Equal(2, runs.Count);
        Assert.DoesNotContain(ui, runs.Select(r => r.Thread));

        int Runs()
        {
            lock (runs)
            {
                return runs.Count;
            }
        }
    }

    private const int CellRefRows = Raffica.Sheets.Model.CellRef.MaxRows;

    // A sum of the rows read by now would be a wrong number for what is selected.
    [AvaloniaFact]
    public async Task RowsThatAreStillReadHaveNoFigures()
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest);
        var (window, cells) = await OpenAsync(fixture, SampleFiles.Workbook(1_000), isRead: false);
        window.Width = 1600;
        GoTo(cells, "A1:A10");
        await ShowsAsync(window, "Average: 5.5|Count: 10|Min: 1|Max: 10|Sum: 55");
        Assert.Null(window.Status.Context);

        GoTo(cells, "A1:A1048576");
        await WaitAsync(() => window.Status.Context is not null);
        Assert.Equal(("The selected rows are still being read.", string.Empty), (window.Status.Context, Shown(window)));
        rest.Set();
        await ShowsAsync(window, "Average: 500.5|Count: 1,000|Min: 1|Max: 1000|Sum: 500500");
        Assert.Null(window.Status.Context);
    }

    [AvaloniaFact]
    public async Task RowsThatCannotBeReadAreNamed()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, SampleFiles.BrokenBehind(300), isRead: false);
        await WaitAsync(() => window.Host.IsOpen);
        window.Host.Close();
        Pump();
        GoTo(cells, "A1:A1048576");
        await WaitAsync(() => window.Status.Context is not null);
        Assert.Equal(("Some of the selected rows could not be read.", string.Empty), (window.Status.Context, Shown(window)));
        GoTo(cells, "A1");
        Assert.Null(window.Status.Context);
    }

    [AvaloniaFact]
    public async Task TheFiguresAreThoseOfTheFileInFront()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Powers());
        GoTo(cells, "A1:A7");
        await ShowsAsync(window, AllOfSix);
        await window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Assert.Equal(string.Empty, Shown(window));
        window.Workspace.Select(window.Workspace.Tabs[0]);
        await ShowsAsync(window, AllOfSix);
        window.Workspace.Close(window.Workspace.Tabs[0]);
        Pump();
        Assert.Equal(string.Empty, Shown(window));
    }

    // One view shows every sheet of a file. What belongs to another one is no figure of this selection, however alike the two are.
    [AvaloniaFact]
    public async Task TheFiguresAreThoseOfTheSheetInFront()
    {
        using var fixture = new WindowFixture();
        using var second = new ManualResetEventSlim();
        fixture.HoldBack(static _ => null);
        fixture.BeforeShow += window => window.CalculateStats = (sheet, selection, token) =>
        {
            if (sheet.Cells.Get(0, 0).Number == 100)
            {
                second.Wait(token);
            }

            return SelectionStats.Of(sheet, selection, token);
        };
        var (window, cells) = await OpenAsync(fixture, TwoSheets());
        await SelectOnBothAsync(window, cells);
        await ShowsAsync(window, "Average: 1.5|Count: 2|Min: 1|Max: 2|Sum: 3");
        window.Workspace.Active!.ShowSheet(Nth(1));
        Assert.Equal("Average: …|Count: …|Min: …|Max: …|Sum: …", Shown(window));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal("Average: …|Count: …|Min: …|Max: …|Sum: …", Shown(window));
        second.Set();
        await ShowsAsync(window, "Average: 150|Count: 2|Min: 100|Max: 200|Sum: 300");
    }

    [AvaloniaFact]
    public async Task ARunOfTheSheetBeforeIsDropped()
    {
        using var fixture = new WindowFixture();
        using var first = new ManualResetEventSlim();
        var (isHeld, runs, ends) = (false, 0, 0);
        fixture.HoldBack(static _ => null);
        fixture.BeforeShow += window => window.CalculateStats = (sheet, selection, token) =>
        {
            if (!Volatile.Read(ref isHeld))
            {
                return SelectionStats.Of(sheet, selection, token);
            }

            Interlocked.Increment(ref runs);
            if (sheet.Cells.Get(0, 0).Number == 1)
            {
                // It overlooks that it was cancelled.
                first.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
            }

            var stats = SelectionStats.Of(sheet, selection, CancellationToken.None);
            Interlocked.Increment(ref ends);
            return stats;
        };
        var (window, cells) = await OpenAsync(fixture, TwoSheets());
        await SelectOnBothAsync(window, cells);
        window.Workspace.Active!.ShowSheet(Nth(1));
        await ShowsAsync(window, "Average: 150|Count: 2|Min: 100|Max: 200|Sum: 300");
        Volatile.Write(ref isHeld, true);
        var shown = new List<string>();
        window.Figures[4].PropertyChanged += (_, _) => shown.Add(Shown(window));
        window.Workspace.Active!.ShowSheet(Nth(0));
        await WaitAsync(() => Volatile.Read(ref runs) == 1);
        window.Workspace.Active!.ShowSheet(Nth(1));
        await ShowsAsync(window, "Average: 150|Count: 2|Min: 100|Max: 200|Sum: 300");
        first.Set();
        await WaitAsync(() => Volatile.Read(ref ends) == 2);
        Pump();
        Assert.Equal("Average: 150|Count: 2|Min: 100|Max: 200|Sum: 300", Shown(window));
        Assert.DoesNotContain(shown, s => s.EndsWith("Sum: 3", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ATextFileReadAgainHasNewFigures()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Encoding.ASCII.GetBytes("a;b\n1,5;2\n3,5;4\n"), "a.csv");
        var tab = window.Workspace.Active!;
        GoTo(cells, "A2:B3");
        await WaitAsync(() => Shown(window).Contains("Count", StringComparison.Ordinal));
        var before = Shown(window);
        await tab.ReopenCsvAsync(tab.Session.Csv!.Options with { Separator = ',' });
        Assert.Equal(SheetKit.Range("A2:B3"), cells.Position.Selection.Primary);
        Assert.NotEqual(before, Shown(window));
        await ShowsAsync(window, "Average: 2|Count: 4|Min: 1|Max: 3|Sum: 4");
    }

    /// <summary>The same two cells are selected on both sheets, and the first one is shown.</summary>
    private static async Task SelectOnBothAsync(SheetsWindow window, GridView cells)
    {
        foreach (var sheet in new[] { 1, 0 })
        {
            window.Workspace.Active!.ShowSheet(Nth(sheet));
            await WaitAsync(() => cells.Scene is { Sheet.IsComplete: true });
            GoTo(cells, "A1:A2");
        }
    }

    private static byte[] TwoSheets() => new XlsxBuilder().Sheet(Rows(1, 2)).Sheet(Rows(100, 200)).Build();

    private static string Rows(params double[] values) =>
        string.Concat(values.Select((v, i) => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i + 1}\"><c r=\"A{i + 1}\"><v>{v}</v></c></row>")));

    /// <summary>Dates, percentages, amounts with a long word and empty cells in a column with a format of its own.</summary>
    private static byte[] Formatted()
    {
        const string Styles = $"""
            <styleSheet xmlns="{XlsxBuilder.Main}"><numFmts count="3"><numFmt numFmtId="164" formatCode="yyyy\-mm\-dd"/>
            <numFmt numFmtId="165" formatCode="#,##0.00&quot; EUR per square metre and calendar year&quot;"/><numFmt numFmtId="166" formatCode="[h]:mm"/></numFmts>
            <cellXfs><xf/><xf numFmtId="164"/><xf numFmtId="9"/><xf numFmtId="165"/><xf numFmtId="166"/></cellXfs></styleSheet>
            """;
        var rows = string.Concat(Enumerable.Range(1, 4).Select(r => string.Create(
            CultureInfo.InvariantCulture,
            $"<row r=\"{r}\"><c r=\"C{r}\" s=\"1\"><v>{45000 + r}</v></c><c r=\"D{r}\" s=\"2\"><v>{0.125 * r}</v></c><c r=\"E{r}\" s=\"3\"><v>{1234567.5 * r}</v></c><c r=\"F{r}\"><v>{0.3 * r}</v></c></row>")));
        return new XlsxBuilder().Styles(Styles).Sheet(rows, "<cols><col min=\"7\" max=\"7\" width=\"9\" style=\"4\"/></cols>").Build();
    }

    // Average, count and sum of the columns C and D and of both together, with the input in either, were read from the status bar of Excel. It shows no least and greatest
    // one; those are the cells with the same format, and so are the figures of column G.
    [AvaloniaFact]
    public async Task TheFiguresTakeTheFormatOfTheCellThatHasTheInput()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Formatted());
        window.Width = 2600;
        foreach (var (range, expected) in new[]
        {
            ("C1:C4", "Average: 2023-03-17|Count: 4|Min: 2023-03-16|Max: 2023-03-19|Sum: 2392-11-05"),
            ("D1:D4", "Average: 31%|Count: 4|Min: 13%|Max: 50%|Sum: 125%"),
            ("C1:D4", "Average: 1961-08-08|Count: 8|Min: 1900-01-00|Max: 2023-03-19|Sum: 2392-11-06"),
        })
        {
            GoTo(cells, range);
            await ShowsAsync(window, expected);
        }

        // Tab takes the input to the next cell of the selection, and the numbers of it follow at once.
        Press(window, PhysicalKey.Tab);
        Assert.Equal(SheetKit.Cell("D1"), cells.Position.Selection.Input);
        Assert.Equal("Average: 2250141%|Count: 8|Min: 13%|Max: 4500400%|Sum: 18001125%", Shown(window));

        // An empty cell has the format of its column.
        cells.GoTo(SheetKit.Range("G1"));
        Press(window, PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Press(window, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        await ShowsAsync(window, "Average: 10:48:00|Count: 2|Min: 7:12:00|Max: 14:24:00|Sum: 21:36:00");
    }

    // In front of the digits a line break would hide them, and the last sign would turn them round.
    [AvaloniaFact]
    public async Task NoSignOfAFormatHidesOrTurnsAFigure()
    {
        const string Code = "&quot;a\u2028b\u0085c\u000Bd\u202Ee\u2066f\u200Fg&quot;0";
        const string Styles = $"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"{{0}}\"/></numFmts><cellXfs><xf/><xf numFmtId=\"164\"/></cellXfs></styleSheet>";
        using var fixture = new WindowFixture();
        var code = Code.Replace("\u000B", "_x000B_", StringComparison.Ordinal);
        var content = new XlsxBuilder().Styles(Styles.Replace("{0}", code, StringComparison.Ordinal))
            .Sheet("<row r=\"1\"><c r=\"A1\" s=\"1\"><v>12</v></c><c r=\"B1\" s=\"1\"><v>13</v></c></row>").Build();
        var (window, cells) = await OpenAsync(fixture, content);
        window.Width = 1600;
        GoTo(cells, "A1:B1");
        await ShowsAsync(window, "Average: a b c defg13|Count: 2|Min: a b c defg12|Max: a b c defg13|Sum: a b c defg25");
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task ALongFormatPushesNothingOutAndIsNeverCut(string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Formatted());
        GoTo(cells, "E1:E4");
        await WaitAsync(() => window.Figures[1].Text!.EndsWith('4'));
        foreach (var width in new[] { 800, 1000, 1280, 2600 })
        {
            window.Width = width;
            Layout(window);
            Assert.True(window.Figures[1].IsVisible);
            Assert.True(width < 1000 || window.Figures[4].IsVisible, Shown(window));
            Assert.Empty(LabelFit.FindClipped(window).Select(c => $"{width}: {c}"));
            var zoom = Named<StatusItem>(window.Status, "PART_ZoomValue");
            Assert.True(zoom.TranslatePoint(new Point(zoom.Bounds.Width, 0), window)!.Value.X <= window.Width, $"{width}");
            Assert.All(window.Figures.Where(f => f.IsVisible), f => Assert.True(f.Bounds.Width >= f.DesiredSize.Width, $"{width}: {f.Text}"));
        }

        Assert.EndsWith("12,345,675.00 EUR per square metre and calendar year", window.Figures[4].Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task AFigureThatGrowsMovesNothing()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Powers());
        window.Width = 1600;
        GoTo(cells, "A2:A3");
        await ShowsAsync(window, "Average: 1.5|Count: 2|Min: 1|Max: 2|Sum: 3");
        Layout(window);
        var before = window.Figures.Select(f => f.Bounds).ToList();
        GoTo(cells, "A2:C7");
        await ShowsAsync(window, "Average: 35353.5|Count: 18|Min: 1|Max: 320000|Sum: 636363");
        Layout(window);
        Assert.Equal(before, window.Figures.Select(f => f.Bounds));
    }

    // The least and the greatest number are given up first, then the average; the numbers that stay are whole. Only a long refusal takes the room of all.
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task NothingIsCutInTheSmallestWindow(string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Powers(inRowFour: "<c r=\"A4\"><v>-98765432.123456</v></c>"));
        foreach (var width in new[] { 800, 1000, 1280 })
        {
            window.Width = width;
            GoTo(cells, "A2:A7");
            GoTo(cells, "A1:C7");
            await WaitAsync(() => Shown(window).Contains("19", StringComparison.Ordinal));
            Layout(window);
            Assert.True(window.Figures[1].IsVisible && window.Figures[4].IsVisible, Shown(window));
            Assert.True(width < 1280 || window.Figures.All(f => f.IsVisible), Shown(window));
            Assert.Equal(window.Figures[2].IsVisible, window.Figures[3].IsVisible);
            Check($"figures at {width}");
            window.Status.Message = SheetsStrings.NoteLinkNotOpened;
            Layout(window);
            Check($"message at {width}");
            window.Status.Message = null;
            Assert.True(window.Figures[4].IsVisible);
        }

        void Check(string where)
        {
            Assert.Empty(LabelFit.FindClipped(window).Select(c => $"{where}: {c}"));
            var zoom = Named<StatusItem>(window.Status, "PART_ZoomValue");
            Assert.True(zoom.TranslatePoint(new Point(zoom.Bounds.Width, 0), window)!.Value.X <= window.Width, where);
            var note = Named<Panel>(window.Status, "PART_Note");
            Assert.All(note.Children.OfType<TextBlock>().Where(t => t.IsVisible && !string.IsNullOrEmpty(t.Text)), t => Assert.False(t.TextLayout.TextLines[0].HasCollapsed, $"{where}: {t.Text}"));
        }
    }

    // ---- the calculation ----

    /// <summary>B reads A with a function that Sheets lacks, C reads B, and D reads A.</summary>
    private static byte[] WithUnsupported(int rows = 1) => new XlsxBuilder().Sheet(string.Concat(Enumerable.Range(1, rows).Select(r =>
        $"<row r=\"{r}\"><c r=\"A{r}\"><v>1</v></c><c r=\"B{r}\"><f>LARGE(A{r}:A{r},1)</f><v>1</v></c><c r=\"C{r}\"><f>B{r}+1</f><v>2</v></c><c r=\"D{r}\"><f>A{r}+1</f><v>2</v></c></row>"))).Build();

    private static string OfCalculation(SheetsWindow window) => string.Join('|', window.Status.Leading.OfType<StatusItem>().Where(i => i.IsVisible).Select(i => i.Text));

    private static string Marked(SheetsWindow window, GridView cells)
    {
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        return string.Join(' ', cells.LastFrame!.Regions.Where(r => r.Kind == RegionKind.Body).SelectMany(r => r.Cells).Where(c => c.Mark == BoxMark.Wrong).Select(c => c.Cell).OrderBy(c => c.Row).ThenBy(c => c.Col));
    }

    [AvaloniaFact]
    public async Task AStaleCellIsMarkedAndCounted()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, WithUnsupported());
        var (window, cells) = (sheet.Window, sheet.Cells);

        // The value of the file is right as long as nothing it reads has changed.
        await sheet.SettleAsync();
        Assert.Equal((string.Empty, string.Empty), (OfCalculation(window), Marked(window, cells)));
        Assert.Empty(window.Status.Leading);

        sheet.GoTo("A1");
        sheet.Type("5");
        sheet.Press(PhysicalKey.Enter);
        await WaitAsync(() => OfCalculation(window) == "2 cells not up to date");
        await sheet.SettleAsync();
        Assert.Equal(("B1 C1", "1", "6"), (Marked(window, cells), sheet.Value("B1"), sheet.Value("D1")));

        // A click goes from one to the next, and behind the last to the first.
        var item = window.Status.Leading.OfType<StatusItem>().Single(i => i.IsVisible);
        foreach (var cell in new[] { "B1", "C1", "B1" })
        {
            item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => cells.Position.Selection == GridSelection.At(SheetKit.Cell(cell)));
        }

        Assert.True(cells.IsFocused);

        // With a value in the place of the formula there is none left.
        sheet.Type("9");
        sheet.Press(PhysicalKey.Enter);
        await WaitAsync(() => OfCalculation(window).Length == 0);
        await sheet.SettleAsync();
        Assert.Equal((string.Empty, "10"), (Marked(window, cells), sheet.Value("C1")));
    }

    [AvaloniaFact]
    public async Task AfterAShiftUnsupportedFormulasAreShownAsNotUpToDate()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, WithUnsupported(3));
        await sheet.SettleAsync();
        await WaitAsync(() => !sheet.Tab.IsReading);
        sheet.GoTo("A2");
        sheet.Window.RunCommand(SheetsCommandIds.InsertCells, "rows");
        await WaitAsync(() => OfCalculation(sheet.Window) == "4 cells not up to date");
        await sheet.SettleAsync();

        // What stands above the new row reads what it did.
        Assert.Equal("B3 C3 B4 C4", Marked(sheet.Window, sheet.Cells));
    }

    // ---- the zoom ----

    [AvaloniaFact]
    public async Task TheZoomOfTheBarIsThatOfTheSheet()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, SampleFiles.Workbook(30, 30));
        var slider = Named<Slider>(window.Status, "PART_ZoomSlider");
        Assert.Equal((10, 400, 100), (slider.Minimum, slider.Maximum, slider.Value));
        Click(Named<StatusItem>(window.Status, "PART_ZoomIn"));
        Assert.Equal((125, 125, "125%"), (cells.Position.Zoom, window.Status.Zoom, window.Status.ZoomText));
        Click(Named<StatusItem>(window.Status, "PART_ZoomOut"));
        Click(Named<StatusItem>(window.Status, "PART_ZoomOut"));
        Assert.Equal((90, "90%"), (cells.Position.Zoom, window.Status.ZoomText));
        slider.Value = 170;
        Pump();
        Assert.Equal((170, "170%"), (cells.Position.Zoom, window.Status.ZoomText));

        // From the wheel and for each sheet and file its own.
        cells.ZoomTo(63);
        Assert.Equal((63, "63%", 63), (window.Status.Zoom, window.Status.ZoomText, slider.Value));
        window.Workspace.Active!.ShowSheet(Nth(1));
        await WaitAsync(() => window.Status.ZoomText == "100%");
        window.Workspace.Active!.ShowSheet(Nth(0));
        await WaitAsync(() => window.Status.ZoomText == "63%");
        await window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Assert.Equal("100%", window.Status.ZoomText);
        window.Workspace.Select(window.Workspace.Tabs[0]);
        Assert.Equal("63%", window.Status.ZoomText);
    }

    [AvaloniaFact]
    public async Task TheZoomCommandsGoByTheStepsAndSayWhyTheyStop()
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, SampleFiles.Workbook(30));
        Assert.Equal((false, "The zoom is 100% already."), StateOf(SheetsCommandIds.ZoomReset));
        Press(window, PhysicalKey.Equal, RawInputModifiers.Control);
        Assert.Equal(125, cells.Position.Zoom);
        Assert.Equal((true, null), StateOf(SheetsCommandIds.ZoomReset));
        for (var i = 0; i < 9; i++)
        {
            Press(window, PhysicalKey.Equal, RawInputModifiers.Control);
        }

        Assert.Equal((400, (false, "Already at the largest zoom.")), (cells.Position.Zoom, StateOf(SheetsCommandIds.ZoomIn)));
        Press(window, PhysicalKey.Digit0, RawInputModifiers.Control);
        Assert.Equal((100, (true, null)), (cells.Position.Zoom, StateOf(SheetsCommandIds.ZoomIn)));
        for (var i = 0; i < 9; i++)
        {
            Press(window, PhysicalKey.Minus, RawInputModifiers.Control);
        }

        Assert.Equal((10, (false, "Already at the smallest zoom.")), (cells.Position.Zoom, StateOf(SheetsCommandIds.ZoomOut)));

        (bool, string?) StateOf(string id) => (CommandOf(window, id).IsEnabled, CommandOf(window, id).CurrentDisabledReason);
    }

    [AvaloniaTheory]
    [InlineData("en", "Charts are not shown yet.")]
    [InlineData("de", "Diagramme werden noch nicht angezeigt.")]
    public async Task ASheetWithoutCellsCannotBeZoomed(string language, string reason)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        window.Workspace.Active!.ShowSheet(Nth(1));
        Pump();
        Assert.All(new[] { SheetsCommandIds.ZoomIn, SheetsCommandIds.ZoomOut, SheetsCommandIds.ZoomReset }, id => Assert.Equal(reason, CommandOf(window, id).CurrentDisabledReason));
        Assert.Null(CommandOf(window, SheetsCommandIds.GoTo).CurrentDisabledReason);

        // The bar does not show a zoom that nothing has.
        Click(Named<StatusItem>(window.Status, "PART_ZoomIn"));
        Assert.Equal((100, "100%"), (window.Status.Zoom, window.Status.ZoomText));
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoAnnouncer()
    {
        var calculations = 0;
        using var fixture = new WindowFixture();
        fixture.HoldBack(static _ => null);
        fixture.BeforeShow += window => window.CalculateStats = (sheet, selection, token) =>
        {
            calculations++;
            return SelectionStats.Of(sheet, selection, token);
        };
        var (window, cells) = await OpenAsync(fixture, SampleFiles.Workbook(1_000));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal((0, false), (calculations, cells.Announcer.Exists));
        Assert.All(window.Figures, f => Assert.False(f.IsVisible));
        Press(window, PhysicalKey.ArrowDown);
        Assert.True(cells.Announcer.Exists);
        Assert.Equal(0, calculations);
    }
}
