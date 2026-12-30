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

    /// <summary>The blocks of a column, null for one that was never written. For reading only.</summary>
    internal CellColumn? ColumnAt(int col) => CellGrid.ColumnAt(_columns, col);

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

    /// <summary>The kind of the value of a cell. No string is made for a text.</summary>
    public CellKind KindOf(int row, int col) =>
        CellGrid.BlockOf(_columns, row, col) is { } block ? (CellKind)block.Kinds[row & CellBlock.Mask] : CellKind.Empty;

    /// <summary>Whether a cell has a value or a formula; a style alone does not count.</summary>
    public bool IsFilled(int row, int col) => CellGrid.BlockOf(_columns, row, col) is { } block && IsFilled(block, row & CellBlock.Mask);

    /// <summary>
    /// Whether the cells of a range have the same values here as in another snapshot of the same store: what <see cref="VisitColumn"/> gives. It costs what was written
    /// since the older one. False too for an equal text that was written anew.
    /// </summary>
    public bool HasSameValues(CellSnapshot other, CellRange range)
    {
        ArgumentNullException.ThrowIfNull(other);
        CellGrid.CheckCell(range.First.Row, range.First.Col);
        CellGrid.CheckCell(range.Last.Row, range.Last.Col);
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (!ReferenceEquals(_strings, other._strings))
        {
            return false;
        }

        var lastColumn = Math.Min(range.Last.Col, Math.Max(ColumnCount, other.ColumnCount) - 1);
        for (var col = range.First.Col; col <= lastColumn; col++)
        {
            var (mine, others) = (ColumnAt(col), other.ColumnAt(col));
            if (ReferenceEquals(mine, others))
            {
                continue;
            }

            var lastBlock = Math.Min(range.Last.Row >> CellBlock.Shift, Math.Max(mine?.Blocks.Length ?? 0, others?.Blocks.Length ?? 0) - 1);
            for (var i = range.First.Row >> CellBlock.Shift; i <= lastBlock; i++)
            {
                var top = i << CellBlock.Shift;
                if (!HaveSameValues(mine?.BlockAt(i), others?.BlockAt(i), Math.Max(0, range.First.Row - top), Math.Min(range.Last.Row - top, CellBlock.Mask)))
                {
                    return false;
                }
            }
        }

        return true;
    }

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
        return Walk(col, firstRow, lastRow, new Values(_strings, visit));
    }

    /// <summary>
    /// <see cref="VisitColumn"/> for who needs no texts: the same cells and the same count. <paramref name="visit"/> gets the kind
    /// and the number, which is 0 for a text, an error and an empty value.
    /// </summary>
    public int VisitNumbers(int col, int firstRow, int lastRow, Func<CellKind, double, bool> visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        return Walk(col, firstRow, lastRow, new Numbers(visit));
    }

    // A visitor is a struct, so that the call for a short stretch of rows costs no object.
    private int Walk<TVisitor>(int col, int firstRow, int lastRow, TVisitor visitor)
        where TVisitor : struct, ICellVisitor
    {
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
                if (IsFilled(block, index) && !visitor.Visit(block, index))
                {
                    return looked;
                }
            }
        }

        return looked;
    }

    private static bool HaveSameValues(CellBlock? one, CellBlock? other, int first, int last)
    {
        for (var index = first; index <= last && !ReferenceEquals(one, other); index++)
        {
            var kind = one?.Kinds[index] ?? 0;
            if (kind != (other?.Kinds[index] ?? 0))
            {
                return false;
            }

            var isSame = (CellKind)kind switch
            {
                CellKind.Empty => (one?.FormulaAt(index) >= 0) == (other?.FormulaAt(index) >= 0),
                CellKind.Number or CellKind.Bool => one!.Numbers![index].Equals(other!.Numbers![index]),
                _ => one!.Codes![index] == other!.Codes![index],
            };
            if (!isSame)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsFilled(CellBlock block, int index) => block.Kinds[index] != (byte)CellKind.Empty || block.FormulaAt(index) >= 0;

    private interface ICellVisitor
    {
        bool Visit(CellBlock block, int index);
    }

    private readonly struct Values(StringPool strings, Func<CellValue, bool> visit) : ICellVisitor
    {
        public bool Visit(CellBlock block, int index) => visit(block.ValueAt(index, strings));
    }

    private readonly struct Numbers(Func<CellKind, double, bool> visit) : ICellVisitor
    {
        public bool Visit(CellBlock block, int index)
        {
            var kind = (CellKind)block.Kinds[index];
            return visit(kind, kind is CellKind.Number or CellKind.Bool ? block.Numbers![index] : 0);
        }
    }
}
