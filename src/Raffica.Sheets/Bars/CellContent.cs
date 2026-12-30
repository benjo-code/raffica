using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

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

    /// <summary>
    /// What an edit of a cell begins with: its formula, else its value, a text with its line breaks. Entered again it gives the same: a text that would become something else
    /// has an apostrophe in front. Null when the row was not read yet.
    /// </summary>
    public static string? ToEdit(SheetScene scene, CellRef cell)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var sheet = scene.Sheet;
        if (!sheet.IsComplete && cell.Row >= sheet.LoadedRows)
        {
            return null;
        }

        if (scene.Formulas.TextAt(sheet.Cells.Formula(cell.Row, cell.Col), cell) is { } formula)
        {
            return "=" + FormulaText.Shown(formula);
        }

        if (sheet.Cells.KindOf(cell.Row, cell.Col) != CellKind.Text)
        {
            return Of(sheet, scene.Styles, cell);
        }

        var text = WithPlainBreaks(sheet.Cells.Get(cell.Row, cell.Col).Text ?? string.Empty);
        var entry = EntryParser.Parse(text, scene.Styles.Culture, scene.Styles.Look(sheet.StyleAt(cell)).Format, sheet.Date1904);
        var isSame = text.Length == 0 || entry is { Formula: null, Problem: FormulaProblem.None, Value.Kind: CellKind.Text } && entry.Value.Text == text;
        return isSame ? text : "'" + text;
    }

    /// <summary>The text with one character for each line break, as a cell holds them.</summary>
    public static string WithPlainBreaks(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains('\r', StringComparison.Ordinal) ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n') : text;
    }

    /// <summary>The text with a space for each line break.</summary>
    public static string OneLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.AsSpan().ContainsAny('\r', '\n')
            ? text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ')
            : text;
    }

    /// <summary>
    /// The text without what is no character of its own: a space for each control character and line break, and nothing for the marks that turn the direction of a text. In
    /// front of a number they would hide it or turn its digits round.
    /// </summary>
    public static string Plain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Any(c => IsBreak(c) || IsDirection(c)) ? string.Concat(text.Where(c => !IsDirection(c)).Select(c => IsBreak(c) ? ' ' : c)).Trim() : text;

        static bool IsBreak(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

        static bool IsDirection(char c) => c is '\u061C' or '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
    }

    /// <summary>No more than so many characters, and never the first half of a pair alone.</summary>
    public static string Cut(string text, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }
}
