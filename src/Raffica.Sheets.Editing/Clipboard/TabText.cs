using System.Globalization;
using System.Text;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>Cells as plain text: a tab between two of them and a line for each row, as Excel and other programs read and write it.</summary>
public static class TabText
{
    /// <summary>The most characters of a text that is written. It can be so large only for a range with millions of cells.</summary>
    internal const int MaxLength = 1 << 26;

    private const string NewLine = "\r\n";

    /// <summary>
    /// What cells show, as a text, whatever the width of their columns. A text with a tab, a line break or a quotation mark at its start stands in quotation marks, so that
    /// <see cref="Read"/> gives it back. Whole columns and rows end with the last cell of the sheet; rows that a filter hides are left out.
    /// </summary>
    /// <param name="workbook">The workbook.</param>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="range">The cells.</param>
    /// <param name="culture">How numbers and dates are written.</param>
    /// <returns>The text; null when the sheet is not read to its end, or for more than 67 million characters.</returns>
    public static string? Write(Workbook workbook, SheetId sheet, CellRange range, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(culture);
        var worksheet = WorkbookEditor.SheetAt(workbook, sheet, range);
        if (!worksheet.IsLoaded)
        {
            return null;
        }

        range = WithoutEnd(range, worksheet.Cells.UsedRange()?.Last ?? default);
        if ((long)range.Rows * range.Columns > MaxLength)
        {
            return null;
        }

        var (cells, isCovered) = (new CopiedCells(worksheet, range), WorkbookEditor.CoveredIn(worksheet, range));
        var isFiltered = FilteredRows.AreIn(worksheet, range);
        var (formats, context) = (new Dictionary<int, NumberFormat>(), new FormatContext(workbook.Date1904, culture));
        var text = new StringBuilder();
        for (var row = range.First.Row; row <= range.Last.Row; row++)
        {
            if (isFiltered && cells.Rows.GetValueOrDefault(row) is { Hidden: true })
            {
                continue;
            }

            for (var col = range.First.Col; col <= range.Last.Col; col++)
            {
                if (col > range.First.Col)
                {
                    text.Append('\t');
                }

                var at = new CellRef(row, col);
                if (cells.Get(at) is { Kind: not CellKind.Empty } value && !isCovered(at))
                {
                    Append(text, FormatOf(cells.StyleOf(at)).Format(value, context).Text);
                }
            }

            text.Append(NewLine);
            if (text.Length > MaxLength)
            {
                return null;
            }
        }

        return text.ToString();

        NumberFormat FormatOf(int style)
        {
            if (!formats.TryGetValue(style, out var format))
            {
                formats[style] = format = EntryStyles.FormatOf(workbook.Styles, style, culture);
            }

            return format;
        }
    }

    /// <summary>The lines of a text with their fields. Lines may have different numbers of them; a line break at the end begins no line.</summary>
    public static string[][] Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (lines, line) = (new List<string[]>(), new List<string>());
        foreach (var (row, _, field) in Fields(text))
        {
            if (row > lines.Count)
            {
                lines.Add([.. line]);
                line.Clear();
            }

            line.Add(field);
        }

        return line.Count == 0 ? [] : [.. lines, [.. line]];
    }

    /// <summary>
    /// The fields of a text, one after the other. One that begins with a quotation mark goes to the next single one, tabs and line breaks included, and two of them stand for
    /// one; where there is no end to it, the marks of the rest are characters like all others.
    /// </summary>
    internal static IEnumerable<(int Row, int Column, string Text)> Fields(string text)
    {
        var (row, column, at, hasMarks) = (0, 0, 0, true);
        while (at < text.Length)
        {
            string? field = null;
            if (text[at] == '"' && hasMarks)
            {
                field = Quoted(text, ref at);
                hasMarks = field is not null;
            }

            yield return (row, column, field ?? Plain(text, ref at));
            if (at == text.Length)
            {
                break;
            }

            if (text[at] == '\t')
            {
                column++;
                at++;
                if (at == text.Length)
                {
                    yield return (row, column, string.Empty);
                }
            }
            else
            {
                at += text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n' ? 2 : 1;
                (row, column) = (row + 1, 0);
            }
        }
    }

    private static string Plain(string text, ref int at)
    {
        var start = at;
        var length = text.AsSpan(start).IndexOfAny('\t', '\r', '\n');
        at = length < 0 ? text.Length : start + length;
        return text[start..at];
    }

    /// <summary>A field in quotation marks, with what stands between the last one and the next tab or line. Null without a last one.</summary>
    private static string? Quoted(string text, ref int at)
    {
        var field = new StringBuilder();
        for (var start = at + 1; text.IndexOf('"', start) is >= 0 and var mark;)
        {
            field.Append(text, start, mark - start);
            if (mark + 1 == text.Length || text[mark + 1] != '"')
            {
                at = mark + 1;
                return field.Append(Plain(text, ref at)).ToString();
            }

            field.Append('"');
            start = mark + 2;
        }

        return null;
    }

    private static void Append(StringBuilder text, string shown)
    {
        if (shown.StartsWith('"') || shown.AsSpan().ContainsAny('\t', '\r', '\n'))
        {
            text.Append('"').Append(shown.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }
        else
        {
            text.Append(shown);
        }
    }

    /// <summary>Whole columns and rows without what is behind the last cell of a sheet.</summary>
    private static CellRange WithoutEnd(CellRange range, CellRef last) => range with
    {
        Last = new CellRef(
            range.Rows == CellRef.MaxRows ? last.Row : range.Last.Row,
            range.Columns == CellRef.MaxColumns ? last.Col : range.Last.Col),
    };
}
