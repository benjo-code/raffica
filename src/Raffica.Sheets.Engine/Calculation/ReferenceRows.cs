using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>A corner of a reference over a few rows of formulas: a fixed row, or the row of the formula and an offset.</summary>
internal readonly record struct RowCorner(bool Moves, int Value)
{
    public int At(int row) => Moves ? row + Value : Value;
}

/// <summary>
/// Rows of formulas over which both corners of a reference stay on the sheet and none comes in at its other side. From row to row a corner then stands still or goes
/// down by one, so neither the top nor the bottom of the range that is read ever goes up. The formulas that read some rows are therefore one interval.
/// </summary>
internal readonly record struct RowPiece(int First, int Last, RowCorner A, RowCorner B)
{
    /// <summary>The first row that the formulas read.</summary>
    public int Top => Math.Min(A.At(First), B.At(First));

    /// <summary>The last row that the formulas read.</summary>
    public int Bottom => Math.Max(A.At(Last), B.At(Last));

    /// <summary>The formulas that read any of the rows <paramref name="top"/> to <paramref name="bottom"/>; false when none does.</summary>
    public bool TryReaders(int top, int bottom, out int first, out int last)
    {
        // The upper corner is not below the changed rows, and the lower corner is not above them.
        first = Math.Max(First, Math.Min(From(A, top), From(B, top)));
        last = Math.Min(Last, Math.Max(UpTo(A, bottom), UpTo(B, bottom)));
        return first <= last;
    }

    // The first formula whose corner is at the row or below it.
    private static int From(RowCorner corner, int row) => corner.Moves ? row - corner.Value : corner.Value >= row ? int.MinValue : int.MaxValue;

    // The last formula whose corner is at the row or above it.
    private static int UpTo(RowCorner corner, int row) => corner.Moves ? row - corner.Value : corner.Value <= row ? int.MaxValue : int.MinValue;
}

/// <summary>What a reference reads as its formula is filled down, by the same rule as <see cref="Reference.TryResolve"/>.</summary>
internal static class ReferenceRows
{
    /// <summary>
    /// The next piece of the formula rows <paramref name="row"/> to <paramref name="last"/>, and in <paramref name="row"/> where to go on. The rows that are left out
    /// have a reference that leaves the sheet. False at the end; there are three pieces at most.
    /// </summary>
    public static bool Next(Reference reference, ref int row, int last, out RowPiece piece)
    {
        while (row <= last)
        {
            var (first, end) = (row, last);
            var isOnSheet = Corner(reference.First, reference.Wraps, first, ref end, out var a);
            isOnSheet &= Corner(reference.Last, reference.Wraps, first, ref end, out var b);
            row = end + 1;
            if (isOnSheet)
            {
                piece = new RowPiece(first, end, a, b);
                return true;
            }
        }

        piece = default;
        return false;
    }

    /// <summary>The columns that the formulas of a column read; false when the reference leaves the sheet.</summary>
    public static bool TryColumns(Reference reference, int col, out int first, out int last)
    {
        var isOnSheet = TryColumn(reference.First, reference.Wraps, col, out var a) & TryColumn(reference.Last, reference.Wraps, col, out var b);
        (first, last) = (Math.Min(a, b), Math.Max(a, b));
        return isOnSheet;
    }

    // The corner for the formula in a row and those below it, down to the row in "last" that it cuts back to where the corner still behaves the same.
    private static bool Corner(RefEnd end, bool wraps, int row, ref int last, out RowCorner corner)
    {
        if (end.FixedRow)
        {
            corner = new RowCorner(false, end.Row);
            return end.Row is >= 0 and < CellRef.MaxRows;
        }

        var at = row + end.Row;
        if (at < 0)
        {
            last = Math.Min(last, -end.Row - 1);
            corner = new RowCorner(true, end.Row + CellRef.MaxRows);
            return wraps;
        }

        if (at >= CellRef.MaxRows)
        {
            corner = new RowCorner(true, end.Row - CellRef.MaxRows);
            return wraps;
        }

        last = Math.Min(last, CellRef.MaxRows - 1 - end.Row);
        corner = new RowCorner(true, end.Row);
        return true;
    }

    private static bool TryColumn(RefEnd end, bool wraps, int col, out int column)
    {
        column = end.FixedColumn ? end.Col : col + end.Col;
        if (wraps)
        {
            column = (column + CellRef.MaxColumns) % CellRef.MaxColumns;
        }

        return column is >= 0 and < CellRef.MaxColumns;
    }
}
