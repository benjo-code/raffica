using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// What a press and a drag of the pointer make of a selection, as in Excel. A range of cells takes in whole merges. A header selects its whole row or column and no other
/// one, also when a merge reaches out of it, and the edge of a header counts as the header.
/// </summary>
public static class GridPointer
{
    /// <summary>
    /// A press on a cell, a header or the corner. With <paramref name="shift"/> the range extends from the cell it was begun in, with
    /// <paramref name="control"/> another range is added to the selected ones. A press on nothing leaves the selection.
    /// </summary>
    public static GridSelection Press(GridSheet sheet, GridSelection selection, GridHit hit, bool shift, bool control)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(selection);
        if (hit.Kind == GridHitKind.None)
        {
            return selection;
        }

        if (hit.Kind == GridHitKind.Corner)
        {
            return GridNavigator.Move(sheet, selection, NavigationKey.SelectAll, shift: false, control: false, pageRows: 0);
        }

        if (shift)
        {
            return Drag(sheet, selection, hit.Kind, hit.Cell);
        }

        IReadOnlyList<CellRange> others = control ? [.. selection.Others, selection.Primary] : [];
        if (IsColumns(hit.Kind) is { } isColumns)
        {
            // The input goes to the first shown cell of the line.
            var across = new GridLines(sheet, isRows: isColumns);
            var first = Math.Max(0, across.Near(0));
            var cell = isColumns ? hit.Cell with { Row = first } : hit.Cell with { Col = first };
            return Lines(cell, cell, isColumns, others);
        }

        var start = sheet.MergeAt(hit.Cell)?.First ?? hit.Cell;
        return GridNavigator.Select(SelectionGrowth.OverMerges(sheet, new CellRange(start, start)), start, start, others);
    }

    /// <summary>
    /// The pointer moved with the button down: the range that is dragged goes from the cell it was begun in to what is under the pointer now, the other ranges
    /// stay. <paramref name="pressed"/> says what the button went down on, so that rows stay rows and columns stay columns.
    /// </summary>
    public static GridSelection Drag(GridSheet sheet, GridSelection selection, GridHitKind pressed, CellRef over)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(selection);
        if (pressed is GridHitKind.None or GridHitKind.Corner)
        {
            return selection;
        }

        var state = GridNavigator.State.Of(sheet, selection);
        if (IsColumns(pressed) is { } isColumns)
        {
            var to = isColumns ? state.Cell with { Col = over.Col } : state.Cell with { Row = over.Row };
            return Lines(state.Cell, to, isColumns, state.Others);
        }

        return GridNavigator.Extend(sheet, state, over, keepsRows: false, keepsColumns: false);
    }

    /// <summary>Whether a hit is on the header of a column or of a row; null for neither.</summary>
    private static bool? IsColumns(GridHitKind kind) => kind switch
    {
        GridHitKind.ColumnHeader or GridHitKind.ColumnEdge => true,
        GridHitKind.RowHeader or GridHitKind.RowEdge => false,
        _ => null,
    };

    /// <summary>
    /// The whole columns or rows from the line of one cell to the line of another, beside ranges that stay as they are. They cut the merges that reach out of
    /// them, as in Excel; only the keys (<see cref="GridNavigator"/>) take those in.
    /// </summary>
    private static GridSelection Lines(CellRef cell, CellRef to, bool isColumns, IReadOnlyList<CellRange> others)
    {
        var range = SelectionGrowth.Around(new CellRange(cell, cell), new CellRange(to, to));
        return GridNavigator.Select(GridNavigator.WholeLines(range, isColumns), cell, GridNavigator.LineEnd(to, isColumns), others);
    }
}
