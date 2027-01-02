using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>A function of single values, which an array or range of one of them calls once for each of its values.</summary>
internal delegate CellValue ScalarBody(EvaluationContext context, ReadOnlySpan<CellValue> values);

/// <summary>The calculation of one formula: its cell, and what the nodes of its tree give there.</summary>
internal sealed partial class EvaluationContext(Workbook workbook, CalcOptions options, SheetId sheet, CellRef at, bool isArray, CellRange? fills, IReadWatcher? watcher, TreeCache trees)
{
    /// <summary>A sum or difference this many binary places below its first operand is what is left of numbers that cancel.</summary>
    private const int CancelledPlaces = 50;

    private const int ValuesPerCheck = 65_536;

    /// <summary>The most characters of a cell text.</summary>
    internal const int LongestText = 32_767;

    /// <summary>The smallest number a cell holds; Excel makes 0 of what is nearer to it.</summary>
    private const double SmallestNumber = 2.2250738585072014e-308;

    private long _values;
    private long _characters;
    private DateTime? _now;

    // A normal formula: whether an IF with an array condition takes its ranges whole here (an argument of SUM) or intersects them (an operand of "+").
    private bool _takesRanges;

    // Whether the formula is a normal one, whatever a node of it is calculated as.
    private bool _isNormal;

    // What the names of the LETs of the formula stand for.
    private FormulaValue[] _locals = [];

    public CultureInfo Culture => options.Culture;

    public bool Date1904 => workbook.Date1904;

    /// <summary>The time of the calculation, the same wherever the formula asks for it.</summary>
    public DateTime Now => _now ??= options.Now();

    /// <summary>A number as a result: #NUM! when it is none, 0 when it is too small for a cell.</summary>
    public static CellValue Number(double number) => !double.IsFinite(number)
        ? CellValue.Err(CellError.Num)
        : CellValue.Num(Math.Abs(number) < SmallestNumber ? 0 : number);

    /// <summary>A text a function made, cut where a cell ends as Excel cuts it and counted against what the formula may hold.</summary>
    public CellValue Text(string text)
    {
        Hold(text.Length);
        return Cut(text);
    }

    /// <summary><paramref name="sum"/>, or 0 when it is all that is left of adding to <paramref name="first"/> what cancels it.</summary>
    public static double Cancelled(double first, double sum) =>
        sum != 0 && first != 0 && Math.ILogB(sum) <= Math.ILogB(first) - CancelledPlaces ? 0 : sum;

    public CellValue[,] Result(FormulaTree tree)
    {
        _isNormal = !isArray;
        _locals = tree.LocalCount == 0 ? [] : new FormulaValue[tree.LocalCount];

        // Only the last step of a whole formula cancels to 0.
        var value = tree.Root is OperatorNode { Operators: var operators } chain && !tree.IsEnclosed && operators[^1] is Operator.Add or Operator.Subtract
            ? Chain(chain, cancels: true)
            : Evaluate(tree.Root);
        value = Dereference(value);
        if (value.Kind == FormulaValueKind.Scalar)
        {
            return new[,] { { Filled(value.Scalar) } };
        }

        var array = value.Array;
        var result = new CellValue[isArray ? array.Rows : 1, isArray ? array.Columns : 1];
        for (var row = 0; row < result.GetLength(0); row++)
        {
            for (var column = 0; column < result.GetLength(1); column++)
            {
                result[row, column] = Filled(array[row, column]);
            }
        }

        return result;
    }

    /// <summary>What a node gives: a single value, a reference, an array, or nothing for an argument that was left out.</summary>
    public FormulaValue Evaluate(Node node)
    {
        // A thread with a small stack refuses a deep formula instead of ending the process.
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw Refused();
        }

