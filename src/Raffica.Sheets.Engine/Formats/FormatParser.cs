using System.Globalization;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>
/// Reads a number format. A code that Excel refuses, or one it shows in a way that is not done here, gives a format that is not supported.
/// The rules were read from the answers of Excel (testdata/sheets-formats) where ECMA-376 says nothing.
/// </summary>
internal ref struct FormatParser
{
    /// <summary>Excel takes no longer code.</summary>
    private const int MaxLength = 255;

    private const int MaxSections = 4;

    /// <summary>The 56 colours of [Color n], as Excel gives them for a workbook without a palette of its own.</summary>
    private static readonly uint[] s_palette =
    [
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
        0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
        0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
        0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
        0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
        0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333,
    ];

    private readonly ReadOnlySpan<char> _code;
    private readonly List<Symbol> _symbols = [];
    private int _at;
    private uint? _color;
    private FormatCondition? _condition;
    private bool _isDate;

    /// <summary>What the literals of the section take in Excel (<see cref="SectionSize"/>).</summary>
    private int _literalSize;

    private FormatParser(string code) => _code = code;

    public static NumberFormat Parse(string code)
    {
        if (code.Length == 0)
        {
            return new NumberFormat([FormatSection.General], false, false);
        }

        if (code.Length > MaxLength)
        {
            return new NumberFormat(null, false, false);
        }

        var parser = new FormatParser(code);
        var numbers = parser.ReadSections(out var hasText);
        var isExclusive = hasText || numbers is [{ Shape: SectionShape.General, Tokens.Length: 1 }];
        return new NumberFormat(numbers, isExclusive, parser._isDate);
    }

    private FormatSection[]? ReadSections(out bool hasText)
    {
        hasText = false;
        var numbers = new List<FormatSection>(3);
        for (var index = 0; ; index++)
        {
            if (index == MaxSections || hasText || !ReadSymbols())
            {
                return null;
            }

            // The fourth section and one with an @ are for texts: a number never uses them.
            hasText = index == MaxSections - 1 || Has(SymbolKind.Text);
            if (hasText)
            {
                if (_condition is not null || Has(SymbolKind.Placeholder) || (Has(SymbolKind.Text) && Has(SymbolKind.General)))
                {
                    return null;
                }
            }
            else
            {
                if ((index == 2 && _condition is not null) || new SectionBuilder(_symbols, _literalSize, _color, _condition).Build() is not { } section)
                {
                    return null;
                }

                // Excel overlooks a third section that takes as many bytes as the first one with its condition: it shows a number as without it.
                if (index < 2 || section.Size != numbers[0].Size || numbers[0].Condition is null || numbers[1].Condition is not null)
                {
                    numbers.Add(section);
                }
            }

            if (_at >= _code.Length)
            {
                // "@" alone shows a number in its General form.
                return numbers.Count == 0 ? [FormatSection.General] : [.. numbers];
            }

            _at++; // the semicolon
        }
    }

    private readonly bool Has(SymbolKind kind)
    {
        foreach (var symbol in _symbols)
        {
            if (symbol.Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    private readonly void Add(SymbolKind kind, char character) => _symbols.Add(new Symbol(kind, character));

    /// <summary>Reads up to the next semicolon or the end; false when the code cannot be used.</summary>
    private bool ReadSymbols()
    {
        _symbols.Clear();
        _color = null;
        _condition = null;
        _literalSize = 0;
        while (_at < _code.Length && _code[_at] != ';')
        {
            if (!ReadSymbol())
            {
                return false;
            }
        }

        return true;
    }

    private bool ReadSymbol()
    {
        var c = _code[_at++];
        switch (c)
        {
            case '0' or '#' or '?':
                Add(SymbolKind.Placeholder, c);
                return true;
            case '.':
                Add(SymbolKind.Dot, c);
                return true;
            case ',':
                Add(SymbolKind.Comma, c);
                return true;
            case '/':
                Add(SymbolKind.Slash, c);
                return true;
            case ':':
                Add(SymbolKind.Colon, c);
                return true;
            case '%':
                Add(SymbolKind.Percent, c);
                return true;
            case '@':
                Add(SymbolKind.Text, c);
                return true;
            case '"':
                return ReadQuoted();
            case '[':
                return ReadBracket();
            case '\\' or '_' or '*':
                return ReadEscape(c);
            case 'E':
                if (_at < _code.Length && _code[_at] is '+' or '-')
                {
                    Add(SymbolKind.Exponent, _code[_at++]);
                    return true;
                }

                return false;
            case 'G' or 'g':
                if (!_code[(_at - 1)..].StartsWith("General", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                _at += "General".Length - 1;
                Add(SymbolKind.General, c);
                return true;
            case 'A' or 'a' when IsHalfOfDay():
            case 'y' or 'Y' or 'm' or 'M' or 'd' or 'D' or 'h' or 'H' or 's' or 'S':
                _isDate = true;
                return false;
            case 'b' or 'B' or 'e' or 'n' or 'N':
                // Years of other calendars; Excel refuses them beside digits.
                return false;
            case >= '1' and <= '9':
                Add(SymbolKind.Digit, c);
                return true;
            default:
                _literalSize += SectionSize.Character;
                Add(SymbolKind.Literal, c);
                return true;
        }
    }

    private readonly bool IsHalfOfDay()
    {
        var rest = _code[(_at - 1)..];
        return rest.StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("A/P", StringComparison.OrdinalIgnoreCase);
    }

    private bool ReadQuoted()
    {
        var length = _code[_at..].IndexOf('"');
        if (length < 0)
        {
            return false;
        }

        foreach (var c in _code.Slice(_at, length))
        {
            Add(SymbolKind.Literal, c);
        }

        _literalSize += SectionSize.OfText(length);
        _at += length + 1;
        return true;
    }

    /// <summary>\x is the character x, _x a space (as wide as x in Excel) and *x fills the column with x.</summary>
    private bool ReadEscape(char escape)
    {
        if (_at >= _code.Length)
        {
            return false;
        }

        var c = _code[_at++];
        _literalSize += SectionSize.Character;
        switch (escape)
        {
            case '\\':
                Add(SymbolKind.Literal, c);
                return true;
            case '_':
                if (char.IsHighSurrogate(c) && _at < _code.Length && char.IsLowSurrogate(_code[_at]))
                {
                    _at++;
                }

                Add(SymbolKind.Literal, ' ');
                return true;
            default:
                Add(SymbolKind.Fill, c);
                return !char.IsSurrogate(c);
        }
    }

    private bool ReadBracket()
    {
        var length = _code[_at..].IndexOf(']');
        if (length <= 0)
        {
            return false;
        }

        var content = _code.Slice(_at, length);
        _at += length + 1;
        return content[0] switch
        {
            '$' => ReadCurrency(content[1..]),
            '<' or '>' or '=' => ReadCondition(content),
            _ => ReadColor(content) || ReadElapsed(content),
        };
    }

    /// <summary>[$x-407]: the text x and the language of names, which a number does not have.</summary>
    private bool ReadCurrency(ReadOnlySpan<char> content)
    {
        var dash = content.IndexOf('-');
        if (dash >= 0)
        {
            var language = content[(dash + 1)..];
            if (uint.TryParse(language, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id))
            {
                if (id is 0xF800 or 0xF400)
                {
                    _isDate = true; // the long date and the time of the system
                    return false;
                }

                if (id >> 24 > 1)
                {
                    return false; // other digits than 0 to 9
                }
            }

            content = content[..dash];
        }

        _literalSize += SectionSize.OfCurrency(content.Length);
        foreach (var c in content)
        {
            Add(SymbolKind.Literal, c);
        }

        return true;
    }

    private bool ReadCondition(ReadOnlySpan<char> content)
    {
        var (comparison, length) = content switch
        {
            ['<', '=', ..] => (ConditionOperator.LessOrEqual, 2),
            ['<', '>', ..] => (ConditionOperator.NotEqual, 2),
            ['>', '=', ..] => (ConditionOperator.GreaterOrEqual, 2),
            ['<', ..] => (ConditionOperator.Less, 1),
            ['>', ..] => (ConditionOperator.Greater, 1),
            _ => (ConditionOperator.Equal, 1),
        };
        if (_condition is not null
            || !double.TryParse(content[length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var operand)
            || !double.IsFinite(operand))
        {
            return false;
        }

        _condition = new FormatCondition(comparison, operand);
        return true;
    }

    private bool ReadColor(ReadOnlySpan<char> content)
    {
        uint? color = null;
        if (content.StartsWith("Color", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(content["Color".Length..], NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out var number)
                && number >= 1 && number <= s_palette.Length)
            {
                color = s_palette[number - 1];
            }
        }
        else
        {
            color = IsName(content, "Black") ? 0x000000
                : IsName(content, "Blue") ? 0x0000FF
                : IsName(content, "Cyan") ? 0x00FFFF
                : IsName(content, "Green") ? 0x00FF00
                : IsName(content, "Magenta") ? 0xFF00FF
                : IsName(content, "Red") ? 0xFF0000
                : IsName(content, "White") ? 0xFFFFFF
                : IsName(content, "Yellow") ? 0xFFFF00
                : null;
        }

        if (color is null || _color is not null)
        {
            return false;
        }

        _color = 0xFF000000 | color;
        return true;

        static bool IsName(ReadOnlySpan<char> content, string name) => content.Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>[h], [mm] and [ss] are the hours, minutes and seconds passed: a time.</summary>
    private bool ReadElapsed(ReadOnlySpan<char> content)
    {
        _isDate |= content[0] is 'h' or 'H' or 'm' or 'M' or 's' or 'S' && content.TrimStart(content[0]).IsEmpty;
        return false;
    }
}
