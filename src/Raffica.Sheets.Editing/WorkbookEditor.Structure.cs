using Raffica.Sheets.Editing.History;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

public sealed partial class WorkbookEditor
{
    /// <summary>
    /// Inserts empty cells, whole rows or whole columns. What stood there goes down or to the right, and everything that refers to it follows: formulas, names, merged
    /// cells, rules, links, tables, filters, page breaks. New cells look like the ones above them or on their left. When something cannot follow, nothing is changed.
    /// </summary>
    /// <param name="sheet">The id of the sheet.</param>
    /// <param name="area">Where the new cells are; of whole rows or columns only these count.</param>
    /// <param name="kind">One of the four kinds that insert.</param>
    public EditOutcome Insert(SheetId sheet, CellRange area, ShiftKind kind) =>
        kind is ShiftKind.InsertRows or ShiftKind.InsertColumns or ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight
            ? MakeShift(sheet, area, kind)
            : throw new ArgumentOutOfRangeException(nameof(kind));

    /// <summary>
    /// Deletes cells, whole rows or whole columns, and moves what is below or on the right of them. A formula that reads a deleted cell shows <c>#REF!</c>, and an undo
    /// brings it back. Rows that a filter hides are not deleted with those around them, which is refused with <see cref="EditRefusal.HiddenByFilter"/>. Otherwise as
    /// <see cref="Insert"/>.
    /// </summary>
    /// <param name="sheet">The id of the sheet.</param>
    /// <param name="area">The cells that go; of whole rows or columns only these count.</param>
    /// <param name="kind">One of the four kinds that delete.</param>
    public EditOutcome Delete(SheetId sheet, CellRange area, ShiftKind kind) =>
        kind is ShiftKind.DeleteRows or ShiftKind.DeleteColumns or ShiftKind.DeleteCellsUp or ShiftKind.DeleteCellsLeft
            ? MakeShift(sheet, area, kind)
            : throw new ArgumentOutOfRangeException(nameof(kind));

    /// <summary>Hides whole rows or columns, or shows them again. Hidden rows are left out by some functions, SUBTOTAL for example.</summary>
    /// <param name="sheet">The id of the sheet.</param>
    /// <param name="first">The first row or column.</param>
    /// <param name="count">How many.</param>
    /// <param name="rows">Whether these are rows, and not columns.</param>
    /// <param name="hidden">Whether they are hidden afterwards.</param>
    public EditOutcome SetHidden(SheetId sheet, int first, int count, bool rows, bool hidden)
    {
        var limit = rows ? CellRef.MaxRows : CellRef.MaxColumns;
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, limit - first);
        var range = rows
            ? new CellRange(new CellRef(first, 0), new CellRef(first + count - 1, CellRef.MaxColumns - 1))
            : new CellRange(new CellRef(0, first), new CellRef(CellRef.MaxRows - 1, first + count - 1));
        var worksheet = SheetAt(sheet, range);
        return !worksheet.IsLoaded ? EditOutcome.Refused(EditRefusal.SheetNotLoaded)

