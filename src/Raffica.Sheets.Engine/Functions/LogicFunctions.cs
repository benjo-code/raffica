using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

// Read from Excel (testdata/sheets-functions). No function takes a text for a logical value, not even "TRUE".
internal static class LogicFunctions
{
    public static FormulaValue If(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var condition = context.Value(arguments[0]);
        if (condition.Kind == FormulaValueKind.Scalar)
        {
            var error = Condition(condition.Scalar, out var holds);
            if (error != CellError.None)
            {
                return FormulaValue.Error(error);
            }

            // The branch that is taken gives what it is, a reference too; the other one is not calculated.
            var taken = holds ? 1 : 2;
            return taken < arguments.Length ? context.Evaluate(arguments[taken]) : FormulaValue.Of(CellValue.Bool(false));
        }

        var otherwise = arguments.Length > 2 ? context.Value(arguments[2]) : FormulaValue.Of(CellValue.Bool(false));
        return context.Map(
            [condition, context.Value(arguments[1]), otherwise],
            static (_, values) => Condition(values[0], out var holds) is var error and not CellError.None
                ? CellValue.Err(error)
                : EvaluationContext.Filled(values[holds ? 1 : 2]),
            choosesValues: true);
    }

    public static FormulaValue IfError(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        Replaced(context, arguments, static value => value.Kind == CellKind.Error);

    public static FormulaValue IfNa(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        Replaced(context, arguments, static value => value is { Kind: CellKind.Error, Error: CellError.NA });

    public static FormulaValue Not(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (_, values) => Condition(values[0], out var holds) is var error and not CellError.None ? CellValue.Err(error) : CellValue.Bool(!holds));

    public static FormulaValue And(EvaluationContext context, ReadOnlySpan<Node> arguments) => All(context, arguments, isAnd: true);

    public static FormulaValue Or(EvaluationContext context, ReadOnlySpan<Node> arguments) => All(context, arguments, isAnd: false);

    private static CellError Condition(in CellValue value, out bool holds)
    {
        holds = false;
        return value.Kind == CellKind.Text ? CellError.Value : Coercion.ToBool(value, out holds);
    }

    // IFERROR and IFNA give values, never a reference.
    private static FormulaValue Replaced(EvaluationContext context, ReadOnlySpan<Node> arguments, Func<CellValue, bool> isReplaced)
    {
        var value = context.Value(arguments[0]);
        if (value.Kind == FormulaValueKind.Scalar)
        {
            return isReplaced(value.Scalar) ? context.Value(arguments[1]) : value;
        }

        return context.Map(
            [value, context.Value(arguments[1])],
            (_, values) => EvaluationContext.Filled(values[isReplaced(values[0]) ? 1 : 0]),
            choosesValues: true);
    }

    // Texts and the empty cells of a range or array do not count, an empty value given on its own is FALSE; without one value that counts there is no result.
    private static FormulaValue All(EvaluationContext context, ReadOnlySpan<Node> arguments, bool isAnd)
    {
        var values = context.Arguments(arguments);
        foreach (var value in values)
        {
            if (value is { Kind: FormulaValueKind.Scalar, Scalar.Kind: CellKind.Error })
            {
                return value;
            }
        }

        var (result, any) = (isAnd, false);
        foreach (var (value, isDirect) in context.Items(values))
        {
            switch (value.Kind)
            {
                case CellKind.Error:
                    return FormulaValue.Of(value);
                case CellKind.Empty when isDirect:
                case CellKind.Number or CellKind.Bool:
                    var holds = value.Number != 0;
                    result = isAnd ? result && holds : result || holds;
                    any = true;
                    break;
            }
        }

        return any ? FormulaValue.Of(CellValue.Bool(result)) : FormulaValue.Error(CellError.Value);
    }
}
