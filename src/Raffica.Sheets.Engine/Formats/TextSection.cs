namespace Raffica.Sheets.Engine.Formats;

/// <summary>The section for texts and logical values: the fourth one, or the last one when it has an @.</summary>
internal static class TextSection
{
    /// <summary>Excel shows no longer text where the section adds something to it; a text alone may have any length.</summary>
    private const int MaxLength = 255;

    /// <summary>Null for symbols that a text cannot have.</summary>
    public static FormatSection? Build(List<Symbol> symbols, int literalSize, uint? color)
    {
        var tokens = new List<FormatToken>(symbols.Count);
        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            switch (symbol.Kind)
            {
                case SymbolKind.Text or SymbolKind.General:
                    if (tokens.Exists(token => token.Kind == TokenKind.Text && (token.Character != '@' || symbol.Kind == SymbolKind.General)))
                    {
                        return null; // General stands for the text as well, but only once and not beside an @
                    }

                    tokens.Add(new FormatToken(TokenKind.Text, symbol.Character));
                    break;
                case SymbolKind.Comma when i > 0 && symbols[i - 1].Kind == SymbolKind.Comma:
                    break; // several stand for one
                case SymbolKind.Literal or SymbolKind.Comma or SymbolKind.Colon:
                    tokens.Add(new FormatToken(TokenKind.Literal, symbol.Character));
                    break;
                case SymbolKind.Fill:
                    tokens.Add(new FormatToken(TokenKind.Fill, symbol.Character));
                    break;
                default:
                    return null;
            }
        }

        if (tokens.Count == 0 && literalSize == 0 && color is not null)
        {
            tokens.Add(new FormatToken(TokenKind.Text, '@')); // [Red] alone colours the text; an empty section hides it
        }

        return new FormatSection { Shape = SectionShape.Text, Tokens = [.. tokens], Color = color };
    }

    public static FormattedValue Render(FormatSection section, string value)
    {
        if (section.Tokens is [{ Kind: TokenKind.Text }])
        {
            return new FormattedValue(value, section.Color, -1, '\0', false);
        }

        var length = 0;
        foreach (var token in section.Tokens)
        {
            length += token.Kind switch { TokenKind.Text => value.Length, TokenKind.Fill => 0, _ => 1 };
        }

        if (length > MaxLength)
        {
            return new FormattedValue(NumberFormat.OverflowText, section.Color, -1, '\0', true);
        }

        var text = new TextBuffer(stackalloc char[MaxLength]);
        var fillAt = -1;
        var fill = '\0';
        foreach (var token in section.Tokens)
        {
            switch (token.Kind)
            {
                case TokenKind.Text:
                    text.Append(value);
                    break;
                case TokenKind.Fill:
                    (fillAt, fill) = (text.Length, token.Character); // Excel fills at the last one only
                    break;
                default:
                    text.Append(token.Character);
                    break;
            }
        }

        return new FormattedValue(text.ToString(), section.Color, fillAt, fill, false);
    }
}
