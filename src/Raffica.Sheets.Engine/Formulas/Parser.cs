using System.Runtime.CompilerServices;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>A change of the typed text that makes it the file form.</summary>
internal readonly record struct TextEdit(int Position, int Remove, string Insert);

/// <summary>
/// Precedence parser over Excel's operators, from the loosest: comparisons, "&amp;", "+ -", "* /", "^", "%", the signs and "@", union, intersection, range,
/// "#". Chains of one level are read in a loop, so only parentheses make it recurse.
/// </summary>
internal sealed class Parser
{
    private const int LoosestLevel = 1;
    private const int TightestLevel = 5;

    // Against names that name other names: a level of one Excel formula each is far more than any file has.
    private const int NameDepth = 64;
    private const int TotalDepth = 2 * FormulaLimits.ParenthesisDepth;
    private const int TotalNodes = 100_000;

    // Functions that are not calculated yet and whose result does not depend on the cells of their arguments alone. AVERAGEIF gives its third range another size.
    private static readonly HashSet<string> s_readMore = ["AVERAGEIF", "CELL", "GETPIVOTDATA", "INFO", "RAND", "RANDARRAY", "RANDBETWEEN"];

    private readonly Session _session;
    private readonly string _text;
    private readonly List<Token> _tokens;
    private readonly SheetId _sheet;
    private readonly CellRef _at;
    private readonly bool _inName;
    private readonly bool _wraps;
    private readonly List<(string Name, int Slot)> _scope = [];
    private int _next;
    private int _parentheses;
    private int _functions;
    private int _implicits;

    private Parser(Session session, string text, List<Token> tokens, SheetId sheet, CellRef at, bool inName, bool wraps = false)
    {
        (_session, _text, _tokens) = (session, text, tokens);
        (_sheet, _at, _inName, _wraps) = (sheet, at, inName, inName || wraps);
    }

    private Token Next => _tokens[_next];

    /// <summary>
    /// The tree of a formula of the cell <paramref name="at"/> of <paramref name="sheet"/>, whose references come in at the other side of the sheet when they leave it if
    /// it <paramref name="wraps"/>. Throws <see cref="FormulaException"/>.
    /// </summary>
    public static FormulaTree Tree(Workbook workbook, ILookup<string, DefinedName> names, string text, List<Token> tokens, SheetId sheet, CellRef at, bool wraps = false)
    {
        var session = new Session(workbook, names, sheet);
        var root = new Parser(session, text, tokens, sheet, at, inName: false, wraps).Whole();
        return new FormulaTree
        {
            Root = root,
            References = session.References,
            IsVolatile = session.IsVolatile,
            ReadsSpills = session.ReadsSpills,
            Names = session.Asked.Count == 0 ? [] : [.. session.Asked],
            IsEnclosed = ReferenceEquals(root, session.Enclosed),
            NotSupported = session.NotSupported,
            UnknownFunction = session.UnknownFunction,
            LocalCount = session.Slots,
        };
    }

    /// <summary>
    /// Checks a formula without a workbook and collects what turns a typed one into the file form. Throws <see cref="FormulaException"/>, also for what only a file may
    /// hold when the formula <paramref name="isTyped"/>.
    /// </summary>
    public static (List<TextEdit> Edits, string? UnknownFunction) Check(string text, List<Token> tokens, bool isTyped)
    {
        var session = new Session(null, null, SheetId.None) { IsTyped = isTyped };
        new Parser(session, text, tokens, SheetId.None, default, inName: false).Whole();
        return (session.Edits, session.UnknownFunction);
    }

    private static FormulaException Fail(in Token token) => new(FormulaProblem.Syntax, token.Start);

    private static FormulaException TooDeep(in Token token) => new(FormulaProblem.TooDeep, token.Start);

    private static bool IsConstant(Node node) => node is ArrayNode || node is ConstantNode { Value.Kind: not CellKind.Error };

    private static string WithoutPrefixes(string word)
    {
        // One text at the end, not one for each prefix: a hostile formula has thousands of them.
        var name = WholeRanges.Bare(word);
        return name.Length == word.Length ? word : name.ToString();
    }

