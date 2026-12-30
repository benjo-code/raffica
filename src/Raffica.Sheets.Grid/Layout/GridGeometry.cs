using System.Globalization;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>The sizes of the rows, columns and headers of a sheet in device independent pixels at one zoom. Immutable.</summary>
public sealed class GridGeometry
{
    private const int SpareRows = 50;
    private const int SpareColumns = 20;

    // Excel's largest row height in points and column width in characters.
    private const double MaxRowHeightPt = 409.5;
    private const double MaxColumnWidth = 255;
    private const double DefaultRowHeightPt = 15;

    private readonly double _digitWidth;

    // What the axes were made from.
    private readonly RowSizes _rowSizes;
    private readonly ColumnSizes _columnSizes;

    private GridGeometry(RowSizes rowSizes, AxisIndex rows, ColumnSizes columnSizes, AxisIndex columns, double digitWidth, double headerHeight)
    {
        (_rowSizes, _columnSizes) = (rowSizes, columnSizes);
        Rows = rows;
        Columns = columns;
        Zoom = rowSizes.Zoom;
        _digitWidth = digitWidth;
        ColumnHeaderHeight = headerHeight;
    }

    public AxisIndex Rows { get; }

    public AxisIndex Columns { get; }

    public double ColumnHeaderHeight { get; }

    public double Zoom { get; }

    /// <summary>
    /// <paramref name="maxDigitWidth"/> is that of the default font in pixels at zoom 1, 7 for Calibri 11. With the sizes of a capture <paramref name="before"/> this one,
    /// rows and columns that have not changed since are not gone through again.
    /// </summary>
    public static GridGeometry Of(GridSheet sheet, double zoom, double maxDigitWidth, GridGeometry? before = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        zoom = double.IsFinite(zoom) && zoom > 0 ? zoom : 1;
        var digit = double.IsFinite(maxDigitWidth) && maxDigitWidth >= 1 ? maxDigitWidth : 7;
        var rowHeight = Pixels(sheet.DefaultRowHeightPt is { } points ? Math.Min(points, MaxRowHeightPt) : DefaultRowHeightPt);

        // Without a width in the file: the base width and five pixels, rounded up to a multiple of eight.
        var columnWidth = sheet.DefaultColumnWidth is { } width ? ColumnPixels(width, digit) : Math.Ceiling(((sheet.BaseColumnWidth * digit) + 5) / 8) * 8;
        var (rowSizes, columnSizes) = (new RowSizes(sheet.Rows, rowHeight, zoom), new ColumnSizes(sheet.Columns, columnWidth, digit, zoom));
        var rows = Math.Min(CellRef.MaxRows, Math.Max(sheet.UsedRows, Math.Max(sheet.FrozenTo.Row, sheet.ScrollStart?.Row + 1 ?? 0)) + SpareRows);
        var columns = Math.Min(CellRef.MaxColumns, Math.Max(sheet.UsedColumns, Math.Max(sheet.FrozenTo.Col, sheet.ScrollStart?.Col + 1 ?? 0)) + SpareColumns);
        return new GridGeometry(
            rowSizes,
            before?._rowSizes == rowSizes ? before.Rows.WithCount(rows) : RowAxis(rowSizes, rows),
            columnSizes,
            before?._columnSizes == columnSizes && before.Columns.Count == columns ? before.Columns : ColumnAxis(columnSizes, columns),
            digit,
            Pixels(DefaultRowHeightPt) * zoom);
    }

    /// <summary>The width of the row numbers when <paramref name="lastVisibleRow"/> (zero-based) is the last one to show: room for three digits at least.</summary>
    public double RowHeaderWidth(int lastVisibleRow)
    {
        var digits = (Math.Clamp(lastVisibleRow, 0, CellRef.MaxRows - 1) + 1).ToString(CultureInfo.InvariantCulture).Length;
        return ((Math.Max(3, digits) * _digitWidth) + 10) * Zoom;
    }

    private static double Pixels(double points) => points * 96 / 72;

    /// <summary>Excel's pixels of a width in characters, which holds the padding already.</summary>
    private static double ColumnPixels(double width, double digit) =>
        Math.Truncate(((256 * Math.Min(width, MaxColumnWidth)) + Math.Truncate(128 / digit)) / 256 * digit);

    // Of all rows, also those behind the end: the axis grows when a cell is filled there.
    private static AxisIndex RowAxis(RowSizes sizes, int count)
    {
        var exceptions = new List<(int Index, double Size)>();
        foreach (var (row, info) in sizes.Rows)
        {
            if (row >= CellRef.MaxRows)
            {
                break;
            }

            var size = info.Hidden ? 0 : info.Height is >= 0 and var points ? Pixels(Math.Min(points, MaxRowHeightPt)) : sizes.Standard;
            if (size != sizes.Standard)
            {
                exceptions.Add((row, size * sizes.Zoom));
            }
        }

        return new AxisIndex(CellRef.MaxRows, sizes.Standard * sizes.Zoom, exceptions).WithCount(count);
    }

    private static AxisIndex ColumnAxis(ColumnSizes sizes, int count)
    {
        var owners = ColumnOwners.Of(sizes.Columns, count);
        var exceptions = new List<(int Index, double Size)>();
        for (var c = 0; c < count; c++)
        {
            var size = owners[c] is not { } column ? sizes.Standard
                : column.Hidden ? 0
                : column.Width is >= 0 and var own ? ColumnPixels(own, sizes.Digit)
                : sizes.Standard;
            if (size != sizes.Standard)
            {
                exceptions.Add((c, size * sizes.Zoom));
            }
        }

        return new AxisIndex(count, sizes.Standard * sizes.Zoom, exceptions);
    }

    // The lists are compared as objects: a capture has the same one as long as nothing in it changed.
    private sealed record RowSizes(IReadOnlyDictionary<int, RowInfo> Rows, double Standard, double Zoom);

    private sealed record ColumnSizes(IReadOnlyList<ColumnInfo> Columns, double Standard, double Digit, double Zoom);
}
