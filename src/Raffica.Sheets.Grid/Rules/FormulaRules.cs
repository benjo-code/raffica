using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The colour rules of a sheet that only the engine can answer: those with a formula, those that compare with a value that a formula gives, and those about a text whose
/// formula is none of the few that <see cref="ConditionalRules"/> reads itself. Immutable; the numbers of its rules are those of <see cref="RuleAnswers"/>.
/// </summary>
public sealed class FormulaRules
{
    private readonly List<FormulaRule> _rules = [];
    private readonly Dictionary<(int Format, int Rule), int> _numbers = [];

    private FormulaRules()
    {
    }

    public static FormulaRules None { get; } = new();

    public int Count => _rules.Count;

    /// <summary>The rules, the most important first.</summary>
    internal IReadOnlyList<FormulaRule> Rules => _rules;

    /// <summary>The rules of a capture. There are none before its sheet was read to its end.</summary>
    public static FormulaRules Of(GridSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var found = new List<(FormulaRule Rule, int Format, int Number)>();
        for (var format = 0; format < sheet.ConditionalFormats.Count; format++)
        {
            var (ranges, rules) = (InSheet(sheet.ConditionalFormats[format].Ranges), sheet.ConditionalFormats[format].Rules);
            if (ranges.Count == 0)
            {
                continue;
            }

            var bounds = Around(ranges);
            for (var rule = 0; rule < rules.Count; rule++)
            {
                if (Formulas(rules[rule], bounds) is { } formulas)
                {
                    found.Add((new FormulaRule(rules[rule], ranges, bounds.First, formulas), format, rule));
                }
            }
        }

        if (found.Count == 0)
        {
            return None;
        }

        // The order of the file decides between equal priorities.
        var result = new FormulaRules();
        foreach (var (rule, format, number) in found.OrderBy(each => each.Rule.Source.Priority))
        {
            result._numbers.Add((format, number), result._rules.Count);
            result._rules.Add(rule);
        }

        return result;
    }

    /// <summary>The number of a rule, by its place among the formats of the sheet and in its format; -1 for one that is not here.</summary>
    internal int NumberOf(int format, int rule) => _numbers.GetValueOrDefault((format, rule), -1);

    internal static CellRange Around(List<CellRange> ranges) => new(
        new CellRef(ranges.Min(r => r.First.Row), ranges.Min(r => r.First.Col)),
        new CellRef(ranges.Max(r => r.Last.Row), ranges.Max(r => r.Last.Col)));

    internal static List<CellRange> InSheet(IReadOnlyList<CellRange> ranges) =>
    [
        .. ranges
            .Where(r => r.First.Row <= r.Last.Row && r.First.Col <= r.Last.Col && r.Last.Row >= 0 && r.Last.Col >= 0
                && r.First.Row < CellRef.MaxRows && r.First.Col < CellRef.MaxColumns)
            .Select(r => new CellRange(
                new CellRef(Math.Max(r.First.Row, 0), Math.Max(r.First.Col, 0)),
                new CellRef(Math.Min(r.Last.Row, CellRef.MaxRows - 1), Math.Min(r.Last.Col, CellRef.MaxColumns - 1))))
            .Distinct(),
    ];

    /// <summary>How a rule of the type cellIs compares, null for an operator that nobody knows and for the two that ask for a range.</summary>
    internal static Comparison? ComparisonOf(string? op) => op switch
    {
        "equal" => Comparison.Equal,
        "notEqual" => Comparison.NotEqual,
        "greaterThan" => Comparison.Greater,
        "greaterThanOrEqual" => Comparison.GreaterOrEqual,
        "lessThan" => Comparison.Less,
        "lessThanOrEqual" => Comparison.LessOrEqual,
        _ => null,
    };

    internal static bool IsRange(string? op) => op is "between" or "notBetween";

    // The formulas to calculate, null for a rule that is answered without one or cannot be answered at all.
    private static List<string>? Formulas(ConditionalRule rule, CellRange bounds)
    {
        switch (rule.Type)
        {
            case "expression":
                return rule.Formulas.Count > 0 ? [rule.Formulas[0]] : null;
            case "containsText" or "notContainsText" or "beginsWith" or "endsWith" or "containsBlanks" or "notContainsBlanks" or "containsErrors" or "notContainsErrors":
                return rule.Formulas.Count > 0 && RuleFormula.Parse(rule.Formulas[0], bounds) is null ? [rule.Formulas[0]] : null;
            case "cellIs":
                var count = IsRange(rule.Operator) ? 2 : ComparisonOf(rule.Operator) is null ? 0 : 1;
                var operands = rule.Formulas.Take(count).ToList();
                return count > 0 && operands.Count == count && operands.Exists(operand => Operand.Parse(operand) is null) ? operands : null;
            default:
                return null;
        }
    }
}

/// <summary>A rule of <see cref="FormulaRules"/>.</summary>
/// <param name="Source">The rule as the model has it.</param>
/// <param name="Ranges">Where it holds, inside the sheet.</param>
/// <param name="Anchor">The cell its formulas are written for: the first one of the smallest range around all of its own.</param>
/// <param name="Formulas">One formula, or both operands of a range.</param>
internal sealed record FormulaRule(ConditionalRule Source, List<CellRange> Ranges, CellRef Anchor, IReadOnlyList<string> Formulas);
