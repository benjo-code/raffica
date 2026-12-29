namespace Raffica.Sheets.Model;

// How a sheet moves its cells when others are inserted or deleted. What refers to them, wherever that is, is the matter of the editing library.
public sealed partial class Worksheet
{
    /// <summary>
    /// Moves the cells, with values, styles, formulas and extras, and the rows with what they have of their own. The formulas keep their texts; array and shared formulas
    /// still say where they were, so that every one of them that has moved has to be replaced (<see cref="ReplaceFormulas"/>).
    /// </summary>
    internal void MoveCells(ShiftPlaces places)
    {
        CheckCanChange();
        _capture?.KeepMove();
        Cells.Shift(places);
        SetAnchors(places.Region);
        if (places is { IsWhole: true, AlongRows: true })
        {
            MoveRows(places);
        }

        MoveExtras(places);
        if (!places.IsWhole)
        {
            // What the row or column of a cell looked like at its old place says nothing at the new one. A blank cell is needed there still to see that it was one.
            KeepLooks(places);
            TidyBlanks(places.Region);
        }

        _workbook.ChangedInputs = true;
        RaiseCellChanged();
    }

    /// <summary>
    /// Gives the inserted cells the look of the ones above them or on their left, as Excel does it: styles, and for whole rows the height and the outline level. Nothing
    /// when they are the first. The columns must have been moved.
    /// </summary>
    internal void FillInserted(ShiftPlaces places)
    {
        if (places.First == 0)
        {
            return;
        }

        var (area, before) = (places.Area, places.First - 1);
        if (places is { IsWhole: true, AlongRows: true } && _rows.TryGetValue(before, out var info))
        {
            var shown = info with { Hidden = false, Collapsed = false, OtherAttributes = [], ChildXml = null };
            for (var row = area.First.Row; row <= area.Last.Row && !shown.IsDefault; row++)
            {
                FillRow(row, shown);
            }
        }

        var line = places.AlongRows
            ? new CellRange(area.First with { Row = before }, area.Last with { Row = before })
            : new CellRange(area.First with { Col = before }, area.Last with { Col = before });
        foreach (var cell in places.IsWhole ? StoredCells(line, (block, index, _) => block.IsUsed(index)) : CellsOf(line))
        {
            var style = ShownStyle(cell);
            var columnStyle = places.AlongRows ? ColumnStyle(cell.Col) : 0;
            for (var i = places.First; i < places.First + places.Count; i++)
            {
                var at = places.AlongRows ? cell with { Row = i } : cell with { Col = i };
                ShowStyle(at, style, places.AlongRows ? columnStyle : ColumnStyle(i));
            }
        }
    }

    /// <summary>At most how many cells <see cref="MoveCells"/> makes of ones that only looked as their row or column does, and how many blocks.</summary>
    internal (long Cells, long Blocks) LooksToKeep(ShiftPlaces places)
    {
        var (cells, blocks) = (0L, 0L);
        foreach (var (line, _) in places.IsWhole ? [] : OtherLooks(places))
        {
            cells += (long)line.Rows * line.Columns;
            blocks += places.AlongRows ? line.Columns : (line.Last.Row >> CellBlock.Shift) - (line.First.Row >> CellBlock.Shift) + 1;
        }

        return (cells, blocks);
    }

    /// <summary>At most how many cells <see cref="FillInserted"/> makes.</summary>
    internal long CellsToFill(ShiftPlaces places)
    {
        if (!places.IsInsert || places.First == 0)
        {
            return 0;
        }

        var before = places.First - 1;
        return (long)places.Count * (!places.IsWhole ? (places.AlongRows ? places.Area.Columns : places.Area.Rows)
            : 1 + CountCells(places.AlongRows ? places.Area with { First = new CellRef(before, 0), Last = new CellRef(before, CellRef.MaxColumns - 1) }
                : new CellRange(new CellRef(0, before), new CellRef(CellRef.MaxRows - 1, before))));
    }

    /// <summary>Whether something with a value or a formula is in a range.</summary>
    internal bool HasContentsIn(CellRange range) =>
        StoredCells(range, (block, index, _) => block.Kinds[index] != 0 || block.FormulaAt(index) >= 0).Count > 0
        || ExtrasIn(range).Any();

    /// <summary>The cells of a range that have a formula of their own, column by column.</summary>
    internal List<CellRef> FormulaCells(CellRange range) => StoredCells(range, (block, index, _) => block.FormulaAt(index) >= 0);

