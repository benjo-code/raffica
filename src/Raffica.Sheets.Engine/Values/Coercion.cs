using System.Globalization;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Values;

/// <summary>How Excel turns a value into another kind and orders two of them.</summary>
internal static partial class Coercion
{
    /// <summary>The number of a value in a calculation; <see cref="CellError.None"/> when there is one, else the error that stands for it.</summary>
    public static CellError ToNumber(in CellValue value, CultureInfo culture, bool date1904, out double number)
    {
        switch (value.Kind)
        {
            case CellKind.Text:
                return TryNumber(value.Text ?? string.Empty, culture, date1904, out number) ? CellError.None : CellError.Value;
            case CellKind.Error:
                number = 0;
                return value.Error;
            default:
                number = value.Number;
                return CellError.None;
        }
    }

    /// <summary>A number is true when it is not 0; of the texts only TRUE and FALSE are logical values.</summary>
    public static CellError ToBool(in CellValue value, out bool result)
    {
        result = false;
        switch (value.Kind)
        {
            case CellKind.Text:
                var text = value.Text;
                result = string.Equals(text, "TRUE", StringComparison.OrdinalIgnoreCase);
                return result || string.Equals(text, "FALSE", StringComparison.OrdinalIgnoreCase) ? CellError.None : CellError.Value;
            case CellKind.Error:
                return value.Error;
            default:
                result = value.Number != 0;
                return CellError.None;
        }
    }

    public static CellError ToText(in CellValue value, CultureInfo culture, out string text)
    {
        text = ExcelText.Of(value, culture) ?? string.Empty;
        return value.Kind == CellKind.Error ? value.Error : CellError.None;
    }

    /// <summary>
    /// The order of two values: numbers, then texts, then logical values. An empty one counts as 0, "" or FALSE, whatever the other one is. Errors have no
    /// order and are the caller's to pass on.
    /// </summary>
    public static int Compare(in CellValue a, in CellValue b, CultureInfo culture)
    {
        if (a.Kind == CellKind.Error || b.Kind == CellKind.Error)
        {
            throw new ArgumentException("An error value has no order.");
        }

        var left = a.Kind == CellKind.Empty ? BlankAs(b.Kind) : a;
        var right = b.Kind == CellKind.Empty ? BlankAs(a.Kind) : b;
        if (left.Kind != right.Kind)
        {
            // The kinds are declared in the order Excel gives them.
            return left.Kind.CompareTo(right.Kind);
        }

        return left.Kind == CellKind.Text
            ? ExcelText.Compare(left.Text ?? string.Empty, right.Text ?? string.Empty, culture)
            : ExcelNumbers.Compare(left.Number, right.Number);
    }

    private static CellValue BlankAs(CellKind other) => other switch
    {
        CellKind.Text => CellValue.Str(string.Empty),
        CellKind.Bool => CellValue.Bool(false),
        _ => CellValue.Num(0),
    };
}
