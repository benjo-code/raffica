using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class GridGeometryTests
{
    private static (Workbook Workbook, Worksheet Sheet) New()
    {
        var workbook = new Workbook();
        return (workbook, workbook.AddSheet("S"));
    }

    private static GridGeometry Geometry((Workbook Workbook, Worksheet Sheet) file, double zoom = 1) =>
        GridGeometry.Of(GridSheet.Capture(file.Workbook, file.Sheet, int.MaxValue), zoom, 7);

    private static ColumnInfo Column(int min, int max, double? width, bool hidden = false) => new(min, max, width, true, hidden, 0, []);

    private static RowInfo Row(double? height, bool hidden = false) => new(height, height is not null, hidden, null, 0, false, []);

    [Fact]
    public void ColumnWidthsAreExcelsPixels()
    {
        var file = New();
        file.Sheet.Columns.Add(Column(0, 0, 9.140625));
        file.Sheet.Columns.Add(Column(1, 2, 21.42578125));

        var columns = Geometry(file).Columns;

        Assert.Equal(64, columns.Size(0));
        Assert.Equal(150, columns.Size(1));
        Assert.Equal(150, columns.Size(2));
        // Without a width of its own: eight characters and five pixels, up to the next multiple of eight.
        Assert.Equal(64, columns.Size(3));
    }

    [Fact]
    public void RowHeightsArePointsAsPixels()
    {
        var file = New();
        file.Sheet.SetRow(1, Row(30));

        var rows = Geometry(file).Rows;

        Assert.Equal(20, rows.Size(0));
        Assert.Equal(40, rows.Size(1));
    }

    [Fact]
    public void HiddenRowsAndColumnsHaveNoSize()
    {
        var file = New();
        file.Sheet.SetRow(1, Row(30, hidden: true));
        file.Sheet.Columns.Add(Column(2, 3, 12, hidden: true));

        var geometry = Geometry(file);

        Assert.Equal(0, geometry.Rows.Size(1));
        Assert.Equal(20, geometry.Rows.Offset(2));
        Assert.Equal(0, geometry.Columns.Size(2));
        Assert.Equal(0, geometry.Columns.Size(3));
        Assert.Equal(128, geometry.Columns.Offset(4));
    }

    [Fact]
    public void TheFirstOfTwoColumnRangesCounts()
    {
        var file = New();
        file.Sheet.Columns.Add(Column(2, 4, 21.42578125));
        file.Sheet.Columns.Add(Column(0, CellRef.MaxColumns - 1, 9.140625, hidden: true));

        var columns = Geometry(file).Columns;

        Assert.Equal([0, 0, 150, 150, 150, 0], Enumerable.Range(0, 6).Select(columns.Size));
    }

    [Fact]
    public void TheAxesReachPastTheUsedRangeAndStopAtTheLimits()
    {
        var file = New();
        Assert.Equal((50, 20), (Geometry(file).Rows.Count, Geometry(file).Columns.Count));

        file.Sheet.SetValue(new CellRef(99, 9), CellValue.Num(1));
        Assert.Equal((150, 30), (Geometry(file).Rows.Count, Geometry(file).Columns.Count));

        file.Sheet.SetValue(new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1), CellValue.Num(1));
        Assert.Equal((CellRef.MaxRows, CellRef.MaxColumns), (Geometry(file).Rows.Count, Geometry(file).Columns.Count));
    }

    [Fact]
    public void ZoomScalesTheSizesAndHeaders()
    {
        var file = New();

        var geometry = Geometry(file, 2);

        Assert.Equal(2, geometry.Zoom);
        Assert.Equal((40.0, 128.0, 40.0), (geometry.Rows.Size(0), geometry.Columns.Size(0), geometry.ColumnHeaderHeight));
        Assert.Equal(geometry.RowHeaderWidth(0), geometry.RowHeaderWidth(98));
        Assert.True(geometry.RowHeaderWidth(1_048_575) > geometry.RowHeaderWidth(98));
    }

    [Fact]
    public void HostileSizesGiveUsableAxes()
    {
        var file = New();
        file.Sheet.SetRow(0, Row(-5));
        file.Sheet.SetRow(1, Row(1e300));
        file.Sheet.SetRow(2, Row(double.NaN));
        file.Sheet.Columns.Add(Column(0, 0, -1));
        file.Sheet.Columns.Add(Column(1, 1, 1e300));
        file.Sheet.View = new SheetView(-3, int.MaxValue, 0, true, false, null);

        var sheet = GridSheet.Capture(file.Workbook, file.Sheet, int.MaxValue);
        var geometry = GridGeometry.Of(sheet, double.NaN, 0);

        Assert.Equal((0, CellRef.MaxColumns, 10), (sheet.FrozenRows, sheet.FrozenColumns, sheet.ZoomPercent));
        Assert.Equal(1, geometry.Zoom);
        Assert.InRange(geometry.Rows.Total, 0, 1e6);
        Assert.InRange(geometry.Columns.Total, 0, 1e9);
        Assert.Equal(20, geometry.Rows.Size(0));
        Assert.Equal(546, geometry.Rows.Size(1));
    }
}
