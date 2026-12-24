namespace Raffica.Sheets.Model;

/// <summary>The cells of a sheet as they were when <see cref="CellStore.Snapshot"/> was called. Immutable: any thread may read it while the store is written.</summary>
public sealed class CellSnapshot
{
    private readonly CellColumn?[] _columns;
    private readonly StringPool _strings;

    internal CellSnapshot(CellColumn?[] columns, StringPool strings, long revision)
    {
        _columns = columns;
        _strings = strings;
        Revision = revision;
    }

    /// <summary>The <see cref="CellStore.Revision"/> of the store this snapshot shows.</summary>
    public long Revision { get; }

    /// <summary>One past the last column that was ever written.</summary>
    public int ColumnCount => _columns.Length;

    /// <inheritdoc cref="CellStore.Contains"/>
    public bool Contains(int row, int col) => CellGrid.Contains(_columns, row, col);

    /// <inheritdoc cref="CellStore.Get"/>
    public CellValue Get(int row, int col) => CellGrid.Value(_columns, _strings, row, col);

    /// <inheritdoc cref="CellStore.Style"/>
    public int Style(int row, int col) => CellGrid.Style(_columns, row, col);

    /// <inheritdoc cref="CellStore.Formula"/>
    public int Formula(int row, int col) => CellGrid.Formula(_columns, row, col);

    /// <inheritdoc cref="CellStore.Read"/>
    public void Read(int row, int col, int rows, int cols, Span<CellValue> into) => CellGrid.Read(_columns, _strings, row, col, rows, cols, into);

    /// <summary>Whether a cell has a value or a formula; a style alone does not count.</summary>
    public bool IsFilled(int row, int col) => CellGrid.BlockOf(_columns, row, col) is { } block && IsFilled(block, row & CellBlock.Mask);

    /// <summary>
    /// The first row from <paramref name="from"/> towards <paramref name="to"/>, up or down and both included, whose cell is filled (<see cref="IsFilled(int, int)"/>)
    /// or, without <paramref name="filled"/>, is not. -1 for none. Stretches that were never written cost nothing.
    /// </summary>
    public int FindRow(int col, int from, int to, bool filled)
    {
        CellGrid.CheckCell(from, col);
        CellGrid.CheckCell(to, col);
        var column = CellGrid.ColumnAt(_columns, col);
        var step = from <= to ? 1 : -1;
        for (var row = from; step > 0 ? row <= to : row >= to;)
        {
            var i = row >> CellBlock.Shift;
            if (column?.BlockAt(i) is not { } block)
            {
                if (!filled)
                {
                    return row;
                }

                if (column is null)
                {
                    return -1;
                }

                row = step > 0 ? (i + 1) << CellBlock.Shift : (i << CellBlock.Shift) - 1;
                continue;
            }

            if (IsFilled(block, row & CellBlock.Mask) == filled)
            {
                return row;
            }

            row += step;
        }

        return -1;
    }

    /// <summary>
    /// Calls <paramref name="visit"/> for each cell of a stretch of a column that has a value, from the top down, and with an empty value for a formula
    /// whose result is not known, until it returns false. Gives the number of rows that were looked at: those of stretches that were never written are not.
    /// </summary>
    public int VisitColumn(int col, int firstRow, int lastRow, Func<CellValue, bool> visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        CellGrid.CheckCell(firstRow, col);
        CellGrid.CheckCell(lastRow, col);
        if (CellGrid.ColumnAt(_columns, col) is not { } column)
        {
            return 0;
        }

        var looked = 0;
        var lastBlock = Math.Min(lastRow >> CellBlock.Shift, column.Blocks.Length - 1);
        for (var i = firstRow >> CellBlock.Shift; i <= lastBlock; i++)
        {
            if (column.BlockAt(i) is not { } block)
            {
                continue;
            }

            var top = i << CellBlock.Shift;
            var end = Math.Min(lastRow - top, CellBlock.Mask);
            for (var index = Math.Max(0, firstRow - top); index <= end; index++)
            {
                looked++;
                if (IsFilled(block, index))
                {
                    if (!visit(block.ValueAt(index, _strings)))
                    {
                        return looked;
                    }
                }
            }
        }

        return looked;
    }

    private static bool IsFilled(CellBlock block, int index) => block.Kinds[index] != (byte)CellKind.Empty || block.FormulaAt(index) >= 0;
}