    /// <summary>The array and data table formulas that are there, with their ranges.</summary>
    internal List<(int Id, CellRange Range)> ArrayRanges() => [.. Formulas.Ranged.Where(IsLive).Select(id => (id, RangeOf(id)))];

    /// <summary>
    /// Gives cells other formulas for the ones they have; values stay, and what the cells look like. A formula of several cells, a shared one, is added once.
    /// </summary>
    /// <param name="formulas">The formulas.</param>
    /// <param name="cells">The cells, each with the place of its formula in <paramref name="formulas"/>.</param>
    internal void ReplaceFormulas(IReadOnlyList<CellFormula> formulas, IReadOnlyList<(CellRef At, int Formula)> cells)
    {
        CheckCanChange();
        if (cells.Count == 0)
        {
            return;
        }

        var first = Formulas.Count;
        foreach (var formula in formulas)
        {
            Formulas.Add(formula);
        }

        foreach (var (at, formula) in cells)
        {
            var around = Cells.Contains(at.Row, at.Col) ? 0 : StyleAround(at, ColumnStyle(at.Col));
            Cells.SetFormula(at.Row, at.Col, first + formula);
            if (around != 0)
            {
                Cells.SetStyle(at.Row, at.Col, around);
            }
        }

        RaiseCellChanged();
    }

    /// <summary>Hides rows or shows them again. One whose height is 0 gets the usual one back.</summary>
    internal void HideRows(int first, int count, bool hidden)
    {
        CheckCanChange();
        for (var row = first; row < first + count; row++)
        {
            var old = _rows.GetValueOrDefault(row);
            if (old is { Hidden: true } == hidden)
            {
                continue;
            }

            var info = (old ?? new RowInfo(null, false, false, null, 0, false, [])) with { Hidden = hidden };
            info = !hidden && info.Height == 0 ? info with { Height = null, CustomHeight = false } : info;
            FillRow(row, info.IsDefault ? null : info);
        }

        Revision++;

        // SUBTOTAL leaves hidden rows out.
        _workbook.ChangedInputs = true;
    }

    /// <summary>Hides columns or shows them again. One whose width is 0 gets the usual one back.</summary>
    /// <param name="first">The first column.</param>
    /// <param name="count">How many.</param>
    /// <param name="hidden">Whether they are hidden afterwards.</param>
    /// <param name="width">The width of a column that says none, which a file needs.</param>
    internal void HideColumns(int first, int count, bool hidden, double width)
    {
        var (columns, next, end) = (new List<ColumnInfo>(), first, first + count - 1);
        foreach (var column in Columns.OrderBy(column => column.Min))
        {
            var (min, max) = (Math.Max(first, column.Min), Math.Min(end, column.Max));
            if (min > max)
            {
                columns.Add(column);
                continue;
            }

            HideOthers(min - 1);
            next = max + 1;
            if (column.Hidden == hidden)
            {
                columns.Add(column);
                continue;
            }

            if (column.Min < min)
            {
                columns.Add(column with { Max = min - 1 });
            }

            var now = column with { Min = min, Max = max, Hidden = hidden };
            now = !hidden && now.Width is null or 0 ? now with { Width = width, CustomWidth = false } : now;
            if (hidden || now.Style != 0 || now.CustomWidth || now.Width != width || now.OtherAttributes.Count > 0)
            {
                columns.Add(now);
            }

            if (column.Max > max)
            {
                columns.Add(column with { Min = max + 1 });
            }
        }

        HideOthers(end);
        columns = [.. columns.OrderBy(column => column.Min)];
        if (!columns.SequenceEqual(Columns))
        {
            Columns.Replace(columns);
        }

        // Those of which the sheet says nothing yet.
        void HideOthers(int last)
        {
            if (hidden && next <= last)
            {
                columns.Add(new ColumnInfo(next, last, width, false, true, 0, []));
            }
        }
    }

    /// <summary>Tells the normal formulas of a range where they are.</summary>
    private void SetAnchors(CellRange range)
    {
        foreach (var cell in FormulaCells(range))
        {
            Formulas.SetAnchor(Cells.Formula(cell.Row, cell.Col), cell);
        }
    }

