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
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="area">Where the new cells are; of whole rows or columns only these count.</param>
    /// <param name="kind">One of the four kinds that insert.</param>
    public EditOutcome Insert(int sheet, CellRange area, ShiftKind kind) =>
        kind is ShiftKind.InsertRows or ShiftKind.InsertColumns or ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight
            ? MakeShift(sheet, area, kind)
            : throw new ArgumentOutOfRangeException(nameof(kind));

    /// <summary>
    /// Deletes cells, whole rows or whole columns, and moves what is below or on the right of them. A formula that reads a deleted cell shows <c>#REF!</c>, and an undo
    /// brings it back. Otherwise as <see cref="Insert"/>.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="area">The cells that go; of whole rows or columns only these count.</param>
    /// <param name="kind">One of the four kinds that delete.</param>
    public EditOutcome Delete(int sheet, CellRange area, ShiftKind kind) =>
        kind is ShiftKind.DeleteRows or ShiftKind.DeleteColumns or ShiftKind.DeleteCellsUp or ShiftKind.DeleteCellsLeft
            ? MakeShift(sheet, area, kind)
            : throw new ArgumentOutOfRangeException(nameof(kind));

    /// <summary>Hides whole rows or columns, or shows them again. Hidden rows are left out by some functions, SUBTOTAL for example.</summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="first">The first row or column.</param>
    /// <param name="count">How many.</param>
    /// <param name="rows">Whether these are rows, and not columns.</param>
    /// <param name="hidden">Whether they are hidden afterwards.</param>
    public EditOutcome SetHidden(int sheet, int first, int count, bool rows, bool hidden)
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

    private EditOutcome MakeShift(int sheet, CellRange area, ShiftKind kind)
    {
        var worksheet = SheetAt(sheet, area);
        var shift = new Shift(sheet, kind, area);
        var places = new ShiftPlaces(shift);
        if (!worksheet.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        var plan = new ShiftPlan(workbook, shift);
        if (plan.Make() is var refusal and not EditRefusal.None)
        {
            return EditOutcome.Refused(refusal);
        }

        var (cells, blocks) = plan.Room();
        return !HasRoom(worksheet, places.Region, cells, blocks) ? EditOutcome.Refused(EditRefusal.TooLarge)
            : Edit([(sheet, places.Area)], plan.Sheets, plan.Apply, new MovedCells(Recorded(shift), Recorded(ShiftPlaces.Inverse(shift)), plan.Told));
    }

    /// <summary>A shift for the parts of a file that the model does not hold. Their formulas name the sheet of every reference, as names do.</summary>
    private RecordedShift Recorded(Shift shift) => new(shift, text => ReferenceRewrite.TryRewriteName(text, null, shift, workbook, out var now) ? now : null);
}
