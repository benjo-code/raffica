namespace Raffica.Sheets.Engine.Formats;

/// <summary>What a character of the code is before the section is known as a whole.</summary>
internal enum SymbolKind : byte
{
    Literal,

    /// <summary>1 to 9 without quotation marks: shown as it is, but Excel takes it for a digit beside a comma, a slash or an E.</summary>
    Digit,
    Fill,
    Placeholder,
    Dot,
    Comma,
    Slash,
    Colon,
    Percent,
    Exponent,
    General,
    Text,

    /// <summary>A run of y, m, d, h or s, in lower case.</summary>
    Date,

    /// <summary>[h], [m] or [s].</summary>
    Elapsed,

    /// <summary>AM/PM, or A/P when it has a length: then the character is the first letter and the length the second one, as they are written.</summary>
    HalfOfDay,
}

/// <summary>A character of the code, or a run of <paramref name="Length"/> equal ones of a date.</summary>
internal readonly record struct Symbol(SymbolKind Kind, char Character, int Length = 0);

/// <summary>Makes a section of the symbols read for it: what a comma, a slash or a digit means depends on what stands around it.</summary>
internal sealed class SectionBuilder(List<Symbol> symbols, int literalSize, uint? color, FormatCondition? condition)
{
    private const int MaxDenominatorDigits = 9;

    /// <summary>Makes the section of the symbols read; null when they do not go together.</summary>
    public FormatSection? Build()
    {
        var section = BuildShape();
        if (section is not null)
        {
            section.Size = SectionSize.Of(section, symbols, literalSize);
        }

        return section;
    }

    private FormatSection? BuildShape()
    {
        if (Has(SymbolKind.Slash))
        {
            return BuildFraction();
        }

        if (symbols.Count == 0 && literalSize == 0 && (color is not null || condition is not null))
        {
            // [Red] or [>5] with nothing behind it shows the General form; a section that is empty, or an empty text, shows nothing.
            return new FormatSection { Shape = SectionShape.General, Tokens = FormatSection.General.Tokens, Color = color, Condition = condition };
        }

        return Has(SymbolKind.General) ? BuildGeneral() : BuildNumber();
    }

    private bool Has(SymbolKind kind) => symbols.Exists(symbol => symbol.Kind == kind);

    private FormatSection? BuildGeneral()
    {
        var tokens = new List<FormatToken>(symbols.Count);
        var generals = 0;
        foreach (var symbol in symbols)
        {
            switch (symbol.Kind)
            {
                case SymbolKind.General:
                    generals++;
                    tokens.Add(new FormatToken(TokenKind.General, '\0'));
                    break;
                case SymbolKind.Literal or SymbolKind.Percent or SymbolKind.Fill:
                    tokens.Add(TokenOf(symbol));
                    break;
                default:
                    return null;
            }
        }

        return generals != 1 ? null : new FormatSection { Shape = SectionShape.General, Tokens = [.. tokens], Color = color, Condition = condition };
    }

    private static FormatToken TokenOf(Symbol symbol) =>
        new(symbol.Kind == SymbolKind.Fill ? TokenKind.Fill : TokenKind.Literal, symbol.Character);

