using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>Cuts a formula without "=" into tokens. Throws <see cref="FormulaException"/>.</summary>
internal sealed class Lexer
{
    private static readonly (string Text, CellError Error)[] s_errors =
    [
        ("#NULL!", CellError.Null), ("#DIV/0!", CellError.Div0), ("#VALUE!", CellError.Value), ("#REF!", CellError.Ref), ("#NAME?", CellError.Name),
        ("#NUM!", CellError.Num), ("#N/A", CellError.NA), ("#SPILL!", CellError.Spill), ("#CALC!", CellError.Calc),
    ];

    private readonly string _text;
    private readonly List<Token> _tokens = new(16);
    private int _at;
    private bool _space;

    private Lexer(string text) => _text = text;

    private enum Shape
    {
        None,
        Cell,
        Column,
        Row,
    }

    public static List<Token> Read(string text)
    {
        var lexer = new Lexer(text);
        while (true)
        {
            var start = lexer._at;
            lexer._at = lexer.SkipSpaces(lexer._at);
            lexer._space = lexer._at > start;
            if (lexer._at == text.Length)
            {
                lexer.Add(TokenKind.End, lexer._at);
                return lexer._tokens;
            }

            lexer.Next();
        }
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || char.IsSurrogate(c) || c is '_' or '.' or '\\' or '?' or '$'
        || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    // Excel writes "½!A1", "x–y!A1" and "x²!A1" without quotes.
    private static bool IsSheetSign(char c) => c >= '\u0080' && !IsWordChar(c) && !char.IsWhiteSpace(c) && !char.IsControl(c);

    private static FormulaException Fail(int position) => new(FormulaProblem.Syntax, position);

    private char CharAt(int i) => i < _text.Length ? _text[i] : '\0';

    private int SkipSpaces(int i)
    {
        while (i < _text.Length && char.IsWhiteSpace(_text[i]))
        {
            i++;
        }

        return i;
    }

    private int WordEnd(int i)
    {
        while (i < _text.Length && IsWordChar(_text[i]))
        {
            i++;
        }

        return i;
    }

    private int SheetEnd(int i)
    {
        while (i < _text.Length && (IsWordChar(_text[i]) || IsSheetSign(_text[i])))
        {
            i++;
        }

        return i;
    }

    private void Add(TokenKind kind, int start, string text = "") =>
        _tokens.Add(new Token { Kind = kind, Start = start, Length = _at - start, SpaceBefore = _space, Text = text });

    private void Add(Token token) => _tokens.Add(token with { Length = _at - token.Start, SpaceBefore = _space });

    private void Single(TokenKind kind, int length)
    {
        var start = _at;
        _at += length;
        Add(kind, start, length == 1 && kind != TokenKind.Operator ? "" : _text.Substring(start, length));
    }

    private void Next()
    {
        var c = _text[_at];
        switch (c)
        {
            case '(':
                Single(TokenKind.Open, 1);
                break;
            case ')':
                Single(TokenKind.Close, 1);
                break;
            case ',':
                Single(TokenKind.Comma, 1);
                break;
            case ';':
                Single(TokenKind.Semicolon, 1);
                break;
            case '{':
                Single(TokenKind.OpenBrace, 1);
                break;
            case '}':
                Single(TokenKind.CloseBrace, 1);
                break;
            case '+' or '-' or '*' or '/' or '^' or '&' or '=' or '%' or '@' or ':':
                Single(TokenKind.Operator, 1);
                break;
            case '<':
                Single(TokenKind.Operator, CharAt(_at + 1) is '>' or '=' ? 2 : 1);
                break;
            case '>':
                Single(TokenKind.Operator, CharAt(_at + 1) == '=' ? 2 : 1);
                break;
            case '#':
                Hash();
                break;
            case '"':
                Quoted();
                break;
            case '\'':
                QuotedSheet();
                break;
            case '[':
                Bracket(_at);
                break;
            default:
                if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(CharAt(_at + 1))))
                {
                    Digits();
                }
                else if (char.IsLetter(c) || char.IsSurrogate(c) || c is '_' or '\\' or '$')
                {
                    Word();
                }
                else if (!IsSheetSign(c) || !TryBareSheet())
                {
                    throw Fail(_at);
                }

                break;
        }
    }

    private bool TryError(out CellError error, out int length)
    {
        foreach (var (literal, value) in s_errors)
        {
            if (_text.AsSpan(_at).StartsWith(literal, StringComparison.OrdinalIgnoreCase))
            {
                (error, length) = (value, literal.Length);
                return true;
            }
        }

        (error, length) = (CellError.None, 0);
        return false;
    }

    private void Hash()
    {
        if (TryError(out var error, out var length))
        {
            Error(_at, error, length);
        }
        else
        {
            Single(TokenKind.Operator, 1);
        }
    }

    private void Error(int start, CellError error, int length)
    {
        var target = _at;
        _at += length;

        // What Excel leaves of a reference to a deleted sheet: "#REF!A1".
        var isFileOnly = error == CellError.Ref && (char.IsAsciiLetterOrDigit(CharAt(_at)) || CharAt(_at) == '$');
        if (isFileOnly)
        {
            _at = WordEnd(_at);
            if (CharAt(_at) == ':')
            {
                _at = WordEnd(_at + 1);
            }
        }

        Add(new Token { Kind = TokenKind.Error, Start = start, Length = 0, TargetStart = target, Error = error, IsFileOnly = isFileOnly, Text = "" });
    }

    // Excel reads a constant below the smallest normal number as 0.
    private static bool IsNearZero(string text, out double number)
    {
        var isNumber = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var read);
        number = 0;
        return isNumber && Math.Abs(read) < 2.2250738585072014e-308;
    }

    /// <summary>The place behind the quote that closes the one at <paramref name="start"/>; a doubled quote is part of the text.</summary>
    private int QuotedEnd(int start)
    {
        var quote = _text[start];
        for (var i = start + 1; i < _text.Length; i++)
        {
            if (_text[i] == quote)
            {
                if (CharAt(i + 1) != quote)
                {
                    return i + 1;
                }

                i++;
            }
        }

        throw Fail(start);
    }

    private void Quoted()
    {
        var start = _at;
        _at = QuotedEnd(start);
        Add(TokenKind.Text, start, _text[(start + 1)..(_at - 1)].Replace("\"\"", "\"", StringComparison.Ordinal));
    }

    private void QuotedSheet()
    {
        var start = _at;
        var end = QuotedEnd(start);
        var sheet = _text[(start + 1)..(end - 1)].Replace("''", "'", StringComparison.Ordinal);
        if (sheet.Length == 0 || CharAt(end) != '!')
        {
            throw Fail(start);
        }

        _at = end + 1;
        if (sheet.Contains('[', StringComparison.Ordinal))
        {
            Unsupported(start, NotSupported.ExternalReference);
        }
        else if (sheet.Contains(':', StringComparison.Ordinal))
        {
            Unsupported(start, NotSupported.SheetSpan);
        }
        else
        {
            Target(start, sheet);
        }
    }

    /// <summary>"[1]Sheet1!A1" and "[1]!Name" lie in another file; "[@Qty]" is a column of a table.</summary>
    private void Bracket(int start)
    {
        _at = BracketEnd(_at);
        var mark = SheetEnd(_at);
        if (CharAt(mark) == ':')
        {
            mark = SheetEnd(mark + 1);
        }

        if (CharAt(mark) == '!')
        {
            _at = mark + 1;
            Unsupported(start, NotSupported.ExternalReference);
            MarkBareSheet(start, mark);
        }
        else
        {
            StructuredReference(start, start);
        }
    }

    private void StructuredReference(int start, int target) =>
        Add(new Token { Kind = TokenKind.Unsupported, Start = start, Length = 0, TargetStart = target, Unsupported = NotSupported.StructuredReference, Text = "" });

    /// <summary>Brackets nest, and in a column name an apostrophe escapes the next character.</summary>
    private int BracketEnd(int start)
    {
        var depth = 0;
        for (var i = start; i < _text.Length; i++)
        {
            switch (_text[i])
            {
                case '\'':
                    i++;
                    break;
                case '[':
                    depth++;
                    break;
                case ']' when --depth == 0:
                    return i + 1;
            }
        }

        throw Fail(start);
    }

    /// <summary>Takes what stands behind the "!" of a part that is not supported into its one token.</summary>
    private void Unsupported(int start, NotSupported why)
    {
        var (space, target) = (_space, _at);
        Target(start, "");
        _tokens[^1] = new Token
        {
            Kind = TokenKind.Unsupported,
            Start = start,
            Length = _at - start,
            TargetStart = target,
            SpaceBefore = space,
            Unsupported = why,
            Text = "",
        };
    }

    /// <summary>What may stand behind a sheet: a reference, a name or #REF!.</summary>
    private void Target(int start, string sheet)
    {
        if (CharAt(_at) == '#' && TryError(out var error, out var length) && error == CellError.Ref)
        {
            Error(start, error, length);
            return;
        }

        var c = CharAt(_at);
        if (char.IsAsciiDigit(c))
        {
            if (!TryReference(start, sheet, _at))
            {
                throw Fail(start);
            }
        }
        else if (char.IsLetter(c) || char.IsSurrogate(c) || c is '_' or '\\' or '$')
        {
            var target = _at;
            var end = WordEnd(_at);
            if (CharAt(end) is '(' or '!')
            {
                throw Fail(start);
            }

            if (CharAt(end) == '[')
            {
                _at = BracketEnd(end);
                StructuredReference(start, target);
            }
            else if (!TryReference(start, sheet, target))
            {
                Name(start, sheet, target, end);
            }
        }
        else
        {
            throw Fail(start);
        }
    }

    private void Name(int start, string? sheet, int target, int end)
    {
        var word = _text[target..end];
        if (word.Contains('$', StringComparison.Ordinal))
        {
            throw Fail(start);
        }

        _at = end;
        Add(new Token { Kind = TokenKind.Name, Start = start, Length = 0, Sheet = sheet, TargetStart = target, Text = word });
    }

    private void Digits()
    {
        var start = _at;
        var word = WordEnd(start);
        if (CharAt(word) == '!')
        {
            _at = word + 1;
            Target(start, _text[start..word]);
            return;
        }

        if (TryReference(start, null, start))
        {
            return;
        }

        var i = SkipDigits(start);
        if (CharAt(i) == '.')
        {
            i = SkipDigits(i + 1);
        }

        if (CharAt(i) is 'e' or 'E')
        {
            var digits = CharAt(i + 1) is '+' or '-' ? i + 2 : i + 1;
            if (char.IsAsciiDigit(CharAt(digits)))
            {
                i = SkipDigits(digits);
            }
        }

        _at = i;
        var written = _text[start..i];
        if (IsWordChar(CharAt(i)) || !(Coercion.TryNumber(written, CultureInfo.InvariantCulture, false, out var number) || IsNearZero(written, out number)))
        {
            throw Fail(start);
        }

        Add(new Token { Kind = TokenKind.Number, Start = start, Length = 0, Number = number, Text = "" });
    }

    private int SkipDigits(int i)
    {
        while (char.IsAsciiDigit(CharAt(i)))
        {
            i++;
        }

        return i;
    }

    private void Word()
    {
        var start = _at;
        var end = WordEnd(start);
        var next = CharAt(end);
        if (IsSheetSign(next) && TryBareSheet())
        {
            return;
        }

        var word = _text.AsSpan(start, end - start);
        var hasDollar = word.Contains('$');
        if (next is '(' or '!' or '[' && hasDollar)
        {
            throw Fail(start);
        }

        switch (next)
        {
            case '(':
                _at = end;
                Add(TokenKind.Function, start, word.ToString());
                return;
            case '!':
                _at = end + 1;
                Target(start, word.ToString());
                return;
            case '[':
                _at = BracketEnd(end);
                StructuredReference(start, start);
                return;
            case ':' when !hasDollar && IsSheetSpan(start, end, out var mark):
                _at = mark + 1;
                Unsupported(start, NotSupported.SheetSpan);
                MarkBareSheet(start, mark);
                return;
        }

        if (TryReference(start, null, start))
        {
            return;
        }

        if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || word.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
        {
            _at = end;
            Add(TokenKind.Logical, start, word.ToString().ToUpperInvariant());
            return;
        }

        Name(start, null, start, end);
    }

    /// <summary>What begins with a sheet, or two, that would be no name: "x–y!A1".</summary>
    private bool TryBareSheet()
    {
        var start = _at;
        var end = SheetEnd(start);
        var isSpan = CharAt(end) == ':';
        var mark = isSpan ? SheetEnd(end + 1) : end;
        if (CharAt(mark) != '!' || (isSpan && mark == end + 1) || _text.AsSpan(start, mark - start).Contains('$'))
        {
            return false;
        }

        _at = mark + 1;
        if (isSpan)
        {
            Unsupported(start, NotSupported.SheetSpan);
        }
        else
        {
            Target(start, _text[start..mark]);
        }

        MarkBareSheet(start, mark);
        return true;
    }

    private void MarkBareSheet(int start, int mark)
    {
        for (var i = start; i < mark; i++)
        {
            if (IsSheetSign(_text[i]))
            {
                _tokens[^1] = _tokens[^1] with { BareSheet = mark - start };
                return;
            }
        }
    }

    /// <summary>"First:Last!A1" names two sheets, unless the first word is a cell and the second is not: a sheet named like a cell is quoted.</summary>
    private bool IsSheetSpan(int start, int end, out int mark)
    {
        mark = SheetEnd(end + 1);
        return mark > end + 1 && CharAt(mark) == '!'
            && !(Parse(start, end, out _) == Shape.Cell && Parse(end + 1, mark, out _) != Shape.Cell);
    }

    /// <summary>A cell, or two cells, columns or rows with ":" between them, from <paramref name="target"/> on.</summary>
    private bool TryReference(int start, string? sheet, int target)
    {
        var end = WordEnd(target);
        var shape = Parse(target, end, out var first);
        if (shape == Shape.None)
        {
            return false;
        }

        var last = first;
        var merged = false;
        var colon = SkipSpaces(end);
        if (CharAt(colon) == ':')
        {
            var second = SkipSpaces(colon + 1);
            var secondEnd = WordEnd(second);
            if (Parse(second, secondEnd, out var other) == shape && CharAt(secondEnd) is not ('(' or '!' or '[' or '#'))
            {
                (last, end, merged) = (other, secondEnd, true);
            }
        }

        // A column or row alone is a name or a number.
        if (!merged && shape != Shape.Cell)
        {
            return false;
        }

        _at = end;
        Add(new Token { Kind = TokenKind.Reference, Start = start, Length = 0, Sheet = sheet, TargetStart = target, First = first, Last = last, Text = "" });
        return true;
    }

    /// <summary>Reads a whole word as a cell ("$A$1"), a column ("$A") or a row ("$1") of a sheet.</summary>
    private Shape Parse(int start, int end, out RefPart part)
    {
        part = default;
        var i = start;
        var dollar = i < end && _text[i] == '$';
        i += dollar ? 1 : 0;

        var col = 0;
        var letters = 0;
        for (; i < end && char.IsAsciiLetter(_text[i]); i++, letters++)
        {
            col = (col * 26) + (_text[i] | 0x20) - 'a' + 1;
            if (col > CellRef.MaxColumns)
            {
                return Shape.None;
            }
        }

        if (letters > 0 && i == end)
        {
            part = new RefPart(-1, col - 1, false, dollar);
            return Shape.Column;
        }

        var rowDollar = dollar;
        if (letters > 0)
        {
            rowDollar = i < end && _text[i] == '$';
            i += rowDollar ? 1 : 0;
        }

        if (i == end)
        {
            return Shape.None;
        }

        var row = 0;
        for (; i < end; i++)
        {
            if (!char.IsAsciiDigit(_text[i]))
            {
                return Shape.None;
            }

            row = (row * 10) + _text[i] - '0';
            if (row > CellRef.MaxRows)
            {
                return Shape.None;
            }
        }

        if (row == 0)
        {
            return Shape.None;
        }

        part = letters > 0 ? new RefPart(row - 1, col - 1, rowDollar, dollar) : new RefPart(row - 1, -1, rowDollar, false);
        return letters > 0 ? Shape.Cell : Shape.Row;
    }
}
