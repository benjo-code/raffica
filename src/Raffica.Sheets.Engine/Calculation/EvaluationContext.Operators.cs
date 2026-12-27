using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// The operators. A chain is taken in a loop, however long it is.
internal sealed partial class EvaluationContext
{
    private FormulaValue Chain(OperatorNode chain, bool cancels)
    {
        var (operands, operators) = (chain.Operands, chain.Operators);
        if (operators[0] is Operator.Union)
        {
            // Several areas are taken by the functions that add them up, and by nothing else yet.
            throw Refused();
        }

        var result = Evaluate(operands[0], takesRanges: false);
        if (operators[0] is Operator.Range or Operator.Intersect)
        {
            for (var i = 0; i < operators.Count; i++)
            {
                result = Areas(result, operators[i], Evaluate(operands[i + 1]));
            }

            return result;
        }

        result = Dereference(result);
        for (var i = 0; i < operators.Count; i++)
        {
            var body = BodyOf(operators[i], cancels && i == operators.Count - 1);
            result = Map([result, Value(operands[i + 1], takesRanges: false)], body);
        }

        return result;
    }

    // ":" is the rectangle around two references, the space what they share.
    private static FormulaValue Areas(FormulaValue left, Operator op, FormulaValue right)
    {
        foreach (var side in (ReadOnlySpan<FormulaValue>)[left, right])
        {
            if (side.Kind != FormulaValueKind.Reference)
            {
                return side.Kind == FormulaValueKind.Scalar && side.Scalar.Kind == CellKind.Error ? side : FormulaValue.Error(CellError.Value);
            }
        }

        if (left.Sheet != right.Sheet)
        {
            return FormulaValue.Error(CellError.Value);
        }

        var (a, b) = (left.Range, right.Range);
        var isRange = op == Operator.Range;
        var first = new CellRef(
            isRange ? Math.Min(a.First.Row, b.First.Row) : Math.Max(a.First.Row, b.First.Row),
            isRange ? Math.Min(a.First.Col, b.First.Col) : Math.Max(a.First.Col, b.First.Col));
        var last = new CellRef(
            isRange ? Math.Max(a.Last.Row, b.Last.Row) : Math.Min(a.Last.Row, b.Last.Row),
            isRange ? Math.Max(a.Last.Col, b.Last.Col) : Math.Min(a.Last.Col, b.Last.Col));
        return first.Row > last.Row || first.Col > last.Col
            ? FormulaValue.Error(CellError.Null)
            : FormulaValue.OfReference(left.Sheet, new CellRange(first, last));
    }

    private static ScalarBody BodyOf(Operator op, bool cancels) => op switch
    {
        Operator.Add when cancels => static (context, values) => context.Calculated(values, static (a, b) => Number(Cancelled(a, a + b))),
        Operator.Subtract when cancels => static (context, values) => context.Calculated(values, static (a, b) => Number(Cancelled(a, a - b))),
        Operator.Add => static (context, values) => context.Calculated(values, static (a, b) => Number(a + b)),
        Operator.Subtract => static (context, values) => context.Calculated(values, static (a, b) => Number(a - b)),
        Operator.Multiply => static (context, values) => context.Calculated(values, static (a, b) => Number(a * b)),
        Operator.Divide => static (context, values) => context.Calculated(values, static (a, b) => b == 0 ? CellValue.Err(CellError.Div0) : Number(a / b)),
        Operator.Power => static (context, values) => context.Calculated(values, Power),
        Operator.Concatenate => static (context, values) => context.Joined(values[0], values[1]),
        Operator.Equal => static (context, values) => context.Compared(values, static order => order == 0),
        Operator.NotEqual => static (context, values) => context.Compared(values, static order => order != 0),
        Operator.Less => static (context, values) => context.Compared(values, static order => order < 0),
        Operator.LessOrEqual => static (context, values) => context.Compared(values, static order => order <= 0),
        Operator.Greater => static (context, values) => context.Compared(values, static order => order > 0),
        Operator.GreaterOrEqual => static (context, values) => context.Compared(values, static order => order >= 0),
        _ => throw Refused(),
    };

    private static CellValue Power(double x, double y)
    {
        if (x == 0)
        {
            return y > 0 ? CellValue.Num(0) : CellValue.Err(y == 0 ? CellError.Num : CellError.Div0);
        }

        if (x > 0 || y == Math.Floor(y))
        {
            return Number(Math.Pow(x, y));
        }

        // A root of a negative number exists when it is one of an odd degree.
        var degree = ExcelNumbers.Rounded(1 / y);
        return degree == Math.Floor(degree) && degree % 2 != 0 ? Number(-Math.Pow(-x, y)) : CellValue.Err(CellError.Num);
    }

    private CellValue Calculated(ReadOnlySpan<CellValue> values, Func<double, double, CellValue> calculate)
    {
        var error = ToNumber(values[0], out var a);
        if (error != CellError.None)
        {
            return CellValue.Err(error);
        }

        error = ToNumber(values[1], out var b);
        return error != CellError.None ? CellValue.Err(error) : calculate(a, b);
    }

    private CellValue Joined(in CellValue left, in CellValue right)
    {
        var error = Coercion.ToText(left, Culture, out var first);
        if (error != CellError.None)
        {
            return CellValue.Err(error);
        }

        error = Coercion.ToText(right, Culture, out var second);
        if (error != CellError.None)
        {
            return CellValue.Err(error);
        }

        // Counted before it is made.
        Hold(Math.Min(first.Length + second.Length, LongestText));
        return Cut(string.Concat(first, second));
    }

    private CellValue Compared(ReadOnlySpan<CellValue> values, Func<int, bool> holds)
    {
        foreach (var value in values)
        {
            if (value.Kind == CellKind.Error)
            {
                return value;
            }
        }

        return CellValue.Bool(holds(Coercion.Compare(values[0], values[1], Culture)));
    }
}
