namespace Raffica.Sheets.Model;

/// <summary>
/// The cells of one sheet: value, style index and formula id, in blocks of 1,024 rows per column.
/// One thread at a time uses the store, <see cref="Snapshot"/> included; other threads read a snapshot handed to them.
/// A block or column that a snapshot holds is copied by the first write to it, so a snapshot costs little and never changes.
/// A row or column outside a sheet throws <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
public sealed partial class CellStore
{
    private readonly StringPool _strings;
    private CellColumn?[] _columns = new CellColumn?[16];
    private long _generation;
    private CellSnapshot? _lastSnapshot;

    // The texts have one writer, the thread of the workbook this one was made of.
    private bool _isFrozen;

    public CellStore(StringPool strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        _strings = strings;
    }

    /// <summary>One past the last row that was ever written; emptying cells does not lower it.</summary>
    public int RowCount { get; private set; }

    /// <summary>One past the last column that was ever written; emptying cells does not lower it.</summary>
    public int ColumnCount { get; private set; }

    /// <summary>Rises with every write; a write that has nothing to change (empty an empty cell, set the style or formula it has) does not count.</summary>
    public long Revision { get; private set; }

    /// <summary>Rises when a cell gets, loses or changes its formula.</summary>
    public long FormulaRevision { get; private set; }

    /// <summary>The number of blocks the cells are in.</summary>
    internal int BlockCount { get; private set; }

    /// <summary>
    /// Whether a cell is there at all: it has a value, a formula or a style other than the default, or it is a blank cell that keeps the default style.
    /// A cell that is not there looks like its row or column, so the last kind matters in a row or column with a style.
    /// </summary>
    public bool Contains(int row, int col) => CellGrid.Contains(_columns, row, col);

    /// <summary>The value of a cell; empty when nothing was stored.</summary>
    public CellValue Get(int row, int col) => CellGrid.Value(_columns, _strings, row, col);

    /// <summary>The pool id of a text cell, -1 for every other cell.</summary>
    public int TextId(int row, int col)
    {
        var block = CellGrid.BlockOf(_columns, row, col);
        var index = row & CellBlock.Mask;
        return block is not null && block.Kinds[index] == (byte)CellKind.Text ? block.Codes![index] : -1;
    }

    /// <summary>The style index of a cell; 0 is the default style.</summary>
    public int Style(int row, int col) => CellGrid.Style(_columns, row, col);

    /// <summary>The formula id of a cell, -1 for none.</summary>
    public int Formula(int row, int col) => CellGrid.Formula(_columns, row, col);

    /// <summary>Reads a rectangle row by row into <paramref name="into"/>.</summary>
    public void Read(int row, int col, int rows, int cols, Span<CellValue> into) => CellGrid.Read(_columns, _strings, row, col, rows, cols, into);

    /// <summary>Every cell that is there (<see cref="Contains"/>). The store must not be written during the enumeration.</summary>
    public IEnumerable<CellRef> CellsInRowOrder()
    {
        var blocks = new List<(int Col, CellBlock Block)>();
        for (var top = 0; top < RowCount; top += CellBlock.Rows)
        {
            blocks.Clear();
            for (var col = 0; col < ColumnCount; col++)
            {
                if (_columns[col]?.BlockAt(top >> CellBlock.Shift) is { } block)
                {
                    blocks.Add((col, block));
                }
            }

            for (var index = 0; index < CellBlock.Rows && blocks.Count > 0; index++)
            {
                foreach (var (col, block) in blocks)
                {
                    if (block.IsUsed(index))
                    {
                        yield return new CellRef(top + index, col);
                    }
                }
            }
        }
    }

