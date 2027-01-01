using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>
/// Calculates single formulas from the values the cells hold, and writes nothing. It keeps what the names and sheets of the workbook said when a formula was first
/// read: after a change of those a new one is needed. One thread at a time uses it.
/// </summary>
public sealed class FormulaEvaluator(Workbook workbook, CalcOptions options)
{
    private readonly TreeCache _trees = new(workbook);

    /// <summary>The trees of the formulas of the workbook.</summary>
    internal TreeCache Trees => _trees;

    /// <summary>How many texts criteria such as those of COUNTIFS have looked at.</summary>
    internal long TextsJudged { get; private set; }

    /// <summary>How many calculations ended in an exception that nobody expected. Each is a fault of the engine, so tests and tools fail when there is one.</summary>
    internal int Failures { get; private set; }

    /// <summary>
    /// The result of a formula in its file form, without "=", of the cell <paramref name="at"/>: one value, or for an array formula the rows and columns it has.
    /// A formula that cannot be calculated gives #NAME?.
    /// </summary>
    public CellValue[,] Evaluate(SheetId sheet, CellRef at, string formula, bool isArray)
    {
        Calculate(_trees.Of(sheet, at, formula), sheet, at, isArray, null, out var result);
        return result ?? new[,] { { CellValue.Err(CellError.Name) } };
    }

    /// <summary>
    /// As <see cref="Evaluate"/> for a parsed formula; there is a result only when it was calculated. <paramref name="fills"/> is the range of an array formula of the
    /// older kind with several cells.
    /// </summary>
    internal Outcome Calculate(FormulaTree tree, SheetId sheet, CellRef at, bool isArray, IReadWatcher? watcher, out CellValue[,]? result, CellRange? fills = null)
    {
        result = null;
        if (tree.NotSupported != NotSupported.None || tree.UnknownFunction is not null)
        {
            return Outcome.Refused;
        }

        var context = new EvaluationContext(workbook, options, sheet, at, isArray, fills, watcher, _trees);
        try
        {
            result = context.Result(tree);
            return Outcome.Calculated;
        }
        catch (CalculationStoppedException stopped)
        {
            return stopped.Outcome;
        }
        catch (Exception e) when (e is not OutOfMemoryException && watcher is not { IsAsked: true })
        {
            // One formula without a value, and not a workbook that can never be calculated.
            Failures++;
            return Outcome.Failed;
        }
        finally
        {
            TextsJudged += context.TextsJudged;
        }
    }
}
