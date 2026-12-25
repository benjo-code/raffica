using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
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
    private static byte[] Powers(string fourth = "", string before = "", string? inRowFour = null)
    {
        var rows = string.Concat(Enumerable.Range(0, 6).Select(i =>
        {
            var (row, value) = (i + 2, 1 << i);
            var first = inRowFour is not null && row == 4 ? inRowFour : $"<c r=\"A{row}\"><v>{value}</v></c>";
            return $"<row r=\"{row}\"{(row == 4 ? fourth : null)}>{first}<c r=\"B{row}\"><v>{value * 100}</v></c><c r=\"C{row}\"><v>{value * 10_000}</v></c></row>";
        }));
        return new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Heading</t></is></c></row>" + rows, before).Build();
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
    [InlineData("A2:C7", "", "<cols><col min=\"2\" max=\"2\" width=\"9\" hidden=\"1\" customWidth=\"1\"/></cols>", "Average: 35,353.5|Count: 18|Min: 1|Max: 320,000|Sum: 636,363")]
    [InlineData("B1:B1048576", "", "", "Average: 1,050|Count: 6|Min: 100|Max: 3,200|Sum: 6,300")]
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
    [InlineData("<c r=\"A4\" t=\"e\"><v>#N/A</v></c>", "A1:A7", "Count: 7")]
    [InlineData("<c r=\"A4\"><v>1E+300</v></c>", "A1:A1", "")]
    [InlineData("<c r=\"A4\"><v>4</v></c>", "A1:A1", "")]
    [InlineData("<c r=\"A4\"><v>4</v></c>", "D1:F9", "")]
    [InlineData("<c r=\"A4\" t=\"inlineStr\"><is><t>x</t></is></c>", "A4:A4", "")]
    public async Task OneErrorLeavesTheCountAlone(string fourth, string range, string expected)
    {
        using var fixture = new WindowFixture();
        var (window, cells) = await OpenAsync(fixture, Powers(inRowFour: fourth));
        GoTo(cells, "A5:A7");
        await ShowsAsync(window, "Average: 18.66666667|Count: 3|Min: 8|Max: 32|Sum: 56");
        GoTo(cells, range);
        await ShowsAsync(window, expected);

        // A single cell and an empty range show nothing, also a while later.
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
        await ShowsAsync(window, "Mittelwert: 35.353,5|Anzahl: 18|Min: 1|Max: 320.000|Summe: 636.363");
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
        await ShowsAsync(window, "Average: 2|Count: 1,000,000|Min: 2|Max: 2|Sum: 1,999,998");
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
        await ShowsAsync(window, "Average: 500.5|Count: 1,000|Min: 1|Max: 1,000|Sum: 500,500");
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
        await ShowsAsync(window, "Average: 35,353.5|Count: 18|Min: 1|Max: 320,000|Sum: 636,363");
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
        window.Workspace.Active!.ShowSheet(1);
        await WaitAsync(() => window.Status.ZoomText == "100%");
        window.Workspace.Active!.ShowSheet(0);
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
    [InlineData("en", "This sheet has no cells to show.")]
    [InlineData("de", "Dieses Blatt enthält keine Zellen, die angezeigt werden können.")]
    public async Task ASheetWithoutCellsCannotBeZoomed(string language, string reason)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        window.Workspace.Active!.ShowSheet(1);
        Pump();
        reason = SheetsStrings.SheetWithoutCells is var words && language == "en" ? reason : words;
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
