using System.Globalization;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Editing.Fill;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

public sealed partial class WorkbookEditor
{
    /// <summary>Pastes cells once, from a cell on. See <see cref="Paste(int, CellRange, CellFragment, PasteWhat)"/>.</summary>
    public EditOutcome Paste(SheetId sheet, CellRef at, CellFragment fragment, PasteWhat what) => Paste(sheet, new CellRange(at, at), fragment, what);

    /// <summary>
    /// Pastes cells that were copied, from this workbook or from another one, as <see cref="Copy"/> does. Within the workbook they keep their styles; another one gets those it
    /// has not. What would mean something else in another workbook is refused with <see cref="EditRefusal.CannotMove"/>: formulas with names, other sheets, tables or other
    /// workbooks, results that spill, and dates when the days of the two count from different years. Their values can still be pasted, but for the dates. Colour rules, links
    /// and what else a fragment does not hold are named in <see cref="EditOutcome.LeftOut"/>.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="target">Where they go: a cell, or cells that are filled with copies.</param>
    /// <param name="fragment">The cells.</param>
    /// <param name="what">What of them.</param>
    public EditOutcome Paste(SheetId sheet, CellRange target, CellFragment fragment, PasteWhat what)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        if (!Enum.IsDefined(what))
        {
            throw new ArgumentOutOfRangeException(nameof(what));
        }

        var to = SheetAt(sheet, target);
        if (!to.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        target = WholeTarget(to, target);
        var isValueOnly = TakesValueOnly(fragment.Range, fragment.Merges, to, target, what);
        if ((isValueOnly ? ValueTiling(fragment.Range, target) : TilingOf(fragment.Range, target, what)) is not { } tiling)
        {
            return EditOutcome.Refused(EditRefusal.TooLarge);
        }

        what = isValueOnly ? PasteWhat.Values : what;

        // Styles are added before the cells are looked at that need them.
        return WithStyles(() =>
        {
            var cells = new FragmentSource(fragment, workbook, to, what);
            var refusal = cells.Make(out var source);
            var outcome = refusal.IsRefused ? EditOutcome.Refused(refusal) : MakeCopy(source!, to, tiling, tiling.Target, what);
            return outcome.Refusal is EditRefusal.None or EditRefusal.Nothing ? outcome with { LeftOut = cells.LeftOut } : outcome;
        });
    }

    /// <summary>
    /// Pastes a text: a tab goes to the next cell and a line break to the next row (see <see cref="TabText.Read"/>). Each field is read as if it was typed
    /// (<see cref="EntryParser.Parse"/>), with two exceptions: an apostrophe at the start is a character, and a formula that cannot be read is a text. An empty field empties
    /// its cell; cells beside the end of a shorter line stay as they are. A field with something in it that would come under merged cells, where nobody sees it, is refused with
    /// <see cref="EditRefusal.SplitsMerge"/>.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="at">The cell of the first field.</param>
    /// <param name="text">The text.</param>
    /// <param name="culture">How numbers and dates are written.</param>
    public EditOutcome PasteText(SheetId sheet, CellRef at, string text, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(culture);
        var worksheet = SheetAt(sheet, new CellRange(at, at));
        if (!worksheet.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        var (widths, fields) = (new List<int>(), new List<(CellRef At, string Text)>());
        foreach (var (row, column, field) in TabText.Fields(text))
        {
            if (row >= CellRef.MaxRows - at.Row || column >= CellRef.MaxColumns - at.Col || field.Length > SheetLimits.MaxText)
            {
                return EditOutcome.Refused(EditRefusal.TooLarge);
            }

            if (column == 0)
            {
                widths.Add(0);
            }

            widths[row] = column + 1;
            if (field.Length > 0)
            {
                fields.Add((new CellRef(at.Row + row, at.Col + column), field));
            }
        }

        if (widths.Count == 0)
        {
            return EditOutcome.Refused(EditRefusal.Nothing);
        }

        var range = new CellRange(at, new CellRef(at.Row + widths.Count - 1, at.Col + widths.Max() - 1));
        var isCovered = CoveredIn(worksheet, range);
        bool IsLeftOut(CellRef cell) => cell.Col - at.Col >= widths[cell.Row - at.Row] || isCovered(cell);

        // Excel takes merged cells apart when a text is larger than they are. Into rows that a filter hides it writes as into all others.
        var refusal = RefusalForContents(worksheet, range) is var contents and not EditRefusal.None ? contents
            : LeavesPartOfArray(worksheet, range, widths) ? EditRefusal.PartOfArray
            : fields.Exists(field => isCovered(field.At)) ? EditRefusal.SplitsMerge
            : !HasRoom(worksheet, range, fields.Count, Math.Min(fields.Count, BlocksOf(range))) ? EditRefusal.TooLarge
            : EditRefusal.None;
        if (refusal != EditRefusal.None)
        {
            return EditOutcome.Refused(refusal);
        }

        return WithStyles(() =>
        {
            var reader = new PastedText(workbook, worksheet, culture);
            var outcome = reader.TryRead(fields, out var entries)
                ? Edit([(sheet, range)], [sheet], () => worksheet.PutEntries(range, entries, IsLeftOut))
                : EditOutcome.Refused(EditRefusal.TooLarge);
            return outcome with { KeptAsText = outcome.IsDone && reader.HasKeptText };
        });
    }

    /// <summary>Whether a line ends beside a cell of an array formula that the range has, so that this cell would stay while others go.</summary>
    private static bool LeavesPartOfArray(Worksheet sheet, CellRange range, List<int> widths)
    {
        foreach (var (_, array) in widths.TrueForAll(width => width == range.Columns) ? [] : sheet.ArrayRanges())
        {
            if (Rectangles.Common(array, range) is { } part
                && widths.GetRange(part.First.Row - range.First.Row, part.Rows).Exists(width => width <= part.Last.Col - range.First.Col))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Makes an edit that adds styles before it is asked whether it can be made. When it is refused, they are as they were.</summary>
    private EditOutcome WithStyles(Func<EditOutcome> edit)
    {
        var (styles, isDone) = (workbook.Styles, false);
        var marks = styles.Mark();
        try
        {
            var outcome = edit();
            isDone = outcome.IsDone;
            return outcome;
        }
        finally
        {
            if (!isDone)
            {
                styles.Revert(marks);
            }
        }
    }
}