            // A row that is hidden counts as a cell of the file.
            : rows && hidden && !HasRoom(worksheet, range, count, 0) ? EditOutcome.Refused(EditRefusal.TooLarge)
            : Edit([(sheet, range)], [sheet], () =>
            {
                if (rows)
                {
                    worksheet.HideRows(first, count, hidden);
                }
                else
                {
                    worksheet.HideColumns(first, count, hidden, DefaultWidth(worksheet));
                }
            });
    }

    /// <summary>
    /// Moves cells to another place, where they replace what is there. What refers to them follows, wherever it is, and formulas among them go on reading the same cells.
    /// Whole rows and columns take along what they have of their own. When something cannot follow, nothing is changed.
    /// </summary>
    /// <param name="sheet">The id of the sheet with the cells.</param>
    /// <param name="source">The cells.</param>
    /// <param name="toSheet">The id of the sheet they go to, which may be the same.</param>
    /// <param name="to">Where the first of them goes.</param>
    public EditOutcome Move(SheetId sheet, CellRange source, SheetId toSheet, CellRef to)
    {
        SheetAt(sheet, source);
        var target = SheetAt(toSheet, new CellRange(to, to));
        if (source.Rows > CellRef.MaxRows - to.Row || source.Columns > CellRef.MaxColumns - to.Col)
        {
            return EditOutcome.Refused(EditRefusal.TooLarge);
        }

        if (toSheet == sheet && to == source.First)
        {
            return EditOutcome.Refused(EditRefusal.Nothing);
        }

        var shift = new Shift(sheet, ShiftKind.Move, source, toSheet, to);
        var plan = new MovePlan(workbook, shift);
        if (plan.Make() is { IsRefused: true } refusal)
        {
            return EditOutcome.Refused(refusal);
        }

        var (cells, blocks) = plan.Room();
        var moved = Moved(shift, new Shift(toSheet, ShiftKind.Move, plan.Target, sheet, source.First), plan.Told);
        return !HasRoom(target, plan.Target, cells, Math.Min(blocks, BlocksOf(plan.Target))) ? EditOutcome.Refused(EditRefusal.TooLarge)
            : AskFile(moved) is { IsRefused: true } reason ? EditOutcome.Refused(reason)
            : Edit([(sheet, source), (toSheet, plan.Target)], plan.Sheets, plan.Apply, moved);
    }

    private EditOutcome MakeShift(SheetId sheet, CellRange area, ShiftKind kind)
    {
        var worksheet = SheetAt(sheet, area);
        var shift = new Shift(sheet, kind, area);
        var places = new ShiftPlaces(shift);
        if (!worksheet.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        // Excel deletes the rows around them only.
        if (kind is ShiftKind.DeleteRows or ShiftKind.DeleteCellsUp or ShiftKind.DeleteCellsLeft && FilteredRows.AreIn(worksheet, area))
        {
            return EditOutcome.Refused(EditRefusal.HiddenByFilter);
        }

        var plan = new ShiftPlan(workbook, shift);
        if (plan.Make() is { IsRefused: true } refusal)
        {
            return EditOutcome.Refused(refusal);
        }

        var (cells, blocks) = plan.Room();
        var moved = Moved(shift, ShiftPlaces.Inverse(shift), plan.Told);
        return !HasRoom(worksheet, places.Region, cells, blocks) ? EditOutcome.Refused(EditRefusal.TooLarge)
            : AskFile(moved) is { IsRefused: true } reason ? EditOutcome.Refused(reason)
            : Edit([(sheet, places.Area)], plan.Sheets, plan.Apply, moved);
    }

    // Notes, pictures and charts of the file. What cannot be saved afterwards is not done: once its step has left the history, nothing would bring the work into a file.
    private Reason AskFile(MovedCells moved)
    {
        try
        {
            return workbook.ObstacleTo?.Invoke(moved.Done) ?? MoveObstacle.None;
        }
        catch (IOException)
        {
            return EditRefusal.FileNotReadable;
        }
    }

    /// <summary>
    /// A shift and what takes it back, also for the parts of a file that the model does not hold. In their formulas a range is always meant as a whole.
    /// </summary>
    private MovedCells Moved(Shift shift, Shift back, IReadOnlyList<(SheetId Sheet, CellRange Range)> told)
    {
        var edit = new object();
        return new MovedCells(Recorded(shift), Recorded(back), told);

        RecordedShift Recorded(Shift each)
        {
            var names = ReferenceRewrite.SheetsOf(each, workbook);
            return new RecordedShift(
                each,
                (text, home) =>
                {
                    var references = new List<Token>();
                    return FormulaFollower.TryReferences(text, references) && (home is not null || references.TrueForAll(reference => reference.Sheet is not null))
                        && ReferenceRewrite.TryRewrite(text, home ?? SheetId.None, each, names, out var now) ? now : null;
                },
                edit);
        }
    }
}
