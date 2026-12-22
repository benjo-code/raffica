using System.Globalization;
using System.Text;
using Engine.Common;

namespace Engine.CSharp.Parser;

/// <summary>One part of a reference: absolute (the row or column itself) or relative (an offset from the formula's cell).</summary>
public readonly record struct RefPart(int Row, bool RowAbs, int Col, bool ColAbs)
{
    public int RowAt(int baseRow) => RowAbs ? Row : baseRow + Row;
    public int ColAt(int baseCol) => ColAbs ? Col : baseCol + Col;
}

public enum T : byte { End, Num, Str, Bool, Err, Cell, Cols, Rows, Name, Func, LParen, RParen, Comma, Semi, LBrace, RBrace, Op }

public struct Tok
{
    public T Kind;
    public string? Text;      // operator, name, function name (upper case, prefixes kept), string literal
    public double Num;
    public ErrorKind Error;
    public string? Sheet;     // explicit sheet prefix
    public RefPart A, B;      // Cell: A; Cols and Rows: A to B
    public bool SpaceBefore;
}

/// <summary>
/// Excel's formula tokens. References are stored relative to the formula's cell where they are relative, so two cells of a
/// shared formula give the same tokens and the same <see cref="Key"/>.
/// </summary>
public sealed class Lexer
{
    readonly string _s;
    readonly int _row, _col;
    readonly bool _r1c1;
    int _i;

    Lexer(string s, int row, int col, bool r1c1) { _s = s; _row = row; _col = col; _r1c1 = r1c1; }

    public static List<Tok> Tokenize(string text, int row, int col, bool r1c1 = false)
    {
        var lx = new Lexer(text, row, col, r1c1);
        var list = new List<Tok>(16);
        while (true)
        {
            var t = lx.Next();
            list.Add(t);
            if (t.Kind == T.End) return list;
        }
    }

    /// <summary>A text that is equal for every cell of a shared formula and different for any other formula.</summary>
    public static string Key(List<Tok> toks)
    {
        var sb = new StringBuilder(64);
        foreach (var t in toks)
        {
            sb.Append((char)('a' + (int)t.Kind));
            switch (t.Kind)
            {
                case T.Num: sb.Append(t.Num.ToString("R", CultureInfo.InvariantCulture)); break;
                case T.Str: sb.Append(t.Text!.Length).Append(':').Append(t.Text); break;
                case T.Err: sb.Append((int)t.Error); break;
                case T.Bool: sb.Append(t.Num); break;
                case T.Name: case T.Func: case T.Op: sb.Append(t.Text); break;
                case T.Cell: case T.Cols: case T.Rows:
                    if (t.Sheet is not null) sb.Append(t.Sheet.Length).Append('!').Append(t.Sheet);
                    Part(sb, t.A);
                    if (t.Kind != T.Cell) Part(sb, t.B);
                    break;
            }
            sb.Append(t.SpaceBefore ? '~' : '|');
        }
        return sb.ToString();

        static void Part(StringBuilder sb, RefPart p) =>
            sb.Append(p.RowAbs ? 'R' : 'r').Append(p.Row).Append(p.ColAbs ? 'C' : 'c').Append(p.Col);
    }

    static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c is '_' or '\\' || c > 127;
    static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '\\' or '?' || c > 127;