        return node switch
        {
            ConstantNode constant => FormulaValue.Of(constant.Value),
            ReferenceNode reference => reference.Reference.TryResolve(sheet, at, out var target, out var range)
                ? FormulaValue.OfReference(target, range)
                : FormulaValue.Error(CellError.Ref),
            FunctionNode { Function.Body: { } body } function => body(this, function.ArgumentSpan),
            OperatorNode chain => Chain(chain, cancels: false),
            UnaryNode unary => Signed(unary),
            PercentNode percent => Percent(percent),
            ArrayNode array => FormulaValue.Of(array.Values),
            OmittedNode => FormulaValue.Omitted,
            LetNode let => Let(let),
            LocalNode local => _locals[local.Slot],
            SpillNode spill => Spilled(spill),
            _ => throw Refused(),
        };
    }

    /// <summary>A node as an array formula reads it, a reference staying one: where Excel takes arrays in a normal formula too.</summary>
    public FormulaValue AsArray(Node node)
    {
        var before = isArray;
        isArray = true;
        var value = Evaluate(node, takesRanges: true);
        isArray = before;
        return value;
    }

    /// <summary>All values of <see cref="AsArray"/>: a single value or an array.</summary>
    public FormulaValue ArrayOf(Node node)
    {
        var before = isArray;
        isArray = true;
        var value = Value(node, takesRanges: true);
        isArray = before;
        return value;
    }

    /// <summary>
    /// A single value of a function that gives a reference or an array of its own (VLOOKUP, INDEX, XLOOKUP, SEQUENCE): in a normal formula it is read as at
    /// the top of the formula, wherever the function stands, so a range is intersected and of an array only the first value is taken. An argument that was left
    /// out is <paramref name="leftOut"/>.
    /// </summary>
    public FormulaValue OwnValue(Node node, in CellValue leftOut = default)
    {
        var before = isArray;
        isArray &= !_isNormal;
        var value = Value(node, leftOut);
        isArray = before;
        return _isNormal ? First(value) : value;
    }

    /// <summary>
    /// What an argument of IFERROR or IFNA is, left out or a value. The ranges of the <paramref name="first"/> one are intersected in a normal formula also inside a
    /// function that takes arrays; an array stays one.
    /// </summary>
    public FormulaValue Replaceable(Node node, bool first)
    {
        var before = isArray;
        isArray &= !first || !_isNormal;
        var value = Evaluate(node, takesRanges: false);
        value = value.Kind == FormulaValueKind.Omitted ? value : Dereference(value);
        isArray = before;
        return value;
    }

    /// <summary>The first value of an array where the formula is a normal one and no function around takes arrays.</summary>
    public FormulaValue FirstInNormal(FormulaValue value) => isArray ? value : First(value);

    /// <summary>What "@" makes of an array: its first value.</summary>
    public static FormulaValue First(FormulaValue value) => value.Kind == FormulaValueKind.Array ? FormulaValue.Of(value.Array[0, 0]) : value;

    /// <summary>The row and column of the cell of the formula.</summary>
    public CellRef At => at;

    /// <summary>The range of an array formula of the older kind with several cells, which ROW() and COLUMN() give the places of.</summary>
    public CellRange? Fills => fills;

    /// <summary>What a node gives where values are wanted: a single value or an array.</summary>
    public FormulaValue Value(Node node) => Dereference(Evaluate(node));

    /// <summary>
    /// The values of a reference: of an array formula all of them as an array, of a normal one the cell in its row or column. One that was left out is empty.
    /// </summary>
    public FormulaValue Dereference(FormulaValue value)
    {
        if (value.Kind == FormulaValueKind.Omitted)
        {
            return FormulaValue.Of(default(CellValue));
        }

        if (value.Kind != FormulaValueKind.Reference)
        {
            return value;
        }

        var range = value.Range;
        if (range.First == range.Last)
        {
            return FormulaValue.Of(Read(value.Sheet, range.First));
        }

        if (isArray)
        {
            return ReadArray(value.Sheet, range);
        }

        return Intersected(range) is { } cell ? FormulaValue.Of(Read(value.Sheet, cell)) : FormulaValue.Error(CellError.Value);
    }

    /// <summary>Calculates a function of single values from its arguments.</summary>
    public FormulaValue Lift(ReadOnlySpan<Node> arguments, ScalarBody body)
    {
        var values = new FormulaValue[arguments.Length];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = Value(arguments[i], takesRanges: false);
        }

        return Map(values, body);
    }

    /// <summary>
    /// Calls <paramref name="body"/> for single values and arrays. The result has the most rows and columns of the arrays; an array of one row or column
    /// repeats, and where another one has no value the result is #N/A. With <paramref name="choosesValues"/> the body is called there too and gets #N/A for
    /// the value that is missing, which matters only when it chooses it.
    /// </summary>
    public FormulaValue Map(ReadOnlySpan<FormulaValue> values, ScalarBody body, bool choosesValues = false)
    {
        var (rows, columns, isSingle) = (1, 1, true);
        foreach (var value in values)
        {
            if (value.Kind == FormulaValueKind.Array)
            {
                (rows, columns, isSingle) = (Math.Max(rows, value.Array.Rows), Math.Max(columns, value.Array.Columns), false);
            }
        }

        var few = default(FewValues);
        Span<CellValue> single = values.Length <= FewValues.Length ? ((Span<CellValue>)few)[..values.Length] : new CellValue[values.Length];
        if (isSingle)
        {
            for (var i = 0; i < values.Length; i++)
            {
                single[i] = values[i].Scalar;
            }

            return FormulaValue.Of(body(this, single));
        }

        if (!TryCreate(rows, columns, out var result))
        {
            return FormulaValue.Error(CellError.Num);
        }

        var count = 0;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                if (count++ % ValuesPerCheck == 0)
                {
                    CheckInterrupted();
                }

                var isThere = true;
                for (var i = 0; i < values.Length; i++)
                {
                    if (values[i].Kind != FormulaValueKind.Array)
                    {
                        single[i] = values[i].Scalar;
                        continue;
                    }

                    var array = values[i].Array;
                    var (r, c) = (array.Rows == 1 ? 0 : row, array.Columns == 1 ? 0 : column);
                    var hasValue = r < array.Rows && c < array.Columns;
                    isThere &= hasValue;
                    single[i] = hasValue ? array[r, c] : CellValue.Err(CellError.NA);
                }

                result[row, column] = isThere || choosesValues ? body(this, single) : CellValue.Err(CellError.NA);
            }
        }

        return FormulaValue.Of(result);
    }

    /// <summary>An empty value as a result or as a value of a calculated array: 0.</summary>
    public static CellValue Filled(CellValue value) => value.Kind switch
    {
        CellKind.Empty => CellValue.Num(0),
        // A text of a cell or constant may be longer than a result may be.
        CellKind.Text when value.TextLength > LongestText => Cut(value.Text!),
        _ => value,
    };

    /// <summary>A node whose value is one operand: there an IF with an array condition intersects the ranges of a normal formula.</summary>
    public FormulaValue Value(Node node, bool takesRanges)
    {
        var before = _takesRanges;
        _takesRanges = takesRanges;
        var value = Value(node);
        _takesRanges = before;
        return value;
    }

    /// <summary>
    /// The value of an argument that stands for <paramref name="leftOut"/> when it was left out. Excel takes it for left out also behind an IF, IFERROR or IFNA that
    /// gives an argument of its own that was left out; an empty cell is 0.
    /// </summary>
    public FormulaValue Value(Node node, in CellValue leftOut)
    {
        var value = Evaluate(node, takesRanges: false);
        return value.Kind == FormulaValueKind.Omitted ? FormulaValue.Of(leftOut) : Dereference(value);
    }

    /// <summary>A node whose result goes on as it is, inside an IF with an array condition or as a branch of an IF.</summary>
    public FormulaValue Evaluate(Node node, bool takesRanges)
    {
        var before = _takesRanges;
        _takesRanges = takesRanges;
        var value = Evaluate(node);
        _takesRanges = before;
        return value;
    }

    public bool TakesRanges => _takesRanges;

    public bool IsArrayFormula => isArray;

    /// <summary>All values of a node, also of a normal formula: the branch of an IF that takes its ranges whole.</summary>
    public FormulaValue Whole(FormulaValue value) =>
        value.Kind == FormulaValueKind.Reference && value.Range.First != value.Range.Last ? ReadArray(value.Sheet, value.Range) : Dereference(value);

    /// <summary>The number of a value. A text that may be a date for Excel and that Sheets cannot read ends the calculation: it has no value of its own.</summary>
    public CellError ToNumber(in CellValue value, out double number)
    {
        var error = Coercion.ToNumber(value, Culture, Date1904, out number);
        if (error == CellError.Value && value.Kind == CellKind.Text && Coercion.MayBeADate(value.Text ?? string.Empty, Culture))
        {
            throw Refused();
        }

        return error;
    }

    /// <summary>The text of a value as an argument of a text function; the error when it is one.</summary>
    public CellError ToText(in CellValue value, out string text) => Coercion.ToText(value, Culture, out text);

    /// <summary>
    /// As <see cref="ToText"/> for a function that counts characters. In a workbook of compatibility version 2 Excel counts a character of two units as one,
    /// which Sheets does not: such a text ends the calculation.
    /// </summary>
    public CellError ToCountedText(in CellValue value, out string text)
    {
        var error = ToText(value, out text);
        if (workbook.CompatibilityVersion >= 2 && text.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'))
        {
            throw Refused();
        }

        return error;
    }

    public static CalculationStoppedException Refused() => new(Outcome.Refused);

    private static CellValue Cut(string text) => CellValue.Str(text.Length > LongestText ? text[..LongestText] : text);

    private void Hold(int characters)
    {
        if ((_characters += characters) > options.MaxCharactersHeld)
        {
            throw Refused();
        }
    }

    // #NUM! is the caller's for an array that is too large; one too many for the formula ends it.
    public bool TryCreate(int rows, int columns, [NotNullWhen(true)] out ValueArray? array)
    {
        if ((long)rows * columns <= ValueArray.MaxValues && (_values += (long)rows * columns) > options.MaxValuesHeld)
        {
            throw Refused();
        }

        return ValueArray.TryCreate(rows, columns, out array);
    }

    public void CheckInterrupted()
    {
        if (watcher is { IsInterrupted: true })
        {
            throw new CalculationStoppedException(Outcome.Interrupted);
        }
    }

    private FormulaValue Let(LetNode let)
    {
        for (var i = 0; i < let.Slots.Count; i++)
        {
            _locals[let.Slots[i]] = Evaluate(let.Values[i], takesRanges: true);
        }

        return Evaluate(let.Body);
    }

    private FormulaValue Spilled(SpillNode spill)
    {
        var value = Evaluate(spill.Operand, takesRanges: true);
        for (var i = 0; i < spill.Count; i++)
        {
            value = Spill(value);
        }

        return value;
    }

    /// <summary>
    /// "#": the range that the array formula of one cell fills, the cell itself when its formula is a normal one, #REF! without a formula. The result of the formula is
    /// read, since it gives the range.
    /// </summary>
    public FormulaValue Spill(FormulaValue value)
    {
        if (value.Kind != FormulaValueKind.Reference)
        {
            return value is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error } ? value : FormulaValue.Error(CellError.Ref);
        }

        var (target, range) = (value.Sheet, value.Range);
        if (range.First != range.Last)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        var cell = range.First;
        _ = Read(target, cell); // Only to wait for it: the range is known when it has been calculated.
        var worksheet = workbook.Sheet(target);
        var id = worksheet.Cells.Formula(cell.Row, cell.Col);
        if (id < 0)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        ref readonly var formula = ref worksheet.Formulas.At(id);
        if (formula.More is { Kind: FormulaKind.DataTable })
        {
            throw Refused();
        }

        if (formula.More is not { Kind: FormulaKind.Array } array)
        {
            return value;
        }

        if (formula.Anchor != cell)
        {
            return FormulaValue.Error(CellError.Ref);
        }

        // One cell for a formula that could not spill. Its value does not tell: the #SPILL! of another cell may be the first value of a spill.
        return FormulaValue.OfReference(target, array.Range ?? range);
    }

    // The implicit intersection: the cell of the range in the row or column of the formula.
    private CellRef? Intersected(CellRange range)
    {
        var row = range.First.Row == range.Last.Row ? range.First.Row : at.Row;
        var col = range.First.Col == range.Last.Col ? range.First.Col : at.Col;
        var cell = new CellRef(row, col);
        return range.Contains(cell) ? cell : null;
    }

    private FormulaValue Signed(UnaryNode unary)
    {
        var value = Evaluate(unary.Operand, takesRanges: false);
        for (var i = unary.Operators.Count - 1; i >= 0; i--)
        {
            value = unary.Operators[i] switch
            {
                // What was left out stays left out behind a "+".
                UnaryOperator.Plus => value.Kind == FormulaValueKind.Omitted ? value : Dereference(value),
                UnaryOperator.Minus => Map(
                    [Dereference(value)],
                    static (context, values) => context.ToNumber(values[0], out var number) is var error and not CellError.None
                        ? CellValue.Err(error)
                        : Number(-number)),
                _ => Single(value),
            };
        }

        return value;
    }

    // "@": a reference stays one, of one cell.
    private FormulaValue Single(FormulaValue value) => value.Kind switch
    {
        FormulaValueKind.Reference => Intersected(value.Range) is { } cell
            ? FormulaValue.OfReference(value.Sheet, new CellRange(cell, cell))
            : FormulaValue.Error(CellError.Value),
        FormulaValueKind.Array => FormulaValue.Of(value.Array[0, 0]),
        _ => value,
    };

    private FormulaValue Percent(PercentNode percent)
    {
        var value = Value(percent.Operand, takesRanges: false);
        for (var i = 0; i < percent.Count; i++)
        {
            value = Map(
                [value],
                static (context, values) => context.ToNumber(values[0], out var number) is var error and not CellError.None
                    ? CellValue.Err(error)
                    : Number(number / 100));
        }

        return value;
    }

    // The arguments of nearly every function of single values, without an allocation.
    [InlineArray(Length)]
    private struct FewValues
    {
        public const int Length = 4;

        private CellValue _first;
    }
}
