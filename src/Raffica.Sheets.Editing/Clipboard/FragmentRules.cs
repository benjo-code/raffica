using System.Globalization;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>Formulas and validations of a fragment, and which of them it can say.</summary>
internal static class FragmentRules
{
    // With the prefixes of newer functions, which do not count, a formula may be longer than one that is typed.
    private const int MaxFormula = 4 * FormulaLimits.Length;

    // The most characters that Excel takes.
    private const int MaxTitle = 32;
    private const int MaxMessage = 255;

    private static readonly string[] s_types = ["none", "whole", "decimal", "list", "date", "time", "textLength", "custom"];
    private static readonly string[] s_operators = ["between", "notBetween", "equal", "notEqual", "lessThan", "lessThanOrEqual", "greaterThan", "greaterThanOrEqual"];

    private static readonly (string Name, Func<string, bool> IsValid)[] s_attributes =
    [
        ("errorStyle", value => value is "stop" or "warning" or "information"),
        ("allowBlank", IsFlag), ("showDropDown", IsFlag), ("showInputMessage", IsFlag), ("showErrorMessage", IsFlag),
        ("errorTitle", value => value.Length <= MaxTitle), ("error", value => value.Length <= MaxMessage),
        ("promptTitle", value => value.Length <= MaxTitle), ("prompt", value => value.Length <= MaxMessage),
    ];

    public static string ReadFormula(ref FragmentReader reader)
    {
        var text = reader.Word(MaxFormula);
        return !reader.IsBad && reader.Expect(FormulaText.Check(text) == FormulaProblem.None) ? text : string.Empty;
    }

    /// <summary>Whether a fragment can say a validation. An identifier of its own and the like do not count.</summary>
    public static bool IsKnown(DataValidation validation) =>
        validation.ChildXml is null && s_types.Contains(validation.Type) && (validation.Operator is null || s_operators.Contains(validation.Operator))
        && HasFormulas(validation) && s_attributes.All(attribute => ValueOf(validation, attribute.Name) is not { } value || (attribute.IsValid(value) && FragmentReader.IsWord(value)));

    public static void Write(FragmentWriter writer, DataValidation validation)
    {
        writer.Byte((byte)Array.IndexOf(s_types, validation.Type));
        writer.Byte(validation.Operator is null ? (byte)0 : (byte)(Array.IndexOf(s_operators, validation.Operator) + 1));
        writer.Byte((byte)((validation.Formula1 is null ? 0 : 1) + (validation.Formula2 is null ? 0 : 2)));
        foreach (var formula in (string?[])[validation.Formula1, validation.Formula2])
        {
            if (formula is not null)
            {
                writer.Text(formula);
            }
        }

        var said = s_attributes.Select((attribute, place) => (Place: place, Value: ValueOf(validation, attribute.Name))).Where(attribute => attribute.Value is not null).ToList();
        writer.Number(said.Count);
        foreach (var (place, value) in said)
        {
            writer.Byte((byte)place);
            writer.Text(value!);
        }

        writer.Number(validation.Ranges.Count);
        foreach (var range in validation.Ranges)
        {
            writer.Range(range);
        }
    }

    public static DataValidation ReadValidation(ref FragmentReader reader, int mostRanges)
    {
        var (type, condition, formulas) = (reader.Number(s_types.Length - 1), reader.Number(s_operators.Length), reader.Number(3));
        var first = (formulas & 1) != 0 ? ReadFormula(ref reader) : null;
        var second = (formulas & 2) != 0 ? ReadFormula(ref reader) : null;
        var (attributes, last) = (new List<RawAttr>(), -1);
        for (var i = reader.Count(s_attributes.Length, 2); i > 0 && !reader.IsBad; i--)
        {
            var place = reader.Number(s_attributes.Length - 1);
            var value = reader.Word(MaxMessage);
            reader.Expect(place > last && s_attributes[place].IsValid(value));
            attributes.Add(new RawAttr(string.Empty, s_attributes[place].Name, string.Empty, value));
            last = place;
        }

        var ranges = new List<CellRange>();
        for (var i = reader.Count(mostRanges, 4); i > 0 && !reader.IsBad; i--)
        {
            ranges.Add(reader.Range());
        }

        var validation = new DataValidation(ranges, s_types[type], condition == 0 ? null : s_operators[condition - 1], first, second, attributes);
        reader.Expect(ranges.Count > 0 && HasFormulas(validation));
        return validation;
    }

    /// <summary>Whether a workbook has colours of its own for the numbers of the palette.</summary>
    public static bool HasOwnPalette(StyleTable styles) =>
        styles.Unknown.Elements.Any(element => element.LocalName == "colors" && element.Xml.Contains("indexedColors", StringComparison.Ordinal));

    /// <summary>Whether a formula of a fragment calls a defined name of the workbook like a function.</summary>
    public static bool CallNames(CellFragment fragment, Workbook workbook) =>
        workbook.Names.Count > 0 && FormulasOf(fragment, withValidations: true).Any(formula => CallsOneOf(NamesOf(workbook), formula));

    public static HashSet<string> NamesOf(Workbook workbook) => workbook.Names.Select(name => name.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The formulas of a fragment, one that several cells have only once.</summary>
    public static IEnumerable<string> FormulasOf(CellFragment fragment, bool withValidations) =>
        fragment.Cells.Where(cell => cell.Formula is not null).Select(cell => cell.Formula!).Concat(fragment.Shared.Select(shared => shared.Text)).Concat(fragment.Arrays.Select(array => array.Text))
            .Concat(withValidations ? fragment.Validations.SelectMany(validation => (string?[])[validation.Formula1, validation.Formula2]).OfType<string>() : []);

    /// <summary>The words of a formula; null for one that cannot be read.</summary>
    public static List<Token>? TokensOf(string formula)
    {
        try
        {
            return Lexer.Read(formula);
        }
        catch (FormulaException)
        {
            return null;
        }
    }

    private static bool CallsOneOf(HashSet<string> names, string formula) =>
        TokensOf(formula) is not { } tokens || tokens.Exists(token => token.Kind == TokenKind.Function && names.Contains(token.Text));

    // Excel does not open a file with a condition that has nothing to compare with.
    private static bool HasFormulas(DataValidation validation) => validation.Type == "none" || validation.Formula1 is not null;

    private static string? ValueOf(DataValidation validation, string name) =>
        validation.OtherAttributes.Where(attribute => attribute.Prefix.Length == 0 && attribute.LocalName == name).Select(attribute => attribute.Value).FirstOrDefault();

    private static bool IsFlag(string value) => value is "0" or "1" or "true" or "false";
}
