using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>A corner of a reference. A row or column that is not fixed is an offset from the cell of the formula.</summary>
internal readonly record struct RefEnd(int Row, int Col, bool FixedRow, bool FixedColumn);

/// <summary>A cell, range, column range or row range of a formula. <paramref name="Sheet"/> is <see cref="SheetId.None"/> for the sheet of the cell.</summary>
internal sealed record Reference(SheetId Sheet, RefEnd First, RefEnd Last)
{
    /// <summary>Whether an offset that leaves the sheet comes in at the other side, as in the reference of a defined name.</summary>
    public bool Wraps { get; init; }

    /// <summary>The sheet and range as the cell <paramref name="at"/> of <paramref name="sheet"/> reads them; false when they leave the sheet.</summary>
    public bool TryResolve(SheetId sheet, CellRef at, out SheetId target, out CellRange range)
    {
        target = Sheet == SheetId.None ? sheet : Sheet;
        range = default;
        if (!TryResolve(First, at, out var first) || !TryResolve(Last, at, out var last))
        {
            return false;
        }

        range = new CellRange(
            new CellRef(Math.Min(first.Row, last.Row), Math.Min(first.Col, last.Col)),
            new CellRef(Math.Max(first.Row, last.Row), Math.Max(first.Col, last.Col)));
        return true;
    }

    private bool TryResolve(RefEnd end, CellRef at, out CellRef cell)
    {
        var row = end.FixedRow ? end.Row : at.Row + end.Row;
        var col = end.FixedColumn ? end.Col : at.Col + end.Col;
        if (Wraps)
        {
            row = (row + CellRef.MaxRows) % CellRef.MaxRows;
            col = (col + CellRef.MaxColumns) % CellRef.MaxColumns;
        }

        cell = new CellRef(row, col);
        return row is >= 0 and < CellRef.MaxRows && col is >= 0 and < CellRef.MaxColumns;
    }
}
