namespace Raffica.Sheets.Model;

// The changes of whole ranges that the editing library makes: one pass over the cells that are there, not one search for each cell. Nothing is asked here that the
// user has to be told; the editor does that before.
public sealed partial class Worksheet
{
    private static readonly CellRange s_all = new(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1));

    /// <summary>
    /// Whether another content for the cells of a range would change a part of an array formula or a data table only. The range has to hold all of it, or the first
    /// cell of one that spills.
    /// </summary>
    internal bool CutsArray(CellRange range)
    {
        foreach (var id in Formulas.Ranged)
        {
            var cells = RangeOf(id);
            if (range.Overlaps(cells) && IsLive(id) && !range.Contains(cells) && !(range.Contains(cells.First) && IsDynamicArray(Formulas[id])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Puts values into cells, an empty one empties its cell and makes none. Their formulas go. A cell that was not there takes the style it showed. A formula is put in by
    /// <see cref="PutFormula"/>. The array formulas in the range must not be cut (<see cref="CutsArray"/>).
    /// </summary>
    /// <param name="at">The first cell.</param>
    /// <param name="values">Rows and columns of values.</param>
    /// <param name="isLeftOut">Which cells stay as they are.</param>
    internal void PutValues(CellRef at, CellValue[,] values, Func<CellRef, bool> isLeftOut)
    {
        var (rows, columns) = (values.GetLength(0), values.GetLength(1));
        RemoveFormulas(new CellRange(at, new CellRef(at.Row + rows - 1, at.Col + columns - 1)), isLeftOut);
        for (var col = 0; col < columns; col++)
        {
            var columnStyle = ColumnStyle(at.Col + col);
            for (var row = 0; row < rows; row++)
            {
                var cell = new CellRef(at.Row + row, at.Col + col);
                if (!isLeftOut(cell))
                {
                    Put(cell, values[row, col], columnStyle);
                }
            }
        }

        RaiseCellChanged();
    }

    /// <summary>Gives a cell a formula of its own, without the equals sign; its value is empty until it is calculated. Otherwise as <see cref="PutValues"/>.</summary>
    internal void PutFormula(CellRef at, string text)
    {
        RemoveFormulas(new CellRange(at, at), _ => false);
        var columnStyle = ColumnStyle(at.Col);
        var around = Cells.Contains(at.Row, at.Col) ? 0 : StyleAround(at, columnStyle);
        Put(at, default, columnStyle);
        Cells.SetFormula(at.Row, at.Col, Formulas.Add(new CellFormula(FormulaKind.Normal, text, at, null, [])));
        if (around != 0)
        {
            Cells.SetStyle(at.Row, at.Col, around);
        }

        RaiseCellChanged();
    }

    /// <summary>Takes the values and formulas out of a range. The styles stay, and so do the cells that are left out.</summary>
    internal void ClearContents(CellRange range, Func<CellRef, bool> isLeftOut)
    {
        RemoveFormulas(range, isLeftOut);
        var (col, columnStyle) = (-1, 0);
        foreach (var cell in StoredCells(range, (block, index, cell) => block.Kinds[index] != 0 && !isLeftOut(cell)))
        {
            if (cell.Col != col)
            {
                (col, columnStyle) = (cell.Col, ColumnStyle(cell.Col));
            }

            Cells.Set(cell.Row, cell.Col, default);
            KeepDefaultStyle(cell, columnStyle);
        }

        foreach (var cell in ExtrasIn(range).Where(cell => !isLeftOut(cell)).ToList())
        {
            _extras.DropValue(cell);
        }

        RaiseCellChanged();
    }

    /// <summary>How many cells of a range are there.</summary>
    internal long CountCells(CellRange range) => StoredCells(range, (block, index, _) => block.IsUsed(index)).Count;

    /// <summary>
    /// At most how many cells <see cref="PutStyle(IReadOnlyList{CellRange}, int, double)"/> has to write that are not there yet, with the rows that get something of their
    /// own, and in how many blocks.
    /// </summary>
    internal (long Cells, long Blocks) CellsForStyle(IReadOnlyList<CellRange> parts, int style)
    {
        // Cells that have only an extra get the style themselves.
        var range = Around(parts);
        var rows = parts.Sum(part => (long)part.Rows);
        long extras = ExtrasIn(parts).Count();
        if (range == s_all && parts.Count == 1)
        {
            return (extras, extras);
        }

        if (IsWholeRows(range))
        {
            return (rows + extras, extras);
        }

        var own = RowsWithStyle(parts);
        var different = own.LongCount(row => row.Style != style);
        var blocks = own.Where(row => row.Style != style).Select(row => row.Row >> CellBlock.Shift).Distinct().LongCount();
        if (IsWholeColumns(range))
        {
            return ((different * range.Columns) + extras, (blocks * range.Columns) + extras);
        }

        var (all, last) = (0L, -1);
        foreach (var part in parts)
        {
            // The last block of one can be the first of the next.
            all += (part.Last.Row >> CellBlock.Shift) - Math.Max(part.First.Row >> CellBlock.Shift, last + 1) + 1L;
            last = part.Last.Row >> CellBlock.Shift;
        }

        var (cells, filled) = (0L, 0L);
        for (var col = range.First.Col; col <= range.Last.Col; col++)
        {
            var isShown = ColumnStyle(col) == style;
            cells += isShown ? different : rows - own.Count + different;
            filled += isShown ? blocks : all;
        }

        return (cells, filled);
    }

    /// <summary>
    /// Gives a range a style. Whole columns and rows keep it themselves, so that cells that are not there show it too; where a row and a column meet the last one
    /// counts, which a cell of its own has to say for a column. An empty cell with the default style is there only while its row or column has another one: a save takes
    /// every other one out, and an undo would miss it.
    /// </summary>
    /// <param name="parts">The pieces of one range that is cut between rows, from top to bottom: as many rows are walked as they have, however many pieces there are.</param>
    /// <param name="style">0 or an index of <see cref="StyleTable.CellFormats"/>.</param>
    /// <param name="width">The width of a column that says none, because Excel hides one with a style and no width.</param>
    internal void PutStyle(IReadOnlyList<CellRange> parts, int style, double width)
    {
        var range = Around(parts);
        if (IsWholeColumns(range) && parts.Count == 1)
        {
            if (IsWholeRows(range))
            {
                RowsWithStyle(parts).ForEach(row => PutRowStyle(row.Row, null));
            }

            PutColumnStyle(range.First.Col, range.Last.Col, style, width);
        }
        else if (IsWholeRows(range))
        {
            // The default style has to be said only where a column has another one.
            int? own = style == 0 && Columns.All(column => column.Style == 0) ? null : style;
            foreach (var part in parts)
            {
                for (var row = part.First.Row; row <= part.Last.Row; row++)
                {
                    PutRowStyle(row, own);
                }
            }
        }

        var others = RowsWithStyle(parts).Where(row => row.Style != style).Select(row => row.Row).ToList();
        for (var col = range.First.Col; col <= range.Last.Col; col++)
        {
            var columnStyle = ColumnStyle(col);
            if (columnStyle != style && !IsWholeRows(range))
            {
                foreach (var part in parts)
                {
                    for (var row = part.First.Row; row <= part.Last.Row; row++)
                    {
                        ShowStyle(new CellRef(row, col), style, columnStyle);
                    }
                }

                continue;
            }

            others.ForEach(row => ShowStyle(new CellRef(row, col), style, columnStyle));
            if (col < Cells.ColumnCount)
            {
                var column = new CellRange(range.First with { Col = col }, range.Last with { Col = col });
                StoredCells(column, (block, index, cell) => block.IsUsed(index) && (block.StyleAt(index) != style || block.Styles?[index] == CellBlock.BlankStyle) && IsIn(parts, cell.Row))
                    .ForEach(cell => ShowStyle(cell, style, columnStyle));
            }
        }

        // Those that the store does not know.
        foreach (var cell in ExtrasIn(parts).ToList())
        {
            ShowStyle(cell, style, ColumnStyle(cell.Col));
        }

        Revision++;
    }

    internal void PutStyle(CellRange range, int style, double width) => PutStyle([range], style, width);

    private static CellRange Around(IReadOnlyList<CellRange> parts) => parts[0] with { Last = parts[^1].Last };

    /// <summary>Whether a row is in one of the pieces of a range, which are in the order of their rows.</summary>
    private static bool IsIn(IReadOnlyList<CellRange> parts, int row)
    {
        var (low, high) = (0, parts.Count - 1);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = parts[middle].Last.Row < row ? (middle + 1, high) : (low, middle);
        }

        return row >= parts[low].First.Row && row <= parts[low].Last.Row;
    }

    private IEnumerable<CellRef> ExtrasIn(IReadOnlyList<CellRange> parts) => ExtrasIn(Around(parts)).Where(cell => IsIn(parts, cell.Row));

    private static bool IsWholeColumns(CellRange range) => range.First.Row == 0 && range.Last.Row == CellRef.MaxRows - 1;

    private static bool IsWholeRows(CellRange range) => range.First.Col == 0 && range.Last.Col == CellRef.MaxColumns - 1;

    private void Put(CellRef at, in CellValue value, int columnStyle)
    {
        var isThere = Cells.Contains(at.Row, at.Col);
        if (!Holds(at, value))
        {
            var around = isThere ? 0 : StyleAround(at, columnStyle);
            Cells.Set(at.Row, at.Col, value);
            if (around != 0)
            {
                Cells.SetStyle(at.Row, at.Col, around);
            }
        }

        if (isThere)
        {
            KeepDefaultStyle(at, columnStyle);
        }

        _extras.DropValue(at);
    }

    /// <summary>Removes the formulas of a range and what depends on them being there: results in other cells, and the text of a shared formula for the rest of its group.</summary>
    private void RemoveFormulas(CellRange range, Func<CellRef, bool> isLeftOut)
    {
        var shared = new HashSet<int>();
        var arrays = new List<(CellRef Anchor, CellRange Range)>();
        var (col, columnStyle) = (-1, 0);
        foreach (var cell in StoredCells(range, (block, index, cell) => block.FormulaAt(index) >= 0 && !isLeftOut(cell)))
        {
            var id = Cells.Formula(cell.Row, cell.Col);
            var formula = Formulas.At(id);
            Cells.SetFormula(cell.Row, cell.Col, -1);
            if (cell.Col != col)
            {
                (col, columnStyle) = (cell.Col, ColumnStyle(cell.Col));
            }

            // One without a result would not be there any more.
            KeepDefaultStyle(cell, columnStyle);
            if (formula.More?.Kind == FormulaKind.Shared && formula.Anchor == cell)
            {
                shared.Add(id);
            }
            else if (formula.More is { Kind: FormulaKind.Array, Range: { } results })
            {
                arrays.Add((cell, results));
            }
        }

        GiveOwnFormulas(shared);
        arrays.ForEach(array => EmptyResults(array.Anchor, array.Range));
    }

    /// <summary>Gives every cell of some shared formulas one of its own.</summary>
    private void GiveOwnFormulas(HashSet<int> shared)
    {
        if (shared.Count == 0)
        {
            return;
        }

        foreach (var cell in StoredCells(s_all, (block, index, _) => block.FormulaAt(index) is >= 0 and var id && shared.Contains(id)))
        {
            GiveOwnFormula(cell, Cells.Formula(cell.Row, cell.Col));
        }
    }

    /// <summary>Empties the cells that an array formula fills which is gone, all but its own.</summary>
    /// <param name="anchor">The cell of the formula.</param>
    /// <param name="range">The cells it fills.</param>
    /// <param name="keepsExtras">Whether what they have besides stays: an undo knows which of it goes.</param>
    private void EmptyResults(CellRef anchor, CellRange range, bool keepsExtras = false)
    {
        // They come column by column.
        var (col, columnStyle) = (-1, 0);
        foreach (var cell in StoredCells(range, (block, index, cell) => block.Kinds[index] != 0 && block.FormulaAt(index) < 0 && cell != anchor))
        {
            if (cell.Col != col)
            {
                (col, columnStyle) = (cell.Col, ColumnStyle(cell.Col));
            }

            Cells.Set(cell.Row, cell.Col, default);
            KeepDefaultStyle(cell, columnStyle);
        }

        // Also of cells that hold nothing but an extra, so the store does not know them.
        foreach (var cell in keepsExtras ? [] : ExtrasIn(range).ToList())
        {
            _extras.DropValue(cell);
        }
    }

    private List<(int Row, int Style)> RowsWithStyle(params IReadOnlyList<CellRange> parts) =>
        [.. from row in _rows where row.Value.Style is not null && IsIn(parts, row.Key) select (row.Key, row.Value.Style!.Value)];

    /// <summary>
    /// Lets a cell show a style. An empty one is there only when its row and column show another, or when it has an extra: a file has a cell for that, which would show
    /// the default style without one of its own.
    /// </summary>
    private void ShowStyle(CellRef at, int style, int columnStyle)
    {
        var block = Cells.BlockAt(at.Row, at.Col);
        var index = at.Row & CellBlock.Mask;
        var around = StyleAround(at, columnStyle);
        var isThere = block?.IsUsed(index) == true;
        if (isThere && block!.StyleAt(index) == style && (around != 0 || block.Styles?[index] != CellBlock.BlankStyle))
        {
            return;
        }

        var isEmpty = !isThere || (block!.Kinds[index] == 0 && block.FormulaAt(index) < 0);
        var needsNone = isEmpty && around == style && (style == 0 || !_extras.Items.ContainsKey(at));
        Cells.PutStyle(at.Row, at.Col, needsNone ? 0 : style != 0 || !isEmpty ? style : CellBlock.BlankStyle);
    }

    private void PutRowStyle(int row, int? style)
    {
        var old = _rows.GetValueOrDefault(row);
        if (old?.Style != style)
        {
            var info = (old ?? new RowInfo(null, false, false, null, 0, false, [])) with { Style = style };
            FillRow(row, info.IsDefault ? null : info);
        }
    }

    private void PutColumnStyle(int first, int last, int style, double width)
    {
        var columns = new List<ColumnInfo>();
        var free = new List<(int Min, int Max)> { (first, last) };
        foreach (var column in Columns)
        {
            var (min, max) = (Math.Max(first, column.Min), Math.Min(last, column.Max));
            if (min > max)
            {
                columns.Add(column);
                continue;
            }

            if (column.Min < min)
            {
                columns.Add(column with { Max = min - 1 });
            }

            // One that was there for its style only goes with it. Without a width Excel hides it, so that says something.
            if (style != 0 || column.Hidden || column.CustomWidth || column.Width != width || column.OtherAttributes.Count > 0)
            {
                columns.Add(column with { Min = min, Max = max, Style = style });
            }

            if (column.Max > max)
            {
                columns.Add(column with { Min = max + 1 });
            }

            free = [.. free.SelectMany(gap => ((int Min, int Max)[])[(gap.Min, Math.Min(gap.Max, min - 1)), (Math.Max(gap.Min, max + 1), gap.Max)]).Where(gap => gap.Min <= gap.Max)];
        }

        if (style != 0)
        {
            columns.AddRange(free.Select(gap => new ColumnInfo(gap.Min, gap.Max, width, false, false, style, [])));
        }

        columns = [.. columns.OrderBy(column => column.Min)];
        if (!columns.SequenceEqual(Columns))
        {
            Columns.Replace(columns);
        }
    }
}
