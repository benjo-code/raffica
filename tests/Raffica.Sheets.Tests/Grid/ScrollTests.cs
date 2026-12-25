using System.Globalization;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using SkiaSharp;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class ScrollTests
{
    private const float Width = 600;
    private const float Height = 400;

    private static readonly GridViewport s_view = new(Width, Height, 0, 0);

    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;

    public ScrollTests()
    {
        _sheet = _workbook.AddSheet("S");
        _sheet.SetValue(new CellRef(1999, 99), CellValue.Num(1));
    }

    private sealed class NoFonts : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => null;
    }

    private GridSheet Capture() => GridSheet.Capture(_workbook, _sheet, int.MaxValue);

    private static GridGeometry Geometry(GridSheet sheet, double zoom = 1) => GridGeometry.Of(sheet, zoom, 7);

    private GridFrame Frame(GridSheet sheet, GridGeometry geometry, (double X, double Y) scroll, CellRef active) => new FrameBuilder(
        sheet,
        new CellStyles(_workbook.Styles, null, CultureInfo.InvariantCulture),
        geometry,
        new TextShaper(FontCatalog.CreateShipped(new NoFonts())),
        null).Build(new GridViewport(Width, Height, scroll.X, scroll.Y), GridSelection.At(active));

    [Fact]
    public void RevealScrollsNothingForAVisibleCell()
    {
        var sheet = Capture();
        var geometry = Geometry(sheet);
        var view = s_view with { ScrollX = 130, ScrollY = 210 };

        Assert.Equal((130, 210), GridScroll.Reveal(geometry, sheet, view, new CellRef(12, 4)));

        // Just as far as needed: to the start of a cell cut on the left or above, to the end of one behind.
        Assert.Equal((128, 200), GridScroll.Reveal(geometry, sheet, view, new CellRef(10, 2)));
        var (x, y) = GridScroll.Reveal(geometry, sheet, view, new CellRef(40, 15));
        var shown = Frame(sheet, geometry, (x, y), new CellRef(40, 15)).ActiveRect;
        Assert.Equal((Width, Height), (shown.Right, shown.Bottom));
    }

    [Fact]
    public void UncoverGoesByTheRowAndTheColumnAlone()
    {
        _sheet.Merges.Add(new CellRange(new CellRef(9, 1), new CellRef(59, 2)));
        _sheet.SetRow(100, new RowInfo(400, true, false, null, 0, false, []));
        var sheet = Capture();
        var geometry = Geometry(sheet);
        var view = s_view with { ScrollX = 30, ScrollY = 1010 };

        // A cell of the merge that is whole, one that is cut above and one that is cut at the left.
        Assert.Equal((30, 1010), GridScroll.Uncover(geometry, sheet, view, new CellRef(54, 1)));
        Assert.Equal((30, 1000), GridScroll.Uncover(geometry, sheet, view, new CellRef(50, 2)));
        Assert.Equal((0, 1010), GridScroll.Uncover(geometry, sheet, view, new CellRef(54, 0)));

        // Any other cell as Reveal does it, but for a row higher than the view, which stays where it is.
        var behind = new CellRef(80, 15);
        Assert.Equal(GridScroll.Reveal(geometry, sheet, view, behind), GridScroll.Uncover(geometry, sheet, view, behind));
        var high = view with { ScrollY = 1900 };
        Assert.Equal((30, 1900), GridScroll.Uncover(geometry, sheet, high, new CellRef(100, 1)));
        Assert.Equal((30, 2000), GridScroll.Reveal(geometry, sheet, high, new CellRef(100, 1)));
    }

    [Fact]
    public void RevealPutsTheLastCellAtTheBottomRight()
    {
        _sheet.SetValue(new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1), CellValue.Num(1));
        var sheet = Capture();
        var geometry = Geometry(sheet);
        var last = new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1);

        var scroll = GridScroll.Reveal(geometry, sheet, s_view, last);

        var shown = Frame(sheet, geometry, scroll, last).ActiveRect;
        Assert.Equal(SKRect.Create(Width - 64, Height - 20, 64, 20), shown);
        Assert.Equal(scroll, GridScroll.Clamp(geometry, sheet, s_view with { ScrollX = 1e300, ScrollY = double.PositiveInfinity }));
    }

    [Fact]
    public void RevealLeavesTheScrollForFrozenCells()
    {
        _sheet.View = new SheetView(3, 2, 100, true, false, null);
        var sheet = Capture();
        var geometry = Geometry(sheet);
        var view = s_view with { ScrollX = 640, ScrollY = 800 };

        Assert.Equal((640, 800), GridScroll.Reveal(geometry, sheet, view, new CellRef(1, 1)));
        Assert.Equal((640, 0), GridScroll.Reveal(geometry, sheet, view, new CellRef(3, 1)));
        Assert.Equal((0, 800), GridScroll.Reveal(geometry, sheet, view, new CellRef(1, 2)));
    }

    [Fact]
    public void RevealOfACellBeforeTheFrozenRowsScrollsNothing()
    {
        _sheet.View = new SheetView(3, 2, 100, true, false, null) { FrozenFrom = new CellRef(4, 5) };
        var sheet = Capture();
        var geometry = Geometry(sheet);
        var view = s_view with { ScrollX = 640, ScrollY = 800 };

        Assert.Equal((640, 800), GridScroll.Reveal(geometry, sheet, view, new CellRef(0, 0)));
        Assert.Equal((640, 800), GridScroll.Reveal(geometry, sheet, view, new CellRef(6, 6)));

        // The first cell that scrolls, and the last one of the sheet at the bottom right.
        Assert.Equal((0, 0), GridScroll.Reveal(geometry, sheet, view, new CellRef(7, 7)));
        var last = new CellRef(geometry.Rows.Count - 1, geometry.Columns.Count - 1);
        var scroll = GridScroll.Reveal(geometry, sheet, view, last);
        Assert.Equal(GridScroll.Clamp(geometry, sheet, view with { ScrollX = 1e300, ScrollY = 1e300 }), scroll);
        var shown = Frame(sheet, geometry, scroll, last).ActiveRect;
        Assert.Equal((Width, Height), (shown.Right, shown.Bottom));
    }

    [Fact]
    public void RevealShowsAMergeWholeOrFromItsStart()
    {
        _sheet.Merges.Add(new CellRange(new CellRef(100, 0), new CellRef(103, 0)));
        _sheet.Merges.Add(new CellRange(new CellRef(200, 0), new CellRef(399, 0)));
        var sheet = Capture();
        var geometry = Geometry(sheet);

        Assert.Equal((104 * 20) - (Height - 20), GridScroll.Reveal(geometry, sheet, s_view, new CellRef(100, 0)).Y);
        Assert.Equal(200 * 20, GridScroll.Reveal(geometry, sheet, s_view, new CellRef(200, 0)).Y);
        Assert.Equal(250 * 20, GridScroll.Reveal(geometry, sheet, s_view with { ScrollY = 250 * 20 }, new CellRef(200, 0)).Y);
    }

    [Theory]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0.75, 0)]
    [InlineData(1, 1.1, 0)]
    [InlineData(1, 1.1, 9)]
    [InlineData(2, 0.75, 9)]
    public void ZoomKeepsTheCellUnderThePointer(double before, double after, int frozenFrom)
    {
        _sheet.View = new SheetView(2, 1, 100, true, false, null) { FrozenFrom = new CellRef(frozenFrom, frozenFrom) };
        var sheet = Capture();
        var (from, to) = (Geometry(sheet, before), Geometry(sheet, after));
        var view = s_view with { ScrollX = 1010, ScrollY = 7013 };
        var point = new SKPoint(437, 311);

        var scroll = GridScroll.ZoomAround(from, to, sheet, view, point);

        var old = Under(sheet, from, view, point);
        var now = Under(sheet, to, view with { ScrollX = scroll.X, ScrollY = scroll.Y }, point);
        Assert.Equal(old.Column, now.Column, 0.001);
        Assert.Equal(old.Row, now.Row, 0.001);
        Assert.Equal(
            GridHit.At(Frame(sheet, from, (view.ScrollX, view.ScrollY), default), point),
            GridHit.At(Frame(sheet, to, scroll, default), point));
    }

    /// <summary>The place under a point in columns and rows: all of them have the same size.</summary>
    private static (double Column, double Row) Under(GridSheet sheet, GridGeometry geometry, GridViewport view, SKPoint point)
    {
        var panes = ViewPanes.Of(geometry, sheet, view);
        return (
            (point.X - panes.Across.BodyShift) / geometry.Columns.Size(0),
            (point.Y - panes.Down.BodyShift) / geometry.Rows.Size(0));
    }

    [Fact]
    public void ClampNeverGoesNegativeWithHugeFrozenPanes()
    {
        _sheet.View = new SheetView(1000, 90, 100, true, false, null);
        var sheet = Capture();
        var geometry = Geometry(sheet);

        foreach (var scroll in new[] { -5, 0, 500, 1e300, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        {
            var view = s_view with { ScrollX = scroll, ScrollY = scroll };
            Assert.Equal((0, 0), GridScroll.Clamp(geometry, sheet, view));
            Assert.Equal((0, 0), GridScroll.Reveal(geometry, sheet, view, new CellRef(1500, 95)));
            Assert.Equal((0, 0), GridScroll.ZoomAround(geometry, Geometry(sheet, 2), sheet, view, new SKPoint(300, 200)));
        }
    }

    [Fact]
    public void TheRoomIsWhatHeadersAndFrozenCellsLeave()
    {
        _sheet.View = new SheetView(3, 2, 100, true, false, null);
        var sheet = Capture();

        // The columns are 64 wide, the rows 20 high; headers of three digits are 31 wide, of four 38.
        Assert.Equal((Width - 31 - 128, Height - 20 - 60), GridScroll.Room(Geometry(sheet), sheet, s_view));
        Assert.Equal((Width - 38 - 128, Height - 20 - 60), GridScroll.Room(Geometry(sheet), sheet, s_view with { ScrollY = 30_000 }));
        Assert.Equal((0, 5), GridScroll.Room(Geometry(sheet), sheet, new GridViewport(100, 85, 0, 0)));
        Assert.Equal((0, 0), GridScroll.Room(Geometry(sheet), sheet, new GridViewport(0, 0, 0, 0)));
    }

    [Fact]
    public void ClampKeepsTheScrollInsideTheSheet()
    {
        var sheet = Capture();
        var geometry = Geometry(sheet);

        Assert.Equal((0, 0), GridScroll.Clamp(geometry, sheet, s_view with { ScrollX = -1, ScrollY = -1 }));
        Assert.Equal((70, 90), GridScroll.Clamp(geometry, sheet, s_view with { ScrollX = 70, ScrollY = 90 }));
        Assert.Equal(geometry.Rows.Total - (Height - 20), GridScroll.Clamp(geometry, sheet, s_view with { ScrollY = 1e9 }).Y);

        // A view larger than the sheet, or without any room.
        Assert.Equal((0, 0), GridScroll.Clamp(geometry, sheet, new GridViewport(90_000, 90_000, 50, 50)));
        Assert.Equal((0, 0), GridScroll.Clamp(geometry, sheet, new GridViewport(float.NaN, -3, 50, 50)));
    }

    [Fact]
    public void ASheetWithoutAVisibleRowScrollsNowhere()
    {
        var workbook = new Workbook();
        var hidden = workbook.AddSheet("H");
        for (var row = 0; row < 50; row++)
        {
            hidden.SetRow(row, new RowInfo(null, false, true, null, 0, false, []));
        }

        var sheet = GridSheet.Capture(workbook, hidden, int.MaxValue);
        var geometry = Geometry(sheet);

        Assert.Equal((0, 0), GridScroll.Reveal(geometry, sheet, s_view, new CellRef(int.MaxValue, -4)));
        Assert.Equal((0, 0), GridScroll.ZoomAround(geometry, Geometry(sheet, 3), sheet, s_view, new SKPoint(float.NaN, 100)));
    }
}
