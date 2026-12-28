using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

// Read from Excel (testdata/sheets-functions). Positions and lengths are UTF-16 units, as in Excel for a file without a compatibility version; where version 2
// would count differently nothing is calculated (ToCountedText).
internal static class TextFunctions
{
    /// <summary>The longest text SEARCH looks for.</summary>
    private const int LongestPattern = 255;

    /// <summary>From this number of characters on MID and REPT give #VALUE!.</summary>
    private const double TooMany = int.MaxValue + 1.0;

    public static FormulaValue Len(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => context.ToCountedText(values[0], out var text) is var error and not CellError.None
            ? CellValue.Err(error)
            : CellValue.Num(text.Length));

    public static FormulaValue Left(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => End(context, values, fromRight: false));

    public static FormulaValue Right(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => End(context, values, fromRight: true));

    public static FormulaValue Mid(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) =>
        {
            var error = context.ToCountedText(values[0], out var text);
            var (start, count) = (0.0, 0.0);
            error = error != CellError.None ? error : context.ToNumber(values[1], out start);
            error = error != CellError.None ? error : context.ToNumber(values[2], out count);
            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            // Unlike LEFT, MID cuts a number off as it is.
            if (start < 1 || start > TooMany || count < 0 || count >= TooMany)
            {
                return CellValue.Err(CellError.Value);
            }

            var from = (int)Math.Min(Math.Floor(start) - 1, text.Length);
            var length = (int)Math.Min(Math.Floor(count), text.Length - from);
            return context.Text(text.Substring(from, length));
        });

    public static FormulaValue Find(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) =>
        {
            var error = Sought(context, values, out var find, out var within, out var start);
            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            if (start < 1 || start > within.Length + 1)
            {
                return CellValue.Err(CellError.Value);
            }

            var at = within.IndexOf(find, (int)start - 1, StringComparison.Ordinal);
            return at < 0 ? CellValue.Err(CellError.Value) : CellValue.Num(at + 1);
        });

    public static FormulaValue Search(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) =>
        {
            var error = Sought(context, values, out var find, out var within, out var start);
            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            // Unlike FIND, SEARCH finds nothing behind the last character, not even an empty text.
            if (find.Length > LongestPattern || start < 1 || start > within.Length)
            {
                return CellValue.Err(CellError.Value);
            }

            var at = Wildcards.IndexOf(ExcelCase.ForSearch(within), ExcelCase.ForSearch(find), (int)start - 1);
            return at < 0 ? CellValue.Err(CellError.Value) : CellValue.Num(at + 1);
        });

    // Only the space of ASCII counts.
    public static FormulaValue Trim(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => context.ToText(values[0], out var text) is var error and not CellError.None
            ? CellValue.Err(error)
            : context.Text(string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries))));

    public static FormulaValue Substitute(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) =>
        {
            var error = context.ToText(values[0], out var text);
            var (old, replacement) = (string.Empty, string.Empty);
            error = error != CellError.None ? error : context.ToText(values[1], out old);
            error = error != CellError.None ? error : context.ToText(values[2], out replacement);
            var instance = 0.0;
            if (error == CellError.None && values.Length > 3)
            {
                error = context.ToNumber(values[3], out var number);
                instance = WholeNumber.Of(number);
                if (error == CellError.None && (instance < 1 || instance >= int.MaxValue))
                {
                    error = CellError.Value;
                }
            }

            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            return Replaced(context, text, old, replacement, (int)instance);
        });

    public static FormulaValue Upper(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => context.ToText(values[0], out var text) is var error and not CellError.None
            ? CellValue.Err(error)
            : context.Text(ExcelCase.Upper(text)));

    public static FormulaValue Lower(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) => context.ToText(values[0], out var text) is var error and not CellError.None
            ? CellValue.Err(error)
            : context.Text(ExcelCase.Lower(text)));

    public static FormulaValue Rept(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (context, values) =>
        {
            var error = context.ToText(values[0], out var text);
            var count = 0.0;
            error = error != CellError.None ? error : context.ToNumber(values[1], out count);
            if (error != CellError.None)
            {
                return CellValue.Err(error);
            }

            var times = Math.Floor(count);
            // The length is known before anything is made.
            if (count < 0 || times >= TooMany || times * text.Length > EvaluationContext.LongestText)
            {
                return CellValue.Err(CellError.Value);
            }

            var result = new StringBuilder((int)times * text.Length);
            for (var i = 0; text.Length > 0 && i < (int)times; i++)
            {
                result.Append(text);
            }

            return context.Text(result.ToString());
        });

    // The values of ranges and arrays one after the other. A union is no argument, and a text that is too long is no result.
    public static FormulaValue Concat(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        if (HasUnion(arguments))
        {
            return FormulaValue.Error(CellError.Value);
        }

        var values = context.Arguments(arguments).Where(value => value.Kind != FormulaValueKind.Omitted).ToList();

        // As for SUM: what an argument of its own cannot give comes before what is in ranges and arrays.
        foreach (var value in values)
        {
            if (value is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error })
            {
                return value;
            }
        }

        var result = new StringBuilder();
        foreach (var (value, _) in context.Items(values))
        {
            if (context.ToText(value, out var text) is var error and not CellError.None)
            {
                return FormulaValue.Error(error);
            }

            if (result.Length + text.Length > EvaluationContext.LongestText)
            {
                return FormulaValue.Error(CellError.Calc);
            }

            result.Append(text);
        }

        return FormulaValue.Of(context.Text(result.ToString()));
    }

    // As "&": a result that is too long is cut.
    public static FormulaValue Concatenate(EvaluationContext context, ReadOnlySpan<Node> arguments) => HasUnion(arguments)
        ? FormulaValue.Error(CellError.Value)
        : context.Lift(
            arguments,
            static (context, values) =>
            {
                var result = new StringBuilder();
                foreach (var value in values)
                {
                    if (context.ToText(value, out var text) is var error and not CellError.None)
                    {
                        return CellValue.Err(error);
                    }

                    result.Append(text.AsSpan(0, Math.Min(text.Length, EvaluationContext.LongestText - result.Length)));
                }

                return context.Text(result.ToString());
            });

    // A range of several cells is refused, in a normal formula too; an array of values gives one of results.
    public static FormulaValue HexToDecimal(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var value = context.Evaluate(arguments[0], takesRanges: false);
        if (value.Kind == FormulaValueKind.Omitted)
        {
            return FormulaValue.Error(CellError.NA);
        }

        return value.Kind == FormulaValueKind.Reference && value.Range.First != value.Range.Last
            ? FormulaValue.Error(CellError.Value)
            : context.Map([context.Dereference(value)], static (context, values) => Hexadecimal(context, values[0]));
    }

    private static CellValue Hexadecimal(EvaluationContext context, in CellValue value)
    {
        const int Digits = 10;
        if (value.Kind == CellKind.Bool)
        {
            return CellValue.Err(CellError.Value);
        }

        if (context.ToText(value, out var text) is var error and not CellError.None)
        {
            return CellValue.Err(error);
        }

        if (text.Length == 0)
        {
            return CellValue.Num(0);
        }

        if (text.Length > Digits || !long.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number))
        {
            return CellValue.Err(CellError.Num);
        }

        // Ten digits are a number in two's complement of 40 bits.
        return CellValue.Num(number >= 1L << 39 ? number - (1L << 40) : number);
    }

    private static bool HasUnion(ReadOnlySpan<Node> arguments)
    {
        foreach (var argument in arguments)
        {
            if (argument is OperatorNode { Operators: [Operator.Union, ..] })
            {
                return true;
            }
        }

        return false;
    }

    // LEFT and RIGHT.
    private static CellValue End(EvaluationContext context, ReadOnlySpan<CellValue> values, bool fromRight)
    {
        var error = context.ToCountedText(values[0], out var text);
        var count = 1.0;
        if (error == CellError.None && values.Length > 1)
        {
            error = context.ToNumber(values[1], out count);
        }

        if (error != CellError.None || count < 0)
        {
            return CellValue.Err(error != CellError.None ? error : CellError.Value);
        }

        var length = (int)Math.Min(WholeNumber.Of(count), text.Length);
        return context.Text(fromRight ? text[^length..] : text[..length]);
    }

    // The arguments of FIND and SEARCH; the start is 1 when there is none.
    private static CellError Sought(EvaluationContext context, ReadOnlySpan<CellValue> values, out string find, out string within, out double start)
    {
        start = 1;
        within = string.Empty;
        var error = context.ToCountedText(values[0], out find);
        error = error != CellError.None ? error : context.ToCountedText(values[1], out within);
        if (error == CellError.None && values.Length > 2)
        {
            error = context.ToNumber(values[2], out var number);
            start = WholeNumber.Of(number);
        }

        return error;
    }

    // Every occurrence, which do not overlap, or the one of the number given: that is counted over all places where the text stands, overlapping ones too.
    private static CellValue Replaced(EvaluationContext context, string text, string old, string replacement, int instance)
    {
        if (old.Length == 0)
        {
            return context.Text(text);
        }

        var result = new StringBuilder();
        var (copied, found) = (0, 0);
        var step = instance == 0 ? old.Length : 1;
        for (var at = text.IndexOf(old, StringComparison.Ordinal); at >= 0; at = text.IndexOf(old, at + step, StringComparison.Ordinal))
        {
            if (++found != instance && instance != 0)
            {
                continue;
            }

            // Stopped here the builder never holds much more than a cell takes.
            if ((long)result.Length + at - copied + replacement.Length > EvaluationContext.LongestText)
            {
                return CellValue.Err(CellError.Value);
            }

            result.Append(text, copied, at - copied).Append(replacement);
            copied = at + old.Length;
            if (instance != 0)
            {
                break;
            }
        }

        return result.Length + text.Length - copied > EvaluationContext.LongestText
            ? CellValue.Err(CellError.Value)
            : context.Text(result.Append(text, copied, text.Length - copied).ToString());
    }
}
