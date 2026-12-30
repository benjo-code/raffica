namespace Raffica.Sheets.Editing;

/// <summary>Why an edit was not made. Whenever it is not <see cref="None"/>, nothing has changed.</summary>
public enum EditRefusal
{
    /// <summary>The edit was made.</summary>
    None,

    /// <summary>The edit would change a part of the range of an array formula, or of a data table.</summary>
    PartOfArray,

    /// <summary>A sheet the edit has to change is not read to its end, or holds no cells.</summary>
    SheetNotLoaded,

    /// <summary>A sheet has formulas the model has no text for, so their references cannot be followed.</summary>
    LostFormulas,

    /// <summary>What undoing the edit takes is more than the history may hold. With <see cref="EditOptions.AllowUnrecorded"/> it is made and the history is emptied.</summary>
    DoesNotFitHistory,

    /// <summary>Cells with something in them would leave the sheet.</summary>
    WouldPushCellsOff,

    /// <summary>The edit would cut a merged range in two.</summary>
    SplitsMerge,

    /// <summary>The edit would cut a table in two.</summary>
    SplitsTable,

    /// <summary>
    /// The edit would change the header of a table, which is the name of a column too, to something that is no name for it or that a formula reading the column cannot
    /// follow.
    /// </summary>
    TableHeader,

    /// <summary>
    /// The edit would put a number, a logical value or an error into the row of totals of a table where the column has no function: Excel does not open such a file. Excel
    /// itself makes a text of it. Also for any edit of these cells when Sheets cannot read what the table says of its columns.
    /// </summary>
    TableTotals,

    /// <summary>
    /// The sheet holds something with positions that cannot be moved, or cut: formats are not cleared where a newer rule, validation or data bar of Excel applies, whose
    /// ranges Sheets keeps as they are. Also for what would mean something else at its new place, such as a formula with a name that is limited to a sheet, and for notes,
    /// pictures, charts and controls of the file that cannot follow: a picture that would lose all of its rows, one of a fixed size among them, a note that would leave its
    /// sheet, the categories of a chart whose cells would all be gone. <see cref="EditOutcome.Obstacle"/> says which kind of thing it is.
    /// </summary>
    CannotMove,

    /// <summary>
    /// The file of the workbook cannot be read, so nobody can say whether its notes, pictures and charts can follow the cells. It could not be saved either. Nothing in the
    /// workbook is in the way: the same edit can be made when the file is there again.
    /// </summary>
    FileNotReadable,

    /// <summary>
    /// More than a cell, a sheet or a file can hold. Also when a sheet has no ids left for its formulas, after thousands of shifts that wrote nearly all of a large sheet
    /// anew; that ends when the file is saved and opened again.
    /// </summary>
    TooLarge,

    /// <summary>The formula cannot be read.</summary>
    BadFormula,

    /// <summary>Values are copied of formulas whose results are not calculated, or cannot be: they would stay wrong for good.</summary>
    NotCalculated,

    /// <summary>
    /// Rows that a filter hides are among those that are copied, filled several times or deleted, or among more than can be left out when others are formatted. Excel
    /// passes over them.
    /// </summary>
    HiddenByFilter,

    /// <summary>
    /// Only a part of the file is there, because it has more rows than a sheet: a save would lose the rest. The editor does not ask, whoever opened the file does.
    /// </summary>
    Truncated,

    /// <summary>There is nothing to change: the cells are like that already, or there is no step to undo or redo.</summary>
    Nothing,
}