    /// <summary>Whether a cell holds one of the newer errors, for which a file has no name that Excel reads (<see cref="CellErrors.IsWithoutName"/>).</summary>
    internal bool HasErrorsWithoutName()
    {
        foreach (var column in _columns.AsSpan(0, ColumnCount))
        {
            foreach (var block in column?.Blocks ?? [])
            {
                for (var i = block?.Codes is null ? -1 : block.Kinds.IndexOf((byte)CellKind.Error); i >= 0 && i < CellBlock.Rows; i++)
                {
                    if (block!.Kinds[i] == (byte)CellKind.Error && ((CellError)block.Codes![i]).IsWithoutName())
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>The number of cells that are there (<see cref="Contains"/>) and of blocks that have one. Lets go of the blocks in which every cell was emptied.</summary>
    internal (long Cells, int Blocks) CountUsed()
    {
        var cells = 0L;
        for (var col = 0; col < ColumnCount; col++)
        {
            for (var i = 0; _columns[col] is { } column && i < column.Blocks.Length; i++)
            {
                if (column.Blocks[i] is not { } block)
                {
                    continue;
                }

                var used = block.CountUsed();
                cells += used;
                if (used > 0)
                {
                    continue;
                }

                Release(col, i);
            }
        }

        return (cells, BlockCount);
    }

    /// <summary>Lets go of the blocks of a range in which every cell was emptied, as <see cref="CountUsed"/> does for the whole store.</summary>
    internal void ReleaseEmptyBlocks(CellRange range)
    {
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, ColumnCount - 1); col++)
        {
            for (var i = range.First.Row >> CellBlock.Shift; _columns[col] is { } column && i <= range.Last.Row >> CellBlock.Shift && i < column.Blocks.Length; i++)
            {
                if (column.Blocks[i]?.CountUsed() == 0)
                {
                    Release(col, i);
                }
            }
        }
    }

    private void Release(int col, int index)
    {
        var column = _columns[col]!;
        if (column.Generation != _generation)
        {
            // A snapshot keeps the one it has.
            _columns[col] = column = new CellColumn(_generation, (CellBlock?[])column.Blocks.Clone());
        }

        column.Blocks[index] = null;
        BlockCount--;
    }

    /// <summary>The smallest range that holds every cell that is there (<see cref="Contains"/>), null for none.</summary>
    internal CellRange? UsedRange()
    {
        var (top, left, bottom, right) = (int.MaxValue, int.MaxValue, -1, -1);
        for (var col = 0; col < ColumnCount; col++)
        {
            var blocks = _columns[col]?.Blocks ?? [];
            for (var i = 0; i < blocks.Length; i++)
            {
                if (blocks[i] is not { } block)
                {
                    continue;
                }

                var (first, last) = (0, CellBlock.Rows - 1);
                while (first <= last && !block.IsUsed(first))
                {
                    first++;
                }

                while (last > first && !block.IsUsed(last))
                {
                    last--;
                }

                if (first <= last)
                {
                    (top, bottom) = (Math.Min(top, (i << CellBlock.Shift) + first), Math.Max(bottom, (i << CellBlock.Shift) + last));
                    (left, right) = (Math.Min(left, col), col);
                }
            }
        }

        return bottom < 0 ? null : new CellRange(new CellRef(top, left), new CellRef(bottom, right));
    }

    /// <summary>The cells as they are now, for other threads. Copies the list of columns only; without a write since the last snapshot it is the same one.</summary>
    public CellSnapshot Snapshot()
    {
        if (_lastSnapshot is { } last && last.Revision == Revision)
        {
            return last;
        }

        // Everything made up to now belongs to the snapshot; the next write to it makes a copy.
        _generation++;
        _lastSnapshot = new CellSnapshot(_columns.AsSpan(0, ColumnCount).ToArray(), _strings, Revision);
        return _lastSnapshot;
    }

    /// <summary>
    /// The same cells for a frozen workbook. Each of the two copies a block or column before it writes to it, as with a snapshot. The other one takes no new text.
    /// </summary>
    internal CellStore Freeze()
    {
        // Always, and not only after a change of the revision: letting go of a block raises none.
        _generation++;
        return new CellStore(_strings)
        {
            _columns = (CellColumn?[])_columns.Clone(),
            _generation = _generation,
            _isFrozen = true,
            RowCount = RowCount,
            ColumnCount = ColumnCount,
            Revision = Revision,
            FormulaRevision = FormulaRevision,
            BlockCount = BlockCount,
        };
    }

    /// <summary>The blocks of a column, null for one that was never written. For reading only, and only until the next write.</summary>
    internal CellColumn? ColumnAt(int col) => CellGrid.ColumnAt(_columns, col);

    /// <summary>The block that holds a cell, null when nothing was ever written there. For reading only.</summary>
    internal CellBlock? BlockAt(int row, int col) => CellGrid.BlockOf(_columns, row, col);

    /// <summary>
    /// Lets go of the 1,024 rows of a block, for a reader that is done with them. <see cref="RowCount"/> and <see cref="BlockCount"/> count them still.
    /// Not for a store of which there is a snapshot.
    /// </summary>
    internal void DropRows(int top)
    {
        for (var col = 0; col < ColumnCount; col++)
        {
            if (_columns[col] is { } column && top >> CellBlock.Shift < column.Blocks.Length)
            {
                column.Blocks[top >> CellBlock.Shift] = null;
            }
        }
    }

    /// <summary>Sets the value; style and formula stay. The default value empties the cell.</summary>
    internal void Set(int row, int col, in CellValue value)
    {
        switch (value.Kind)
        {
            case CellKind.Empty:
                if (CellGrid.BlockOf(_columns, row, col) is { } existing && existing.Kinds[row & CellBlock.Mask] != 0)
                {
                    WritableBlock(row, col).Kinds[row & CellBlock.Mask] = (byte)CellKind.Empty;
                }

                break;
            case CellKind.Number:
                SetNumber(row, col, CellKind.Number, CellValue.Finite(value.Number, nameof(value)));
                break;
            case CellKind.Bool:
                SetNumber(row, col, CellKind.Bool, value.Number != 0 ? 1 : 0);
                break;
            case CellKind.Text:
                CellGrid.CheckCell(row, col);
                if (_isFrozen)
                {
                    throw new InvalidOperationException("A frozen workbook takes no new text: its texts belong to another thread.");
                }

                SetCode(row, col, CellKind.Text, _strings.Intern(value.Text ?? string.Empty));
                break;
            case CellKind.Error:
                if (value.Error == CellError.None)
                {
                    throw new ArgumentException("An error value needs an error.", nameof(value));
                }

                SetCode(row, col, CellKind.Error, (int)value.Error);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(value), "Unknown kind of value.");
        }
    }

    /// <summary>Makes the cell a text cell with an entry of the pool.</summary>
    internal void SetTextId(int row, int col, int id)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)_strings.Count, nameof(id));
        SetCode(row, col, CellKind.Text, id);
    }

    internal void SetStyle(int row, int col, int style)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(style);
        if (Style(row, col) != style)
        {
            (WritableBlock(row, col).Styles ??= new int[CellBlock.Rows])[row & CellBlock.Mask] = style;
        }
    }

    /// <summary>Makes a cell that is not there a blank one with the default style, which it keeps when a value comes and goes. Gives whether it was not there.</summary>
    internal bool SetBlank(int row, int col)
    {
        if (Contains(row, col))
        {
            return false;
        }

        (WritableBlock(row, col).Styles ??= new int[CellBlock.Rows])[row & CellBlock.Mask] = CellBlock.BlankStyle;
        return true;
    }

    /// <summary>Takes a blank cell with the default style out again.</summary>
    internal void ClearBlank(int row, int col) => WritableBlock(row, col).Styles![row & CellBlock.Mask] = 0;

    /// <summary>Sets the formula id, -1 removes the formula; the value stays.</summary>
    internal void SetFormula(int row, int col, int id)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(id, -1);
        ArgumentOutOfRangeException.ThrowIfEqual(id, int.MaxValue);
        if (Formula(row, col) != id)
        {
            (WritableBlock(row, col).Formulas ??= new int[CellBlock.Rows])[row & CellBlock.Mask] = id + 1;
            FormulaRevision++;
        }
    }

    /// <summary>
    /// Writes a whole cell for a reader, as one change: whatever it held is replaced. <paramref name="number"/> counts for a number or logical value,
    /// <paramref name="code"/> for a text (its pool id) or an error; <paramref name="formula"/> is -1 for none, <paramref name="style"/> may be <see cref="CellBlock.BlankStyle"/>. The arguments are not checked, the place is.
    /// </summary>
    internal void Fill(int row, int col, CellKind kind, double number, int code, int style, int formula)
    {
        var block = WritableBlock(row, col);
        var index = row & CellBlock.Mask;
        block.Kinds[index] = (byte)kind;
        if (kind is CellKind.Number or CellKind.Bool)
        {
            (block.Numbers ??= new double[CellBlock.Rows])[index] = number;
        }
        else if (kind is CellKind.Text or CellKind.Error)
        {
            (block.Codes ??= new int[CellBlock.Rows])[index] = code;
        }

        if (style != 0 || block.Styles is not null)
        {
            (block.Styles ??= new int[CellBlock.Rows])[index] = style;
        }

        if (formula != block.FormulaAt(index))
        {
            (block.Formulas ??= new int[CellBlock.Rows])[index] = formula + 1;
            FormulaRevision++;
        }
    }

    /// <summary>
    /// Puts a column in place that a reader made itself, as one change. The column must be an empty one, and neither the array nor a block may be written afterwards.
    /// The texts are ids of the pool; there are no formulas. Nothing of it is checked but the place.
    /// </summary>
    internal void FillColumn(int col, CellBlock?[] blocks)
    {
        CellGrid.CheckCell(0, col);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(blocks.Length, CellRef.MaxRows >> CellBlock.Shift, nameof(blocks));
        if (CellGrid.ColumnAt(_columns, col) is not null)
        {
            throw new InvalidOperationException("The column has cells already.");
        }

        var last = Array.FindLastIndex(blocks, block => block is not null);
        if (last < 0)
        {
            return;
        }

        if (col >= _columns.Length)
        {
            Array.Resize(ref _columns, Math.Max(col + 1, _columns.Length * 2));
        }

        _columns[col] = new CellColumn(_generation, blocks);
        BlockCount += blocks.Count(block => block is not null);
        var row = CellBlock.Rows - 1;
        while (row > 0 && !blocks[last]!.IsUsed(row))
        {
            row--;
        }

        RowCount = Math.Max(RowCount, (last << CellBlock.Shift) + row + 1);
        ColumnCount = Math.Max(ColumnCount, col + 1);
        Revision++;
    }

    /// <summary>
    /// Puts other blocks in the place of those of a column, as one change; a snapshot keeps the ones it has. The new ones are for the rows the column had:
    /// <see cref="RowCount"/> stays. Neither the array nor a block may be written afterwards, and only the place is checked.
    /// </summary>
    internal void ReplaceColumn(int col, CellBlock?[] blocks)
    {
        CellGrid.CheckCell(0, col);
        var old = CellGrid.ColumnAt(_columns, col) ?? throw new InvalidOperationException("The column has no cells.");
        _columns[col] = new CellColumn(_generation, blocks);
        BlockCount += blocks.Count(block => block is not null) - old.Blocks.Count(block => block is not null);
        Revision++;
    }

    private void SetNumber(int row, int col, CellKind kind, double number)
    {
        var block = WritableBlock(row, col);
        (block.Numbers ??= new double[CellBlock.Rows])[row & CellBlock.Mask] = number;
        block.Kinds[row & CellBlock.Mask] = (byte)kind;
    }

    private void SetCode(int row, int col, CellKind kind, int code)
    {
        var block = WritableBlock(row, col);
        (block.Codes ??= new int[CellBlock.Rows])[row & CellBlock.Mask] = code;
        block.Kinds[row & CellBlock.Mask] = (byte)kind;
    }

    /// <summary>The block of a cell that is about to be written: made when missing, copied when a snapshot holds it. Raises the revision.</summary>
    private CellBlock WritableBlock(int row, int col)
    {
        CellGrid.CheckCell(row, col);
        if (col >= _columns.Length)
        {
            Array.Resize(ref _columns, Math.Max(col + 1, _columns.Length * 2));
        }

        var blockIndex = row >> CellBlock.Shift;
        var column = _columns[col];
        if (column is null || column.Generation != _generation)
        {
            column = new CellColumn(_generation, column is null ? new CellBlock?[blockIndex + 1] : (CellBlock?[])column.Blocks.Clone());
            _columns[col] = column;
        }

        if (blockIndex >= column.Blocks.Length)
        {
            Array.Resize(ref column.Blocks, Math.Max(blockIndex + 1, column.Blocks.Length * 2));
        }

        var block = column.Blocks[blockIndex];
        if (block is null || block.Generation != _generation)
        {
            BlockCount += block is null ? 1 : 0;
            block = block is null ? new CellBlock(_generation) : block.Clone(_generation);
            column.Blocks[blockIndex] = block;
        }

        RowCount = Math.Max(RowCount, row + 1);
        ColumnCount = Math.Max(ColumnCount, col + 1);
        Revision++;
        return block;
    }
}
