using Engine.Common;
using Engine.CSharp.Functions;

namespace Engine.CSharp.Parser;

/// <summary>What the parser needs from the workbook: sheet indexes and defined names.</summary>
public interface IParseHost
{
    int FindSheet(string name);
    /// <summary>The text of a defined name visible from <paramref name="sheet"/> (a sheet's own name first), or null.</summary>
    string? FindName(string name, int sheet);
}

/// <summary>
/// Recursive descent over Excel's grammar, lowest precedence first: comparisons, &amp;, + -, * /, ^, %, unary - +,
/// ':' (range), postfix '#' (spill) and prefix '@'. Function names lose Excel's _xlfn. and _xlws. prefixes.
/// </summary>
public sealed class FormulaParser
{
    readonly List<Tok> _t;
    readonly IParseHost _host;
    readonly int _sheet;
    readonly List<RefNode> _refs = [];
    readonly List<(string Name, int Slot)> _scope = [];
    int _p, _locals, _nameDepth;
    bool _volatile;
    string? _unsupported;

    FormulaParser(List<Tok> tokens, IParseHost host, int sheet) { _t = tokens; _host = host; _sheet = sheet; }

    public static FormulaDef Parse(List<Tok> tokens, IParseHost host, int sheet)
    {
        var p = new FormulaParser(tokens, host, sheet);
        Node root;
        try
        {
            root = p.ParseExpr();
            if (p.Peek.Kind != T.End) throw new FormatException("unexpected token after the end of the formula");
        }
        catch (FormatException e)
        {
            return new FormulaDef { Root = new ConstNode(Val.Err(ErrorKind.Name)), Refs = [], Unsupported = "parse error: " + e.Message };
        }
        return new FormulaDef { Root = root, Refs = p._refs.ToArray(), Volatile = p._volatile, Unsupported = p._unsupported, Locals = p._locals };
    }

    /// <summary>Parses a formula text at a cell (the cell only matters for relative references).</summary>
    public static FormulaDef Parse(string text, IParseHost host, int sheet, int row, int col)
    {
        List<Tok> toks;
        try { toks = Lexer.Tokenize(text, row, col); }
        catch (FormatException e) { return new FormulaDef { Root = new ConstNode(Val.Err(ErrorKind.Name)), Refs = [], Unsupported = "parse error: " + e.Message }; }
        return Parse(toks, host, sheet);
    }

    Tok Peek => _t[_p];
    Tok Take() => _t[_p++];
    bool IsOp(string op) => Peek.Kind == T.Op && Peek.Text == op;

    void Expect(T kind)
    {
        if (Peek.Kind != kind) throw new FormatException($"expected {kind}, found {Peek.Kind}");
        _p++;
    }

    Node ParseExpr() => ParseCompare();

    Node ParseCompare()
    {
        var l = ParseConcat();
        while (Peek.Kind == T.Op)
        {
            BinOp op;
            switch (Peek.Text)
            {
                case "=": op = BinOp.Eq; break;
                case "<>": op = BinOp.Ne; break;
                case "<": op = BinOp.Lt; break;
                case "<=": op = BinOp.Le; break;
                case ">": op = BinOp.Gt; break;
                case ">=": op = BinOp.Ge; break;
                default: return l;
            }
            _p++;
            l = new BinaryNode(op, l, ParseConcat());
        }
        return l;
    }

    Node ParseConcat()
    {
        var l = ParseAdd();
        while (IsOp("&")) { _p++; l = new BinaryNode(BinOp.Concat, l, ParseAdd()); }
        return l;
    }

    Node ParseAdd()
    {
        var l = ParseMul();
        while (IsOp("+") || IsOp("-")) { var op = Take().Text == "+" ? BinOp.Add : BinOp.Sub; l = new BinaryNode(op, l, ParseMul()); }
        return l;
    }

