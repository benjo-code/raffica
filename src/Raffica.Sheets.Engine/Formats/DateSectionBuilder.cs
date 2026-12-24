namespace Raffica.Sheets.Engine.Formats;

/// <summary>
/// Makes a section with a date or a time of the symbols read for it. What an "m" and a dot with zeros mean depends on what stands around
/// them; the rules were read from the answers of Excel (testdata/sheets-formats).
/// </summary>
internal static class DateSectionBuilder
{
    /// <summary>Excel shows no more decimals of a second.</summary>
    private const int MostDecimals = 3;

    public static bool IsDate(List<Symbol> symbols) =>
        symbols.Exists(symbol => symbol.Kind is SymbolKind.Date or SymbolKind.HalfOfDay or SymbolKind.Elapsed);

    /// <summary>Null for symbols that do not go together, a language whose names are not known, and what Excel shows by no rule.</summary>
    public static FormatSection? Build(List<Symbol> symbols, SectionLanguage language, uint? color, FormatCondition? condition)
    {
        if (!language.IsGregorian)
        {
            return null;
        }

        var elapsed = symbols.Find(symbol => symbol.Kind == SymbolKind.Elapsed).Character;
        var tokens = new List<FormatToken>(symbols.Count);
        var hasParts = false; // whether a part of the date was read
        var hasNames = false;
        var lastHour = -1;
        var hasHalves = false;
        var isElapsedOnly = elapsed != '\0';
        var decimals = 0;

        // An "m" is the minutes once behind each h, or behind the first s: isTime says that one of them was read, hasMinutes that the
        // minutes were as well. Right before an s it is the minutes in any case.
        var isTime = false;
        var hasMinutes = elapsed == 'm';
        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            switch (symbol.Kind)
            {
                case SymbolKind.Elapsed when hasParts:
                    return null; // d [h] shows a number that follows no rule, and Excel refuses a second one
                case SymbolKind.Elapsed:
                    tokens.Add(new FormatToken(TokenKind.Elapsed, symbol.Character, symbol.Length));
                    hasParts = true;
                    isTime |= elapsed != 'm';
                    break;
                case SymbolKind.Date when symbol.Character == elapsed && elapsed != 'm':
                    if (!hasParts || !isElapsedOnly)
                    {
                        return null; // [h] d h as well; h [h] is refused
                    }

                    tokens.Add(new FormatToken(TokenKind.Elapsed, elapsed, Math.Min(symbol.Length, 2)));
                    hasMinutes &= elapsed != 'h';
                    break;
                case SymbolKind.Date when symbol.Character == 'm' && symbol.Length <= 2 && elapsed != 'm'
                    && ((isTime && !hasMinutes) || IsBeforeSeconds(symbols, i)):
                    if (elapsed == 's')
                    {
                        return null;
                    }

                    tokens.Add(new FormatToken(TokenKind.Minute, 'm', symbol.Length));
                    hasParts = hasMinutes = true;
                    isElapsedOnly = false;
                    break;
                case SymbolKind.Date:
                    if (symbol.Character == 'h')
                    {
                        if (elapsed != '\0')
                        {
                            return null; // [m] h
                        }

                        hasMinutes = false;
                        lastHour = tokens.Count;
                    }

                    isTime |= symbol.Character is 'h' or 's';
                    hasNames |= symbol.Character is 'm' or 'd' && symbol.Length > 2;
                    tokens.Add(PartOf(symbol));
                    hasParts = true;
                    isElapsedOnly = false;
                    break;
                case SymbolKind.HalfOfDay:
                    if (elapsed != '\0' || (i > 0 && symbols[i - 1].Kind == SymbolKind.HalfOfDay))
                    {
                        return null; // two side by side show one
                    }

                    TakeHalves(tokens, lastHour);
                    AddHalfOfDay(tokens, symbol, language);
                    hasNames |= tokens[^1].Kind == TokenKind.HalfOfDay;
                    hasParts = hasHalves = true;
                    break;
                case SymbolKind.Dot when !hasParts:
                case SymbolKind.Slash when !hasParts:
                    return null;
                case SymbolKind.Dot:
                    var places = PlacesFrom(symbols, i + 1);
                    if (places > MostDecimals)
                    {
                        return null;
                    }

                    tokens.Add(places == 0 ? new FormatToken(TokenKind.Literal, '.') : new FormatToken(TokenKind.SecondFraction, '.', places));
                    if (places > 0)
                    {
                        i += places;
                        decimals = Math.Max(decimals, places);
                        isTime = true;
                        isElapsedOnly = false;
                    }

                    break;
                case SymbolKind.Slash:
                    tokens.Add(new FormatToken(TokenKind.DateSeparator, '/'));
                    break;
                case SymbolKind.Colon:
                    tokens.Add(new FormatToken(TokenKind.TimeSeparator, ':'));
                    break;
                case SymbolKind.Comma when i > 0 && symbols[i - 1].Kind == SymbolKind.Comma:
                    break; // several stand for one
                case SymbolKind.Literal or SymbolKind.Comma:
                    tokens.Add(new FormatToken(TokenKind.Literal, symbol.Character));
                    break;
                case SymbolKind.Fill:
                    tokens.Add(new FormatToken(TokenKind.Fill, symbol.Character));
                    break;
                default:
                    return null;
            }
        }

