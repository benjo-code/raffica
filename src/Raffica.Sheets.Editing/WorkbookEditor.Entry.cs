using System.Globalization;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

public sealed partial class WorkbookEditor
{
    /// <summary>
    /// Enters what a user typed into a cell: a value, with the number format that shows it as it was typed when the cell has the General one, or a formula. See
    /// <see cref="EntryParser.Parse"/>. An empty text empties the cell. A formula whose result Excel would spill gives one value here.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="at">The cell.</param>
    /// <param name="typed">What was typed.</param>
    /// <param name="culture">How numbers and dates are written.</param>
    public EditOutcome Enter(int sheet, CellRef at, string typed, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(culture);
        var worksheet = SheetAt(sheet, new CellRange(at, at));
        if (!worksheet.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        var style = worksheet.ShownStyle(at);
        var entry = EntryParser.Parse(typed, culture, EntryStyles.FormatOf(workbook.Styles, style, culture), workbook.Date1904);
        if (entry.Problem != FormulaProblem.None)
        {
            return EditOutcome.Refused(entry.Problem == FormulaProblem.TooLong ? EditRefusal.TooLarge : EditRefusal.BadFormula);
        }

        if (entry.Formula is { } formula)
        {
            return TypedReferences.CanBeWritten(formula, workbook) ? SetFormula(sheet, at, formula) : EditOutcome.Refused(EditRefusal.BadFormula);
        }

        var outcome = SetTyped(sheet, at, entry.Value, style, entry.NumberFormatCode);
        return outcome with { KeptAsText = outcome.IsDone && entry.KeptAsText };
    }

    /// <summary>
    /// Puts the number in that was typed, for a user who was told that the text was kept (<see cref="EditOutcome.KeptAsText"/>) and wants the number: 443 for "0443". The cell
    /// keeps its number format, so it shows the number in another way than it was typed. <see cref="EditRefusal.Nothing"/> when the text is not written as a number: a word, a
    /// date or a time, a number with more digits than Excel keeps; and in a cell with the format for texts.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="at">The cell.</param>
    /// <param name="typed">What was typed.</param>
    /// <param name="culture">How numbers are written.</param>
    public EditOutcome EnterNumber(int sheet, CellRef at, string typed, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(culture);
        var worksheet = SheetAt(sheet, new CellRange(at, at));
        if (!worksheet.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        var style = worksheet.ShownStyle(at);
        return EntryParser.TryNumber(typed, culture, out var number) && !EntryStyles.FormatOf(workbook.Styles, style, culture).IsText
            ? SetTyped(sheet, at, CellValue.Num(number), style, null)
            : EditOutcome.Refused(EditRefusal.Nothing);
    }

    private EditOutcome SetTyped(int sheet, CellRef at, CellValue value, int style, string? code)
    {
        // Without room for one more format a number goes in with the mark of a quoted text, which says nothing there.
        var losesQuote = value.Kind is not (CellKind.Text or CellKind.Empty) && EntryStyles.IsQuoted(workbook.Styles, style)
            && (workbook.Styles.CellFormats.Count < SheetLimits.MaxCellFormats || EntryStyles.Find(workbook.Styles, style, null) is not null);
        return code is not null || losesQuote ? SetWithFormat(sheet, at, value, style, code) : SetValues(sheet, at, new[,] { { value } });
    }

    /// <summary>Puts a value that is no text into a cell and gives it the style for that and a number format, as one step. When that is refused, the formats are as they were too.</summary>
    private EditOutcome SetWithFormat(int sheet, CellRef at, CellValue value, int style, string? code)
    {
        var (worksheet, range, styles) = (workbook.Sheets[sheet], new CellRange(at, at), workbook.Styles);
        var found = EntryStyles.Find(styles, style, code);

        // A table without an entry gets the default one too.
        var refusal = RefusalForContents(worksheet, range) is var contents and not EditRefusal.None ? contents
            : CoveredIn(worksheet, range)(at) ? EditRefusal.Nothing
            : !HasRoom(worksheet, range, 1, 1) || (found is null && Math.Max(styles.CellFormats.Count, 1) >= SheetLimits.MaxCellFormats) ? EditRefusal.TooLarge
            : EditRefusal.None;
        if (refusal != EditRefusal.None)
        {
            return EditOutcome.Refused(refusal);
        }

        var marks = styles.Mark();
        var isDone = false;
        try
        {
            var shown = found ?? EntryStyles.Add(styles, style, code);
            var outcome = Edit([(sheet, range)], [sheet], () =>
            {
                worksheet.PutValues(at, new[,] { { value } }, _ => false);
                worksheet.PutStyle(range, shown, DefaultWidth(worksheet));
            });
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
