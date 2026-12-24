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

    private GridGeometry(AxisIndex rows, AxisIndex columns, double zoom, double digitWidth, double headerHeight)
    {
        Rows = rows;
        Columns = columns;
        Zoom = zoom;
        _digitWidth = digitWidth;
        ColumnHeaderHeight = headerHeight;
    }

    public AxisIndex Rows { get; }

    public AxisIndex Columns { get; }

    public double ColumnHeaderHeight { get; }

    public double Zoom { get; }

    /// <summary><paramref name="maxDigitWidth"/> is that of the default font in pixels at zoom 1, 7 for Calibri 11.</summary>
    public static GridGeometry Of(GridSheet sheet, double zoom, double maxDigitWidth)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        zoom = double.IsFinite(zoom) && zoom > 0 ? zoom : 1;
        var digit = double.IsFinite(maxDigitWidth) && maxDigitWidth >= 1 ? maxDigitWidth : 7;
        var rowHeight = Pixels(sheet.DefaultRowHeightPt is { } points ? Math.Min(points, MaxRowHeightPt) : DefaultRowHeightPt);
        return new GridGeometry(
            RowAxis(sheet, rowHeight, zoom),
            ColumnAxis(sheet, digit, zoom),
            zoom,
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

    private static AxisIndex RowAxis(GridSheet sheet, double standard, double zoom)
    {
        var count = Math.Min(CellRef.MaxRows, Math.Max(sheet.UsedRows, sheet.FrozenRows) + SpareRows);
        var exceptions = new List<(int Index, double Size)>();
        foreach (var (row, info) in sheet.Rows)
        {
            if (row >= count)
            {
                break;
            }

            var size = info.Hidden ? 0 : info.Height is >= 0 and var points ? Pixels(Math.Min(points, MaxRowHeightPt)) : standard;
            if (size != standard)
            {
                exceptions.Add((row, size * zoom));
            }
        }

        return new AxisIndex(count, standard * zoom, exceptions);
    }

    private static AxisIndex ColumnAxis(GridSheet sheet, double digit, double zoom)
    {
        var count = Math.Min(CellRef.MaxColumns, Math.Max(sheet.UsedColumns, sheet.FrozenColumns) + SpareColumns);

        // Without a width in the file: the base width and five pixels, rounded up to a multiple of eight.
        var standard = sheet.DefaultColumnWidth is { } width
            ? ColumnPixels(width, digit)
            : Math.Ceiling(((sheet.BaseColumnWidth * digit) + 5) / 8) * 8;
        var sizes = new double[count];
        Array.Fill(sizes, standard);

        // Ranges of a hostile file overlap, where the first one counts. next[c] leads to the first column from c on that no range has taken,
        // so that no column is visited twice.
        var next = new int[count + 1];
        for (var c = 0; c <= count; c++)
        {
            next[c] = c;
        }

        foreach (var column in sheet.Columns)
        {
            var size = column.Hidden ? 0 : column.Width is >= 0 and var own ? ColumnPixels(own, digit) : standard;
            var last = Math.Min(column.Max, count - 1);
            for (var c = Free(next, Math.Clamp(column.Min, 0, count)); c <= last; c = Free(next, c + 1))
            {
                sizes[c] = size;
                next[c] = c + 1;
            }
        }

        var exceptions = new List<(int Index, double Size)>();
        for (var c = 0; c < count; c++)
        {
            if (sizes[c] != standard)
            {
                exceptions.Add((c, sizes[c] * zoom));
            }
        }

        return new AxisIndex(count, standard * zoom, exceptions);
    }

    private static int Free(int[] next, int c)
    {
        while (next[c] != c)
        {
            next[c] = next[next[c]];
            c = next[c];
        }

        return c;
    }
}