        if (hasHalves)
        {
            TakeHalves(tokens, lastHour);
        }

        return hasNames && !language.HasNames
            ? null
            : SectionOf([.. tokens], new DateForm(language.Names, SystemForm.None, decimals, isElapsedOnly), color, condition);
    }

    /// <summary>A section in the form of the system.</summary>
    public static FormatSection OfSystem(SystemForm system, uint? color, FormatCondition? condition) =>
        SectionOf([], new DateForm(null, system, 0, false), color, condition);

    private static FormatSection SectionOf(FormatToken[] tokens, DateForm form, uint? color, FormatCondition? condition) => new()
    {
        Shape = SectionShape.Date,
        Tokens = tokens,
        Color = color,
        Condition = condition,
        Size = SectionSize.Unknown,
        Date = form,
    };

    private static FormatToken PartOf(Symbol symbol) => symbol.Character switch
    {
        'y' => new(TokenKind.Year, 'y', symbol.Length <= 2 ? 2 : 4),
        'm' => new(TokenKind.Month, 'm', symbol.Length > 5 ? 4 : symbol.Length),
        'd' => new(TokenKind.Day, 'd', Math.Min(symbol.Length, 4)),
        'h' => new(TokenKind.Hour, 'h', Math.Min(symbol.Length, 2)),
        _ => new(TokenKind.Second, 's', Math.Min(symbol.Length, 2)),
    };

    /// <summary>Only the hour right before each AM/PM and the last one of the section count to twelve.</summary>
    private static void TakeHalves(List<FormatToken> tokens, int hour)
    {
        if (hour >= 0)
        {
            tokens[hour] = tokens[hour] with { Kind = TokenKind.HourOfHalf };
        }
    }

    /// <summary>With a language A/P is the same as AM/PM; without one it shows the letters as they are written.</summary>
    private static void AddHalfOfDay(List<FormatToken> tokens, Symbol symbol, SectionLanguage language)
    {
        if (symbol.Length == 0 || language.IsNamed)
        {
            tokens.Add(new FormatToken(TokenKind.HalfOfDay, 'a'));
            return;
        }

        tokens.Add(new FormatToken(TokenKind.Morning, symbol.Character));
        tokens.Add(new FormatToken(TokenKind.Afternoon, (char)symbol.Length));
    }

    /// <summary>Whether the next part of the date is the seconds or their decimals; AM/PM and literals do not count.</summary>
    private static bool IsBeforeSeconds(List<Symbol> symbols, int index)
    {
        for (var i = index + 1; i < symbols.Count; i++)
        {
            switch (symbols[i].Kind)
            {
                case SymbolKind.Date:
                    return symbols[i].Character == 's';
                case SymbolKind.Elapsed:
                    return false;
                case SymbolKind.Dot when PlacesFrom(symbols, i + 1) > 0:
                    return true;
            }
        }

        return false;
    }

    private static int PlacesFrom(List<Symbol> symbols, int start)
    {
        var end = start;
        while (end < symbols.Count && symbols[end] is { Kind: SymbolKind.Placeholder, Character: '0' })
        {
            end++;
        }

        return end - start;
    }
}