    private FormatSection? BuildNumber()
    {
        if (Has(SymbolKind.Digit) && (Has(SymbolKind.Comma) || Has(SymbolKind.Exponent)))
        {
            return null; // 5,0 of 1234567 is 51,234,567 in Excel
        }

        var exponentAt = symbols.FindIndex(s => s.Kind == SymbolKind.Exponent);
        var mantissaEnd = exponentAt < 0 ? symbols.Count : exponentAt;
        var dotAt = symbols.FindIndex(0, mantissaEnd, s => s.Kind == SymbolKind.Dot);
        var integerEnd = dotAt < 0 ? mantissaEnd : dotAt;
        var integers = Count(0, integerEnd);
        var decimals = Count(integerEnd, mantissaEnd);
        var exponentDigits = Count(mantissaEnd, symbols.Count);
        if (exponentAt >= 0 && (exponentDigits == 0 || integers + decimals == 0))
        {
            return null;
        }

        var tokens = new List<FormatToken>(symbols.Count);
        int integer = integers, fraction = 0, exponent = exponentDigits, scale = 0;
        var isPercent = false;
        var thousands = false;
        var attached = false; // whether a comma here belongs to the digits before it
        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            switch (symbol.Kind)
            {
                case SymbolKind.Placeholder:
                    tokens.Add(i < integerEnd ? new FormatToken(TokenKind.Integer, symbol.Character, --integer)
                        : i < mantissaEnd ? new FormatToken(TokenKind.Fraction, symbol.Character, fraction++)
                        : new FormatToken(TokenKind.ExponentDigit, symbol.Character, --exponent));
                    attached = true;
                    break;
                case SymbolKind.Dot:
                    tokens.Add(new FormatToken(TokenKind.Decimal, '.', i == dotAt ? 0 : 1));
                    attached = true;
                    break;
                case SymbolKind.Comma when attached:
                    var next = i + 1;
                    while (next < symbols.Count && symbols[next].Kind == SymbolKind.Comma)
                    {
                        next++;
                    }

                    if (next < symbols.Count && symbols[next].Kind == SymbolKind.Placeholder)
                    {
                        thousands |= next < integerEnd;
                    }
                    else if (exponentAt < 0 && (next == dotAt || !HasDigitsFrom(next)))
                    {
                        scale -= 3 * (next - i);
                    }

                    i = next - 1;
                    break;
                case SymbolKind.Comma:
                    tokens.Add(new FormatToken(TokenKind.Group, ','));
                    while (i + 1 < symbols.Count && symbols[i + 1].Kind == SymbolKind.Comma)
                    {
                        i++; // several stand for one
                    }

                    break;
                case SymbolKind.Exponent:
                    if (i != exponentAt)
                    {
                        return null;
                    }

                    tokens.Add(new FormatToken(TokenKind.Exponent, symbol.Character));
                    attached = true;
                    break;
                case SymbolKind.Colon when Count(i, symbols.Count) > 0 || (dotAt > i && Count(0, i) == 0):
                    return null; // with a dot and no digit Excel takes it for a time
                default:
                    var counts = symbol.Kind == SymbolKind.Percent && exponentAt < 0;
                    scale += counts ? 2 : 0;
                    isPercent |= counts;
                    tokens.Add(TokenOf(symbol));
                    attached = false;
                    break;
            }
        }

