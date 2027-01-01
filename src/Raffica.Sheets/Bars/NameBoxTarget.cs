using System.Text;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Bars;

/// <summary>A place in a workbook. Whether its sheet can be shown is another question: it may be hidden or have no cells.</summary>
/// <param name="Sheet">The sheet.</param>
/// <param name="Range">In order, the first cell at the top left.</param>
internal readonly record struct GoToTarget(SheetId Sheet, CellRange Range);

/// <summary>
/// Reads what names a place: a cell, a range, whole columns or rows, each with or without a sheet and dollar signs, a defined name or a table. The text can come from a file.
/// </summary>
internal static class NameBoxTarget
{
    // Far more than a sheet name and a range, or a defined name, can have.
    private const int MaxLength = 1_000;

    /// <summary>The place, or null when the text names none. A name counts only when its formula is one plain range. Upper and lower case are the same.</summary>
    /// <param name="activeSheet">Where a range without a sheet is, and whose own names come first; <see cref="SheetId.None"/> for none.</param>
    public static GoToTarget? Parse(string text, WorkbookOutline outline, SheetId activeSheet)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(outline);
        if (text.Length > MaxLength)
        {
            return null;
        }

        text = text.Trim();
        if (SplitSheet(text, outline, activeSheet) is not { } found)
        {
            return null;
        }

        if (RangeOf(found.Place) is { } range)
        {
            return found.Sheet != SheetId.None ? new GoToTarget(found.Sheet, range) : null;
        }

        var name = outline.Names.FirstOrDefault(n => n.Sheet == found.Sheet && IsSame(n.Name, found.Place)) ?? outline.Names.FirstOrDefault(n => n.Sheet is null && IsSame(n.Name, found.Place));
        if (name is not null)
        {
            return name.Formula.Length <= MaxLength && SplitSheet(name.Formula, outline, name.Sheet ?? activeSheet) is { } its && its.Sheet != SheetId.None && RangeOf(its.Place) is { } named
                ? new GoToTarget(its.Sheet, named)
                : null;
        }

        return outline.Tables.FirstOrDefault(t => IsSame(t.Name, found.Place)) is { } table ? new GoToTarget(table.Sheet, table.Range) : null;
    }

    private static bool IsSame(string name, string text) => string.Equals(name, text, StringComparison.OrdinalIgnoreCase);

    /// <summary>The sheet in front of the exclamation mark, in quotes or not, and what follows; without one the sheet given. Null for a sheet that is not there.</summary>
    private static (SheetId Sheet, string Place)? SplitSheet(string text, WorkbookOutline outline, SheetId without)
    {
        string name;
        int end;
        if (text.StartsWith('\''))
        {
            // A quote in the name is written twice.
            var letters = new StringBuilder();
            for (end = 1; end < text.Length && (text[end] != '\'' || (end + 1 < text.Length && text[end + 1] == '\'')); end++)
            {
                letters.Append(text[end]);
                end += text[end] == '\'' ? 1 : 0;
            }

            name = letters.ToString();
            end++;
            if (end >= text.Length || text[end] != '!')
            {
                return null;
            }
        }
        else
        {
            end = text.IndexOf('!', StringComparison.Ordinal);
            if (end < 0)
            {
                return (without, text);
            }

            name = text[..end];
        }

        return outline.Sheets.FirstOrDefault(s => IsSame(s.Name, name)) is { } sheet ? (sheet.Id, text[(end + 1)..]) : null;
    }

    private static CellRange? RangeOf(string text)
    {
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var (from, to) = colon < 0 ? (text, text) : (text[..colon], text[(colon + 1)..]);
        if (WithoutDollars(from) is not { } first || WithoutDollars(to) is not { } last)
        {
            return null;
        }

        // Whole columns and whole rows are ranges to the end of the sheet.
        if (colon >= 0 && first.All(char.IsAsciiLetter) && last.All(char.IsAsciiLetter))
        {
            (first, last) = (first + "1", last + "1");
            return CellRange.TryParse($"{first}:{last}", out var columns) ? columns with { Last = columns.Last with { Row = CellRef.MaxRows - 1 } } : null;
        }

        if (colon >= 0 && first.All(char.IsAsciiDigit) && last.All(char.IsAsciiDigit))
        {
            return CellRange.TryParse($"A{first}:A{last}", out var rows) ? rows with { Last = rows.Last with { Col = CellRef.MaxColumns - 1 } } : null;
        }

        return CellRange.TryParse($"{first}:{last}", out var range) ? range : null;
    }

    /// <summary>One end of a range without the dollar signs in front of its letters and its digits; null when one stands elsewhere.</summary>
    private static string? WithoutDollars(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '$')
            {
                result.Append(text[i]);
                continue;
            }

            var isInFront = i == 0 || (char.IsAsciiLetter(text[i - 1]) && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]));
            if (!isInFront || i + 1 == text.Length || text[i + 1] == '$')
            {
                return null;
            }
        }

        return result.Length == 0 ? null : result.ToString();
    }
}