    Tok Next()
    {
        bool space = false;
        while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) { _i++; space = true; }
        var t = Next0();
        t.SpaceBefore = space;
        return t;
    }

    Tok Next0()
    {
        if (_i >= _s.Length) return new Tok { Kind = T.End };
        char c = _s[_i];
        switch (c)
        {
            case '"': return String();
            case '(': _i++; return new Tok { Kind = T.LParen };
            case ')': _i++; return new Tok { Kind = T.RParen };
            case ',': _i++; return new Tok { Kind = T.Comma };
            case ';': _i++; return new Tok { Kind = T.Semi };
            case '{': _i++; return new Tok { Kind = T.LBrace };
            case '}': _i++; return new Tok { Kind = T.RBrace };
            case '\'':
                {
                    var sheet = Quoted();
                    if (_i < _s.Length && _s[_i] == '!') { _i++; return WithSheet(sheet); }
                    throw new FormatException("quoted name without '!'");
                }
            case '#':
                foreach (var lit in ErrorText.Literals)
                    if (string.Compare(_s, _i, lit, 0, lit.Length, StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        _i += lit.Length;
                        return new Tok { Kind = T.Err, Error = ErrorText.Parse(lit) };
                    }
                _i++;
                return Op("#");
            case '<':
                if (Peek(1) == '>') { _i += 2; return Op("<>"); }
                if (Peek(1) == '=') { _i += 2; return Op("<="); }
                _i++; return Op("<");
            case '>':
                if (Peek(1) == '=') { _i += 2; return Op(">="); }
                _i++; return Op(">");
            case '+': case '-': case '*': case '/': case '^': case '&': case '=': case '%': case ':': case '@':
                _i++; return Op(c.ToString());
        }
        if (char.IsAsciiDigit(c) || c == '.' || c == '$') return NumberOrRef(null);
        if (IsNameStart(c)) return Word(null);
        throw new FormatException($"unexpected '{c}'");
    }

    char Peek(int k) => _i + k < _s.Length ? _s[_i + k] : '\0';

    static Tok Op(string op) => new() { Kind = T.Op, Text = op };

    Tok String()
    {
        var sb = new StringBuilder();
        _i++;
        while (true)
        {
            if (_i >= _s.Length) throw new FormatException("unterminated string");
            char c = _s[_i++];
            if (c == '"') { if (Peek(0) == '"') { sb.Append('"'); _i++; continue; } break; }
            sb.Append(c);
        }
        return new Tok { Kind = T.Str, Text = sb.ToString() };
    }

    string Quoted()
    {
        var sb = new StringBuilder();
        _i++;
        while (true)
        {
            if (_i >= _s.Length) throw new FormatException("unterminated quoted name");
            char c = _s[_i++];
            if (c == '\'') { if (Peek(0) == '\'') { sb.Append('\''); _i++; continue; } break; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>The token after "Sheet!": a reference or a name local to that sheet.</summary>
    Tok WithSheet(string sheet)
    {
        if (_i >= _s.Length) throw new FormatException("nothing after '!'");
        char c = _s[_i];
        if (c == '#' && string.Compare(_s, _i, "#REF!", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { _i += 5; return new Tok { Kind = T.Err, Error = ErrorKind.Ref }; }
        var t = char.IsAsciiDigit(c) || c == '$' ? NumberOrRef(sheet) : Word(sheet);
        if (t.Kind is not (T.Cell or T.Cols or T.Rows or T.Name)) throw new FormatException("a sheet prefix before something that is not a reference");
        return t;
    }

    /// <summary>A number, a row range (2:5, $2:$5) or, after a '$', a cell or column reference.</summary>
    Tok NumberOrRef(string? sheet)
    {
        int start = _i;
        if (_s[_i] == '$')
        {
            if (char.IsAsciiDigit(Peek(1)) && TryRows(sheet, out var rows)) return rows;
            return Word(sheet);
        }
        if (TryRows(sheet, out var r)) return r;
        if (sheet is not null) throw new FormatException("a number after a sheet prefix");
        int j = _i;
        while (j < _s.Length && char.IsAsciiDigit(_s[j])) j++;
        if (j < _s.Length && _s[j] == '.') { j++; while (j < _s.Length && char.IsAsciiDigit(_s[j])) j++; }
        if (j < _s.Length && (_s[j] == 'E' || _s[j] == 'e'))
        {
            int k = j + 1;
            if (k < _s.Length && (_s[k] == '+' || _s[k] == '-')) k++;
            if (k < _s.Length && char.IsAsciiDigit(_s[k])) { while (k < _s.Length && char.IsAsciiDigit(_s[k])) k++; j = k; }
        }
        _i = j;
        return new Tok { Kind = T.Num, Num = double.Parse(_s.AsSpan(start, j - start), NumberStyles.Float, CultureInfo.InvariantCulture) };
    }

    bool TryRows(string? sheet, out Tok tok)
    {
        tok = default;
        int i = _i;
        if (!RowPart(ref i, out bool a1, out int r1) || i >= _s.Length || _s[i] != ':') return false;
        i++;
        if (!RowPart(ref i, out bool a2, out int r2)) return false;
        if (i < _s.Length && (IsNameChar(_s[i]) || _s[i] == '(')) return false;
        _i = i;
        tok = new Tok
        {
            Kind = T.Rows, Sheet = sheet,
            A = new RefPart(a1 ? r1 : r1 - _row, a1, 0, true),
            B = new RefPart(a2 ? r2 : r2 - _row, a2, A1.MaxCols - 1, true),
        };
        return true;
    }

    bool RowPart(ref int i, out bool abs, out int row)
    {
        abs = false; row = 0;
        if (i < _s.Length && _s[i] == '$') { abs = true; i++; }
        int n = 0, v = 0;
        while (i < _s.Length && char.IsAsciiDigit(_s[i]) && n < 8) { v = v * 10 + (_s[i] - '0'); i++; n++; }
        if (n == 0 || v < 1 || v > A1.MaxRows) return false;
        row = v - 1;
        return true;
    }

    /// <summary>A name, a function, TRUE or FALSE, a cell reference, a column range, or a sheet prefix.</summary>
    Tok Word(string? sheet)
    {
        int start = _i;
        if (_r1c1 && TryR1C1(sheet, out var rc)) return rc;
        int j = _i;
        while (j < _s.Length && (IsNameChar(_s[j]) || _s[j] == '$')) j++;
        var word = _s.AsSpan(start, j - start);
        // a sheet prefix: Sheet1!A1
        if (j < _s.Length && _s[j] == '!' && sheet is null && word.IndexOf('$') < 0)
        {
            _i = j + 1;
            return WithSheet(word.ToString());
        }
        if (j < _s.Length && _s[j] == '(' && sheet is null && word.IndexOf('$') < 0)
        {
            _i = j;
            return new Tok { Kind = T.Func, Text = word.ToString().ToUpperInvariant() };
        }
        if (!_r1c1 && TryCell(word, out var part))
        {
            _i = j;
            return new Tok { Kind = T.Cell, Sheet = sheet, A = part };
        }
        // a column range A:C (each side letters only)
        if (!_r1c1 && j < _s.Length && _s[j] == ':' && TryCol(word, out bool ca1, out int c1))
        {
            int k = j + 1, s2 = k;
            while (k < _s.Length && (char.IsAsciiLetter(_s[k]) || _s[k] == '$')) k++;
            if (TryCol(_s.AsSpan(s2, k - s2), out bool ca2, out int c2) && !(k < _s.Length && (IsNameChar(_s[k]) || _s[k] == '(')))
            {
                _i = k;
                return new Tok
                {
                    Kind = T.Cols, Sheet = sheet,
                    A = new RefPart(0, true, ca1 ? c1 : c1 - _col, ca1),
                    B = new RefPart(A1.MaxRows - 1, true, ca2 ? c2 : c2 - _col, ca2),
                };
            }
        }
        _i = j;
        if (word.IndexOf('$') >= 0) throw new FormatException("bad reference " + word.ToString());
        if (sheet is null && (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || word.Equals("FALSE", StringComparison.OrdinalIgnoreCase)))
            return new Tok { Kind = T.Bool, Num = word[0] is 'T' or 't' ? 1 : 0 };
        return new Tok { Kind = T.Name, Sheet = sheet, Text = word.ToString() };
    }

    bool TryCell(ReadOnlySpan<char> w, out RefPart part)
    {
        part = default;
        int i = 0;
        bool ca = false, ra = false;
        if (i < w.Length && w[i] == '$') { ca = true; i++; }
        int col = 0, n = 0;
        while (i < w.Length && char.IsAsciiLetter(w[i])) { col = col * 26 + (char.ToUpperInvariant(w[i]) - 'A' + 1); i++; n++; if (n > 3) return false; }
        if (n == 0) return false;
        if (i < w.Length && w[i] == '$') { ra = true; i++; }
        int row = 0, d = 0;
        while (i < w.Length && char.IsAsciiDigit(w[i])) { row = row * 10 + (w[i] - '0'); i++; d++; if (d > 7) return false; }
        if (d == 0 || i != w.Length || row < 1 || row > A1.MaxRows || col > A1.MaxCols) return false;
        row--; col--;
        part = new RefPart(ra ? row : row - _row, ra, ca ? col : col - _col, ca);
        return true;
    }

    static bool TryCol(ReadOnlySpan<char> w, out bool abs, out int col)
    {
        abs = false; col = 0;
        int i = 0;
        if (i < w.Length && w[i] == '$') { abs = true; i++; }
        int n = 0;
        while (i < w.Length && char.IsAsciiLetter(w[i])) { col = col * 26 + (char.ToUpperInvariant(w[i]) - 'A' + 1); i++; n++; }
        if (n is 0 or > 3 || i != w.Length || col > A1.MaxCols) return false;
        col--;
        return true;
    }

    /// <summary>R1C1 references (INDIRECT with a1 FALSE): R2C3, R[-1]C, RC[2], R2 (a row), C3 (a column).</summary>
    bool TryR1C1(string? sheet, out Tok tok)
    {
        tok = default;
        int i = _i;
        bool hasR = false, hasC = false, ra = false, ca = false;
        int r = 0, c = 0;
        if (i < _s.Length && (_s[i] is 'R' or 'r')) { hasR = true; i++; if (!Index(ref i, out ra, out r)) return false; }
        if (i < _s.Length && (_s[i] is 'C' or 'c')) { hasC = true; i++; if (!Index(ref i, out ca, out c)) return false; }
        if (!hasR && !hasC) return false;
        if (i < _s.Length && (IsNameChar(_s[i]) || _s[i] == '(')) return false;
        _i = i;
        if (hasR && hasC) tok = new Tok { Kind = T.Cell, Sheet = sheet, A = new RefPart(r, ra, c, ca) };
        else if (hasR) tok = new Tok { Kind = T.Rows, Sheet = sheet, A = new RefPart(r, ra, 0, true), B = new RefPart(r, ra, A1.MaxCols - 1, true) };
        else tok = new Tok { Kind = T.Cols, Sheet = sheet, A = new RefPart(0, true, c, ca), B = new RefPart(A1.MaxRows - 1, true, c, ca) };
        return true;

        bool Index(ref int i, out bool abs, out int v)
        {
            abs = false; v = 0;
            if (i < _s.Length && _s[i] == '[')
            {
                int j = _s.IndexOf(']', i);
                if (j < 0 || !int.TryParse(_s.AsSpan(i + 1, j - i - 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) return false;
                i = j + 1;
                return true;
            }
            int n = 0, x = 0;
            while (i < _s.Length && char.IsAsciiDigit(_s[i])) { x = x * 10 + (_s[i] - '0'); i++; n++; }
            if (n == 0) return true;   // R or C alone: the formula's own row or column
            abs = true; v = x - 1;
            return x >= 1;
        }
    }
}
