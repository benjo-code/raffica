using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>Finds what becomes of a rule when cells go to other places.</summary>
internal interface IRuleFollower
{
    /// <summary>
    /// The ranges of a rule afterwards with its formulas: nothing when all its cells are gone, one group nearly always, more when it comes apart. False when a formula
    /// cannot be followed.
    /// </summary>
    bool TryFollow(IReadOnlyList<CellRange> ranges, IReadOnlyList<string> formulas, out List<RuleGroup> groups);
}

/// <summary>The colour rules and validations of a sheet after a shift or a move.</summary>
internal static class RuleLists
{
    // Which cells get a colour from these depends on all cells of the rule together, so two rules would not be the same.
    private static readonly HashSet<string> s_ofAllCells =
        new(StringComparer.Ordinal) { "colorScale", "dataBar", "iconSet", "top10", "aboveAverage", "duplicateValues", "uniqueValues" };

    /// <summary>The rules and validations of a sheet afterwards, the same objects for those that stay as they are. False when one cannot be followed.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="rules">What becomes of a rule.</param>
    /// <param name="formats">The rules.</param>
    /// <param name="validations">The validations.</param>
    /// <param name="passesUnreadable">Whether XML that cannot be read is passed over, for a caller that changes nothing.</param>
    public static bool TryFollow(Worksheet sheet, IRuleFollower rules, out List<ConditionalFormat> formats, out List<DataValidation> validations, bool passesUnreadable = false)
    {
        (formats, validations) = ([], []);
        foreach (var format in sheet.ConditionalFormats)
        {
            if (!TryFollow(rules, format, formats, passesUnreadable))
            {
                return false;
            }
        }

        foreach (var validation in sheet.Validations)
        {
            if (!TryFollow(rules, validation, validations))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryFollow(IRuleFollower rules, ConditionalFormat format, List<ConditionalFormat> now, bool passesUnreadable)
    {
        // The limits of scales, bars and icons can be formulas too.
        var limits = new List<Limits>();
        var texts = format.Rules.SelectMany(rule => rule.Formulas).ToList();
        foreach (var rule in format.Rules)
        {
            if (!Limits.TryRead(rule.ChildXml, out var read) && !passesUnreadable)
            {
                return false;
            }

            limits.Add(read);
            texts.AddRange(read.Formulas);
        }

        if (!rules.TryFollow(format.Ranges, texts, out var groups) || (groups.Count > 1 && format.Rules.Any(rule => s_ofAllCells.Contains(rule.Type))))
        {
            return false;
        }

        foreach (var group in groups)
        {
            var isOther = !group.Formulas.SequenceEqual(texts, StringComparer.Ordinal);
            if (!isOther && group.Ranges.SequenceEqual(format.Ranges))
            {
                now.Add(format);
                continue;
            }

            var changed = format with { Ranges = group.Ranges };
            if (isOther)
            {
                var (next, nextLimit, newRules) = (0, format.Rules.Sum(rule => rule.Formulas.Count), new List<ConditionalRule>());
                for (var i = 0; i < format.Rules.Count; i++)
                {
                    var rule = format.Rules[i];
                    newRules.Add(rule with
                    {
                        Formulas = [.. group.Formulas.Skip(next).Take(rule.Formulas.Count)],
                        ChildXml = limits[i].With(rule.ChildXml, group.Formulas.Skip(nextLimit)),
                    });
                    (next, nextLimit) = (next + rule.Formulas.Count, nextLimit + limits[i].Formulas.Count);
                }

                changed = changed with { Rules = newRules };
            }

            now.Add(changed);
        }

        return true;
    }

    private static bool TryFollow(IRuleFollower rules, DataValidation validation, List<DataValidation> now)
    {
        string[] texts = [.. new[] { validation.Formula1, validation.Formula2 }.OfType<string>()];
        if (!rules.TryFollow(validation.Ranges, texts, out var groups))
        {
            return false;
        }

        foreach (var group in groups)
        {
            if (group.Formulas.SequenceEqual(texts, StringComparer.Ordinal))
            {
                now.Add(group.Ranges.SequenceEqual(validation.Ranges) ? validation : validation with { Ranges = group.Ranges });
                continue;
            }

            now.Add(validation with
            {
                Ranges = group.Ranges,
                Formula1 = validation.Formula1 is null ? null : group.Formulas[0],
                Formula2 = validation.Formula2 is null ? null : group.Formulas[^1],
            });
        }

        return true;
    }

    /// <summary>The formulas among the limits in the XML of a rule. False when it cannot be read.</summary>
    public static bool TryLimits(string? xml, out List<string> formulas)
    {
        var isRead = Limits.TryRead(xml, out var limits);
        formulas = limits.Formulas;
        return isRead;
    }

    /// <summary>The formulas among the limits of a colour scale, data bar or icon set.</summary>
    private sealed class Limits
    {
        private static readonly Limits s_none = new([], []);

        private readonly List<XNode> _nodes;
        private readonly List<XAttribute> _values;

        private Limits(List<XNode> nodes, List<XAttribute> values) => (_nodes, _values, Formulas) = (nodes, values, values.ConvertAll(value => value.Value));

        public List<string> Formulas { get; }

        public static bool TryRead(string? xml, out Limits limits)
        {
            limits = s_none;
            if (xml?.Contains("cfvo", StringComparison.Ordinal) != true)
            {
                return true;
            }

            if (!KeptXml.TryParseAll(xml, out var nodes))
            {
                return false;
            }

            limits = new Limits(nodes, [.. nodes.OfType<XElement>().SelectMany(node => node.DescendantsAndSelf(KeptXml.Main + "cfvo")).Select(node => node.Attribute("val")).OfType<XAttribute>()
                .Where(value => value.Value.Length > 0 && !double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))]);
            return true;
        }

        /// <summary>The XML with other formulas, the first of <paramref name="formulas"/>.</summary>
        public string? With(string? xml, IEnumerable<string> formulas)
        {
            if (_values.Count == 0)
            {
                return xml;
            }

            foreach (var (value, formula) in _values.Zip(formulas))
            {
                value.Value = formula;
            }

            return KeptXml.TextOf(_nodes);
        }
    }
}