    Node ParseMul()
    {
        var l = ParsePow();
        while (IsOp("*") || IsOp("/")) { var op = Take().Text == "*" ? BinOp.Mul : BinOp.Div; l = new BinaryNode(op, l, ParsePow()); }
        return l;
    }

    Node ParsePow()
    {
        var l = ParsePercent();
        while (IsOp("^")) { _p++; l = new BinaryNode(BinOp.Pow, l, ParsePercent()); }
        return l;
    }

    Node ParsePercent()
    {
        var x = ParseUnary();
        while (IsOp("%")) { _p++; x = new PercentNode(x); }
        return x;
    }

    Node ParseUnary()
    {
        if (IsOp("-")) { _p++; return new UnaryNode(true, ParseUnary()); }
        if (IsOp("+")) { _p++; return new UnaryNode(false, ParseUnary()); }
        return ParseRange();
    }

    Node ParseRange()
    {
        var x = ParsePostfix();
        while (IsOp(":"))
        {
            _p++;
            var y = ParsePostfix();
            // two static cells on one sheet fold into one static rectangle
            if (x is RefNode a && y is RefNode b && Single(a) && Single(b) && (b.Sheet < 0 || b.Sheet == a.Sheet))
            {
                _refs.Remove(a); _refs.Remove(b);
                var n = new RefNode(a.Sheet, a.A, b.A);
                _refs.Add(n);
                x = n;
            }
            else x = new RangeNode(x, y);
        }
        return x;

        static bool Single(RefNode r) => r.A == r.B;
    }

    Node ParsePostfix()
    {
        if (IsOp("@")) { _p++; return new AtNode(ParsePostfix()); }
        var x = ParsePrimary();
        while (IsOp("#")) { _p++; x = new SpillRefNode(x); }
        return x;
    }

    Node ParsePrimary()
    {
        var t = Take();
        switch (t.Kind)
        {
            case T.Num: return new ConstNode(Val.Num(t.Num));
            case T.Str: return new ConstNode(Val.Str(t.Text!));
            case T.Bool: return new ConstNode(Val.Bool(t.Num != 0));
            case T.Err: return new ConstNode(Val.Err(t.Error));
            case T.Cell: return Ref(t, t.A, t.A);
            case T.Cols: case T.Rows: return Ref(t, t.A, t.B);
            case T.Name: return Name(t);
            case T.Func: return Function(t.Text!);
            case T.LParen:
                {
                    var x = ParseExpr();
                    if (Peek.Kind == T.Comma) throw new FormatException("the union operator is not supported");
                    Expect(T.RParen);
                    return x;
                }
            case T.LBrace: return ArrayConst();
            case T.Op when t.Text is "-" or "+": { _p--; return ParseUnary(); }
            default: throw new FormatException($"unexpected {t.Kind} {t.Text}");
        }
    }

    Node Ref(Tok t, RefPart a, RefPart b)
    {
        int sheet = -1;
        if (t.Sheet is not null)
        {
            sheet = _host.FindSheet(t.Sheet);
            if (sheet < 0) return new ConstNode(Val.Err(ErrorKind.Ref));
        }
        var n = new RefNode(sheet, a, b);
        _refs.Add(n);
        return n;
    }

