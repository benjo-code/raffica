using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

// Read from Excel (testdata/sheets-functions).
internal static class MathFunctions
{
    /// <summary>From this quotient on MOD gives #NUM!.</summary>
    private const double LargestQuotient = 1_125_900_000_000;

    /// <summary>More places than any number has, before or behind the point.</summary>
    private const int AllPlaces = 400;

    private const int Digits = 15;

    /// <summary>From this size on INT takes the number as it is, not by its 15 digits.</summary>
    private const double ExactFrom = 1E+15;

    public static FormulaValue Sum(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var error = Numbers(context, arguments, out Total numbers);
        return error != CellError.None ? FormulaValue.Error(error) : FormulaValue.Of(EvaluationContext.Number(numbers.Finished));
    }

    public static FormulaValue Average(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var error = Numbers(context, arguments, out Total numbers);
        error = error != CellError.None ? error : numbers.Count == 0 ? CellError.Div0 : CellError.None;
        return error != CellError.None ? FormulaValue.Error(error) : FormulaValue.Of(EvaluationContext.Number(numbers.Finished / numbers.Count));
    }

    public static FormulaValue Min(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var error = Numbers(context, arguments, out Extremes numbers);
        return error != CellError.None ? FormulaValue.Error(error) : FormulaValue.Of(EvaluationContext.Number(numbers.Count == 0 ? 0 : numbers.Min));
    }

    public static FormulaValue Max(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var error = Numbers(context, arguments, out Extremes numbers);
        return error != CellError.None ? FormulaValue.Error(error) : FormulaValue.Of(EvaluationContext.Number(numbers.Count == 0 ? 0 : numbers.Max));
    }

    public static FormulaValue Count(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var count = 0L;
        foreach (var (value, isDirect) in context.Items(context.Arguments(arguments)))
        {
            // An argument of its own counts when it can be read as a number, a value of a range or array when it is one.
            var counts = value.Kind == CellKind.Number
                || (isDirect && value.Kind is CellKind.Bool or CellKind.Text or CellKind.Empty && context.ToNumber(value, out _) == CellError.None);
            count += counts ? 1 : 0;
        }

        return FormulaValue.Of(CellValue.Num(count));
    }

    public static FormulaValue CountA(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var count = 0L;
        foreach (var _ in context.Items(context.Arguments(arguments)))
        {
            count++;
        }

        return FormulaValue.Of(CellValue.Num(count));
    }

    public static FormulaValue Abs(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => context.ToNumber(values[0], out var number) is var error and not CellError.None
            ? CellValue.Err(error)
            : EvaluationContext.Number(Math.Abs(number)));

    public static FormulaValue Int(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => context.ToNumber(values[0], out var number) is var error and not CellError.None
            ? CellValue.Err(error)
            : EvaluationContext.Number(Math.Floor(Math.Abs(number) < ExactFrom ? ExcelNumbers.Rounded(number) : number)));

    public static FormulaValue Mod(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) =>
        {
            var error = Both(context, values, out var number, out var divisor);
            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            if (divisor == 0)
            {
                return CellValue.Err(CellError.Div0);
            }

            if (Math.Abs(number / divisor) >= LargestQuotient)
            {
                return CellValue.Err(CellError.Num);
            }

            // The exact remainder, with the sign of the divisor.
            var rest = number % divisor;
            if (rest != 0 && (rest < 0) != (divisor < 0))
            {
                // A rest too small to change the divisor is none.
                rest = rest + divisor == divisor ? 0 : rest + divisor;
            }

            return EvaluationContext.Number(rest);
        });

    public static FormulaValue Round(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => Both(context, values, out var number, out var places) is var error and not CellError.None
            ? CellValue.Err(error)
            : Rounded(number, Math.Truncate(places)));

    private static CellError Both(EvaluationContext context, ReadOnlySpan<CellValue> values, out double first, out double second)
    {
        second = 0;
        var error = context.ToNumber(values[0], out first);
        return error != CellError.None ? error : context.ToNumber(values[1], out second);
    }

    // Half away from zero on the 15 digits that Excel shows: 1.005 is rounded up, though its double is a little below.
    private static CellValue Rounded(double number, double places)
    {
        // More places than an int holds give 0 in Excel.
        if (number == 0 || places >= int.MaxValue || places < -AllPlaces)
        {
            return CellValue.Num(0);
        }

        var text = Math.Abs(number).ToString("E14", CultureInfo.InvariantCulture);
        var digits = string.Concat(text.AsSpan(0, 1), text.AsSpan(2, Digits - 1));
        var exponent = int.Parse(text.AsSpan(text.IndexOf('E', StringComparison.Ordinal) + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var kept = exponent + (int)Math.Min(places, AllPlaces) + 1;
        if (kept >= Digits)
        {
            return EvaluationContext.Number(ExcelNumbers.Rounded(number));
        }

        if (kept < 0)
        {
            return CellValue.Num(0);
        }

        var head = kept == 0 ? 0 : long.Parse(digits.AsSpan(0, kept), NumberStyles.None, CultureInfo.InvariantCulture);
        head += digits[kept] >= '5' ? 1 : 0;
        var rounded = double.Parse(string.Create(CultureInfo.InvariantCulture, $"{head}E{exponent + 1 - kept}"), NumberStyles.Float, CultureInfo.InvariantCulture);
        return EvaluationContext.Number(number < 0 ? -rounded : rounded);
    }

    // The numbers of SUM, AVERAGE, MIN and MAX; the first error there is otherwise.
    private static CellError Numbers<T>(EvaluationContext context, ReadOnlySpan<Node> arguments, out T totals)
        where T : struct, INumbers
    {
        totals = default;
        var values = context.Arguments(arguments);

        // What an argument of its own cannot give comes before the errors in ranges and arrays.
        foreach (var value in values)
        {
            if (value.Kind == FormulaValueKind.Scalar && context.ToNumber(value.Scalar, out _) is var error and not CellError.None)
            {
                return error;
            }
        }

        foreach (var argument in values)
        {
            // A range can be a whole column: its numbers are taken from the store.
            if (argument.Kind == FormulaValueKind.Reference)
            {
                if (context.Numbers(argument.Sheet, argument.Range, ref totals) is var inRange and not CellError.None)
                {
                    return inRange;
                }

                continue;
            }

            foreach (var (value, isDirect) in context.Items([argument]))
            {
                if (value.Kind == CellKind.Error)
                {
                    return value.Error;
                }

                if (isDirect)
                {
                    context.ToNumber(value, out var number);
                    totals.Add(number);
                }
                else if (value.Kind == CellKind.Number)
                {
                    totals.Add(value.Number);
                }
            }
        }

        return CellError.None;
    }

    private struct Total : INumbers
    {
        private double _before;
        private double _sum;

        public long Count { get; private set; }

        /// <summary>The sum: only the last addition cancels to 0.</summary>
        public readonly double Finished => EvaluationContext.Cancelled(_before, _sum);

        public void Add(double number)
        {
            _before = _sum;
            _sum += number;
            Count++;
        }
    }

    private struct Extremes : INumbers
    {
        public long Count { get; private set; }

        public double Min { get; private set; }

        public double Max { get; private set; }

        public void Add(double number)
        {
            (Min, Max) = Count == 0 ? (number, number) : (Math.Min(Min, number), Math.Max(Max, number));
            Count++;
        }
    }
}
