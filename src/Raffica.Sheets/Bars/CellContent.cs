using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Bars;

/// <summary>What a cell holds, as a formula bar shows it: not rounded and not cut, whatever its format makes of it.</summary>
internal static class CellContent
{
    /// <summary>
    /// The value of a cell whose row was read. Numbers and dates are written as the system of the user writes them, as in the cells; logical values and errors have the
    /// words of the language of the app.
    /// </summary>
    public static string Of(GridSheet sheet, CellStyles styles, CellRef cell)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(styles);
        var value = sheet.Cells.Get(cell.Row, cell.Col);
        return value.Kind switch
        {
            CellKind.Number => styles.Look(sheet.Cells.Style(cell.Row, cell.Col)).Format.EditText(value.Number, new FormatContext(sheet.Date1904, styles.Culture)),
            CellKind.Text => OneLine(value.Text ?? string.Empty),
            CellKind.Bool => value.Number != 0 ? SheetsStrings.CellTrue : SheetsStrings.CellFalse,
            CellKind.Error => WordOf(value.Error),
            _ => string.Empty,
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

    private static string WordOf(CellError error) => error switch
    {
        CellError.Null => SheetsStrings.CellErrorNull,
        CellError.Div0 => SheetsStrings.CellErrorDiv0,
        CellError.Value => SheetsStrings.CellErrorValue,
        CellError.Ref => SheetsStrings.CellErrorRef,
        CellError.Name => SheetsStrings.CellErrorName,
        CellError.Num => SheetsStrings.CellErrorNum,
        CellError.NA => SheetsStrings.CellErrorNA,
        CellError.Spill => SheetsStrings.CellErrorSpill,
        CellError.Calc => SheetsStrings.CellErrorCalc,
        _ => string.Empty,
    };
}
