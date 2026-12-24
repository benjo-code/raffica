namespace Raffica.Sheets.Engine.Formats;

/// <summary>
/// The bytes a section takes in the form Excel keeps it in. They matter for one thing: a third section as long as the first is overlooked
/// (<see cref="FormatParser"/>). The numbers were found with tools/excel-format-probe.ps1 by making a section longer until that happened.
/// </summary>
internal static class SectionSize
{
    /// <summary>The size of a date, which was not looked for.</summary>
    public const int Unknown = -1;

    /// <summary>A character that is not in quotation marks, also behind a backslash, an underscore or a star.</summary>
    public const int Character = 3;

    private const int NumberHeader = 4;
    private const int Condition = 10;
    private const int Color = 2;
    private const int Run = 2; // places of the same kind behind each other
    private const int Exponent = 5;

    /// <summary>With thousands separators Excel fills up to so many places.</summary>
    private const int LeastPlacesWithThousands = 4;

    /// <summary>A text in quotation marks; Excel keeps a denominator that is a number as one.</summary>
    public static int OfText(int length) => 2 + (2 * length);

    public static int OfCurrency(int length) => 15 + (2 * length);

    /// <param name="section">The section.</param>
    /// <param name="symbols">What it was made of.</param>
    /// <param name="literals">The size of its literals, of which the symbols do not tell whether they were in quotation marks.</param>
    public static int Of(FormatSection section, List<Symbol> symbols, int literals)
    {
        var size = literals + (section.Condition is null ? 0 : Condition) + (section.Color is null ? 0 : Color);
        if (section.Shape == SectionShape.General)
        {
            size++;
        }
        else if (section.Shape != SectionShape.Literal || symbols.Exists(symbol => symbol.Kind == SymbolKind.Digit))
        {
            size += NumberHeader;
        }

        var run = '\0';
        if (section.HasThousands)
        {
            size += section.Shape == SectionShape.Scientific ? 2 : 1;
            if (section.Integers < LeastPlacesWithThousands)
            {
                size += Run;
                run = '#';
            }
        }

        var previous = SymbolKind.Literal;
        var hasPlace = false; // whether a comma here belongs to the digits before it and is no literal
        foreach (var (kind, character, _) in symbols)
        {
            switch (kind)
            {
                case SymbolKind.Placeholder:
                    size += character == run ? 0 : Run;
                    run = character;
                    hasPlace = true;
                    break;
                case SymbolKind.Comma when hasPlace || previous == SymbolKind.Comma:
                    break;
                case SymbolKind.Slash when section.Fraction is { FixedDenominator: > 0 } fraction:
                    // Nothing behind the number has a size that is not among the literals but a percent sign.
                    return size + Character + OfText(fraction.DenominatorDigits) + PercentsBehind(symbols);
                default:
                    size += kind switch
                    {
                        SymbolKind.Dot => 1,
                        SymbolKind.Exponent => Exponent,
                        SymbolKind.Literal or SymbolKind.Fill or SymbolKind.General => 0,
                        _ => Character,
                    };
                    run = '\0';
                    hasPlace = kind is SymbolKind.Dot or SymbolKind.Exponent;
                    break;
            }

            previous = kind;
        }

        return size;
    }

    private static int PercentsBehind(List<Symbol> symbols) =>
        Character * symbols.Skip(symbols.FindIndex(s => s.Kind == SymbolKind.Slash)).Count(s => s.Kind == SymbolKind.Percent);
}
