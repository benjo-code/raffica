namespace Raffica.Sheets.Model;

/// <summary>Reading of cells, the same for the store and its snapshots.</summary>
internal static class CellGrid
{
    public static CellBlock? BlockOf(CellColumn?[] columns, int row, int col)
    {
        CheckCell(row, col);
        return ColumnAt(columns, col)?.BlockAt(row >> CellBlock.Shift);
    }

    public static CellColumn? ColumnAt(CellColumn?[] columns, int col) => col < columns.Length ? columns[col] : null;

    public static void CheckCell(int row, int col)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)CellRef.MaxRows, nameof(row));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)col, (uint)CellRef.MaxColumns, nameof(col));
    }

    public static CellValue Value(CellColumn?[] columns, StringPool strings, int row, int col) =>
        BlockOf(columns, row, col)?.ValueAt(row & CellBlock.Mask, strings) ?? default;

    public static int Style(CellColumn?[] columns, int row, int col) =>
        BlockOf(columns, row, col)?.StyleAt(row & CellBlock.Mask) ?? 0;

    public static bool Contains(CellColumn?[] columns, int row, int col) =>
        BlockOf(columns, row, col)?.IsUsed(row & CellBlock.Mask) ?? false;

    public static int Formula(CellColumn?[] columns, int row, int col) =>
        BlockOf(columns, row, col)?.FormulaAt(row & CellBlock.Mask) ?? -1;

    public static void Read(CellColumn?[] columns, StringPool strings, int row, int col, int rows, int cols, Span<CellValue> into)
    {
        CheckCell(row, col);
        ArgumentOutOfRangeException.ThrowIfNegative(rows);
        ArgumentOutOfRangeException.ThrowIfNegative(cols);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, CellRef.MaxRows - row);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cols, CellRef.MaxColumns - col);
        if (into.Length < (long)rows * cols)
        {
            throw new ArgumentException("The target is smaller than the rectangle.", nameof(into));
        }

        into[..(rows * cols)].Clear();
        for (var c = 0; c < cols; c++)
        {
            var column = ColumnAt(columns, col + c);
            if (column is null)
            {
                continue;
            }

            for (var done = 0; done < rows;)
            {
                var index = (row + done) & CellBlock.Mask;
                var count = Math.Min(rows - done, CellBlock.Rows - index);
                if (column.BlockAt((row + done) >> CellBlock.Shift) is { } block)
                {
                    for (var i = 0; i < count; i++)
                    {
                        into[((done + i) * cols) + c] = block.ValueAt(index + i, strings);
                    }
                }

                done += count;
            }
        }
    }
}
