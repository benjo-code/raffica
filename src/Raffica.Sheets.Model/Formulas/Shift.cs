namespace Raffica.Sheets.Model;

/// <summary>What happens to cells that are inserted, deleted or moved.</summary>
public enum ShiftKind
{
    /// <summary>Whole rows come in where the area is; only the rows of the area count.</summary>
    InsertRows,

    /// <summary>The whole rows of the area go; only the rows of the area count.</summary>
    DeleteRows,

    /// <summary>Whole columns come in where the area is; only the columns of the area count.</summary>
    InsertColumns,

    /// <summary>The whole columns of the area go; only the columns of the area count.</summary>
    DeleteColumns,

    /// <summary>Empty cells come in at the area; what stood there and below it moves down.</summary>
    InsertCellsDown,

    /// <summary>Empty cells come in at the area; what stood there and right of it moves right.</summary>
    InsertCellsRight,

    /// <summary>The cells of the area go; what is below moves up.</summary>
    DeleteCellsUp,

    /// <summary>The cells of the area go; what is right of it moves left.</summary>
    DeleteCellsLeft,

    /// <summary>The cells of the area move to another place and replace what is there.</summary>
    Move,
}

/// <summary>
/// One insertion, deletion or move of cells: what references to them, and a file that is saved, have to follow. <paramref name="Sheet"/> is the sheet of
/// <paramref name="Area"/>, whose size is what is inserted, deleted or moved. Only a <see cref="ShiftKind.Move"/> uses the two others: <paramref name="ToSheet"/> is
/// the sheet it goes to, <see cref="SheetId.None"/> for the same one, and <paramref name="To"/> the first cell there.
/// </summary>
public readonly record struct Shift(SheetId Sheet, ShiftKind Kind, CellRange Area, SheetId ToSheet = default, CellRef To = default);
