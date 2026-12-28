namespace Raffica.Sheets.Model;

// What a calculation puts into the cells of a sheet. A result is no edit: the sheet is not dirty by it, and no formula changed.
public sealed partial class Worksheet
{
    /// <summary>Whether a result or the range of an array formula was changed since the sheet was read or saved.</summary>
    public bool ResultsChanged { get; private set; }

    /// <summary>
    /// Sets the result of a formula: of a cell with a formula, or of one in the range of an array formula. Formula and style stay, a raw value and the value metadata
    /// of the file go. A result the cell already holds changes nothing at all. Neither <see cref="Revision"/> nor <see cref="Workbook.ChangedCells"/> rises.
    /// </summary>
    /// <exception cref="InvalidOperationException">The cell has no formula and no array formula fills it, or the sheet is not loaded.</exception>
    public void SetResult(CellRef at, in CellValue value)
    {
        CheckCanChange();
        CellGrid.CheckCell(at.Row, at.Col);
        if (Cells.Formula(at.Row, at.Col) < 0 && !IsFilledByArray(at))
        {
            throw new InvalidOperationException("Only a cell with a formula, or one an array formula fills, takes a result.");
        }

        PutResult(at, value);
    }

    /// <summary>As <see cref="SetResult"/> for a caller that knows that a formula fills the cell: nothing is looked up for that.</summary>
    internal void PutResult(CellRef at, in CellValue value)
    {
        var hasRawValue = _extras.Items.TryGetValue(at, out var extra) && extra.RawValue is not null;
        if (!hasRawValue && Holds(at, value))
        {
            return;
        }

        // A cell that was not there shows the style of its row or column, and goes on to show it.
        var around = Cells.Contains(at.Row, at.Col) ? 0 : StyleAround(at, ColumnStyle(at.Col));

        // The value first: an invalid one throws before anything has changed.
        Cells.Set(at.Row, at.Col, value);
        if (value.Kind == CellKind.Empty)
        {
            KeepDefaultStyle(at, ColumnStyle(at.Col));
        }
        else if (around != 0)
        {
            Cells.SetStyle(at.Row, at.Col, around);
        }

        _extras.DropResult(at);
        ResultsChanged = true;
    }

    /// <summary>
    /// Gives the array formula of <paramref name="anchor"/> another range, which begins at the anchor. Cells that fall out of it are emptied, those with a formula of
    /// their own excepted. The new cells get their results from <see cref="SetResult"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The cell has no array formula of its own, or the sheet is not loaded.</exception>
    /// <exception cref="ArgumentException">The range does not begin at the anchor.</exception>
    public void SetArrayRange(CellRef anchor, CellRange range)
    {
        CheckCanChange();
        CellGrid.CheckCell(anchor.Row, anchor.Col);
        CellGrid.CheckCell(range.Last.Row, range.Last.Col);
        if (range.First != anchor || range.Last.Row < anchor.Row || range.Last.Col < anchor.Col)
        {
            throw new ArgumentException("The range of an array formula begins at its anchor.", nameof(range));
        }

        var id = Cells.Formula(anchor.Row, anchor.Col);
        if (id < 0 || Formulas.At(id).Anchor != anchor || Formulas.At(id).More is not { Kind: FormulaKind.Array } more)
        {
            throw new InvalidOperationException("The cell has no array formula.");
        }

        var old = more.Range ?? new CellRange(anchor, anchor);
        if (old == range)
        {
            return;
        }

        _capture?.KeepArray(id, old);
        Formulas.SetRange(id, range);
        ResultsChanged = true;

        // The cells with a value first, then those that hold nothing but an extra, which the store does not know.
        foreach (var cell in StoredCells(old, (block, index, cell) => block.Kinds[index] != 0 && block.FormulaAt(index) < 0 && !range.Contains(cell)))
        {
            SetEmptyResult(cell);
        }

        foreach (var cell in ExtrasIn(old).Where(c => !range.Contains(c) && Cells.Formula(c.Row, c.Col) < 0).ToList())
        {
            _extras.DropResult(cell);
        }
    }

    // The fewer: the cells of the range, or all with an extra. Every formula that spills has one.
    private IEnumerable<CellRef> ExtrasIn(CellRange range)
    {
        var columns = range.Last.Col - range.First.Col + 1L;
        var rows = range.Last.Row - range.First.Row + 1L;
        return columns * rows > _extras.Count
            ? _extras.Items.Keys.Where(range.Contains)
            : Enumerable.Range(range.First.Row, (int)rows).SelectMany(row => Enumerable.Range(range.First.Col, (int)columns).Select(col => new CellRef(row, col)))
                .Where(_extras.Items.ContainsKey);
    }

    /// <summary>Whether a cell holds an array formula that spills: one with cell metadata.</summary>
    public bool IsDynamicArray(CellRef anchor)
    {
        var id = Cells.Formula(anchor.Row, anchor.Col);
        return id >= 0 && Formulas.At(id).Anchor == anchor && IsDynamicArray(Formulas[id]);
    }

    private void SetEmptyResult(CellRef cell)
    {
        Cells.Set(cell.Row, cell.Col, default);
        KeepDefaultStyle(cell, ColumnStyle(cell.Col));
        _extras.DropResult(cell);
    }

    /// <summary>Whether the range of an array formula that is still there holds the cell.</summary>
    private bool IsFilledByArray(CellRef at)
    {
        foreach (var id in Formulas.Ranged)
        {
            ref readonly var formula = ref Formulas.At(id);
            if (formula.More is { Kind: FormulaKind.Array, Range: { } range } && range.Contains(at)
                && Cells.Formula(formula.Anchor.Row, formula.Anchor.Col) == id)
            {
                return true;
            }
        }

        return false;
    }
}