        return new FormatSection
        {
            Shape = exponentAt >= 0 ? SectionShape.Scientific : integers + decimals > 0 || dotAt >= 0 ? SectionShape.Number : SectionShape.Literal,
            Tokens = [.. tokens],
            Color = color,
            Condition = condition,
            Integers = integers,
            Decimals = decimals,
            HasThousands = thousands,
            Scale = scale,
            HasPercent = isPercent,
        };
    }

    private int Count(int start, int end)
    {
        var count = 0;
        for (var i = start; i < end; i++)
        {
            count += symbols[i].Kind == SymbolKind.Placeholder ? 1 : 0;
        }

        return count;
    }

    private bool HasDigitsFrom(int start)
    {
        for (var i = start; i < symbols.Count; i++)
        {
            if (symbols[i].Kind is SymbolKind.Placeholder or SymbolKind.Dot)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsDigit(int index) => index >= 0 && index < symbols.Count
        && symbols[index].Kind is SymbolKind.Placeholder or SymbolKind.Digit;

    /// <summary>
    /// The number a denominator is, or 0 when it is places of one kind; null for a mixture, of which Excel makes nothing that follows a rule.
    /// </summary>
    private int? DenominatorOf(int start, int end)
    {
        var first = symbols[start];
        var value = 0;
        for (var i = start; i < end; i++)
        {
            var c = symbols[i].Character;
            if (first.Kind == SymbolKind.Placeholder ? symbols[i] != first : !char.IsAsciiDigit(c) || first.Character == '0')
            {
                return null;
            }

            value = first.Kind == SymbolKind.Placeholder ? 0 : (value * 10) + (c - '0');
        }

        return value;
    }

    /// <summary>
    /// A fraction: the digits right before the slash are the numerator, the ones behind it the denominator (places, or a number of its own),
    /// and all before the numerator are the whole number. Literals may stand between them.
    /// </summary>
    private FormatSection? BuildFraction()
    {
        var slash = symbols.FindIndex(s => s.Kind == SymbolKind.Slash);
        foreach (var symbol in symbols)
        {
            if (symbol.Kind is SymbolKind.Dot or SymbolKind.Exponent or SymbolKind.General or SymbolKind.Colon)
            {
                return null;
            }
        }

        var numeratorEnd = slash;
        while (numeratorEnd > 0 && symbols[numeratorEnd - 1].Kind == SymbolKind.Literal)
        {
            numeratorEnd--;
        }

        var start = numeratorEnd;
        while (start > 0 && symbols[start - 1].Kind == SymbolKind.Placeholder)
        {
            start--;
        }

        var denominator = slash + 1;
        while (denominator < symbols.Count && symbols[denominator].Kind == SymbolKind.Literal)
        {
            denominator++;
        }

        var end = denominator;
        while (IsDigit(end))
        {
            end++;
        }

        var digits = end - denominator;
        if (start == numeratorEnd || digits is 0 or > MaxDenominatorDigits || Count(end, symbols.Count) > 0 || symbols.FindIndex(slash + 1, s => s.Kind == SymbolKind.Slash) >= 0)
        {
            return null;
        }

        if (DenominatorOf(denominator, end) is not { } fixedDenominator || symbols.FindIndex(0, denominator, s => s.Kind == SymbolKind.Digit) >= 0
            || symbols.FindIndex(end, s => s.Kind == SymbolKind.Digit) >= 0)
        {
            return null;
        }

        var integerEnd = start;
        while (integerEnd > 0 && symbols[integerEnd - 1].Kind is not (SymbolKind.Placeholder or SymbolKind.Comma))
        {
            integerEnd--;
        }

        var integers = Count(0, integerEnd);
        var tokens = new List<FormatToken>(symbols.Count);
        var thousands = false;
        int integer = integers, numerator = numeratorEnd - start, commas = 0, scale = 0;
        var isPercent = false;
        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            switch (symbol.Kind)
            {
                case SymbolKind.Placeholder when i < start:
                    tokens.Add(new FormatToken(TokenKind.Integer, symbol.Character, --integer));
                    break;
                case SymbolKind.Placeholder when i < numeratorEnd:
                    tokens.Add(new FormatToken(TokenKind.Numerator, symbol.Character, --numerator));
                    break;
                case SymbolKind.Comma when i > 0 && i + 1 < integerEnd && symbols[i - 1].Kind == SymbolKind.Placeholder && symbols[i + 1].Kind == SymbolKind.Placeholder:
                    thousands = true;
                    commas++;
                    break;
                case SymbolKind.Comma:
                    return null;
                case SymbolKind.Slash:
                    tokens.Add(new FormatToken(TokenKind.Slash, '/'));
                    break;
                default:
                    if (i >= denominator && i < end)
                    {
                        tokens.Add(new FormatToken(TokenKind.Denominator, symbol.Character, i - denominator));
                        break;
                    }

                    scale += symbol.Kind == SymbolKind.Percent ? 2 : 0;
                    isPercent |= symbol.Kind == SymbolKind.Percent;
                    tokens.Add(TokenOf(symbol));
                    break;
            }
        }

        var keepsGap = symbols[start].Character == '?' || (integers > 0 && symbols[integerEnd - 1].Character == '?');
        return new FormatSection
        {
            Shape = SectionShape.Fraction,
            Tokens = [.. tokens],
            Color = color,
            Condition = condition,
            Integers = integers,
            HasThousands = thousands,
            Scale = scale,
            HasPercent = isPercent,
            Fraction = new FractionForm(
                integers == 0 ? 0 : integerEnd - commas,
                start - commas,
                end - commas,
                numeratorEnd - start,
                digits,
                fixedDenominator,
                symbols.FindIndex(start, numeratorEnd - start, s => s.Character == '0') >= 0,
                keepsGap,
                keepsGap || symbols[denominator].Character == '?' || symbols.FindIndex(start, numeratorEnd - start, s => s.Character == '?') >= 0),
        };
    }
}
