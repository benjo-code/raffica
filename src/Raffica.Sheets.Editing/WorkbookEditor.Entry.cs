using System.Globalization;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

public sealed partial class WorkbookEditor
{
    // As many as the cells of a pasted text may be formulas.
    private const int MostEntered = 2_000_000;

    /// <summary>
    /// Enters what a user typed into a cell: a value, with the number format that shows it as it was typed when the cell has the General one, or a formula. See
    /// <see cref="EntryParser.Parse"/>. An empty text empties the cell. A formula whose result Excel would spill gives one value here.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="at">The cell.</param>
    /// <param name="typed">What was typed.</param>
    /// <param name="culture">How numbers and dates are written.</param>
    public EditOutcome Enter(SheetId sheet, CellRef at, string typed, CultureInfo culture)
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
    /// Enters one typed text into every cell of some ranges as one step (Ctrl+Enter). Each cell reads it with the format it has, and a formula follows from
    /// <paramref name="at"/>. Cells under a merged one and rows that a filter hides are left out. More than 2,000,000 cells are refused.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="ranges">The ranges; they may overlap.</param>
    /// <param name="at">The cell the text was typed in.</param>
    /// <param name="typed">What was typed.</param>
    /// <param name="culture">How numbers and dates are written.</param>
    public EditOutcome Enter(SheetId sheet, IReadOnlyList<CellRange> ranges, CellRef at, string typed, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(culture);
        if (ranges.Count == 0)
        {
            throw new ArgumentException("No range.", nameof(ranges));
        }

        if (ranges is [{ } only] && only.First == only.Last && only.First == at)
        {
            return Enter(sheet, at, typed, culture);
        }

        var worksheet = SheetAt(sheet, new CellRange(at, at));
        foreach (var range in ranges)
        {
            SheetAt(sheet, range);
        }

        if (!worksheet.IsLoaded)
        {
            return EditOutcome.Refused(EditRefusal.SheetNotLoaded);
        }

        // Counted before anything goes through the cells: whole columns are a million each.
        var count = ranges.Sum(range => (long)range.Rows * range.Columns);
        var refusal = count > MostEntered ? EditRefusal.TooLarge
            : ranges.Select(range => RefusalForContents(worksheet, range)).FirstOrDefault(each => each != EditRefusal.None);
        if (refusal != EditRefusal.None)
        {
            return EditOutcome.Refused(refusal);
        }

        var around = new CellRange(
            new CellRef(ranges.Min(range => range.First.Row), ranges.Min(range => range.First.Col)),
            new CellRef(ranges.Max(range => range.Last.Row), ranges.Max(range => range.Last.Col)));
        var isCovered = CoveredIn(worksheet, around);
        var parts = ranges.Select(range => (Range: range, Unseen: FilteredRows.Unseen(worksheet, range))).ToList();
        if (parts.Exists(part => part.Unseen.Count > 0 && worksheet.ArrayRanges().Any(array => array.Range.Overlaps(part.Range))))
        {
            return EditOutcome.Refused(EditRefusal.PartOfArray);
        }

        if (typed.Length > 0 && !HasRoom(worksheet, around, count, ranges.Sum(BlocksOf)))
        {
            return EditOutcome.Refused(EditRefusal.TooLarge);
        }

        return WithStyles(() =>
        {
            var reader = new PastedText(workbook, worksheet, culture);
            var filled = new List<(CellRange Range, List<(CellRef At, CellValue Value, string? Formula, int? Style)> Entries, Func<CellRef, bool> IsLeftOut)>();
            foreach (var (range, unseen) in parts)
            {
                bool IsLeftOut(CellRef cell) => unseen.Contains(cell.Row) || isCovered(cell);
                if (reader.ReadTyped(CellsOf(range).Where(cell => !IsLeftOut(cell)), at, typed, out var entries) is var problem and not EditRefusal.None)
                {
                    return EditOutcome.Refused(problem);
                }

                filled.Add((range, entries, IsLeftOut));
            }

            var outcome = Edit([.. ranges.Select(range => (sheet, range))], [sheet], () => filled.ForEach(part => worksheet.PutEntries(part.Range, part.Entries, part.IsLeftOut)));
            return outcome with { KeptAsText = outcome.IsDone && reader.HasKeptText };
        });

        static IEnumerable<CellRef> CellsOf(CellRange range) =>
            Enumerable.Range(range.First.Row, range.Rows).SelectMany(row => Enumerable.Range(range.First.Col, range.Columns), (row, col) => new CellRef(row, col));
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
    public EditOutcome EnterNumber(SheetId sheet, CellRef at, string typed, CultureInfo culture)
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

    private EditOutcome SetTyped(SheetId sheet, CellRef at, CellValue value, int style, string? code)
    {
        // Without room for one more format a number goes in with the mark of a quoted text, which says nothing there.
        var losesQuote = value.Kind is not (CellKind.Text or CellKind.Empty) && EntryStyles.IsQuoted(workbook.Styles, style)
            && (workbook.Styles.CellFormats.Count < SheetLimits.MaxCellFormats || EntryStyles.Find(workbook.Styles, style, null) is not null);
        return code is not null || losesQuote ? SetWithFormat(sheet, at, value, style, code) : SetValues(sheet, at, new[,] { { value } });
    }

    /// <summary>Puts a value that is no text into a cell and gives it the style for that and a number format, as one step. When that is refused, the formats are as they were too.</summary>
    private EditOutcome SetWithFormat(SheetId sheet, CellRef at, CellValue value, int style, string? code)
    {
        var (worksheet, range, styles) = (workbook.Sheet(sheet), new CellRange(at, at), workbook.Styles);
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
