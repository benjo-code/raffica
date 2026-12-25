using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Bars;

/// <summary>What a cell holds, as a formula bar shows it: not rounded and not cut, whatever its format makes of it.</summary>
internal static class CellContent
{
    /// <summary>
    /// The value of a cell whose row was read. Numbers and dates are written as the system of the user writes them, and logical values and errors have the words they have
    /// in the cells.
    /// </summary>
    public static string Of(GridSheet sheet, CellStyles styles, CellRef cell)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(styles);
        var value = sheet.Cells.Get(cell.Row, cell.Col);
        var context = new FormatContext(sheet.Date1904, styles.Culture);
        return value.Kind switch
        {
            CellKind.Number => styles.Look(sheet.Cells.Style(cell.Row, cell.Col)).Format.EditText(value.Number, context),
            CellKind.Text => OneLine(value.Text ?? string.Empty),
            _ => NumberFormat.General.Format(value, context).Text,
        };
    }

    /// <summary>The text with a space for each line break.</summary>
    public static string OneLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.AsSpan().ContainsAny('\r', '\n')
            ? text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ')
            : text;
    }

    /// <summary>No more than so many characters, and never the first half of a pair alone.</summary>
    public static string Cut(string text, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }
}
