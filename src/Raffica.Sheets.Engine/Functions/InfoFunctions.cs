using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Functions;

internal static class InfoFunctions
{
    public static FormulaValue IsBlank(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        context.Lift(arguments, static (_, values) => CellValue.Bool(values[0].Kind == CellKind.Empty));

    public static FormulaValue IsNumber(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        context.Lift(arguments, static (_, values) => CellValue.Bool(values[0].Kind == CellKind.Number));

    public static FormulaValue IsText(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        context.Lift(arguments, static (_, values) => CellValue.Bool(values[0].Kind == CellKind.Text));

    public static FormulaValue IsError(EvaluationContext context, ReadOnlySpan<Node> arguments) =>
        context.Lift(arguments, static (_, values) => CellValue.Bool(values[0].Kind == CellKind.Error));
}
