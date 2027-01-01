using System.Globalization;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>A constant that a rule compares the values of cells with: a number, a text or a logical value.</summary>
internal sealed record Operand(CellKind Kind, double Number, string Text)
{
    /// <summary>The longest text a formula may hold as a constant.</summary>
    public const int MaxText = 255;

    /// <summary>Reads the formula of an operand, null for everything that is no constant.</summary>
    public static Operand? Parse(string formula)
    {
        var text = formula.AsSpan().Trim(" \t\r\n");
        if (text.StartsWith("="))
        {
            text = text[1..].TrimStart(' ');
        }

        if (text.Length > 1 && text[0] == '"' && text[^1] == '"')
        {
            return Unquote(text[1..^1]) is { } quoted ? new Operand(CellKind.Text, 0, quoted) : null;
        }

        if (IsTrue(text) || text.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
        {
            return new Operand(CellKind.Bool, text.Length == 4 ? 1 : 0, string.Empty);
        }

        var isPercent = text.EndsWith("%");
        const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        return double.TryParse(isPercent ? text[..^1] : text, Styles, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? new Operand(CellKind.Number, isPercent ? number / 100 : number, string.Empty)
            : null;
    }

    /// <summary>The operand that a value of a cell or of a formula is, where an empty one counts as 0. Null for an error.</summary>
    public static Operand? Of(in CellValue value) => value.Kind switch
    {
        CellKind.Error => null,
        CellKind.Text => new Operand(CellKind.Text, 0, value.Text ?? string.Empty),
        CellKind.Bool => new Operand(CellKind.Bool, value.Number, string.Empty),
        _ => new Operand(CellKind.Number, value.Number, string.Empty),
    };

    public static bool IsTrue(ReadOnlySpan<char> text) => text.Equals("TRUE", StringComparison.OrdinalIgnoreCase);

    /// <summary>The text between the quotes of a constant, null when a quote inside is not doubled or the text is too long.</summary>
    public static string? Unquote(ReadOnlySpan<char> inside)
    {
        var text = inside.ToString().Replace("\"\"", "\0", StringComparison.Ordinal);
        return text.Contains('"') || text.Length > MaxText ? null : text.Replace('\0', '"');
    }

    /// <summary>
    /// How a value stands to the constant: below zero when it is less. A number is less than every text and a text less than every logical value; an empty cell
    /// counts as 0, as the empty text or as FALSE. Null for an error, which compares with nothing.
    /// </summary>
    public int? Compare(in CellValue value, CultureInfo culture)
    {
        var kind = value.Kind == CellKind.Empty ? Kind : value.Kind;
        return kind == CellKind.Error ? null
            : kind != Kind ? Rank(kind).CompareTo(Rank(Kind))
            : kind == CellKind.Text ? ExcelText.Compare(value.Text ?? string.Empty, Text, culture)
            : ExcelNumbers.Compare(value.Number, Number);
    }

    public CellValue ToValue() => new(Kind, Number, Kind == CellKind.Text ? Text : null, CellError.None);

    private static int Rank(CellKind kind) => kind switch { CellKind.Number => 0, CellKind.Text => 1, _ => 2 };
}
