using System.Globalization;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using SkiaSharp;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class GridPainterTests
{
    // Without a width of its own a column is 64 wide and a row 20 high; the row header of a short sheet is 31 wide, the column header 20 high.
    private const int Left = 31;
    private const int Top = 20;
    private const int Column = 64;
    private const int Row = 20;

    private const string ThreeArrows = "<iconSet iconSet=\"3Arrows\"><cfvo type=\"num\" val=\"0\"/><cfvo type=\"num\" val=\"10\"/><cfvo type=\"num\" val=\"20\"/></iconSet>";

    private static readonly SKColor s_red = new(0xFFFF0000);
    private static readonly SKColor s_blue = new(0xFF0000FF);
    private static readonly GridPalette s_palette = GridPalette.Light;
    private static readonly GridViewport s_view = new(400, 200, 0, 0);

    // Far from the cells that a test looks at.
    private static readonly GridSelection s_away = GridSelection.At(new CellRef(8, 5));

    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;

    public GridPainterTests()
    {
        _sheet = _workbook.AddSheet("S");
        var styles = _workbook.Styles;
        styles.AddFont("<font><sz val=\"11\"/><name val=\"Calibri\"/></font>");
        styles.AddFill("<fill/>");
        styles.AddBorder("<border/>");
        styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
    }

    private sealed class NoFonts : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => null;
    }

    private static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private void Set(string at, string text) => _sheet.SetValue(Cell(at), CellValue.Str(text));

    private void Set(string at, double number) => _sheet.SetValue(Cell(at), CellValue.Num(number));

    private void Style(string at, string? fill = null, string? border = null, string? font = null, string alignment = "")
    {
        var styles = _workbook.Styles;
        _sheet.SetStyle(Cell(at), styles.AddCellFormat(new CellFormat(
            0,
            font is null ? 0 : styles.AddFont($"<font><sz val=\"11\"/><name val=\"Calibri\"/>{font}</font>"),
            fill is null ? 0 : styles.AddFill($"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"{fill}\"/></patternFill></fill>"),
            border is null ? 0 : styles.AddBorder(border),
            0,
            $"<xf><alignment {alignment}/></xf>")));
    }

    private void Rule(string range, string type, string xml) =>
        _sheet.ConditionalFormats.Add(new ConditionalFormat([Range(range)], [new ConditionalRule(type, 1, null, false, null, [], [], xml)]));

    private GridFrame Build(GridSelection? selection = null, GridViewport? view = null, double zoom = 1, int loaded = int.MaxValue, Func<CellRef, BoxMark>? marks = null)
    {
        var sheet = GridSheet.Capture(_workbook, _sheet, loaded);
        var styles = new CellStyles(_workbook.Styles, null, CultureInfo.GetCultureInfo("en-US"));
        var rules = new ConditionalRules(sheet, styles, new DateOnly(2026, 12, 24));
        rules.Prepare(CancellationToken.None);
        return new FrameBuilder(sheet, styles, GridGeometry.Of(sheet, zoom, 7), new TextShaper(FontCatalog.CreateShipped(new NoFonts())), rules)
            .Build(view ?? s_view, selection ?? s_away, null, marks);
    }

    private static SKBitmap Paint(GridFrame frame, float scale = 1)
    {
        var bitmap = new SKBitmap((int)Math.Ceiling(frame.Width * scale), (int)Math.Ceiling(frame.Height * scale));
        using var canvas = new SKCanvas(bitmap);
        new GridPainter(s_palette).Paint(canvas, frame, scale);
        return bitmap;
    }

    private static int Count(SKBitmap bitmap, SKRectI area, Func<SKColor, bool> matches)
    {
        var count = 0;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                count += matches(bitmap.GetPixel(x, y)) ? 1 : 0;
            }
        }

        return count;
    }

    private static int Inked(SKBitmap bitmap, SKRectI area) => Count(bitmap, area, c => c != s_palette.Background);

    private static bool IsDark(SKColor color) => color.Red + color.Green + color.Blue < 300;

    /// <summary>The pixels of a cell at a scale of 1 without the lines around it.</summary>
    private static SKRectI Inside(int column, int row, int columns = 1) =>
        new(Left + (column * Column), Top + (row * Row), Left + ((column + columns) * Column) - 1, Top + ((row + 1) * Row) - 1);

    [Fact]
    public void AValueThatWaitsIsQuiet()
    {
        Set("A1", 8888);
        Set("B1", 8888);
        Set("C1", 8888);
        Style("C1", fill: "FF0000FF", font: "<color rgb=\"FFFFFFFF\"/>");

        using var plain = Paint(Build());
        using var bitmap = Paint(Build(marks: cell => cell.Col == 0 ? BoxMark.None : BoxMark.Waits));

        // The strokes of small letters are lighter than their colour, never darker.
        Assert.InRange(Count(bitmap, Inside(0, 0), IsDark), 5, int.MaxValue);
        Assert.Equal(0, Count(bitmap, Inside(1, 0), c => c.Red < s_palette.Waiting.Red - 1));
        Assert.InRange(Count(bitmap, Inside(1, 0), c => c != s_palette.Background), 20, int.MaxValue);

        // On a colour of the cell the text keeps its own colour and lets some of the other through.
        Assert.InRange(Count(plain, Inside(2, 0), c => c.Red > 230), 1, int.MaxValue);
        Assert.Equal(0, Count(bitmap, Inside(2, 0), c => c.Red > 170));
        Assert.InRange(Count(bitmap, Inside(2, 0), c => c.Red > 100), 5, int.MaxValue);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void AWrongValueHasACornerOnEveryColour(float scale)
    {
        Set("A1", 1);
        Style("C1", fill: "FF8A6A00");
        Style("D1", fill: "FF0000FF");

        using var bitmap = Paint(Build(marks: cell => cell.Row == 0 && cell.Col is 1 or 2 ? BoxMark.Wrong : BoxMark.None), scale);

        // An empty cell can have a mark too, and one of the colour of the mark has a light line beside it.
        Assert.Equal(0, Count(bitmap, Scaled(Inside(0, 0)), c => c == s_palette.Mark));
        Assert.InRange(Count(bitmap, Scaled(Inside(1, 0)), c => c == s_palette.Mark), (int)(12 * scale * scale), (int)(21 * scale * scale));
        Assert.InRange(Count(bitmap, Scaled(Inside(2, 0)), c => c.Red > 200), 2, 20);
        Assert.Equal(0, Count(bitmap, Scaled(Inside(3, 0)), c => c != s_blue));

        SKRectI Scaled(SKRectI cell) => new((int)Math.Ceiling(cell.Left * scale), (int)Math.Ceiling(cell.Top * scale), (int)(cell.Right * scale) - 1, (int)(cell.Bottom * scale) - 1);
    }

    [Fact]
    public void AFillColoursTheCellAndHidesItsGridLines()
    {
        Style("B2", fill: "FFFF0000");

        using var bitmap = Paint(Build());

        // The lines on all four sides, which are the last pixels of the cells before.
        var cell = Inside(1, 1);
        var whole = new SKRectI(cell.Left - 1, cell.Top - 1, cell.Right + 1, cell.Bottom + 1);
        Assert.Equal(whole.Width * whole.Height, Count(bitmap, whole, c => c == s_red));
        whole.Inflate(1, 1);
        Assert.Equal((whole.Width - 2) * (whole.Height - 2), Count(bitmap, whole, c => c == s_red));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(1.75f)]
    public void AGridLineIsOneDevicePixelAt125And150Percent(float scale)
    {
        using var bitmap = Paint(Build(), scale);

        var y = (int)((Top + (Row / 2)) * scale);
        var lines = Enumerable.Range(0, bitmap.Width).Where(x => bitmap.GetPixel(x, y) == s_palette.GridLine).ToList();
        int[] expected = [.. Enumerable.Range(1, 5).Select(c => (int)Math.Round((Left + (c * Column)) * scale, MidpointRounding.AwayFromZero) - 1)];
        Assert.Equal(expected, lines.Where(x => x >= Left * scale));

        // Nothing but the two colours: no line is spread over two pixels.
        var between = new SKRectI((int)((Left + 2) * scale), y, bitmap.Width, y + 1);
        Assert.Equal(between.Width - 5, Count(bitmap, between, c => c == s_palette.Background));
    }

    [Fact]
    public void NoGridLinesWhenTheSheetHidesThem()
    {
        _sheet.View = _sheet.View with { ShowGridLines = false };

        using var bitmap = Paint(Build());

        Assert.Equal(0, Inked(bitmap, new SKRectI(Left, Top, Left + (4 * Column), Top + (6 * Row))));
        Assert.Contains(Enumerable.Range(Left, 100), x => bitmap.GetPixel(x, 2) == s_palette.GridLine);
    }

    [Fact]
    public void TheLinesEndWithTheSheet()
    {
        using var bitmap = Paint(Build(view: new GridViewport(1500, 1200, 0, 0)));

        // An empty sheet has 50 rows and 20 columns to show.
        var (right, bottom) = (Left + (20 * Column), Top + (50 * Row));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(right - 1, bottom - 10));
        Assert.Equal(0, Inked(bitmap, new SKRectI(right, Top, 1500, 1200)));
        Assert.Equal(0, Inked(bitmap, new SKRectI(Left, bottom, 1500, 1200)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<i/>")]
    [InlineData("<u/><strike/>")]
    public void TextStaysInsideItsClip(string font)
    {
        Set("B1", "WWWWWWWWWWWWWWWWWWWWWWWW");
        Style("B1", font: font);
        Set("C1", "x");
        Style("C1", alignment: "horizontal=\"right\"");
        Set("B3", "WfWfWfWfWfWf WfWfWf");
        Style("B3", font: font, alignment: "wrapText=\"1\"");

        using var bitmap = Paint(Build());

        Assert.True(Count(bitmap, Inside(1, 0), IsDark) > 50);
        Assert.Equal(0, Inked(bitmap, new SKRectI(Left + (2 * Column), Top, Left + (2 * Column) + 40, Top + Row - 1)));
        Assert.True(Count(bitmap, Inside(1, 2), IsDark) > 50);
        Assert.Equal(0, Inked(bitmap, Inside(1, 3)));
        Assert.Equal(0, Inked(bitmap, Inside(2, 2)));
    }

    [Fact]
    public void TextHidesTheGridLinesItRunsOver()
    {
        Set("A2", "A text that runs over two cells");

        using var bitmap = Paint(Build());

        var y = Top + Row + 1;
        Assert.Equal(s_palette.Background, bitmap.GetPixel(Left + Column - 1, y));
        Assert.Equal(s_palette.Background, bitmap.GetPixel(Left + (2 * Column) - 1, y));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(Left + (3 * Column) - 1, y));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(Left + Column - 1, y - Row));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(Left + Column - 5, y + Row - 2));
    }

    [Fact]
    public void AMergeCoversTheLinesInside()
    {
        _sheet.Merges.Add(Range("B2:C3"));

        using var bitmap = Paint(Build());

        var inside = new SKRectI(Left + Column, Top + Row, Left + (3 * Column) - 1, Top + (3 * Row) - 1);
        Assert.Equal(0, Inked(bitmap, inside));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(inside.Right, inside.Top + 5));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(inside.Left + 5, inside.Bottom));
    }

    [Fact]
    public void BordersDrawTheirColour()
    {
        const string Line = "style=\"{0}\"><color rgb=\"{1}\"/>";
        string Side(string name, string style, string color) => $"<{name} {string.Format(CultureInfo.InvariantCulture, Line, style, color)}</{name}>";
        Style("B2", border: $"<border>{Side("left", "thin", "FFFF0000")}{Side("right", "thick", "FF0000FF")}<top/>{Side("bottom", "double", "FFFF0000")}</border>");

        using var bitmap = Paint(Build());

        var cell = Inside(1, 1);
        var middle = cell.Top + 8;
        Assert.Equal(s_red, bitmap.GetPixel(cell.Left - 1, middle));
        Assert.Equal(s_palette.Background, bitmap.GetPixel(cell.Left, middle));
        Assert.Equal(s_palette.Background, bitmap.GetPixel(cell.Left - 2, middle));

        // Three pixels around the grid line.
        Assert.Equal(3, Count(bitmap, new SKRectI(cell.Right - 5, middle, cell.Right + 6, middle + 1), c => c == s_blue));
        Assert.Equal(s_blue, bitmap.GetPixel(cell.Right, middle));

        // Two lines and what is behind the cell between them, not the grid line.
        Assert.Equal(s_red, bitmap.GetPixel(cell.Left + 20, cell.Bottom - 1));
        Assert.Equal(s_palette.Background, bitmap.GetPixel(cell.Left + 20, cell.Bottom));
        Assert.Equal(s_red, bitmap.GetPixel(cell.Left + 20, cell.Bottom + 1));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(cell.Left + 20, cell.Top - 1));
    }

    [Fact]
    public void EveryBorderStyleIsDrawn()
    {
        string[] styles =
        [
            "hair", "thin", "medium", "thick", "double", "dotted", "dashed", "dashDot", "dashDotDot", "mediumDashed", "mediumDashDot", "mediumDashDotDot",
            "slantDashDot",
        ];
        for (var i = 0; i < styles.Length; i++)
        {
            Style("B" + ((2 * i) + 2), border: $"<border><left style=\"{styles[i]}\"/><right/><top style=\"{styles[i]}\"/><bottom/></border>");
        }

        var black = new SKColor(0xFF000000);
        using var bitmap = Paint(Build(view: new GridViewport(400, 600, 0, 0), selection: GridSelection.At(Cell("F28"))));

        for (var i = 0; i < styles.Length; i++)
        {
            var cell = Inside(1, (2 * i) + 1);
            var across = Count(bitmap, new SKRectI(cell.Left + 3, cell.Top - 3, cell.Right - 3, cell.Top + 3), c => c == black);
            var down = Count(bitmap, new SKRectI(cell.Left - 3, cell.Top + 3, cell.Left + 3, cell.Bottom - 3), c => c == black);
            var isWhole = styles[i] is "thin" or "medium" or "thick" or "double";
            Assert.True(isWhole ? across % 57 == 0 && across > 0 : across > 15 && across % 57 != 0, styles[i]);
            Assert.True(down > 3, styles[i]);
        }
    }

    [Fact]
    public void ABorderAtTheHeadersIsSeen()
    {
        Style("A1", border: "<border><left style=\"thin\"><color rgb=\"FFFF0000\"/></left><right/><top style=\"thin\"><color rgb=\"FF0000FF\"/></top><bottom/></border>");

        using var bitmap = Paint(Build());

        Assert.Equal(s_red, bitmap.GetPixel(Left, Top + 10));
        Assert.Equal(s_blue, bitmap.GetPixel(Left + 10, Top));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void TheActiveCellHasItsFrame(float scale)
    {
        using var bitmap = Paint(Build(GridSelection.At(Cell("B2"))), scale);

        int Px(int value) => (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        var (left, top, right, bottom) = (Px(Left + Column), Px(Top + Row), Px(Left + (2 * Column)), Px(Top + (2 * Row)));
        var (x, y) = ((left + right) / 2, (top + bottom) / 2);
        foreach (var on in new[] { (left - 1, y), (right - 1, y), (x, top - 1), (x, bottom - 1) })
        {
            Assert.Equal(s_palette.Selection, bitmap.GetPixel(on.Item1, on.Item2));
        }

        // The cell itself is not tinted.
        Assert.Equal(s_palette.Background, bitmap.GetPixel(x, y));
        Assert.Equal(s_palette.Background, bitmap.GetPixel(right + 5, y));
    }

    [Fact]
    public void ARangeIsTintedWithoutItsActiveCell()
    {
        using var bitmap = Paint(Build(new GridSelection(Cell("B2"), Cell("D4"), [Range("F1")])));

        Assert.Equal(s_palette.Background, bitmap.GetPixel(Left + Column + 30, Top + Row + 10));
        foreach (var (column, row) in new[] { (2, 1), (3, 3), (5, 0) })
        {
            var color = bitmap.GetPixel(Left + (column * Column) + 30, Top + (row * Row) + 10);
            Assert.True(color.Green > color.Red && color.Red is > 200 and < 250);
        }
    }

    [Fact]
    public void ADataBarFillsItsShare()
    {
        Set("A1", 5);
        Set("A2", 0);
        Set("A3", 10);
        Rule("A1:A3", "dataBar", "<dataBar minLength=\"0\" maxLength=\"100\"><cfvo type=\"num\" val=\"0\"/><cfvo type=\"num\" val=\"10\"/><color rgb=\"FFFF0000\"/></dataBar>");

        using var bitmap = Paint(Build());

        int Length(int row) => Count(bitmap, new SKRectI(Left, Top + (row * Row) + 3, Left + Column, Top + (row * Row) + 4), c => c == s_red);
        Assert.InRange(Length(0), 29, 32);
        Assert.Equal(0, Length(1));
        Assert.InRange(Length(2), 59, 62);
        Assert.Equal(s_red, bitmap.GetPixel(Left + 5, Top + 3));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(Left + Column - 1, Top + (2 * Row) + 3));
    }

    [Fact]
    public void ANegativeBarGoesLeftOfTheAxis()
    {
        var look = Build().Regions.SelectMany(r => r.Cells).First().Look;
        var bounds = SKRect.Create(10, 10, 100, 20);
        var box = new CellBox(default, new CellRange(default, default), bounds, bounds, string.Empty, null, look, default, new CellDecoration(0.2, 0.5, 0xFFFF0000, null), false);
        using var bitmap = Paint(Single(box));

        Assert.Equal(s_palette.Background, bitmap.GetPixel(27, 20));
        Assert.Equal(s_red, bitmap.GetPixel(33, 20));
        Assert.Equal(s_red, bitmap.GetPixel(57, 20));
        Assert.Equal(s_palette.Background, bitmap.GetPixel(63, 20));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void TheHeaderShowsTheSelectedColumn(int frozen)
    {
        _sheet.View = _sheet.View with { FrozenColumns = frozen, FrozenRows = frozen };

        using var bitmap = Paint(Build(GridSelection.At(Cell("C4"))));

        SKColor ColumnHeader(int column) => bitmap.GetPixel(Left + (column * Column) + 3, 3);
        SKColor RowHeader(int row) => bitmap.GetPixel(2, Top + (row * Row) + 3);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(i == 2 ? s_palette.HeaderSelected : s_palette.HeaderBackground, ColumnHeader(i));
            Assert.Equal(i == 3 ? s_palette.HeaderSelected : s_palette.HeaderBackground, RowHeader(i));
            Assert.True(Count(bitmap, new SKRectI(Left + (i * Column) + 20, 0, Left + (i * Column) + 44, Top - 3), c => c.Red < 170) > 5);
        }
    }

    [Fact]
    public void HeadersOfASelectionScrolledOutOfViewStayMarked()
    {
        Set("A2000", 1);
        var selection = new GridSelection(Cell("B3"), Cell("B1"), [Range("D2")]);

        var frame = Build(selection, new GridViewport(400, 200, 0, 1000 * Row));
        using var bitmap = Paint(frame);

        // None of the rows in view is selected; of the columns B and D are.
        Assert.Empty(frame.SelectionRects);
        var headers = frame.Regions.Where(r => r.Kind is RegionKind.ColumnHeaders or RegionKind.RowHeaders).ToList();
        foreach (var region in headers)
        {
            var isColumns = region.Kind == RegionKind.ColumnHeaders;
            foreach (var box in region.Cells.Where(c => c.Bounds.Left < 350 && c.Bounds.Top < 180 && c.Bounds.Top >= (isColumns ? 0 : Top)))
            {
                var expected = isColumns && box.Cell.Col is 1 or 3 ? s_palette.HeaderSelected : s_palette.HeaderBackground;
                Assert.Equal(expected, bitmap.GetPixel((int)box.Bounds.Left + 2, (int)box.Bounds.Top + 3));
            }
        }

        Assert.Equal(2, headers.Count);
    }

    [Fact]
    public void FrozenPanesHaveADivider()
    {
        _sheet.View = _sheet.View with { FrozenColumns = 1, FrozenRows = 2 };

        using var bitmap = Paint(Build(view: new GridViewport(400, 200, 30, 10)));

        Assert.Equal(s_palette.FrozenLine, bitmap.GetPixel(Left + Column - 1, 150));
        Assert.Equal(s_palette.FrozenLine, bitmap.GetPixel(350, Top + (2 * Row) - 1));
    }

    [Fact]
    public void ARowThatIsNotReadYetIsMarked()
    {
        Set("A1", 1);
        Set("A4", 1);

        using var bitmap = Paint(Build(loaded: 1));

        Assert.Equal(s_palette.Background, bitmap.GetPixel(Left + Column + 10, Top + 5));
        Assert.Equal(s_palette.Loading, bitmap.GetPixel(Left + Column + 10, Top + Row + 5));
        Assert.Equal(s_palette.GridLine, bitmap.GetPixel(Left + Column - 1, Top + Row + 5));
    }

    [Fact]
    public void ACellTooSmallForItsTextIsNotShownAsEmpty()
    {
        Set("A1", "a text");
        Set("A2", 12);
        Set("B2", 12);

        using var bitmap = Paint(Build(zoom: 0.1));

        // The headers are 2 high and 3.1 wide, a cell 6.4 by 2.
        Assert.True(Count(bitmap, new SKRectI(4, 2, 9, 6), c => c != s_palette.Background && c != s_palette.GridLine) > 3);
        Assert.Equal(0, Count(bitmap, new SKRectI(4, 6, 9, 10), c => c != s_palette.Background && c != s_palette.GridLine));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("12.5")]
    [InlineData("12345678")]
    [InlineData("1234567.891")]
    [InlineData("0.123456789")]
    public void ANumberStandsBesideItsIcon(string number)
    {
        var value = double.Parse(number, CultureInfo.InvariantCulture);
        string[] cells = ["A1", "B1", "C1", "D1"];
        string[] alignments = ["", "horizontal=\"left\"", "horizontal=\"center\"", "horizontal=\"right\" indent=\"1\""];
        for (var i = 0; i < cells.Length; i++)
        {
            Set(cells[i], value);
            Style(cells[i], alignment: alignments[i]);
        }

        Rule("A1:D1", "iconSet", ThreeArrows);

        foreach (var zoom in new[] { 0.5, 1, 1.7 })
        {
            var body = Build(zoom: zoom, view: new GridViewport(700, 200, 0, 0)).Regions.Single(r => r.Kind == RegionKind.Body);
            foreach (var box in body.Cells.Where(c => c.Decoration is not null))
            {
                Assert.True(box.Bounds.Contains(box.IconBounds));
                Assert.InRange(box.IconBounds.Width, 5 * zoom, 18 * zoom);
                Assert.NotNull(box.Shaped);
                Assert.True(box.TextOrigin.X >= box.IconBounds.Right);
                Assert.True(box.TextOrigin.X + box.Shaped.Width <= box.Bounds.Right);
            }

            Assert.Equal(4, body.Cells.Count(c => c.Decoration is not null));
        }
    }

    [Fact]
    public void AnIconWithoutItsValueStandsWhereTheAlignmentSays()
    {
        string[] cells = ["A1", "B1", "C1"];
        string[] alignments = ["", "horizontal=\"center\"", "horizontal=\"right\""];
        for (var i = 0; i < cells.Length; i++)
        {
            Set(cells[i], 15);
            Style(cells[i], alignment: alignments[i]);
        }

        Rule("A1:C1", "iconSet", ThreeArrows.Replace("<iconSet ", "<iconSet showValue=\"0\" ", StringComparison.Ordinal));

        var boxes = Build().Regions.Single(r => r.Kind == RegionKind.Body).Cells;
        Assert.All(boxes, b => Assert.Null(b.Shaped));
        Assert.InRange(boxes[0].IconBounds.Left - boxes[0].Bounds.Left, 0, 4);
        Assert.Equal(boxes[1].Bounds.MidX, boxes[1].IconBounds.MidX, 0.5f);
        Assert.InRange(boxes[2].Bounds.Right - boxes[2].IconBounds.Right, 0, 4);
    }

    [Fact]
    public void EveryIconIsDrawnInItsColour()
    {
        var look = Build().Regions.SelectMany(r => r.Cells).First().Look;
        var pictures = new HashSet<string>();
        foreach (var kind in Enum.GetValues<IconKind>())
        {
            var bounds = SKRect.Create(10, 10, 60, 30);
            var icon = SKRect.Create(20, 12, 24, 24);
            var decoration = new CellDecoration(null, null, 0xFF0000FF, kind) { IconColor = 0xFFFF0000 };
            var box = new CellBox(default, new CellRange(default, default), bounds, bounds, string.Empty, null, look, default, decoration, false) { IconBounds = icon };
            using var bitmap = Paint(Single(box));

            Assert.True(Count(bitmap, SKRectI.Round(icon), c => c == s_red) > 25, kind.ToString());
            Assert.Equal(Inked(bitmap, new SKRectI(0, 0, 100, 60)), Inked(bitmap, SKRectI.Round(icon)));
            Assert.Equal(0, Count(bitmap, new SKRectI(0, 0, 100, 60), c => c == s_blue));
            pictures.Add(Convert.ToHexString(bitmap.GetPixelSpan()));
        }

        // The four circles differ in their colour only.
        Assert.Equal(Enum.GetValues<IconKind>().Length - 3, pictures.Count);
    }

    [Fact]
    public void AFrameWithImpossiblePlacesDoesNotThrow()
    {
        var look = Build().Regions.SelectMany(r => r.Cells).First().Look;
        var edge = new Edge(BorderStyle.DashDot, 0xFFFF0000);
        var bordered = look with { Borders = new CellBorders(edge, edge, edge, edge), Fill = 0xFF00FF00 };
        float[] places = [float.NaN, float.NegativeInfinity, float.PositiveInfinity, -3e30f, 3e30f, 0, 50];
        var boxes = new List<CellBox>();
        foreach (var a in places)
        {
            foreach (var b in places)
            {
                var bounds = new SKRect(a, b, b, a);
                boxes.Add(new CellBox(default, new CellRange(default, new CellRef(5, 5)), bounds, bounds, "x", null, bordered, new SKPoint(a, b), new CellDecoration(a, b, 0xFF112233, IconKind.Star), false)
                {
                    IconBounds = bounds,
                    HasTinyText = true,
                });
            }
        }

        var frame = new GridFrame(
            [
                new GridRegion(RegionKind.Body, new SKRect(0, 0, 100, 60), boxes, places, places),
                new GridRegion(RegionKind.ColumnHeaders, new SKRect(0, 0, 100, 10), boxes, places, places),
            ],
            [.. boxes.Select(b => b.Bounds)],
            boxes[3].Bounds,
            100,
            60);
        foreach (var scale in new[] { 1, 0, -1, float.NaN, float.PositiveInfinity, 1e30f })
        {
            using var bitmap = new SKBitmap(100, 60);
            using var canvas = new SKCanvas(bitmap);
            new GridPainter(s_palette).Paint(canvas, frame, scale);
        }
    }

    [Fact]
    public void TheCanvasIsLeftAsItWas()
    {
        using var bitmap = new SKBitmap(400, 200);
        using var canvas = new SKCanvas(bitmap);
        var count = canvas.SaveCount;

        new GridPainter(s_palette).Paint(canvas, Build(), 1.5f);

        Assert.Equal(count, canvas.SaveCount);
        Assert.Equal(SKMatrix.Identity, canvas.TotalMatrix);
    }

    private static GridFrame Single(CellBox box) => new([new GridRegion(RegionKind.Body, new SKRect(0, 0, 200, 60), [box], [], [])], [], SKRect.Empty, 200, 60);

    [Theory]
    [InlineData("hair")]
    [InlineData("dashDot")]
    [InlineData("mediumDashDotDot")]
    public void DashesKeepTheirPlacesWhileTheSheetScrolls(string style)
    {
        for (var row = 1; row < 40; row++)
        {
            Style("C" + row, border: $"<border><left style=\"{style}\"/><right/><top/><bottom/></border>");
        }

        using var before = Paint(Build(view: new GridViewport(400, 200, 0, 0)));
        const int Scrolled = 27;
        using var after = Paint(Build(view: new GridViewport(400, 200, 0, Scrolled)));

        var x = Left + (2 * Column) - 1;
        var line = Enumerable.Range(Top + 2, 200 - Top - Scrolled - 4).ToList();
        Assert.Equal(line.Select(y => before.GetPixel(x, y + Scrolled) == SKColors.Black), line.Select(y => after.GetPixel(x, y) == SKColors.Black));
        Assert.Contains(line, y => after.GetPixel(x, y) != SKColors.Black);
    }

    [Fact]
    public void OfTwoBordersOnOneEdgeTheLaterCellWinsInEveryRow()
    {
        for (var row = 1; row <= 3; row++)
        {
            Style("B" + row, border: "<border><left/><right style=\"thin\"><color rgb=\"FFFF0000\"/></right><top/><bottom/></border>");
            Style("C" + row, border: "<border><left style=\"thin\"><color rgb=\"FF0000FF\"/></left><right/><top/><bottom/></border>");
        }

        using var bitmap = Paint(Build());

        for (var row = 0; row < 3; row++)
        {
            Assert.Equal(s_blue, bitmap.GetPixel(Left + (2 * Column) - 1, Top + (row * Row) + 8));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OfTwoBorderStylesOnOneEdgeOnlyTheStrongerShows(bool isDown)
    {
        // From weak to strong, as Excel shows them.
        string[] styles =
        [
            "hair", "dashDotDot", "dashDot", "dotted", "dashed", "thin", "mediumDashDotDot", "slantDashDot", "mediumDashDot", "mediumDashed", "medium", "thick",
            "double",
        ];
        for (var i = 0; i < styles.Length; i++)
        {
            for (var j = 0; j < styles.Length; j++)
            {
                var before = $" style=\"{styles[i]}\"><color rgb=\"FFFF0000\"/>";
                var after = $" style=\"{styles[j]}\"><color rgb=\"FF0000FF\"/>";
                if (isDown)
                {
                    Style(new CellRef(2 * j, 3 * i).ToString(), border: $"<border><left/><right{before}</right><top/><bottom/></border>");
                    Style(new CellRef(2 * j, (3 * i) + 1).ToString(), border: $"<border><left{after}</left><right/><top/><bottom/></border>");
                }
                else
                {
                    Style(new CellRef(3 * i, 2 * j).ToString(), border: $"<border><left/><right/><top/><bottom{before}</bottom></border>");
                    Style(new CellRef((3 * i) + 1, 2 * j).ToString(), border: $"<border><left/><right/><top{after}</top><bottom/></border>");
                }
            }
        }

        using var bitmap = Paint(Build(GridSelection.At(Cell("A60")), new GridViewport(isDown ? 2600 : 1800, 850, 0, 0)));

        for (var i = 0; i < styles.Length; i++)
        {
            for (var j = 0; j < styles.Length; j++)
            {
                var edge = ((3 * i) + 1) * (isDown ? Column : Row);
                var along = 2 * j * (isDown ? Row : Column);
                var area = isDown
                    ? new SKRectI(Left + edge - 4, Top + along - 3, Left + edge + 4, Top + along + Row + 3)
                    : new SKRectI(Left + along - 3, Top + edge - 4, Left + along + Column + 3, Top + edge + 4);
                var (red, blue) = (Count(bitmap, area, c => c == s_red), Count(bitmap, area, c => c == s_blue));
                Assert.True(i > j ? red > 0 && blue == 0 : blue > 0 && red == 0, $"{styles[i]} before {styles[j]}: {red}, {blue}");
            }
        }
    }

    [Fact]
    public void AWideBorderIsReplacedOnlyWhereAStrongerOneStands()
    {
        foreach (var at in new[] { "B1", "C1", "D1" })
        {
            Style(at, border: "<border><left/><right/><top/><bottom style=\"thin\"><color rgb=\"FFFF0000\"/></bottom></border>");
        }

        Style("C2", border: "<border><left/><right/><top style=\"thick\"><color rgb=\"FF0000FF\"/></top><bottom/></border>");

        using var bitmap = Paint(Build());

        SKColor At(int column) => bitmap.GetPixel(Left + (column * Column) + 30, Top + Row - 1);
        Assert.Equal((s_red, s_blue, s_red), (At(1), At(2), At(3)));
    }

    [Fact]
    public void GridLinesThatWouldTouchAreLeftOut()
    {
        using var bitmap = Paint(Build(zoom: 0.1));

        // A row is two pixels high, a column more than six wide.
        Assert.True(Count(bitmap, new SKRectI(20, 50, 21, 90), c => c == s_palette.GridLine) is 0 or 40);
        Assert.InRange(Count(bitmap, new SKRectI(4, 50, 68, 51), c => c == s_palette.GridLine), 9, 11);
    }
}