    Node Name(Tok t)
    {
        var name = t.Text!;
        if (t.Sheet is null)
        {
            var bare = name.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase) ? name[6..] : name;
            for (int i = _scope.Count - 1; i >= 0; i--)
                if (string.Equals(_scope[i].Name, bare, StringComparison.OrdinalIgnoreCase)) return new LocalNode(_scope[i].Slot);
        }
        int sheet = t.Sheet is null ? _sheet : _host.FindSheet(t.Sheet);
        var text = sheet < 0 ? null : _host.FindName(name, sheet);
        if (text is null || _nameDepth > 16) return new ConstNode(Val.Err(ErrorKind.Name));
        // a defined name is parsed in place (names hold absolute references; relative ones count from A1)
        List<Tok> toks;
        try { toks = Lexer.Tokenize(text.StartsWith('=') ? text[1..] : text, 0, 0); }
        catch (FormatException) { return new ConstNode(Val.Err(ErrorKind.Name)); }
        var saveT = _p;
        var inner = new FormulaParser(toks, _host, sheet) { _nameDepth = _nameDepth + 1 };
        var node = inner.ParseExpr();
        _p = saveT;
        _refs.AddRange(inner._refs);
        _volatile |= inner._volatile;
        _unsupported ??= inner._unsupported;
        return node;
    }

    static string Bare(string name)
    {
        // _xlfn._xlws.FILTER, _xlfn.XLOOKUP, _xlws.SORT
        while (true)
        {
            if (name.StartsWith("_XLFN.", StringComparison.Ordinal)) { name = name[6..]; continue; }
            if (name.StartsWith("_XLWS.", StringComparison.Ordinal)) { name = name[6..]; continue; }
            return name;
        }
    }

    Node Function(string rawName)
    {
        var name = Bare(rawName);
        Expect(T.LParen);
        if (name == "LET") return Let();
        var args = new List<Node>();
        if (Peek.Kind != T.RParen)
        {
            while (true)
            {
                args.Add(Peek.Kind is T.Comma or T.RParen ? MissingNode.Instance : ParseExpr());
                if (Peek.Kind == T.Comma) { _p++; continue; }
                break;
            }
        }
        Expect(T.RParen);
        if (name == "ANCHORARRAY" && args.Count == 1) return new SpillRefNode(args[0]);
        var def = Registry.Find(name);
        if (def is null)
        {
            _unsupported ??= "function " + name;
            return new UnknownFuncNode(name);
        }
        if (args.Count < def.Min || args.Count > def.Max) return new ConstNode(Val.Err(ErrorKind.Value));
        _volatile |= def.Volatile;
        return new FuncNode(def, args.ToArray());
    }

    Node Let()
    {
        var slots = new List<int>();
        var values = new List<Node>();
        int mark = _scope.Count;
        while (true)
        {
            var t = Take();
            if (t.Kind != T.Name) throw new FormatException("LET needs a name");
            var bare = t.Text!.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase) ? t.Text[6..] : t.Text;
            Expect(T.Comma);
            var value = ParseExpr();
            int slot = _locals++;
            _scope.Add((bare, slot));
            slots.Add(slot);
            values.Add(value);
            Expect(T.Comma);
            // the last argument is the calculation: a name followed by ',' starts another pair
            if (Peek.Kind == T.Name && _t[_p + 1].Kind == T.Comma) continue;
            break;
        }
        var body = ParseExpr();
        Expect(T.RParen);
        _scope.RemoveRange(mark, _scope.Count - mark);
        return new LetNode(slots.ToArray(), values.ToArray(), body);
    }

    Node ArrayConst()
    {
        var rows = new List<List<CellValue>> { new() };
        while (true)
        {
            var t = Take();
            bool neg = false;
            if (t.Kind == T.Op && t.Text == "-") { neg = true; t = Take(); }
            rows[^1].Add(t.Kind switch
            {
                T.Num => CellValue.Num(neg ? -t.Num : t.Num),
                T.Str => CellValue.Str(t.Text!),
                T.Bool => CellValue.Bool(t.Num != 0),
                T.Err => CellValue.Err(t.Error),
                _ => throw new FormatException("bad array constant"),
            });
            var sep = Take();
            if (sep.Kind == T.Comma) continue;
            if (sep.Kind == T.Semi) { rows.Add([]); continue; }
            if (sep.Kind == T.RBrace) break;
            throw new FormatException("bad array constant");
        }
        int cols = rows[0].Count;
        if (rows.Any(r => r.Count != cols)) throw new FormatException("ragged array constant");
        var arr = ArrayVal.Of(rows.Count, cols);
        for (int r = 0; r < rows.Count; r++) for (int c = 0; c < cols; c++) arr.Items[r * cols + c] = rows[r][c];
        return new ConstNode(Val.Arr(arr));
    }
}
