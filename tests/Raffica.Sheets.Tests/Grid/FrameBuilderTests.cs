using System.Diagnostics;
using System.Globalization;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using SkiaSharp;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

[Collection(WallClockGroup.Name)]
public sealed class FrameBuilderTests
{
    private const string LongText = "A text that is a good deal wider than its cell";

    // Without a width of its own a column is 64 wide and a row 20 high; the row header of a short sheet is 31 wide, the column header 20 high.
    private const float Left = 31;
    private const float Top = 20;
    private const float Column = 64;
    private const float Row = 20;

    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");
    private static readonly GridViewport s_view = new(600, 400, 0, 0);

    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;

    public FrameBuilderTests() => _sheet = _workbook.AddSheet("S");

    private sealed class NoFonts : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => null;
    }

    private static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private void Set(string at, string text) => _sheet.SetValue(Cell(at), CellValue.Str(text));

    private void Set(string at, double number) => _sheet.SetValue(Cell(at), CellValue.Num(number));

    private int Style(string alignment = "", string? code = null, string? fill = null, string? border = null, string? font = null)
    {
        var styles = _workbook.Styles;
        if (styles.CellFormats.Count == 0)
        {
            styles.AddFont("<font><sz val=\"11\"/><name val=\"Calibri\"/></font>");
            styles.AddFill("<fill/>");
            styles.AddBorder("<border/>");
            styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        }

        return styles.AddCellFormat(new CellFormat(
            code is null ? 0 : styles.AddNumberFormat(code),
            font is null ? 0 : styles.AddFont(font),
            fill is null ? 0 : styles.AddFill($"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"{fill}\"/></patternFill></fill>"),
            border is null ? 0 : styles.AddBorder(border),
            0,
            $"<xf><alignment {alignment}/></xf>"));
    }

    private void Style(string at, int style) => _sheet.SetStyle(Cell(at), style);

    private void Width(int column, double width, bool hidden = false, int style = 0) =>
        _sheet.Columns.Add(new ColumnInfo(column, column, width, true, hidden, style, []));

    private FrameBuilder Builder(double zoom = 1, int loaded = int.MaxValue, TextShaper? shaper = null)
    {
        var sheet = GridSheet.Capture(_workbook, _sheet, loaded);
        var styles = new CellStyles(_workbook.Styles, null, s_english);
        return new FrameBuilder(
            sheet,
            styles,
            GridGeometry.Of(sheet, zoom, 7),
            shaper ?? new TextShaper(FontCatalog.CreateShipped(new NoFonts())),
            sheet.ConditionalFormats.Count == 0 ? null : new ConditionalRules(sheet, styles, new DateOnly(2026, 12, 24)));
    }

    private GridFrame Build(GridViewport? view = null, GridSelection? selection = null, double zoom = 1, int loaded = int.MaxValue) =>
        Builder(zoom, loaded).Build(view ?? s_view, selection ?? GridSelection.At(default));

    private static GridRegion Region(GridFrame frame, RegionKind kind) => Assert.Single(frame.Regions, r => r.Kind == kind);

    private static CellBox Box(GridFrame frame, string at, RegionKind kind = RegionKind.Body) =>
        Assert.Single(Region(frame, kind).Cells, c => c.Cell == Cell(at));

    private static SKRect At(float column, float row, float columns = 1, float rows = 1) =>
        SKRect.Create(Left + (column * Column), Top + (row * Row), columns * Column, rows * Row);

    private static float TextRight(CellBox box) => box.TextOrigin.X + box.Shaped!.Width;

    private static void AssertInside(CellBox box)
    {
        Assert.NotNull(box.Shaped);
        Assert.False(box.Shaped.IsCut);
        Assert.InRange(box.TextOrigin.X, box.Bounds.Left, box.Bounds.Right);
        Assert.InRange(TextRight(box), box.Bounds.Left, box.Bounds.Right);
    }

    [Fact]
    public void NumbersStandRightAndTextLeft()
    {
        Set("A1", "ab");
        Set("B1", 12);
        _sheet.SetValue(Cell("C1"), CellValue.Bool(true));
        _sheet.SetValue(Cell("D1"), CellValue.Err(CellError.NA));

        var frame = Build();

        var (text, number, logical, error) = (Box(frame, "A1"), Box(frame, "B1"), Box(frame, "C1"), Box(frame, "D1"));
        Assert.Equal(At(0, 0), text.Bounds);
        Assert.Equal(At(1, 0), number.Bounds);
        Assert.Equal(text.Bounds.Left + 2, text.TextOrigin.X, 0.01f);
        Assert.Equal(number.Bounds.Right - 3, TextRight(number), 0.01f);
        Assert.Equal(("ab", "12", "TRUE", "#N/A"), (text.Text, number.Text, logical.Text, error.Text));
        foreach (var box in new[] { logical, error })
        {
            Assert.Equal(box.Bounds.MidX, box.TextOrigin.X + (box.Shaped!.Width / 2), 0.6f);
        }

        // The baseline leaves room for the descent at the bottom of the row.
        Assert.InRange(text.TextOrigin.Y, 32, 37);
        Assert.Equal(text.Bounds, text.TextClip);
        Assert.False(text.IsLoading);
    }

    [Fact]
    public void TextRunsOverEmptyCellsAndStopsAtAFilledOne()
    {
        Set("A1", LongText);
        Set("C1", 1);
        Set("A2", LongText);
        Set("A3", LongText);
        Set("B3", string.Empty);

        var frame = Build();

        Assert.Equal(At(2, 0).Left, Box(frame, "A1").TextClip.Right);
        Assert.Equal(At(0, 0), Box(frame, "A1").Bounds);

        // Free to run, the clip ends with the last column the text touches.
        var free = Box(frame, "A2");
        Assert.False(free.Shaped!.IsCut);
        Assert.InRange(TextRight(free), free.TextClip.Right - Column, free.TextClip.Right);

        // An empty text is a value.
        Assert.Equal(At(1, 0).Left, Box(frame, "A3").TextClip.Right);
    }

    [Fact]
    public void TextRunsToTheLeftOrToBothSidesByItsAlignment()
    {
        var (right, center) = (Style("horizontal=\"right\""), Style("horizontal=\"center\""));
        Set("E1", LongText);
        Style("E1", right);
        Set("E2", LongText);
        Style("E2", center);
        Set("C3", 1);
        Set("E3", LongText);
        Style("E3", right);

        var frame = Build();

        var (toLeft, both, stopped) = (Box(frame, "E1"), Box(frame, "E2"), Box(frame, "E3"));
        Assert.Equal(toLeft.Bounds.Right, toLeft.TextClip.Right);
        Assert.InRange(toLeft.TextOrigin.X, toLeft.TextClip.Left, toLeft.TextClip.Left + Column);
        Assert.Equal(toLeft.Bounds.Right - 3, TextRight(toLeft), 0.01f);
        Assert.True(both.TextClip.Left < both.Bounds.Left && both.TextClip.Right > both.Bounds.Right);
        Assert.Equal(both.Bounds.MidX, both.TextOrigin.X + (both.Shaped!.Width / 2), 0.01f);
        Assert.Equal(At(3, 0).Left, stopped.TextClip.Left);
    }

    [Fact]
    public void ALongTextToTheRightShowsItsEnd()
    {
        Set("B1", new string('a', 30_000) + "end");
        Style("B1", Style("horizontal=\"right\""));

        var box = Box(Build(), "B1");

        Assert.Equal(box.Bounds.Right - 3, TextRight(box), 0.01f);
        Assert.False(box.Shaped!.IsCut);
        Assert.True(box.TextOrigin.X < Left);
        Assert.Equal(30_003, box.Text.Length);
    }

    [Fact]
    public void ATextStartingLeftOfTheViewStillShows()
    {
        Set("A1", LongText);
        Set("A2", LongText);
        Set("C2", 1);
        Set("J3", LongText);
        Style("J3", Style("horizontal=\"right\""));

        var frame = Build(new GridViewport(Left + 190, 400, 2 * Column, 0));

        var box = Box(frame, "A1");
        Assert.Equal(Left - (2 * Column), box.Bounds.Left);
        Assert.True(box.TextClip.Right > Left);
        Assert.DoesNotContain(Region(frame, RegionKind.Body).Cells, c => c.Cell == Cell("A2"));

        // C to E are in view and the text of J ends in G; from F on it shows.
        Assert.DoesNotContain(Region(frame, RegionKind.Body).Cells, c => c.Cell == Cell("J3"));
        Assert.True(Box(Build(new GridViewport(Left + 190, 400, 5 * Column, 0)), "J3").TextClip.Left < Left + 190);
    }

    [Fact]
    public void AMergeStopsAText()
    {
        Set("A1", LongText);
        Set("A2", LongText);
        _sheet.Merges.Add(Range("B1:C1"));

        var frame = Build(new GridViewport(400, 400, 2 * Column, 0));

        Assert.DoesNotContain(Region(frame, RegionKind.Body).Cells, c => c.Cell == Cell("A1"));
        Assert.Contains(Region(frame, RegionKind.Body).Cells, c => c.Cell == Cell("A2"));
        Assert.Equal(At(1, 0).Left, Box(Build(), "A1").TextClip.Right);
    }

    [Fact]
    public void TheSearchForATextOutsideTheViewIsBounded()
    {
        Set("A1", new string('m', 3000));
        Set("KZ1", 1);

        Assert.Contains(Region(Build(new GridViewport(400, 400, 250 * Column, 0)), RegionKind.Body).Cells, c => c.Cell == Cell("A1"));
        Assert.DoesNotContain(Region(Build(new GridViewport(400, 400, 258 * Column, 0)), RegionKind.Body).Cells, c => c.Cell == Cell("A1"));
    }

    [Theory]
    [InlineData("0.00", 1234567.891)]
    [InlineData("yyyy-mm-dd hh:mm", 45000.5)]
    [InlineData(null, 123456789012.0)]
    public void ANumberTooWideShowsHashes(string? code, double value)
    {
        Width(0, 4);
        Set("A1", value);
        Style("A1", Style(code: code));

        var box = Box(Build(), "A1");

        Assert.Matches("^#{2,}$", box.Text);
        Assert.Equal(box.Bounds, box.TextClip);
        AssertInside(box);
    }

    [Fact]
    public void ALogicalValueOrAnErrorTooWideShowsHashes()
    {
        Width(0, 2);
        _sheet.SetValue(Cell("A1"), CellValue.Bool(true));
        _sheet.SetValue(Cell("A2"), CellValue.Err(CellError.Div0));

        var frame = Build();

        Assert.Matches("^#+$", Box(frame, "A1").Text);
        Assert.Matches("^#+$", Box(frame, "A2").Text);
    }

    [Fact]
    public void ANegativeDateShowsHashesOverTheCell()
    {
        Set("A1", -1);
        Style("A1", Style(code: "yyyy-mm-dd"));

        var box = Box(Build(), "A1");

        Assert.Matches("^#+$", box.Text);
        Assert.InRange(box.Shaped!.Width, Column - 12, Column);
    }

    // What Excel shows (Range.Text) in a column of 64 pixels in Calibri 11.
    [Theory]
    [InlineData(1.0 / 3, "0.333333")]
    [InlineData(-1234.56789, "-1234.57")]
    [InlineData(1234.5678, "1234.568")]
    [InlineData(12345.678901, "12345.68")]
    [InlineData(-0.123456789, "-0.12346")]
    [InlineData(1234567890123456.0, "1.23E+15")]
    [InlineData(12345678, "12345678")]
    [InlineData(123456789, "1.23E+08")]
    [InlineData(-12345678, "-1.2E+07")]
    public void AGeneralNumberIsShortenedAsExcelDoes(double value, string expected)
    {
        Set("A1", value);
        Set("A2", value);
        Style("A2", Style(code: "General\"m\""));

        var frame = Build();

        Assert.Equal(expected, Box(frame, "A1").Text);
        AssertInside(Box(frame, "A1"));
        AssertInside(Box(frame, "A2"));
    }

    [Theory]
    [InlineData(1.0 / 3, "0.333333333")]
    [InlineData(-1.0 / 3, "-0.333333333")]
    [InlineData(-12345678901.0, "-12345678901")]
    public void AWideColumnShowsTheFullGeneralForm(double value, string expected)
    {
        Width(0, 20);
        Set("A1", value);

        Assert.Equal(expected, Box(Build(), "A1").Text);
    }

    [Fact]
    public void ANegativeNumberInAColumnOfElevenCharactersIsNotCut()
    {
        Width(0, 11.75);
        Set("A1", -12345678901.0);

        var box = Box(Build(), "A1");

        Assert.Matches("^-1\\.23\\d*E\\+10$", box.Text);
        AssertInside(box);
    }

    [Fact]
    public void ANumberInAColumnExcelFittedToItIsShownWhole()
    {
        // Excel gives a column 7 pixels a digit and 5 more; the digits of the font are a little wider than that.
        Width(0, 25.0);
        var width = GridGeometry.Of(GridSheet.Capture(_workbook, _sheet, int.MaxValue), 1, 7).Columns.Size(0);
        Assert.Equal((25 * 7) + 0, width);
        Set("A1", 123456789012345.0);
        Style("A1", Style(code: "000000000000000000000000"));

        var box = Box(Build(), "A1");

        Assert.Equal("000000000123456789012345", box.Text);
        AssertInside(box);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(4)]
    public void ANumberIsNeverCut(double zoom)
    {
        double[] values = [0.1, -12.5, 1e-9, 123456.789, -98765432.1, 1e300, 3, 100];
        string?[] codes = [null, "#,##0.00", "0%", "yyyy-mm-dd", "* #,##0.00 _-", "0.00E+00"];
        for (var c = 0; c < 12; c++)
        {
            Width(c, 1 + (c * 1.7));
            for (var r = 0; r < values.Length * codes.Length; r++)
            {
                var at = new CellRef(r, c);
                _sheet.SetValue(at, CellValue.Num(values[r % values.Length]));
                _sheet.SetStyle(at, Style(code: codes[r / values.Length]));
            }
        }

        var boxes = Region(Build(new GridViewport(4000, 4000, 0, 0), zoom: zoom), RegionKind.Body).Cells;

        Assert.Equal(12 * values.Length * codes.Length, boxes.Count);
        foreach (var box in boxes)
        {
            Assert.Equal(box.Bounds, box.TextClip);
            if (box.Shaped is not null && box.Text != "#")
            {
                AssertInside(box);
            }
        }
    }

    [Fact]
    public void TheColourOfTheFormatWins()
    {
        Set("A1", -5);
        Style("A1", Style(code: "0;[Red]0"));

        var box = Box(Build(), "A1");

        Assert.Equal(("5", 0xFFFF0000), (box.Text, box.Look.Font.Color));
    }

    [Fact]
    public void TheFillCharacterOfAFormatFillsTheColumn()
    {
        Width(0, 20);
        Set("A1", 5);
        Style("A1", Style(code: "\"x\"*-0"));

        var box = Box(Build(), "A1");

        Assert.Matches("^x-{10,}5$", box.Text);
        AssertInside(box);
        Assert.InRange(box.Shaped!.Width, box.Bounds.Width - 12, box.Bounds.Width);
    }

    [Fact]
    public void AFillAlignmentRepeatsTheText()
    {
        Set("A1", "ab");
        Style("A1", Style("horizontal=\"fill\""));

        var box = Box(Build(), "A1");

        Assert.Matches("^(ab){4}$", box.Text);
        AssertInside(box);
    }

    [Fact]
    public void AMergeIsOneBoxEvenWhenItsStartIsScrolledOut()
    {
        Set("B2", "merged");
        var border = "<border><left style=\"thin\"/><right style=\"thin\"/><bottom style=\"thin\"/></border>";
        Style("B2", Style("horizontal=\"center\"", border: border));
        Style("D5", Style(border: border));
        Style("D2", Style(border: "<border><right style=\"thick\"/></border>"));
        _sheet.Merges.Add(Range("B2:D5"));

        var frame = Build(new GridViewport(400, 300, 2 * Column, 3 * Row));

        var box = Assert.Single(Region(frame, RegionKind.Body).Cells);
        Assert.Equal((Cell("B2"), Range("B2:D5"), "merged"), (box.Cell, box.Merge, box.Text));
        Assert.Equal(SKRect.Create(Left - Column, Top - (2 * Row), 3 * Column, 4 * Row), box.Bounds);
        Assert.Equal(box.Bounds, box.TextClip);
        Assert.Equal(box.Bounds.MidX, box.TextOrigin.X + (box.Shaped!.Width / 2), 0.01f);

        // The right and bottom line of a merge belong to the cells there.
        Assert.Equal((BorderStyle.Thin, BorderStyle.Thick, BorderStyle.None), (box.Look.Borders.Left.Style, box.Look.Borders.Right.Style, box.Look.Borders.Bottom.Style));
    }

    [Fact]
    public void FrozenRowsAndColumnsStayWhileScrolling()
    {
        _sheet.View = new SheetView(1, 1, 100, true, false, null);
        for (var row = 0; row < 30; row++)
        {
            for (var col = 0; col < 15; col++)
            {
                _sheet.SetValue(new CellRef(row, col), CellValue.Num((row * 100) + col));
            }
        }

        var frame = Build(new GridViewport(400, 300, 3 * Column, 5 * Row));

        Assert.Equal(At(0, 0), Box(frame, "A1", RegionKind.Corner).Bounds);
        Assert.Equal(At(1, 0), Box(frame, "E1", RegionKind.FrozenRows).Bounds);
        Assert.Equal(At(0, 1), Box(frame, "A7", RegionKind.FrozenColumns).Bounds);
        Assert.Equal(At(1, 1), Box(frame, "E7").Bounds);
        Assert.Equal("604", Box(frame, "E7").Text);
        Assert.DoesNotContain(Region(frame, RegionKind.Body).Cells, c => c.Cell.Col < 4 || c.Cell.Row < 6);
        Assert.Equal(new SKRect(Left + Column, Top + Row, 400, 300), Region(frame, RegionKind.Body).Clip);
        Assert.Equal(new SKRect(Left, Top, Left + Column, Top + Row), Region(frame, RegionKind.Corner).Clip);

        // One header region above each part.
        var headers = frame.Regions.Where(r => r.Kind == RegionKind.ColumnHeaders).ToArray();
        Assert.Equal(["A", "E"], headers.Select(r => r.Cells[0].Text));
        Assert.Equal(["1", "7"], frame.Regions.Where(r => r.Kind == RegionKind.RowHeaders).Select(r => r.Cells[0].Text));
        Assert.Equal((new CellRef(0, 4), new CellRef(6, 0)), (headers[1].Cells[0].Cell, frame.Regions.Last(r => r.Kind == RegionKind.RowHeaders).Cells[0].Cell));
    }

    private static GridSheet Opened(string sheetView)
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet("<row r=\"6\"><c r=\"B6\"><v>6</v></c></row><row r=\"20\"><c r=\"B20\"><v>20</v></c></row>", $"<sheetViews>{sheetView}</sheetViews>").Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        return GridSheet.Capture(file.Workbook, file.Workbook.Sheets[0], int.MaxValue);
    }

    private static string[] RowNumbers(GridFrame frame) =>
        [.. frame.Regions.Where(r => r.Kind == RegionKind.RowHeaders).Select(r => $"{r.Cells[0].Text}-{r.Cells[^1].Text}")];

    [Fact]
    public void PanesFrozenWhileScrolledShowTheRowsOfTheFile()
    {
        var sheet = Opened("<sheetView topLeftCell=\"A5\" workbookViewId=\"0\"><pane ySplit=\"3\" topLeftCell=\"A20\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView>");
        var geometry = GridGeometry.Of(sheet, 1, 7);
        var builder = new FrameBuilder(sheet, new CellStyles(new StyleTable(), null, s_english), geometry, new TextShaper(FontCatalog.CreateShipped(new NoFonts())), null);
        var scroll = geometry.Rows.Offset(sheet.ScrollStart!.Value.Row) - geometry.Rows.Offset(sheet.FrozenTo.Row);

        var opened = builder.Build(new GridViewport(400, 200, 0, scroll), GridSelection.At(Cell("B20")));
        var top = builder.Build(new GridViewport(400, 200, 0, -500), GridSelection.At(Cell("B2")));

        // Three rows of 20 below the header leave 120 for those that scroll.
        Assert.Equal(["5-7", "20-25"], RowNumbers(opened));
        Assert.Equal(["5-7", "8-13"], RowNumbers(top));
        Assert.Equal(("6", At(1, 1)), (Box(opened, "B6", RegionKind.FrozenRows).Text, Box(opened, "B6", RegionKind.FrozenRows).Bounds));
        Assert.Equal(("20", At(1, 3)), (Box(opened, "B20").Text, Box(opened, "B20").Bounds));
        Assert.Equal(At(1, 3), opened.ActiveRect);

        // What is before the frozen rows is nowhere.
        Assert.Equal(SKRect.Empty, top.ActiveRect);
        Assert.Empty(top.SelectionRects);
        Assert.Equal([new LineSpan(1, 1, false)], top.SelectedRows);
    }

    [Fact]
    public void RowsFrozenAloneLeaveEveryColumnInReach()
    {
        var sheet = Opened("<sheetView topLeftCell=\"C5\" workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A6\" activePane=\"bottomLeft\" state=\"frozenSplit\"/></sheetView>");
        var geometry = GridGeometry.Of(sheet, 1, 7);
        var builder = new FrameBuilder(sheet, new CellStyles(new StyleTable(), null, s_english), geometry, new TextShaper(FontCatalog.CreateShipped(new NoFonts())), null);
        var start = geometry.Columns.Offset(sheet.ScrollStart!.Value.Col) - geometry.Columns.Offset(sheet.FrozenTo.Col);

        var opened = builder.Build(new GridViewport(400, 200, start, 0), GridSelection.At(default));
        var left = builder.Build(new GridViewport(400, 200, 0, 0), GridSelection.At(default));

        Assert.Equal(["5-5", "6-13"], RowNumbers(opened));
        Assert.Equal(("C", "A"), (Region(opened, RegionKind.ColumnHeaders).Cells[0].Text, Region(left, RegionKind.ColumnHeaders).Cells[0].Text));
    }

    [Fact]
    public void ColumnsFrozenWhileScrolledLeaveOutTheOnesBefore()
    {
        _sheet.View = new SheetView(1, 2, 100, true, false, null) { FrozenFrom = Cell("D9") };
        Set("E9", "corner");
        Set("K30", 3);
        _sheet.Merges.Add(Range("C12:D13"));

        var frame = Build(new GridViewport(600, 300, 2 * Column, 2 * Row), new GridSelection(Cell("E12"), Cell("A1"), []));

        Assert.Equal(["D", "H"], frame.Regions.Where(r => r.Kind == RegionKind.ColumnHeaders).Select(r => r.Cells[0].Text));
        Assert.Equal(At(1, 0), Box(frame, "E9", RegionKind.Corner).Bounds);

        // A merge that begins before the frozen cells is cut there.
        Assert.Equal(At(-1, 1, 2, 2), Box(frame, "C12", RegionKind.FrozenColumns).Bounds);

        // So is a selection, whose edges there stand outside the cells.
        var selected = Assert.Single(frame.SelectionRects);
        Assert.True(selected.Left < Left && selected.Top < Top);
        Assert.Equal((Left + (2 * Column), Top + (2 * Row)), (selected.Right, selected.Bottom));
    }

    [Fact]
    public void ThePointerSelectsWhatPanesFrozenWhileScrolledShow()
    {
        _sheet.View = new SheetView(3, 1, 100, true, false, null) { FrozenFrom = Cell("C5") };
        Set("K60", 1);
        var sheet = GridSheet.Capture(_workbook, _sheet, int.MaxValue);
        var view = new GridViewport(600, 300, 2 * Column, 10 * Row);
        var frame = Build(view);
        var (frozen, scrolled) = (new SKPoint(Left + 10, Top + 30), new SKPoint(Left + Column + 10, Top + (3 * Row) + 10));
        Assert.Equal((new GridHit(GridHitKind.Cell, Cell("C6")), new GridHit(GridHitKind.Cell, Cell("F18"))), (GridHit.At(frame, frozen), GridHit.At(frame, scrolled)));

        var pressed = GridPointer.Press(sheet, GridSelection.At(default), GridHit.At(frame, frozen), shift: false, control: false);
        var dragged = GridPointer.Drag(sheet, pressed, GridHitKind.Cell, GridHit.At(frame, scrolled).Cell);
        var row = GridPointer.Press(sheet, dragged, GridHit.At(frame, new SKPoint(5, frozen.Y)), shift: false, control: false);

        Assert.Equal((Range("C6:F18"), Range("A6:XFD6")), (dragged.Primary, row.Primary));
        frame = Build(view, dragged);
        Assert.Equal((new LineSpan(5, 17, false), new LineSpan(2, 5, false)), (Assert.Single(frame.SelectedRows), Assert.Single(frame.SelectedColumns)));
        Assert.Equal(At(0, 1, 2, 3), Assert.Single(frame.SelectionRects));
        Assert.Equal(new LineSpan(5, 5, true), Assert.Single(Build(view, row).SelectedRows));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 2)]
    [InlineData(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)]
    public void ASavedPositionFarBehindTheDataCostsWhatIsVisible(int rows, int columns)
    {
        var last = new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1);
        Set("A1", 1);
        foreach (var from in new[] { default, new CellRef(900_000, 9000), last })
        {
            _sheet.View = new SheetView(rows, columns, 100, true, false, null) { FrozenFrom = from, ScrollStart = last, ActiveCell = last };
            foreach (var scroll in new[] { 0, 1e6, 1e300 })
            {
                var frame = Build(new GridViewport(600, 400, scroll, scroll), GridSelection.At(last));

                Assert.NotEmpty(frame.Regions);

                // A view that is not moved into the sheet first may stand behind its last cell and is empty then.
                Assert.InRange(frame.Regions.Sum(r => r.Cells.Count + r.ColumnLines.Count + r.RowLines.Count), scroll == 0 ? 1 : 0, 200);
            }
        }
    }

    [Theory]
    [InlineData(CellRef.MaxRows, CellRef.MaxColumns)]
    [InlineData(100, 0)]
    [InlineData(0, 100)]
    public void FrozenPanesWiderThanTheViewDoNotThrow(int rows, int columns)
    {
        _sheet.View = new SheetView(rows, columns, 100, true, false, null);
        Set("A1", LongText);

        var frame = Build(new GridViewport(300, 200, 5000, 5000));

        Assert.DoesNotContain(frame.Regions, r => r.Kind == RegionKind.Body);
        Assert.All(frame.Regions, r => Assert.True(r.Clip.Width > 0 && r.Clip.Height > 0));
        Assert.NotEmpty(frame.Regions);
    }

    [Fact]
    public void HiddenColumnsGiveNoBoxes()
    {
        Set("A1", LongText);
        Set("B1", "hidden");
        Set("C1", string.Empty);
        Set("A2", LongText);
        Set("B2", 7);
        Width(1, 9, hidden: true);
        _sheet.SetRow(2, new RowInfo(null, false, true, null, 0, false, []));
        Set("A3", 3);

        var frame = Build();

        var cells = Region(frame, RegionKind.Body).Cells;
        Assert.DoesNotContain(cells, c => c.Cell.Col == 1 || c.Cell.Row == 2);
        Assert.Equal(["A", "C", "D"], Region(frame, RegionKind.ColumnHeaders).Cells.Take(3).Select(c => c.Text));
        Assert.Equal(["1", "2", "4"], Region(frame, RegionKind.RowHeaders).Cells.Take(3).Select(c => c.Text));
        Assert.Equal([Left + Column, Left + (2 * Column)], Region(frame, RegionKind.Body).ColumnLines.Take(2));

        // A hidden cell does not stop a text, a visible one does.
        Assert.Equal(Left + Column, Box(frame, "A1").TextClip.Right);
        Assert.True(Box(frame, "A2").TextClip.Right > Left + (2 * Column));
    }

    [Fact]
    public void AllColumnsAndRowsHiddenDoNotThrow()
    {
        _sheet.Columns.Add(new ColumnInfo(0, CellRef.MaxColumns - 1, 9, true, true, 0, []));
        for (var row = 0; row < 60; row++)
        {
            _sheet.SetRow(row, new RowInfo(null, false, true, null, 0, false, []));
        }

        Set("A1", LongText);

        var frame = Build();

        Assert.Empty(Region(frame, RegionKind.Body).Cells);
        Assert.Equal(SKRect.Empty, frame.ActiveRect);
        Assert.Empty(frame.SelectionRects);
    }

    [Fact]
    public void RowsNotLoadedAreLoading()
    {
        Set("A1", 1);
        Set("A3", 3);
        Style("A3", Style(fill: "FFFF0000"));

        var frame = Build(new GridViewport(Left + Column, 400, 0, 0), loaded: 2);

        var cells = Region(frame, RegionKind.Body).Cells;
        Assert.False(Box(frame, "A1").IsLoading);
        var box = Box(frame, "A3");
        Assert.Equal((true, string.Empty, null, null), (box.IsLoading, box.Text, box.Shaped, box.Look.Fill));
        Assert.All(cells, c => Assert.Equal(c.Cell.Row >= 2, c.IsLoading));
        Assert.Equal(17, cells.Count(c => c.IsLoading));
    }

    [Fact]
    public void AMergeOfTheWholeSheetBuildsOneBox()
    {
        Set("A1", "all");
        _sheet.Merges.Add(Range("A1:XFD1048576"));
        var builder = Builder();
        _ = builder.Build(s_view, GridSelection.At(default));

        var watch = Stopwatch.StartNew();
        var frame = builder.Build(new GridViewport(1920, 1080, 500_000, 10_000_000), GridSelection.At(default));
        watch.Stop();

        Assert.Equal(default, Assert.Single(Region(frame, RegionKind.Body).Cells).Cell);
        Assert.InRange(watch.ElapsedMilliseconds, 0, 50);
    }

    [Fact]
    public void TheCostDoesNotGrowWithTheSheet()
    {
        var small = Allocated(100);
        var large = Allocated(100_000);

        Assert.InRange(large, small * 0.8, small * 1.2);

        static long Allocated(int rows)
        {
            var tests = new FrameBuilderTests();
            for (var row = 0; row < rows; row++)
            {
                for (var col = 0; col < 8; col++)
                {
                    tests._sheet.SetValue(new CellRef(row, col), col == 0 ? CellValue.Str("row") : CellValue.Num(row + col));
                }
            }

            var builder = tests.Builder();
            _ = builder.Build(s_view, GridSelection.At(default));
            var before = GC.GetAllocatedBytesForCurrentThread();
            _ = builder.Build(s_view, GridSelection.At(default));
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASheetOfHairThinCellsIsBounded(bool withValues)
    {
        // One pixel each: two million cells in view, all filled or all with a number.
        _sheet.Columns.Add(new ColumnInfo(0, CellRef.MaxColumns - 1, 0.15, true, false, withValues ? 0 : Style(fill: "FF00FF00"), []));
        for (var row = 0; row < 1200; row++)
        {
            _sheet.SetRow(row, new RowInfo(0.75, true, false, null, 0, false, []));
            for (var col = 0; withValues && col < 2000; col++)
            {
                _sheet.SetValue(new CellRef(row, col), CellValue.Num((row * 10_000) + col));
            }
        }

        _sheet.SetValue(new CellRef(1199, 1999), CellValue.Num(1));
        var shaper = new TextShaper(FontCatalog.CreateShipped(new NoFonts()));
        var builder = Builder(shaper: shaper);
        var before = GC.GetAllocatedBytesForCurrentThread();

        var cells = Region(builder.Build(new GridViewport(1920, 1080, 0, 0), GridSelection.At(default)), RegionKind.Body).Cells;

        // As many as there are cells of the default size at 10 %, and nothing of their values is worked out.
        Assert.InRange(cells.Count, 50_000, 1920 * 1080 / 12);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64 * 1024 * 1024);
        Assert.InRange(shaper.ShapeCount, 0, 10);
        Assert.All(cells, c => Assert.True(c.Shaped is null && c.HasTinyText == withValues || c.Cell == new CellRef(1199, 1999)));
    }

    [Theory]
    [InlineData(9.140625, 15, 0.1, 3840, 2160)]
    [InlineData(9, 12, 0.1, 1920, 1080)]
    [InlineData(9, 12.75, 0.1, 1920, 1080)]
    [InlineData(2.7, 15, 0.1, 1920, 1080)]
    [InlineData(2.7, 15, 0.15, 1920, 1080)]
    [InlineData(2, 12, 0.1, 1920, 1080)]
    [InlineData(2, 12, 0.1, 3840, 2160)]
    public void NoOrdinaryCellIsLeftOutAtTheSmallestZoom(double width, double points, double zoom, float viewWidth, float viewHeight)
    {
        _sheet.Columns.Add(new ColumnInfo(0, CellRef.MaxColumns - 1, width, true, false, Style(fill: "FF00FF00"), []));
        for (var row = 0; row < 1500; row++)
        {
            _sheet.SetRow(row, new RowInfo(points, true, false, null, 0, false, []));
        }

        _sheet.SetValue(new CellRef(1499, 3000), CellValue.Num(1));

        var body = Region(Build(new GridViewport(viewWidth, viewHeight, 0, 0), zoom: zoom), RegionKind.Body);

        AssertWithoutGap(body.Cells.Where(c => c.Cell.Row == 0).Select(c => (c.Bounds.Left, c.Bounds.Right)), body.Clip.Left, body.Clip.Right);
        AssertWithoutGap(body.Cells.Where(c => c.Cell.Col == 0).Select(c => (c.Bounds.Top, c.Bounds.Bottom)), body.Clip.Top, body.Clip.Bottom);
        Assert.Equal(body.Cells.Count(c => c.Cell.Row == 0) * body.Cells.Count(c => c.Cell.Col == 0), body.Cells.Count);

        static void AssertWithoutGap(IEnumerable<(float From, float To)> cells, float from, float to)
        {
            var at = from;
            foreach (var cell in cells)
            {
                Assert.Equal(at, cell.From, 0.01f);
                at = cell.To;
            }

            Assert.True(at >= to);
        }
    }

    [Fact]
    public void AnOrdinaryColumnBetweenThinOnesIsShown()
    {
        // Every hundredth column is wide, the others have one pixel.
        for (var col = 0; col < 2000; col++)
        {
            Width(col, col % 100 == 50 ? 9 : 0.15);
        }

        for (var row = 0; row < 1200; row++)
        {
            _sheet.SetRow(row, new RowInfo(0.75, true, false, null, 0, false, []));
        }

        _sheet.SetValue(new CellRef(1199, 1999), CellValue.Num(1));

        var headers = Region(Build(new GridViewport(1920, 1080, 0, 0)), RegionKind.ColumnHeaders).Cells;

        Assert.InRange(headers.Count, 20, 1000);
        Assert.Equal([50, 150, 250, 350, 450], headers.Where(c => c.Bounds.Width > 10).Select(c => c.Cell.Col).Take(5));
    }

    [Fact]
    public void AMergeWithLinesOfItsOwnIsWorkedOutOnce()
    {
        var bottom = Style(border: "<border><bottom style=\"thick\"/></border>");
        for (var row = 0; row < 20; row += 2)
        {
            _sheet.Merges.Add(new CellRange(new CellRef(row, 0), new CellRef(row + 1, 1)));
            _sheet.SetValue(new CellRef(row, 0), CellValue.Num(row));
            _sheet.SetStyle(new CellRef(row + 1, 0), bottom);
        }

        var builder = Builder();

        var first = Box(builder.Build(s_view, GridSelection.At(default)), "A1");
        var second = Box(builder.Build(s_view, GridSelection.At(default)), "A1");

        Assert.Equal(BorderStyle.Thick, first.Look.Borders.Bottom.Style);
        Assert.Same(first.Look, second.Look);
        Assert.Same(first.Shaped, second.Shaped);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.25)]
    public void ASecondFrameShapesNothingNew(double zoom)
    {
        var accounting = Style(code: "_-* #,##0.00_-");
        for (var row = 0; row < 230; row++)
        {
            for (var col = 0; col < 125; col++)
            {
                var at = new CellRef(row, col);
                _sheet.SetValue(at, CellValue.Num((row * 1000) + col));
                _sheet.SetStyle(at, accounting);
            }
        }

        var shaper = new TextShaper(FontCatalog.CreateShipped(new NoFonts()));
        var builder = Builder(zoom, shaper: shaper);

        // The last row and column are cut, so the small scroll brings no new cell into view.
        var view = new GridViewport(1920, 1077, 0, 0);
        var first = Region(builder.Build(view, GridSelection.At(default)), RegionKind.Body).Cells;
        var shaped = shaper.ShapeCount;

        var second = Region(builder.Build(view with { ScrollX = 0.3, ScrollY = 0.3 }, GridSelection.At(default)), RegionKind.Body).Cells;

        Assert.True(first.Count > 6000 && shaped > first.Count);
        Assert.Equal(shaped, shaper.ShapeCount);
        Assert.Same(first[0].Shaped, second[0].Shaped);
    }

    [Fact]
    public void ManyWrappedTextsAreBrokenOnce()
    {
        var wrap = Style("wrapText=\"1\"");
        for (var row = 0; row < 110; row++)
        {
            for (var col = 0; col < 60; col++)
            {
                _sheet.SetValue(new CellRef(row, col), CellValue.Str($"{row} and {col} and"));
                _sheet.SetStyle(new CellRef(row, col), wrap);
            }
        }

        var builder = Builder(0.5);
        var view = new GridViewport(1920, 1080, 0, 0);
        _ = builder.Build(view, GridSelection.At(default));
        var steady = Allocated();

        // Lines, boxes and lists of 6,000 cells; breaking them again takes several times as much.
        Assert.InRange(steady, 0, 12 * 1024 * 1024);

        long Allocated()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            _ = builder.Build(view, GridSelection.At(default));
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Fact]
    public void ANarrowCellShowsItsTextOnlyWhereItCanRunOut()
    {
        Width(0, 0.15);
        Set("A1", LongText);
        Set("A2", LongText);
        Set("B2", 1);
        Set("A3", 12);
        _sheet.SetRow(3, new RowInfo(0.75, true, false, null, 0, false, []));
        Set("B4", 5);

        var frame = Build();

        Assert.True(Box(frame, "A1").TextClip.Right > Box(frame, "A1").Bounds.Right + Column);
        Assert.NotNull(Box(frame, "A1").Shaped);
        Assert.All(["A2", "A3", "B4"], at => Assert.Equal((null, string.Empty, true), (Box(frame, at).Shaped, Box(frame, at).Text, Box(frame, at).HasTinyText)));
    }

    [Fact]
    public void AMergeOverTheFrozenEdgeIsOneBoxInEachPane()
    {
        _sheet.View = new SheetView(1, 1, 100, true, false, null);
        Set("A1", "m");
        _sheet.Merges.Add(Range("A1:F8"));

        var frame = Build(new GridViewport(400, 300, 2 * Column, 3 * Row));

        // The frozen part stands still; in the others the merge moves with the scroll.
        Assert.Equal(At(0, 0, 6, 8), Assert.Single(Region(frame, RegionKind.Corner).Cells).Bounds);
        Assert.Equal(At(-2, 0, 6, 8), Assert.Single(Region(frame, RegionKind.FrozenRows).Cells).Bounds);
        Assert.Equal(At(0, -3, 6, 8), Assert.Single(Region(frame, RegionKind.FrozenColumns).Cells).Bounds);
        Assert.Equal(At(-2, -3, 6, 8), Assert.Single(Region(frame, RegionKind.Body).Cells).Bounds);
        Assert.Equal(At(0, 0, 4, 5), frame.ActiveRect);
    }

    [Fact]
    public void TheBottomLineOfAMergeWaitsForItsRow()
    {
        _sheet.Merges.Add(Range("A1:A4"));
        Style("A4", Style(border: "<border><bottom style=\"thick\"/></border>"));

        Assert.Equal(BorderStyle.None, Box(Build(loaded: 2), "A1").Look.Borders.Bottom.Style);
        Assert.Equal(BorderStyle.Thick, Box(Build(), "A1").Look.Borders.Bottom.Style);
    }

    [Fact]
    public void AStyleIsTheCellsElseTheRowsElseTheColumns()
    {
        var (cell, row, column) = (Style(fill: "FF000001"), Style(fill: "FF000002"), Style(fill: "FF000003"));
        Width(0, 9, style: column);
        _sheet.SetRow(1, new RowInfo(null, false, false, row, 0, false, []));
        Style("A3", cell);
        Style("A2", cell);

        var frame = Build();

        Assert.Equal(
            (0xFF000003u, 0xFF000001u, 0xFF000002u, 0xFF000001u),
            (Box(frame, "A1").Look.Fill!.Value, Box(frame, "A2").Look.Fill!.Value, Box(frame, "B2").Look.Fill!.Value, Box(frame, "A3").Look.Fill!.Value));

        // Nothing to show, no box.
        Assert.DoesNotContain(Region(frame, RegionKind.Body).Cells, c => c.Cell == Cell("B1"));
    }

    [Fact]
    public void AWrappedTextBreaksAtSpacesInsideItsCell()
    {
        _sheet.SetRow(0, new RowInfo(75, true, false, null, 0, false, []));
        Set("A1", "one two three\nfour");
        Style("A1", Style("wrapText=\"1\" vertical=\"top\""));

        var box = Box(Build(), "A1");

        Assert.Equal(box.Bounds, box.TextClip);
        Assert.Equal("one two three\nfour", box.Text);

        // "one two", "three", "four"
        Assert.Equal(2, box.MoreLines.Count);
        var lines = box.MoreLines.Prepend(new TextLine(box.Shaped!, box.TextOrigin)).ToArray();
        Assert.All(lines, line => Assert.InRange(line.Origin.X + line.Shaped.Width, box.Bounds.Left, box.Bounds.Right));

        // 20 pixels in Excel.
        Assert.Equal(20, lines[1].Origin.Y - lines[0].Origin.Y, 0.2f);
        Assert.InRange(lines[2].Origin.Y, lines[1].Origin.Y + 10, box.Bounds.Bottom);
    }

    [Theory]
    [InlineData("top", 30, 2)]
    [InlineData("center", 30, 2)]
    [InlineData("bottom", 30, 2)]
    [InlineData("top", 15, 1)]
    [InlineData("bottom", 15, 1)]
    [InlineData("bottom", 50.25, 4)]
    public void ACellTakesTheLinesThatBeginInsideItAndAlignsThose(string vertical, double height, int expected)
    {
        _sheet.SetRow(0, new RowInfo(height, true, false, null, 0, false, []));
        Set("A1", "a\nb\nc\nd\ne\nf");
        Style("A1", Style($"wrapText=\"1\" vertical=\"{vertical}\""));

        var box = Box(Build(), "A1");

        var lines = box.MoreLines.Prepend(new TextLine(box.Shaped!, box.TextOrigin)).ToArray();
        Assert.Equal(expected, lines.Length);
        var (top, bottom) = (lines[0].Origin.Y - lines[0].Shaped.Ascent, lines[^1].Origin.Y + lines[^1].Shaped.Descent);
        switch (vertical)
        {
            case "top":
                Assert.Equal(box.Bounds.Top, top, 0.01f);
                break;
            case "center":
                Assert.Equal(box.Bounds.MidY, (top + bottom) / 2, 0.01f);
                break;
            default:
                Assert.Equal(box.Bounds.Bottom - 1, bottom, 0.01f);
                break;
        }
    }

    // Read from pictures of Excel. The fonts are not needed: their shipped replacement is drawn, and the lines stand as Excel puts them.
    [Theory]
    [InlineData("Calibri", 8, 30, 2)]
    [InlineData("Calibri", 8, 31, 3)]
    [InlineData("Calibri", 11, 40, 2)]
    [InlineData("Calibri", 11, 41, 3)]
    [InlineData("Arial", 10, 34, 2)]
    [InlineData("Arial", 10, 35, 3)]
    [InlineData("Arial", 11, 19, 1)]
    [InlineData("Arial", 11, 38, 2)]
    [InlineData("Arial", 11, 39, 3)]
    [InlineData("Segoe UI", 11, 44, 2)]
    [InlineData("Segoe UI", 11, 45, 3)]
    [InlineData("Times New Roman", 11, 40, 2)]
    [InlineData("Times New Roman", 11, 41, 3)]
    public void ACutWrappedTextHasAsManyLinesAsInExcel(string family, double size, double pixels, int expected)
    {
        _sheet.SetRow(0, new RowInfo(pixels * 0.75, true, false, null, 0, false, []));
        Set("A1", "a\nb\nc\nd\ne\nf");
        Style("A1", Style("wrapText=\"1\"", font: $"<font><sz val=\"{size.ToString(CultureInfo.InvariantCulture)}\"/><name val=\"{family}\"/></font>"));

        foreach (var zoom in (double[])[1, 0.7, 1.1, 1.5, 3])
        {
            var box = Box(Build(zoom: zoom), "A1");

            Assert.Equal((zoom, expected), (zoom, box.MoreLines.Count + 1));
        }
    }

    [Theory]
    [InlineData("Calibri", 15, 17, 20, 21, 25)]
    [InlineData("carlito", 15, 17, 20, 21, 25)]
    [InlineData("Cambria", 14, 17, 19, 21, 24)]
    [InlineData("Arial", 15, 17, 19, 20, 24)]
    [InlineData("Segoe UI", 14, 19, 22, 23, 27)]
    [InlineData("Times New Roman", 15, 17, 20, 21, 25)]
    [InlineData("Verdana", 14, 17, 19, 20, 24)]
    [InlineData("Tahoma", 14, 17, 19, 20, 24)]
    [InlineData("Georgia", 15, 17, 19, 20, 24)]
    [InlineData("Courier New", 15, 18, 20, 21, 25)]
    public void WrappedLinesStandAsFarApartAsInExcel(string family, params int[] expected)
    {
        var sizes = new double[] { 8, 10, 11, 12, 14 };

        Assert.Equal(expected, sizes.Select(size => ExcelLinePitch.Of(new FontSpec(family, size, false, false, false, false, 0), 1, 1)));
    }

    // The ascent and descent of Arial and Segoe UI under another name: made from the outlines, right or a pixel off.
    [Theory]
    [InlineData(0.905f, 0.212f, 11, 19)]
    [InlineData(0.905f, 0.212f, 10, 17)]
    [InlineData(1.079f, 0.251f, 11, 22)]
    [InlineData(1.079f, 0.251f, 10, 19)]
    [InlineData(0.75f, 0.25f, 11, 20)]
    [InlineData(float.NaN, float.PositiveInfinity, 11, 16)]
    public void TheLinesOfAnUnknownFontGoByItsMetrics(float ascent, float descent, double size, int expected) =>
        Assert.Equal(expected, ExcelLinePitch.Of(new FontSpec("No such font", size, false, false, false, false, 0), ascent, descent));

    [Theory]
    [InlineData("@", true)]
    [InlineData("\"x\"@", true)]
    [InlineData("0;0;0;@", false)]
    [InlineData("General", false)]
    public void ANumberWithATextFormatStandsAtTheLeft(string code, bool isLeft)
    {
        Set("A1", 7);
        Style("A1", Style(code: code));

        var box = Box(Build(), "A1");

        Assert.Equal(isLeft, box.TextOrigin.X < box.Bounds.MidX);
    }

    [Fact]
    public void AWordWiderThanItsCellBreaksInside()
    {
        _sheet.SetRow(0, new RowInfo(400, true, false, null, 0, false, []));
        Set("A1", new string('m', 32_767));
        Set("B1", new string('\u200B', 32_767));
        Set("C1", string.Concat(Enumerable.Repeat("\U0001F600", 16_000)));
        foreach (var at in new[] { "A1", "B1", "C1" })
        {
            Style(at, Style("wrapText=\"1\""));
        }

        var box = Box(Build(), "A1");

        Assert.InRange(box.MoreLines.Count, 20, 60);
        Assert.All(box.MoreLines, line => Assert.InRange(line.Origin.X + line.Shaped.Width, box.Bounds.Left, box.Bounds.Right));

        // The lines fill the cell.
        Assert.InRange(box.TextOrigin.Y, box.Bounds.Top - 20, box.Bounds.Top + 20);
        Assert.InRange(box.MoreLines[^1].Origin.Y, box.Bounds.Bottom - 20, box.Bounds.Bottom);
    }

    [Fact]
    public void WithoutWrapALineBreakShowsNothing()
    {
        Set("A1", "a\nb");
        Set("A2", "ab");

        var frame = Build();

        Assert.Empty(Box(frame, "A1").MoreLines);
        Assert.Equal(Box(frame, "A2").Shaped!.Width, Box(frame, "A1").Shaped!.Width, 0.5f);
    }

    [Fact]
    public void AShrunkTextFitsItsCell()
    {
        Set("A1", LongText);
        Set("A2", 1234567.125);
        Style("A1", Style("shrinkToFit=\"1\""));
        Style("A2", Style("shrinkToFit=\"1\"", code: "0.0000000"));

        var frame = Build();

        Assert.Equal((LongText, "1234567.1250000"), (Box(frame, "A1").Text, Box(frame, "A2").Text));
        AssertInside(Box(frame, "A1"));
        AssertInside(Box(frame, "A2"));
        Assert.Equal(At(0, 0), Box(frame, "A1").TextClip);
    }

    [Fact]
    public void ATextCentredAcrossStandsOverTheEmptyCells()
    {
        var across = Style("horizontal=\"centerContinuous\"");
        Set("A1", "ab");
        foreach (var at in new[] { "A1", "B1", "C1" })
        {
            Style(at, across);
        }

        var box = Box(Build(), "A1");

        Assert.Equal(At(0, 0), box.Bounds);
        Assert.Equal(At(0, 0, columns: 3), box.TextClip);
        Assert.Equal(At(0, 0, columns: 3).MidX, box.TextOrigin.X + (box.Shaped!.Width / 2), 0.01f);
    }

    [Fact]
    public void AnIndentMovesTheText()
    {
        Set("A1", "ab");
        Style("A1", Style("horizontal=\"left\" indent=\"2\""));

        Assert.Equal(Left + 2 + 18, Box(Build(), "A1").TextOrigin.X, 0.01f);
    }

    [Fact]
    public void LinesAreTheEdgesOfTheCells()
    {
        var shown = Region(Build(), RegionKind.Body);
        _sheet.View = new SheetView(0, 0, 100, false, false, null);
        var hidden = Build();

        Assert.Equal([Left + Column, Left + (2 * Column)], shown.ColumnLines.Take(2));
        Assert.Equal([Top + Row, Top + (2 * Row)], shown.RowLines.Take(2));
        Assert.Empty(Region(hidden, RegionKind.Body).ColumnLines);
        Assert.Empty(Region(hidden, RegionKind.Body).RowLines);
        Assert.NotEmpty(Region(hidden, RegionKind.ColumnHeaders).ColumnLines);
        Assert.NotEmpty(Region(hidden, RegionKind.RowHeaders).RowLines);
    }

    [Fact]
    public void TheSelectionIsWhatIsInView()
    {
        _sheet.Merges.Add(Range("E5:F6"));
        var selection = new GridSelection(Cell("C3"), Cell("B2"), [Range("E5"), Range("Z40"), Range("A8:XFD8")]);

        var frame = Build(selection: selection);

        Assert.Equal(3, frame.SelectionRects.Count);
        Assert.Equal(At(1, 1, 2, 2), frame.SelectionRects[^1]);
        Assert.Equal(At(4, 4, 2, 2), frame.SelectionRects[0]);
        Assert.Equal((Left, 604f), (frame.SelectionRects[1].Left, frame.SelectionRects[1].Right));
        Assert.Equal(At(2, 2), frame.ActiveRect);

        var scrolled = Build(new GridViewport(600, 400, Column / 2, 3 * Row), GridSelection.At(Cell("A1")));
        Assert.Equal(SKRect.Empty, scrolled.ActiveRect);
        Assert.Empty(scrolled.SelectionRects);
    }

    [Fact]
    public void ASelectionOverFrozenColumnsIsOneRectangle()
    {
        _sheet.View = new SheetView(0, 1, 100, true, false, null);
        var view = new GridViewport(600, 400, 2 * Column, 0);

        var over = Build(view, new GridSelection(Cell("E1"), Cell("A1"), []));
        var gone = Build(view, GridSelection.At(Cell("B1")));

        // A, then D and E behind the two columns that are scrolled out.
        Assert.Equal(At(0, 0, columns: 3), Assert.Single(over.SelectionRects));
        Assert.Empty(gone.SelectionRects);
    }

    [Fact]
    public void TheSpansNameASelectionOutsideTheView()
    {
        Set("A200000", 1);
        var selection = new GridSelection(Cell("B200000"), Cell("A1"), []);

        var frame = Build(new GridViewport(600, 400, 0, 100_000 * Row), selection);

        Assert.Equal([new LineSpan(0, 199_999, false)], frame.SelectedRows);
        Assert.Equal([new LineSpan(0, 1, false)], frame.SelectedColumns);
    }

    [Fact]
    public void OverlappingRangesGiveOneSpan()
    {
        var selection = new GridSelection(Cell("C4"), Cell("B2"), [Range("A3:B6"), Range("D7")]);

        var frame = Build(selection: selection);

        Assert.Equal([new LineSpan(1, 6, false)], frame.SelectedRows);
        Assert.Equal([new LineSpan(0, 3, false)], frame.SelectedColumns);
    }

    [Fact]
    public void WholeLinesHaveSpansOfTheirOwn()
    {
        var selection = new GridSelection(Cell("XFD3"), Cell("A2"), [Range("B1:B9"), Range("E1:E1048576")]);

        var frame = Build(selection: selection);

        Assert.Equal([new LineSpan(0, 0, false), new LineSpan(1, 2, true), new LineSpan(3, CellRef.MaxRows - 1, false)], frame.SelectedRows);
        Assert.Equal(
            [new LineSpan(0, 3, false), new LineSpan(4, 4, true), new LineSpan(5, CellRef.MaxColumns - 1, false)],
            frame.SelectedColumns);
    }

    [Fact]
    public void ACellOfAMergeSelectsTheLinesOfAllOfIt()
    {
        _sheet.Merges.Add(Range("B2:C3"));

        var frame = Build(selection: GridSelection.At(Cell("B2")));

        Assert.Equal([new LineSpan(1, 2, false)], frame.SelectedRows);
        Assert.Equal([new LineSpan(1, 2, false)], frame.SelectedColumns);
    }

    // A press on a header takes that line alone, also when a merge reaches out of it.
    [Fact]
    public void AHeaderBesideAMergeMarksItsOwnLine()
    {
        _sheet.Merges.Add(Range("B2:D2"));
        _sheet.Merges.Add(Range("F5:F7"));
        var sheet = GridSheet.Capture(_workbook, _sheet, int.MaxValue);

        var column = Build(selection: Pressed(GridHitKind.ColumnHeader, "D1"));
        var row = Build(selection: Pressed(GridHitKind.RowHeader, "A6"));

        Assert.Equal([new LineSpan(3, 3, true)], column.SelectedColumns);
        Assert.Equal([new LineSpan(5, 5, true)], row.SelectedRows);
        Assert.Equal((At(3, 0).Left, At(3, 0).Right), (Assert.Single(column.SelectionRects).Left, column.SelectionRects[0].Right));
        Assert.Equal((At(0, 5).Top, At(0, 5).Bottom), (Assert.Single(row.SelectionRects).Top, row.SelectionRects[0].Bottom));

        GridSelection Pressed(GridHitKind kind, string cell) => GridPointer.Press(sheet, GridSelection.At(default), new GridHit(kind, Cell(cell)), shift: false, control: false);
    }

    [Fact]
    public void ATextTooSmallToReadIsNotShaped()
    {
        Set("A1", 1234567);
        Style("B1", Style(fill: "FFFF0000"));
        _sheet.SetRow(0, new RowInfo(400, true, false, null, 0, false, []));

        var frame = Build(zoom: 0.1);

        var box = Box(frame, "A1");
        Assert.Equal((null, string.Empty, true), (box.Shaped, box.Text, box.HasTinyText));
        Assert.False(Box(frame, "B1").HasTinyText);
        Assert.False(Box(Build(), "A1").HasTinyText);
    }

    // At a small zoom a view shows more cells than the pool keeps strings for, so each frame would make them again.
    [Fact]
    public void TextsTooSmallToReadAreNotMade()
    {
        const int Rows = 100;
        const int Length = 10_000;
        for (var row = 0; row < Rows; row++)
        {
            _sheet.SetValue(new CellRef(row, 0), CellValue.Str($"{row}" + new string('x', Length)));
        }

        long Allocated(double zoom)
        {
            var builder = Builder(zoom);
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(Rows, Region(builder.Build(new GridViewport(400, 2_100, 0, 0), GridSelection.At(default)), RegionKind.Body).Cells.Count);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Assert.InRange(Allocated(0.1), 0, Rows * Length);
        Assert.InRange(Allocated(1), 2 * Rows * Length, int.MaxValue);
    }

    // Every row of every frame looks for the next text on both sides of the view. These are aligned away from it, so what they say is never asked.
    [Fact]
    public void TheSearchForATextOutsideTheViewMakesNoString()
    {
        const int Rows = 15;
        const int Length = 100_000;
        var style = Style("horizontal=\"right\"");
        for (var row = 0; row < Rows; row++)
        {
            _sheet.SetValue(new CellRef(row, 0), CellValue.Str($"{row}" + new string('x', Length)));
            _sheet.SetStyle(new CellRef(row, 0), style);
            _sheet.SetValue(new CellRef(row, 20), CellValue.Str($"{row}" + new string('y', Length)));
        }

        var builder = Builder();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var frame = builder.Build(new GridViewport(400, 300, 4 * Column, 0), GridSelection.At(default));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Empty(Region(frame, RegionKind.Body).Cells);
        Assert.InRange(allocated, 0, Rows * Length);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(float.NaN, float.PositiveInfinity, double.NaN)]
    [InlineData(-5, 1e30f, -1e300)]
    [InlineData(10, 10, 1e300)]
    [InlineData(600, 400, double.PositiveInfinity)]
    public void AHostileViewDoesNotThrow(float width, float height, double scroll)
    {
        Set("A1", LongText);
        var selection = new GridSelection(new CellRef(-1, int.MaxValue), new CellRef(int.MaxValue, -9), [new CellRange(new CellRef(5, 5), new CellRef(1, 1))]);

        var frame = Build(new GridViewport(width, height, scroll, scroll), selection);

        Assert.All(frame.Regions, r => Assert.True(r.Clip.Width > 0 && r.Clip.Height > 0));
    }

    [Fact]
    public void OverlappingMergesDoNotThrow()
    {
        Set("A1", "one");
        Set("B1", "two");
        foreach (var merge in new[] { "A1:C2", "B1:E1", "C2:C9", "A1:C2" })
        {
            _sheet.Merges.Add(Range(merge));
        }

        var cells = Region(Build(), RegionKind.Body).Cells;

        Assert.Equal(cells.Count, cells.Select(c => c.Merge).Distinct().Count());
        Assert.Contains(cells, c => c.Merge == Range("A1:C2"));
    }

    [Fact]
    public void NoTwoBoxesOverlapWhereTheMergesOfTheFileDo()
    {
        _sheet.View = new SheetView(2, 1, 100, true, false, null);
        var fill = Style(fill: "FF00FF00");
        var random = new Random(4242);
        for (var i = 0; i < 300; i++)
        {
            var first = new CellRef(random.Next(25), random.Next(12));
            _sheet.Merges.Add(new CellRange(first, new CellRef(first.Row + random.Next(5), first.Col + random.Next(4))));
            _sheet.SetValue(first, CellValue.Num(i));
            _sheet.SetStyle(first, fill);
        }

        var regions = Build(new GridViewport(800, 500, 30, 30)).Regions.Where(r => r.Kind is RegionKind.Body or RegionKind.FrozenRows or RegionKind.FrozenColumns or RegionKind.Corner);

        Assert.All(regions, region =>
        {
            Assert.NotEmpty(region.Cells);
            for (var i = 0; i < region.Cells.Count; i++)
            {
                Assert.DoesNotContain(region.Cells.Skip(i + 1), c => c.Bounds.IntersectsWith(region.Cells[i].Bounds));
            }
        });
    }

    [Fact]
    public void AMergeForEveryVisibleCellDoesNotFreezeAFrame()
    {
        // Each of them begins in the first column and ends in the last row, so without a limit each fills and wraps over the whole view.
        const int rows = 250;
        const int columns = 400;
        var look = Style("wrapText=\"1\"", fill: "FFFFFF00");
        _sheet.Columns.Add(new ColumnInfo(0, columns - 1, 0.4, true, false, 0, []));
        for (var row = 0; row < rows; row++)
        {
            _sheet.SetRow(row, new RowInfo(3, true, false, null, 0, false, []));
            _sheet.SetValue(new CellRef(row, 0), CellValue.Str(string.Concat(Enumerable.Repeat($"{row} words to wrap ", 400))));
            _sheet.SetStyle(new CellRef(row, 0), look);
            for (var col = 0; col < columns; col++)
            {
                _sheet.Merges.Add(new CellRange(new CellRef(row, 0), new CellRef(rows - 1, col)));
            }
        }

        using var bitmap = new SKBitmap(2400, 1350);
        using var canvas = new SKCanvas(bitmap);

        var watch = Stopwatch.StartNew();
        var frame = Build(new GridViewport(1920, 1080, 0, 0));
        new GridPainter(GridPalette.Light).Paint(canvas, frame, 1.25f);
        watch.Stop();

        Assert.Equal(Range("A1:A250"), Assert.Single(Region(frame, RegionKind.Body).Cells, c => c.Merge.First != c.Merge.Last).Merge);
        Assert.True(watch.ElapsedMilliseconds < 3000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void AHeaderBoxNamesItsColumnOrRow()
    {
        var frame = Build(new GridViewport(600, 400, 0, 0));

        var column = Region(frame, RegionKind.ColumnHeaders).Cells[1];
        var row = Region(frame, RegionKind.RowHeaders).Cells[2];

        Assert.Equal((new CellRef(0, 1), "B", SKRect.Create(Left + Column, 0, Column, Top)), (column.Cell, column.Text, column.Bounds));
        Assert.Equal((new CellRef(2, 0), "3", SKRect.Create(0, Top + (2 * Row), Left, Row)), (row.Cell, row.Text, row.Bounds));
        Assert.Equal(column.Bounds.MidX, column.TextOrigin.X + (column.Shaped!.Width / 2), 0.01f);
        Assert.Equal(new SKRect(0, 0, Left, Top), Region(frame, RegionKind.HeaderCorner).Clip);
    }

    [Fact]
    public void ColourRulesChangeTheVisibleCells()
    {
        var red = _workbook.Styles.AddDifferential("<dxf><font><b/></font><fill><patternFill><bgColor rgb=\"FFFF0000\"/></patternFill></fill></dxf>");
        Set("A1", 5);
        Set("B1", 6);
        Set("A2", 5);
        _sheet.Merges.Add(Range("A2:B3"));
        _sheet.SetFormula(Cell("D1"), "1+1");
        _sheet.ConditionalFormats.Add(new ConditionalFormat([Range("A1:B9")], [new ConditionalRule("cellIs", 1, red, false, "equal", ["5"], [], null)]));
        _sheet.ConditionalFormats.Add(new ConditionalFormat([Range("C1:D1")], [new ConditionalRule("containsBlanks", 2, red, false, null, ["LEN(TRIM(C1))=0"], [], null)]));
        var builder = Builder();

        var frame = builder.Build(s_view, GridSelection.At(default));

        Assert.Equal((0xFFFF0000, true), (Box(frame, "A1").Look.Fill, Box(frame, "A1").Look.Font.Bold));
        Assert.Null(Box(frame, "B1").Look.Fill);
        Assert.Equal(0xFFFF0000, Box(frame, "A2").Look.Fill);

        // An empty cell gets a box for its colour; one whose value is not known is not asked about.
        Assert.Equal(0xFFFF0000, Box(frame, "C1").Look.Fill);
        Assert.DoesNotContain(Region(frame, RegionKind.Body).Cells, c => c.Cell == Cell("D1"));
        Assert.Same(Box(frame, "A1").Look, Box(builder.Build(s_view, GridSelection.At(default)), "A1").Look);
    }
}