    private static string LocalName(string word) => word.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase) ? word[6..] : word;

    private static (Operator Operator, int Level) Binary(string text) => text switch
    {
        "=" => (Operator.Equal, 1),
        "<>" => (Operator.NotEqual, 1),
        "<" => (Operator.Less, 1),
        "<=" => (Operator.LessOrEqual, 1),
        ">" => (Operator.Greater, 1),
        ">=" => (Operator.GreaterOrEqual, 1),
        "&" => (Operator.Concatenate, 2),
        "+" => (Operator.Add, 3),
        "-" => (Operator.Subtract, 3),
        "*" => (Operator.Multiply, 4),
        "/" => (Operator.Divide, 4),
        "^" => (Operator.Power, 5),
        _ => (default, 0),
    };

    private Token Take() => _tokens[_next++];

    private bool IsNext(string op) => Next.Kind == TokenKind.Operator && Next.Text == op;

    private T Made<T>(T node, in Token token)
        where T : Node
    {
        Weigh(1, token);
        return node;
    }

    private void Weigh(int nodes, in Token token)
    {
        _session.Nodes += nodes;
        if (_session.Nodes > TotalNodes)
        {
            throw TooDeep(token);
        }
    }

    private void Edit(int position, int remove, string insert)
    {
        if (_session.Workbook is null)
        {
            _session.Edits.Add(new TextEdit(position, remove, insert));
        }
    }

    private Node Whole()
    {
        var root = Expression(LoosestLevel, union: true);
        return Next.Kind == TokenKind.End ? root : throw Fail(Next);
    }

    private Node Expression(int minimum, bool union)
    {
        // A thread with a small stack refuses a formula earlier instead of ending the process.
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw TooDeep(Next);
        }

        var node = Signed(union);
        while (Next.Kind == TokenKind.Operator && Binary(Next.Text) is var (_, level) && level >= minimum)
        {
            var operands = new List<Node> { node };
            var operators = new List<Operator>();
            while (Next.Kind == TokenKind.Operator && Binary(Next.Text) is var (op, same) && same == level)
            {
                Take();
                operators.Add(op);
                operands.Add(level == TightestLevel ? Signed(union) : Expression(level + 1, union));
            }

            node = Made(new OperatorNode(operands, operators), _tokens[_next - 1]);
        }

        return node;
    }

    /// <summary>An operand with its signs and percent signs.</summary>
    private Node Signed(bool union)
    {
        var node = Next.Kind == TokenKind.Operator && Next.Text is "+" or "-" or "@" ? Prefixed(union) : union ? United(Intersected()) : Intersected();
        var percents = 0;
        while (IsNext("%"))
        {
            Take();
            percents++;
        }

        return percents == 0 ? node : Made(new PercentNode(node, percents), _tokens[_next - 1]);
    }

    /// <summary>
    /// The signs and "@" in front of an operand. "@" takes the intersection that follows, wherever it stands, and ends at a union (probed 2026-12-27);
    /// so it may also stand behind ":" and behind the space of an intersection.
    /// </summary>
    private Node Prefixed(bool union)
    {
        // "A1:@A1:@A1" nests: it counts as the parentheses of the file form do.
        if (_implicits >= FormulaLimits.ParenthesisDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw TooDeep(Next);
        }

        var signs = new List<UnaryOperator>();
        var implicits = 0;
        while (Next.Kind == TokenKind.Operator && Next.Text is "+" or "-" or "@")
        {
            var sign = Take();
            var op = sign.Text == "+" ? UnaryOperator.Plus : sign.Text == "-" ? UnaryOperator.Minus : UnaryOperator.Implicit;
            signs.Add(op);
            if (op == UnaryOperator.Implicit)
            {
                implicits++;
                if (++_implicits > FormulaLimits.ParenthesisDepth)
                {
                    throw TooDeep(sign);
                }

                Edit(sign.Start, 1, "_xlfn.SINGLE(");
            }
        }

        var node = union && implicits == 0 ? United(Intersected()) : Intersected();
        _implicits -= implicits;
        for (var i = 0; i < implicits; i++)
        {
            Edit(_tokens[_next - 1].End, 0, ")");
        }

        node = Made(new UnaryNode(signs, node), _tokens[_next - 1]);
        return union && implicits > 0 ? United(node) : node;
    }

    private Node United(Node node)
    {
        if (Next.Kind != TokenKind.Comma)
        {
            return node;
        }

        var operands = new List<Node> { node };
        var operators = new List<Operator>();
        while (Next.Kind == TokenKind.Comma)
        {
            var comma = Take();
            CheckNotConstant(node, comma);
            var start = Next;
            var operand = IsNext("@") ? Prefixed(union: false) : Intersected();
            CheckNotConstant(operand, start);
            operators.Add(Operator.Union);
            operands.Add(operand);
        }

        return Made(new OperatorNode(operands, operators), _tokens[_next - 1]);
    }

    private static void CheckNotConstant(Node node, in Token token)
    {
        if (IsConstant(node))
        {
            throw Fail(token);
        }
    }

    private Node Intersected()
    {
        var node = Ranged();
        List<Node>? operands = null;
        while (Next.SpaceBefore && (IsNext("@")
            || Next.Kind is TokenKind.Reference or TokenKind.Name or TokenKind.Function or TokenKind.Open or TokenKind.Error or TokenKind.Unsupported))
        {
            var start = Next;
            CheckNotConstant(node, start);
            var operand = IsNext("@") ? Prefixed(union: false) : Ranged();
            CheckNotConstant(operand, start);
            (operands ??= [node]).Add(operand);
        }

        return operands is null ? node : Made(new OperatorNode(operands, [.. Enumerable.Repeat(Operator.Intersect, operands.Count - 1)]), _tokens[_next - 1]);
    }

    private Node Ranged()
    {
        var node = Spilled();
        if (!IsNext(":"))
        {
            return node;
        }

        var operands = new List<Node> { node };
        while (IsNext(":"))
        {
            // Each of them can have two sheets around it: "A1:Data:'Last'!A1".
            RefuseSpan();
            var colon = Take();
            CheckNotConstant(node, colon);
            var start = Next;
            var operand = IsNext("@") ? Prefixed(union: false) : Spilled();
            CheckNotConstant(operand, start);
            operands.Add(operand);
        }

        var range = Made(new OperatorNode(operands, [.. Enumerable.Repeat(Operator.Range, operands.Count - 1)]), _tokens[_next - 1]);
        _session.IsVolatile |= !_session.Areas.TryAddRange(range, _session.References);
        return range;
    }

    // "Data:'Last'!A1" is a name and a cell here, and could be two sheets for Excel (see ReferenceRewrite.EndsOf). With a sheet of that name nobody knows.
    private void RefuseSpan()
    {
        if (_session.Workbook is { } workbook && ReferenceRewrite.EndsOf(_text, _tokens, _next - 1) is [var front, ..])
        {
            _session.Asked.Add(WorkbookNames.OfSheet(front));
            if (workbook.Sheets.Any(sheet => string.Equals(sheet.Name, front, StringComparison.OrdinalIgnoreCase)))
            {
                _session.Refuse(NotSupported.SheetSpan);
            }
        }
    }

    private Node Spilled()
    {
        var start = Next;
        var (node, canSpill) = Primary();
        var count = 0;
        while (IsNext("#"))
        {
            var hash = Take();
            if (!canSpill || ++count > FormulaLimits.ParenthesisDepth)
            {
                throw canSpill ? TooDeep(hash) : Fail(hash);
            }

            Edit(start.Start, 0, "_xlfn.ANCHORARRAY(");
            Edit(hash.Start, 1, ")");
        }

        _session.ReadsSpills |= count > 0;
        return count == 0 ? node : Made(new SpillNode(node, count), _tokens[_next - 1]);
    }

    /// <summary>An operand, and whether a "#" may follow it.</summary>
    private (Node Node, bool CanSpill) Primary()
    {
        var token = Take();
        switch (token.Kind)
        {
            case TokenKind.Number:
                return (Made(new ConstantNode(CellValue.Num(token.Number)), token), false);
            case TokenKind.Text:
                return (Made(new ConstantNode(CellValue.Str(token.Text)), token), false);
            case TokenKind.Logical:
                Edit(token.Start, token.Length, token.Text);
                return (Made(new ConstantNode(CellValue.Bool(token.Text == "TRUE")), token), false);
            case TokenKind.Error:
                // "#REF!#" is what Excel leaves of "A1#" when the cell is deleted; no other error takes a "#".
                return (ErrorConstant(token), token.Error == CellError.Ref);
            case TokenKind.Reference:
                return (ReferenceOf(token), true);
            case TokenKind.Name:
                return (NameOf(token), true);
            case TokenKind.Function:
                return Call(token);
            case TokenKind.Unsupported:
                _session.Refuse(token.Unsupported);

                // "[0]Data!A1" is a cell of this workbook, and not in the references.
                _session.IsVolatile |= token.Unsupported == NotSupported.ExternalReference && ReferenceRewrite.OwnSheets(ReferenceRewrite.SheetsOf(_text, token)).Length > 0;
                return (Made(new ConstantNode(CellValue.Err(CellError.Ref)), token), true);
            case TokenKind.Open:
                Enter(token);
                var inner = Expression(LoosestLevel, union: true);
                Close();
                _session.Enclosed = inner;
                return (inner, true);
            case TokenKind.OpenBrace:
                return (Array(), false);
            default:
                throw Fail(token);
        }
    }

    private void Enter(in Token open)
    {
        if (++_parentheses > FormulaLimits.ParenthesisDepth || ++_session.Depth > TotalDepth)
        {
            throw TooDeep(open);
        }
    }

    private Token Close()
    {
        var token = Take();
        if (token.Kind != TokenKind.Close)
        {
            throw Fail(token);
        }

        _parentheses--;
        _session.Depth--;
        return token;
    }

    private ConstantNode ErrorConstant(in Token token)
    {
        if (_session.Workbook is null)
        {
            if (token.IsFileOnly && _session.IsTyped)
            {
                throw Fail(token);
            }

            var literal = _text[token.Start..token.End];
            Edit(token.Start, token.Length, literal[..(literal.LastIndexOf('#'))] + literal[literal.LastIndexOf('#')..].ToUpperInvariant());
        }

        return Made(new ConstantNode(CellValue.Err(token.Error)), token);
    }

    // None for the sheet of the cell, null for a sheet the workbook does not have. Without a workbook every name is taken.
    private SheetId? SheetOf(string? name)
    {
        if (name is null || _session.Workbook is not { } workbook)
        {
            return SheetId.None;
        }

        _session.Asked.Add(WorkbookNames.OfSheet(name));
        foreach (var sheet in workbook.Sheets)
        {
            if (string.Equals(sheet.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return sheet.Id;
            }
        }

        return null;
    }

    private Node ReferenceOf(in Token token)
    {
        if (_session.Workbook is null && !IsRangeFromLocal(token))
        {
            Edit(token.TargetStart, token.End - token.TargetStart, Canonical(_text.AsSpan(token.TargetStart, token.End - token.TargetStart)));
        }

        if (SheetOf(token.Sheet) is not { } sheet)
        {
            return Made(new ConstantNode(CellValue.Err(CellError.Ref)), token);
        }

        var reference = new Reference(sheet, End(token.First, 0, 0), End(token.Last, CellRef.MaxRows - 1, CellRef.MaxColumns - 1)) { Wraps = _wraps };
        _session.References.Add(reference);
        return Made(new ReferenceNode(reference), token);
    }

    // In a typed LET "x:y" is a range from the name x when x is declared, and columns when only y is (probed 2026-12-27). A file says "_xlpm.x:_xlpm.y".
    private bool IsRangeFromLocal(in Token token)
    {
        if (_scope.Count == 0 || token is not { Sheet: null, First: { Row: < 0, FixedColumn: false }, Last.FixedColumn: false })
        {
            return false;
        }

        var word = _text.AsSpan(token.Start, token.Length);
        var colon = word.IndexOf(':');
        var left = word[..colon].TrimEnd().ToString();
        if (FindLocal(left) is null)
        {
            return false;
        }

        Edit(token.Start, 0, "_xlpm.");
        var right = word[(colon + 1)..].TrimStart().ToString();
        if (FindLocal(right) is not null)
        {
            Edit(token.End - right.Length, 0, "_xlpm.");
        }

        return true;
    }

    // A column has every row and a row every column, fixed.
    private RefEnd End(RefPart part, int allRows, int allColumns) => new(
        part.Row < 0 ? allRows : part.FixedRow ? part.Row : part.Row - _at.Row,
        part.Col < 0 ? allColumns : part.FixedColumn ? part.Col : part.Col - _at.Col,
        part.Row < 0 || part.FixedRow,
        part.Col < 0 || part.FixedColumn);

    // Upper case, and "A01" is "A1".
    private static string Canonical(ReadOnlySpan<char> target)
    {
        var result = new System.Text.StringBuilder(target.Length);
        for (var i = 0; i < target.Length; i++)
        {
            var isLeadingZero = target[i] == '0' && (result.Length == 0 || !char.IsAsciiDigit(result[^1]));
            if (!isLeadingZero)
            {
                result.Append(char.ToUpperInvariant(target[i]));
            }
        }

        return result.ToString();
    }

    private int? FindLocal(string name)
    {
        for (var i = _scope.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_scope[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return _scope[i].Slot;
            }
        }

        return null;
    }

    private Node NameOf(in Token token)
    {
        if (token.Sheet is null && MayBeLocal(token.Text) && FindLocal(LocalName(token.Text)) is { } slot)
        {
            Edit(token.Start, token.Length, "_xlpm." + LocalName(token.Text));
            return Made(new LocalNode(slot), token);
        }

        // "SUM (A1)" is a slip and not an intersection.
        if (Next is { Kind: TokenKind.Open, SpaceBefore: true } && FunctionTable.Find(token.Text) is not null)
        {
            throw Fail(Next);
        }

        if (_session.Workbook is not { } workbook)
        {
            if (BuiltInNames.Find(token.Text) is { } builtIn)
            {
                Edit(token.TargetStart, token.End - token.TargetStart, BuiltInNames.Prefix + builtIn);
            }

            return Made(new ConstantNode(CellValue.Err(CellError.Name)), token);
        }

        _session.Asked.Add(token.Text);
        if (SheetOf(token.Sheet) is not { } qualified)
        {
            return Made(new ConstantNode(CellValue.Err(CellError.Ref)), token);
        }

        var scope = qualified == SheetId.None ? _sheet : qualified;
        DefinedName? found = null;
        foreach (var name in _session.Defined![token.Text])
        {
            if (name.Sheet == scope || (name.Sheet is null && found is null))
            {
                found = name;
            }
        }

        if (found is not null)
        {
            return Expand(found, found.Sheet ?? _sheet, token);
        }

        var word = token.Text;
        if (workbook.Sheets.Any(sheet => sheet.Tables.Any(table => string.Equals(table.Name, word, StringComparison.OrdinalIgnoreCase))))
        {
            _session.Refuse(NotSupported.StructuredReference);
        }

        return Made(new ConstantNode(CellValue.Err(CellError.Name)), token);
    }

    /// <summary>The tree of a name in the place of the word, parsed once for each sheet it is seen from.</summary>
    private Node Expand(DefinedName name, SheetId sheet, in Token token)
    {
        if (_session.Names.TryGetValue((name, sheet), out var known))
        {
            Weigh(known.Nodes, token);
            return known.Node;
        }

        if (_session.Open.Count == NameDepth || _session.Open.Any(open => ReferenceEquals(open, name)))
        {
            throw TooDeep(token);
        }

        var before = _session.Nodes;
        _session.Open.Add(name);
        var tokens = Lexer.Read(name.Formula);
        var node = new Parser(_session, name.Formula, tokens, sheet, default, inName: true).Whole();
        _session.Open.RemoveAt(_session.Open.Count - 1);
        _session.Names.Add((name, sheet), (node, _session.Nodes - before));
        return node;
    }

    private (Node Node, bool CanSpill) Call(in Token token)
    {
        var name = WithoutPrefixes(token.Text).ToUpperInvariant();
        var open = Take();
        Enter(open);
        var function = FunctionTable.Find(name);
        if (_session.IsTyped && (name == "LAMBDA" || (function is null && IsCallOfLocal(token.Text, name))))
        {
            throw Fail(token);
        }

        if (name is "SINGLE" or "ANCHORARRAY")
        {
            var operands = Arguments();
            var close = Close();
            if (operands.Count != 1)
            {
                throw Fail(close);
            }

            Edit(token.Start, token.Length, "_xlfn." + name);
            _session.ReadsSpills |= name != "SINGLE";
            return name == "SINGLE"
                ? (Made(new UnaryNode([UnaryOperator.Implicit], operands[0]), token), false)
                : (Made(new SpillNode(operands[0], 1), token), true);
        }

        var prefix = token.Text[..^WithoutPrefixes(token.Text).Length].ToLowerInvariant();
        Edit(token.Start, token.Length, function is not null ? function.Prefix + function.Name : (prefix.Length > 0 ? prefix : FunctionTable.PrefixOf(name)) + name);
        if (++_functions > FormulaLimits.FunctionDepth)
        {
            throw TooDeep(token);
        }

        var result = function?.Name == "LET" ? Let(function) : Function(name, function);
        _functions--;
        return result;
    }

    // What a name of LET holds can be called only when it is a LAMBDA. The word of a function is the function in Excel, whatever name is written like it (probed).
    private bool IsCallOfLocal(string word, string name) =>
        word.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase) || (FindLocal(name) is not null && FunctionTable.PrefixOf(name).Length == 0);

    private List<Node> Arguments()
    {
        var arguments = new List<Node>();
        if (Next.Kind == TokenKind.Close)
        {
            return arguments;
        }

        while (true)
        {
            arguments.Add(Next.Kind is TokenKind.Comma or TokenKind.Close ? OmittedNode.Instance : Expression(LoosestLevel, union: false));
            if (Next.Kind != TokenKind.Comma)
            {
                return arguments;
            }

            Take();
        }
    }

    private (Node Node, bool CanSpill) Function(string name, FunctionInfo? function)
    {
        var arguments = Arguments();
        var close = Close();
        if (function is not null)
        {
            if (!FunctionTable.Takes(function, arguments.Count))
            {
                throw Fail(close);
            }

            _session.IsVolatile |= function.IsVolatile;
            if (function.Name == "SUMIF" && arguments.Count > 2)
            {
                _session.IsVolatile |= !_session.Areas.TryAddSum(arguments[0], arguments[2], _session.References);
            }

            return (Made(new FunctionNode(function, arguments), close), name is "INDEX" or "OFFSET" or "INDIRECT" or "XLOOKUP" or "IF");
        }

        // TRUE() and FALSE() of other programs are the constants.
        if (name is "TRUE" or "FALSE" && arguments.Count == 0)
        {
            return (Made(new ConstantNode(CellValue.Bool(name == "TRUE")), close), false);
        }

        // A name with a LAMBDA is called like a function and may read any cell.
        _session.Asked.Add(name);
        if (name is "SHEET" or "SHEETS")
        {
            _session.Asked.Add(WorkbookNames.SheetList);
        }

        _session.IsVolatile |= _session.Defined?.Contains(name) == true || (s_readMore.Contains(name) && (name != "AVERAGEIF" || arguments.Count > 2));
        _session.UnknownFunction ??= name;
        _session.Refuse(NotSupported.UnknownFunction);
        return (Made(new ConstantNode(CellValue.Err(CellError.Name)), close), true);
    }

    private (Node Node, bool CanSpill) Let(FunctionInfo function)
    {
        var mark = _scope.Count;
        var values = new List<Node>();
        var slots = new List<int>();
        while (IsDeclaration())
        {
            var token = Take();
            var name = LocalName(token.Text);

            // "_xlpm.a1" typed by hand: without its prefix it is a cell.
            if (_session.Workbook is null && Lexer.Read(name) is not [{ Kind: TokenKind.Name }, _])
            {
                throw Fail(token);
            }

            if (_scope.Skip(mark).Any(local => string.Equals(local.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw Fail(token);
            }

            Edit(token.Start, token.Length, "_xlpm." + name);
            Take();
            values.Add(Expression(LoosestLevel, union: false));
            var comma = Take();
            if (comma.Kind != TokenKind.Comma)
            {
                throw Fail(comma);
            }

            // After the value: a LET inside it has taken its slots.
            slots.Add(_session.Slots++);
            _session.Areas.AddLocal(values[^1]);
            _scope.Add((name, slots[^1]));
        }

        var body = Expression(LoosestLevel, union: false);
        var close = Close();
        if (!FunctionTable.Takes(function, (2 * values.Count) + 1))
        {
            throw Fail(close);
        }

        _scope.RemoveRange(mark, _scope.Count - mark);
        return (Made(new LetNode(slots, values, body), close), true);
    }

    // Excel marks the names of a LET in a file with "_xlpm.": a word without it is a cell or a defined name, also when a LET name is written like it.
    private bool MayBeLocal(string word) => _session.Workbook is null || word.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase);

    // A name with a "," behind it. The last argument of LET has a ")" there. A typed word like a cell is a cell, as in Excel.
    private bool IsDeclaration() =>
        Next is { Kind: TokenKind.Name, Sheet: null } && MayBeLocal(Next.Text) && _tokens[_next + 1].Kind == TokenKind.Comma;

    /// <summary>{1,-2;"a",TRUE}: constants only.</summary>
    private ArrayNode Array()
    {
        var values = new List<CellValue>();
        var (columns, column, rows) = (0, 0, 1);
        Token end;
        while (true)
        {
            values.Add(Element());
            column++;
            end = Take();
            if (end.Kind == TokenKind.Comma)
            {
                continue;
            }

            if (end.Kind is not (TokenKind.Semicolon or TokenKind.CloseBrace) || (columns != 0 && column != columns))
            {
                throw Fail(end);
            }

            (columns, column) = (column, 0);
            if (end.Kind == TokenKind.CloseBrace)
            {
                break;
            }

            rows++;
        }

        if (!ValueArray.TryCreate(rows, columns, out var array))
        {
            throw TooDeep(end);
        }

        for (var i = 0; i < values.Count; i++)
        {
            array[i / columns, i % columns] = values[i];
        }

        Weigh(values.Count, end);
        return new ArrayNode(array);
    }

    private CellValue Element()
    {
        var token = Take();
        if (token.Kind == TokenKind.Operator && token.Text is "+" or "-")
        {
            var number = Take();
            return number.Kind == TokenKind.Number && !number.SpaceBefore
                ? CellValue.Num(token.Text == "-" ? -number.Number : number.Number)
                : throw Fail(token);
        }

        switch (token.Kind)
        {
            case TokenKind.Number:
                return CellValue.Num(token.Number);
            case TokenKind.Text:
                return CellValue.Str(token.Text);
            case TokenKind.Logical:
                Edit(token.Start, token.Length, token.Text);
                return CellValue.Bool(token.Text == "TRUE");
            case TokenKind.Error:
                ErrorConstant(token);
                return CellValue.Err(token.Error);
            default:
                throw Fail(token);
        }
    }

    /// <summary>What a formula and the names it uses share while they are parsed.</summary>
    private sealed class Session(Workbook? workbook, ILookup<string, DefinedName>? names, SheetId sheet)
    {
        /// <summary>Null when a typed formula is checked.</summary>
        public Workbook? Workbook { get; } = workbook;

        /// <summary>Whether a user typed the formula: a LAMBDA is refused then, because its parameters are not read, which a file marks one by one.</summary>
        public bool IsTyped { get; init; }

        /// <summary>The defined names of <see cref="Workbook"/> by their name.</summary>
        public ILookup<string, DefinedName>? Defined { get; } = names;

        public List<Reference> References { get; } = [];

        public ReadAreas Areas { get; } = new(sheet);

        public List<TextEdit> Edits { get; } = [];

        public Dictionary<(DefinedName Name, SheetId Sheet), (Node Node, int Nodes)> Names { get; } = [];

        public List<DefinedName> Open { get; } = [];

        public bool IsVolatile { get; set; }

        public bool ReadsSpills { get; set; }

        /// <summary>See <see cref="FormulaTree.Names"/>.</summary>
        public HashSet<string> Asked { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>What the parentheses that closed last hold.</summary>
        public Node? Enclosed { get; set; }

        public NotSupported NotSupported { get; private set; }

        public string? UnknownFunction { get; set; }

        public int Slots { get; set; }

        public int Depth { get; set; }

        public int Nodes { get; set; }

        public void Refuse(NotSupported why)
        {
            NotSupported = NotSupported == NotSupported.None ? why : NotSupported;

            // The cells of these are not in the references.
            IsVolatile |= why is NotSupported.StructuredReference or NotSupported.SheetSpan;
        }
    }
}