    /// <summary>Lets empty cells that a file does not have look at their new places as they did at their old ones.</summary>
    private void KeepLooks(ShiftPlaces places)
    {
        var columnStyles = ColumnStyles();
        foreach (var (line, style) in OtherLooks(places))
        {
            foreach (var cell in CellsOf(line))
            {
                // A row with a style hides that of the columns.
                if (!Cells.Contains(cell.Row, cell.Col) && (places.AlongRows || _rows.GetValueOrDefault(cell.Row)?.Style is null))
                {
                    ShowStyle(cell, style ?? columnStyles[cell.Col], columnStyles[cell.Col]);
                }
            }
        }
    }

    /// <summary>The style of each column of the sheet.</summary>
    internal int[] ColumnStyles() => ColumnStyles(Columns);

    private static int[] ColumnStyles(IEnumerable<ColumnInfo> columns)
    {
        var styles = new int[CellRef.MaxColumns];

        // The first one that has a column counts.
        foreach (var column in columns.Reverse())
        {
            styles.AsSpan(column.Min, column.Max - column.Min + 1).Fill(column.Style);
        }

        return styles;
    }

    /// <summary>
    /// The lines of single cells that go to a row or column with another style than theirs, at their new places, and the style of their old one. An empty cell takes its look
    /// along, so there it has to say what it did not have to say before, as in Excel.
    /// </summary>
    private List<(CellRange Line, int? Style)> OtherLooks(ShiftPlaces places)
    {
        var (area, back) = (places.Area, places.IsInsert ? -places.Count : places.Count);
        var (first, end) = places.IsInsert ? (places.First + places.Count, places.Limit) : (places.First, places.Limit - places.Count);
        var lines = new List<(CellRange, int?)>();
        if (places.AlongRows)
        {
            var styled = _rows.Where(row => row.Value.Style is not null).Select(row => row.Key).ToList();
            foreach (var row in styled.Concat(styled.Select(row => row - back)).Where(row => row >= first && row < end).Distinct().Order())
            {
                var old = _rows.GetValueOrDefault(row + back)?.Style;
                if (old != _rows.GetValueOrDefault(row)?.Style)
                {
                    lines.Add((new CellRange(area.First with { Row = row }, area.Last with { Row = row }), old));
                }
            }

            return lines;
        }

        var styles = ColumnStyles();
        for (var col = first; col < end; col++)
        {
            if (styles[col] != styles[col + back])
            {
                lines.Add((new CellRange(area.First with { Col = col }, area.Last with { Col = col }), styles[col + back]));
            }
        }

        return lines;
    }

    private static IEnumerable<CellRef> CellsOf(CellRange range)
    {
        for (var col = range.First.Col; col <= range.Last.Col; col++)
        {
            for (var row = range.First.Row; row <= range.Last.Row; row++)
            {
                yield return new CellRef(row, col);
            }
        }
    }

    private void MoveRows(ShiftPlaces places)
    {
        var old = _rows.Where(row => row.Key >= places.First).ToList();
        var moved = new Dictionary<int, RowInfo>(old.Count);
        foreach (var (row, info) in old)
        {
            if (places.MoveLine(row) is >= 0 and var to)
            {
                moved.Add(to, info);
            }
        }

        // Many files have the same height for every row, and nothing changes then but at the end.
        foreach (var (row, info) in old)
        {
            if (!moved.TryGetValue(row, out var now))
            {
                FillRow(row, null);
            }
            else if (now != info)
            {
                FillRow(row, now);
            }
        }

        foreach (var (row, info) in moved)
        {
            if (!_rows.ContainsKey(row))
            {
                FillRow(row, info);
            }
        }
    }

    private void MoveExtras(ShiftPlaces places)
    {
        var old = _extras.Items.Where(extra => places.Region.Contains(extra.Key)).ToList();
        foreach (var (at, _) in old)
        {
            _extras.Fill(at, null);
        }

        foreach (var (at, extra) in old)
        {
            if (places.TryMove(at, out var to))
            {
                _extras.Fill(to, extra);
            }
        }
    }

    private void TidyBlanks(CellRange range)
    {
        var (col, columnStyle) = (-1, 0);
        foreach (var cell in StoredCells(range, (block, index, _) => block.Styles?[index] == CellBlock.BlankStyle && block.Kinds[index] == 0 && block.FormulaAt(index) < 0))
        {
            if (cell.Col != col)
            {
                (col, columnStyle) = (cell.Col, ColumnStyle(cell.Col));
            }

            if (StyleAround(cell, columnStyle) == 0)
            {
                Cells.ClearBlank(cell.Row, cell.Col);
            }
        }
    }
}
