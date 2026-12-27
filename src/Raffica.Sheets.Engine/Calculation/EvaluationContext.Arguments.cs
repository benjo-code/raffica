using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// The arguments of the functions that take any number of values, ranges and arrays.
internal sealed partial class EvaluationContext
{
    /// <summary>What each argument gives; the areas of a union count as arguments of their own.</summary>
    public IReadOnlyList<FormulaValue> Arguments(ReadOnlySpan<Node> arguments)
    {
        var values = new List<FormulaValue>(arguments.Length);
        foreach (var argument in arguments)
        {
            Add(argument);
        }

        return values;

        void Add(Node node)
        {
            if (node is OperatorNode { Operators: [Operator.Union, ..] } union)
            {
                foreach (var area in union.Operands)
                {
                    Add(area);
                }
            }
            else
            {
                values.Add(Evaluate(node, takesRanges: true));
            }
        }
    }

    /// <summary>
    /// Every value of the arguments, and whether it was given as an argument of its own and not in a range or array. The empty cells of a range are left out,
    /// those of an array are not. An argument that was left out is 0.
    /// </summary>
    public IEnumerable<(CellValue Value, bool IsDirect)> Items(IReadOnlyList<FormulaValue> values)
    {
        foreach (var value in values)
        {
            switch (value.Kind)
            {
                case FormulaValueKind.Scalar:
                    yield return (value.Scalar, true);
                    break;
                case FormulaValueKind.Omitted:
                    yield return (CellValue.Num(0), true);
                    break;
                case FormulaValueKind.Reference:
                    foreach (var stored in StoredValues(value.Sheet, value.Range))
                    {
                        yield return (stored, false);
                    }

                    break;
                default:
                    var array = value.Array;
                    for (var row = 0; row < array.Rows; row++)
                    {
                        CheckInterrupted();
                        for (var column = 0; column < array.Columns; column++)
                        {
                            yield return (array[row, column], false);
                        }
                    }

                    break;
            }
        }
    }
}
