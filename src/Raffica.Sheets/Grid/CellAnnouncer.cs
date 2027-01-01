using System.Globalization;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What a screen reader says after a move: the cell with its value and its kind, or the corners of the range with its size. The view draws its cells itself, so no control holds them.</summary>
internal static class CellAnnouncer
{
    /// <summary>The most characters of one announcement. A longer value is cut, because the reader cannot be stopped by the next key in every program.</summary>
    public const int MaxLength = 500;

    /// <param name="before">What was selected before the move: a move of the input inside the same ranges says the cell and not the range again.</param>
    /// <param name="hasFormula">Whether the cell that has the input holds a formula.</param>
    /// <param name="instead">What that cell shows in the place of its value, null for the value.</param>
    /// <param name="isOld">Whether its value is not the one it should be, or not yet.</param>
    public static string Describe(GridSheet sheet, CellStyles styles, GridSelection before, GridSelection after, bool hasFormula, string? instead = null, bool isOld = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(styles);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var isInside = before.Input != after.Input && before.Primary == after.Primary && before.Others.SequenceEqual(after.Others);
        var old = isOld ? ", " + SheetsStrings.AnnounceNotCurrent : string.Empty;
        if (isInside)
        {
            return OfCell(sheet, styles, after.Input, hasFormula, instead, old);
        }

        var ranges = after.Others.Count == 0 ? string.Empty : ", " + SheetsStrings.Fill(SheetsStrings.AnnounceRanges, Number(after.Others.Count + 1));
        return after.IsOneCell(sheet) ? OfCell(sheet, styles, after.Input, hasFormula, instead, old + ranges) : OfRange(after.Primary) + ranges;
    }

    private static string OfRange(CellRange range)
    {
        var (rows, columns) = (range.Last.Row - range.First.Row + 1, range.Last.Col - range.First.Col + 1);
        var corners = SheetsStrings.Fill(SheetsStrings.AnnounceRange, range.First).Replace("{1}", range.Last.ToString(), StringComparison.Ordinal);
        return string.Join(
            ", ",
            corners,
            rows == 1 ? SheetsStrings.AnnounceOneRow : SheetsStrings.Fill(SheetsStrings.AnnounceRows, Number(rows)),
            columns == 1 ? SheetsStrings.AnnounceOneColumn : SheetsStrings.Fill(SheetsStrings.AnnounceColumns, Number(columns)));
    }

    private static string OfCell(GridSheet sheet, CellStyles styles, CellRef cell, bool hasFormula, string? instead, string end)
    {
        if (!sheet.IsComplete && cell.Row >= sheet.LoadedRows)
        {
            return $"{cell}, {SheetsStrings.AnnounceLoading}{end}";
        }

        var value = sheet.Cells.Get(cell.Row, cell.Col);
        var format = styles.Look(sheet.Cells.Style(cell.Row, cell.Col)).Format;
        var context = new FormatContext(sheet.Date1904, styles.Culture);
        var shown = instead ?? (format.Format(value, context) is { IsOverflow: false } text ? text.Text : format.EditText(value.Number, context));
        end = (hasFormula ? ", " + SheetsStrings.AnnounceFormula : string.Empty)
            + (value.Kind != CellKind.Number ? string.Empty
                : format.KindOf(value.Number) switch
                {
                    NumberKind.Date => ", " + SheetsStrings.AnnounceDate,
                    NumberKind.Percentage => ", " + SheetsStrings.AnnouncePercent,
                    _ => string.Empty,
                })
            + end;
        var start = $"{cell}, ";
        shown = CellContent.OneLine(shown).Trim();
        return start
            + (shown.Length > 0 ? CellContent.Cut(shown, MaxLength - start.Length - end.Length)
                : value.Kind == CellKind.Empty && !hasFormula ? SheetsStrings.AnnounceEmpty
                : SheetsStrings.AnnounceShowsNothing)
            + end;
    }

    private static string Number(int count) => count.ToString("N0", SheetsStrings.Culture ?? CultureInfo.CurrentUICulture);
}
