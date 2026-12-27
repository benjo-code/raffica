using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

// Read from Excel (testdata/sheets-functions). The texts TRUE and FALSE are logical values where they are given for one, not in a range or array.
internal static class LogicFunctions
{
    // In a normal formula the ranges of the branches are taken whole where a function takes the IF; where an operator takes it they are intersected and of
    // an array only its first value is left.
    public static FormulaValue If(EvaluationContext context, ReadOnlySpan<Node> arguments)
    {
        var condition = context.Value(arguments[0], takesRanges: false);
        var whole = context.IsArrayFormula || context.TakesRanges;
        if (condition.Kind == FormulaValueKind.Scalar)
        {
            var error = Coercion.ToBool(condition.Scalar, out var holds);
            if (error != CellError.None)
            {
                return FormulaValue.Error(error);
            }

            // The branch that is taken gives what it is, a reference too; the other one is not calculated.
            var taken = holds ? 1 : 2;
            if (taken >= arguments.Length)
            {
                return FormulaValue.Of(CellValue.Bool(false));
            }

            var branch = Branch(context, arguments[taken]);
            return whole ? branch : First(branch);
        }

        FormulaValue Values(Node node) => whole ? context.Whole(Branch(context, node)) : context.Dereference(Branch(context, node));

        var then = Values(arguments[1]);
        var otherwise = arguments.Length > 2 ? Values(arguments[2]) : FormulaValue.Of(CellValue.Bool(false));
        var result = context.Map(
            [condition, then, otherwise],
            static (_, values) => Coercion.ToBool(values[0], out var holds) is var error and not CellError.None
                ? CellValue.Err(error)
                : EvaluationContext.Filled(values[holds ? 1 : 2]),
            choosesValues: true);
        return whole ? result : First(result);
    }

    // What "@" makes of an array: its first value.
    private static FormulaValue First(FormulaValue value) => value.Kind == FormulaValueKind.Array ? FormulaValue.Of(value.Array[0, 0]) : value;

    // An IF that is a branch of an IF takes its ranges whole, wherever the outer one stands.
    private static FormulaValue Branch(EvaluationContext context, Node node) =>
        context.Evaluate(node, context.TakesRanges || node is FunctionNode { Function.Name: "IF" });

    public static FormulaValue IfError(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        Replaced(context, arguments, static value => value.Kind == CellKind.Error);

    public static FormulaValue IfNa(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        Replaced(context, arguments, static value => value is { Kind: CellKind.Error, Error: CellError.NA });

    public static FormulaValue Not(EvaluationContext context, ReadOnlySpan<Node> arguments) => context.Lift(
        arguments,
        static (_, values) => Coercion.ToBool(values[0], out var holds) is var error and not CellError.None ? CellValue.Err(error) : CellValue.Bool(!holds));

    public static FormulaValue And(EvaluationContext context, ReadOnlySpan<Node> arguments) => All(context, arguments, isAnd: true);

    public static FormulaValue Or(EvaluationContext context, ReadOnlySpan<Node> arguments) => All(context, arguments, isAnd: false);

    // IFERROR and IFNA give values, never a reference.
    // In a normal formula an array they give is its first value, as with "@".
    private static FormulaValue Replaced(EvaluationContext context, ReadOnlySpan<Node> arguments, Func<CellValue, bool> isReplaced)
    {
        var value = context.Value(arguments[0], takesRanges: false);
        var result = value.Kind == FormulaValueKind.Scalar
            ? isReplaced(value.Scalar) ? context.Value(arguments[1], takesRanges: false) : value
            : context.Map(
                [value, context.Value(arguments[1], takesRanges: false)],
                (_, values) => EvaluationContext.Filled(values[isReplaced(values[0]) ? 1 : 0]),
                choosesValues: true);
        return context.IsArrayFormula ? result : First(result);
    }

    // The texts and empty cells of a range or array do not count. Given on its own, an empty value is FALSE and the text TRUE or FALSE that value; other texts
    // are left out. Without one value that counts there is no result.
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
                case CellKind.Text when isDirect && Coercion.ToBool(value, out _) == CellError.None:
                    Coercion.ToBool(value, out var holds);
                    result = isAnd ? result && holds : result || holds;
                    any = true;
                    break;
            }
        }

        return any ? FormulaValue.Of(CellValue.Bool(result)) : FormulaValue.Error(CellError.Value);
    }
}
