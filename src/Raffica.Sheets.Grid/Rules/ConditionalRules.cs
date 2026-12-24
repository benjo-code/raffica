using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The colour rules of a captured sheet. <see cref="Prepare"/> may run on any thread; everything else belongs to the thread that builds the frames.
/// </summary>
public sealed class ConditionalRules
{
    // No real file comes near these numbers; they keep the time of a frame in bounds for a file made to break them. What is above them is not applied.
    private const int MaxRules = 65_536;
    private const int MaxRanges = 131_072;
    private const int MaxRulesOfCell = 256;

    /// <summary>Up to so many simple tests cost less than looking up what came out the last time.</summary>
    private const int FewTests = 8;

    private readonly GridSheet _sheet;
    private readonly CellStyles _styles;

    /// <summary>All rules that can be applied, the most important first.</summary>
    private readonly List<Rule> _rules = [];

    /// <summary>The numbers of the rules of each format that has a place in the index, ascending.</summary>
    private readonly List<int[]> _groups = [];
    private readonly List<StatisticGroup> _statistics = [];
    private readonly int _statisticCount;
    private readonly RuleIndex? _index;
    private readonly int _skipped;

    private readonly FrameCache<OutcomeKey, CellLook> _outcomes = new(EqualityComparer<OutcomeKey>.Default);
    private readonly bool[] _crowdedOut;
    private readonly NumberSet _sorted;
    private readonly List<int> _gathered = [];
    private readonly HashSet<int> _contents = [];
    private readonly List<int> _changes = [];
    private readonly HashSet<int> _known = [];
    private Results? _results;
    private Results? _seenResults;
    private int _crowdedOutCount;

    /// <param name="sheet">The capture the rules are of.</param>
    /// <param name="styles">The looks of its workbook.</param>
    /// <param name="today">The day the rules about dates go by.</param>
    public ConditionalRules(GridSheet sheet, CellStyles styles, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(styles);
        _sheet = sheet;
        _styles = styles;

        var formats = sheet.ConditionalFormats
            .Select(f => (Ranges: InSheet(f.Ranges), f.Rules))
            .Where(f => f.Ranges.Count > 0 && f.Rules.Count > 0)
            .ToList();
        var numbers = formats.ConvertAll(_ => new List<int>());
        var statistics = new Dictionary<int, StatisticGroup>();
        var same = new Dictionary<(RuleTest, int?, bool), int>();

        // The order of the file decides between equal priorities.
        foreach (var (rule, format) in formats.SelectMany((f, i) => f.Rules.Select(r => (Rule: r, Format: i))).OrderBy(r => r.Rule.Priority))
        {
            var ranges = formats[format].Ranges;
            var statistic = StatisticOf(rule);
            var test = statistic is null ? TestOf(rule, ranges, today) : null;
            if ((test is null && statistic is null) || _rules.Count == MaxRules)
            {
                _skipped++;
                continue;
            }

            var number = _rules.Count;
            var (content, result) = (number, -1);
            if (statistic is not null)
            {
                if (!statistics.TryGetValue(format, out var group))
                {
                    statistics.Add(format, group = new StatisticGroup(ranges, [], []));
                }

                result = _statisticCount++;
                group.Rules.Add(statistic);
                group.Results.Add(result);
            }
            else if (!same.TryAdd((test!, rule.DxfId, rule.StopIfTrue), number))
            {
                content = same[(test!, rule.DxfId, rule.StopIfTrue)];
            }

            _rules.Add(new Rule(test, result, rule.DxfId ?? -1, rule.StopIfTrue, content));
            numbers[format].Add(number);
        }

        _statistics.AddRange(statistics.Values);

        // The formats with the most important rules get the room there is.
        var placed = new List<(CellRange Range, int Group)>();
        foreach (var format in Enumerable.Range(0, formats.Count).Where(i => numbers[i].Count > 0).OrderBy(i => numbers[i].Min()))
        {
            if (placed.Count + formats[format].Ranges.Count > MaxRanges)
            {
                _skipped += numbers[format].Count;
                continue;
            }

            foreach (var range in formats[format].Ranges)
            {
                placed.Add((range, _groups.Count));
            }

            // Copying cells leaves files with the same rule many times over: a copy behind the first one changes nothing.
            _groups.Add([.. numbers[format].DistinctBy(n => _rules[n].Content)]);
        }

        _index = placed.Count > 0 ? new RuleIndex(placed, ListOf, LeaveOut) : null;
        _sorted = new NumberSet(_rules.Count);
        _crowdedOut = new bool[_rules.Count];
    }

    /// <summary>
    /// The rules that are not applied, at least not everywhere: those of an unknown type or with a formula, and those that cannot be calculated or are too
    /// many. It can grow with <see cref="Prepare"/>, and in a sheet with hundreds of rules for one cell or thousands of ranges in one row also when that cell is shown.
    /// </summary>
    public int SkippedRules => _skipped + (Volatile.Read(ref _results)?.Skipped ?? 0) + Volatile.Read(ref _crowdedOutCount);

    /// <summary>The cells that <see cref="Prepare"/> has looked at.</summary>
    internal long PreparedCells => Volatile.Read(ref _results)?.Cells ?? 0;

    /// <summary>
    /// Works out what the rules about duplicates, top values and averages need to know of all their cells. Until then, and for a sheet that is not read
    /// to its end, they colour nothing. Slow; the result is there at once when it is done.
    /// </summary>
    public void Prepare(CancellationToken token)
    {
        if (_statisticCount == 0 || !_sheet.IsComplete || Volatile.Read(ref _results) is not null)
        {
            return;
        }

        var statistics = new RuleStatistics(_sheet, _styles.Culture, token);
        var tests = new RuleTest?[_statisticCount];
        foreach (var group in _statistics)
        {
            var found = statistics.TestsOf(group.Ranges, group.Rules);
            for (var i = 0; i < found.Length; i++)
            {
                tests[group.Results[i]] = found[i];
            }
        }

        Volatile.Write(ref _results, new Results(tests, tests.Count(t => t is null), statistics.Cells));
    }

    /// <summary>
    /// The look of a cell with what the rules change, where a rule with a lower priority number goes first for each property. The same look and the same
    /// rules that hold give the same instance. <paramref name="decoration"/> is what a rule draws besides, null for nothing.
    /// </summary>
    public CellLook Apply(CellLook look, CellRef cell, in CellValue value, out CellDecoration? decoration)
    {
        ArgumentNullException.ThrowIfNull(look);
        decoration = null;
        if (_index is null || _index.Of(cell) is not { Rules.Length: > 0 } list)
        {
            return look;
        }

        var results = Volatile.Read(ref _results);
        if (!ReferenceEquals(results, _seenResults))
        {
            _seenResults = results;
            _outcomes.Clear();
        }

        if (list.Rules.Length <= FewTests && (!list.ReadsText || value.Kind == CellKind.Empty))
        {
            return Outcome(look, list, value, results);
        }

        var key = new OutcomeKey(list, look, value);
        if (!_outcomes.TryGet(key, out var outcome))
        {
            outcome = Outcome(look, list, value, results);
            _outcomes.Add(key, outcome);
        }

        return outcome;
    }

    /// <summary>Makes room for what a view with so many cells needs, so that the next frame finds it.</summary>
    internal void Reserve(int cells) => _outcomes.Limit = FrameCache<OutcomeKey, CellLook>.LimitFor(cells);

    private CellLook Outcome(CellLook look, RuleList list, in CellValue value, Results? results)
    {
        _changes.Clear();
        _known.Clear();
        foreach (var number in list.Rules)
        {
            var rule = _rules[number];
            var test = rule.Test ?? results?.Tests[rule.Result];
            if (test is null || !test.Matches(value, _styles.Culture))
            {
                continue;
            }

            // A format that an earlier rule has set already changes nothing more.
            if (rule.DxfId >= 0 && _known.Add(rule.DxfId))
            {
                _changes.Add(rule.DxfId);
            }

            if (rule.StopIfTrue)
            {
                break;
            }
        }

        // The last word is that of the most important rule.
        for (var i = _changes.Count - 1; i >= 0; i--)
        {
            look = _styles.WithDifferential(look, _changes[i]);
        }

        return look;
    }

    private RuleList ListOf(List<int> groups)
    {
        _gathered.Clear();
        foreach (var group in groups)
        {
            _gathered.AddRange(_groups[group]);
        }

        _sorted.Take(_gathered);
        _contents.Clear();
        var rules = new List<int>();
        for (var i = 0; i < _gathered.Count; i++)
        {
            if (!_contents.Add(_rules[_gathered[i]].Content))
            {
                continue;
            }

            if (rules.Count == MaxRulesOfCell)
            {
                _contents.Remove(_rules[_gathered[i]].Content);
                CrowdOut(CollectionsMarshal.AsSpan(_gathered)[i..]);
                break;
            }

            rules.Add(_gathered[i]);
        }

        return new RuleList([.. rules], rules.Exists(r => _rules[r].Test?.ReadsText ?? true));
    }

    private void LeaveOut(int group)
    {
        _contents.Clear();
        CrowdOut(_groups[group]);
    }

    /// <summary>Counts rules that are not applied, but not the copies of those that are.</summary>
    private void CrowdOut(ReadOnlySpan<int> rules)
    {
        foreach (var rule in rules)
        {
            if (!_crowdedOut[rule] && !_contents.Contains(_rules[rule].Content))
            {
                _crowdedOut[rule] = true;
                Volatile.Write(ref _crowdedOutCount, _crowdedOutCount + 1);
            }
        }
    }

    private static List<CellRange> InSheet(IReadOnlyList<CellRange> ranges) =>
    [
        .. ranges
            .Where(r => r.First.Row <= r.Last.Row && r.First.Col <= r.Last.Col && r.Last.Row >= 0 && r.Last.Col >= 0
                && r.First.Row < CellRef.MaxRows && r.First.Col < CellRef.MaxColumns)
            .Select(r => new CellRange(
                new CellRef(Math.Max(r.First.Row, 0), Math.Max(r.First.Col, 0)),
                new CellRef(Math.Min(r.Last.Row, CellRef.MaxRows - 1), Math.Min(r.Last.Col, CellRef.MaxColumns - 1))))
            .Distinct(),
    ];

    private RuleTest? TestOf(ConditionalRule rule, List<CellRange> ranges, DateOnly today)
    {
        switch (rule.Type)
        {
            case "cellIs":
                return CompareTestOf(rule);
            case "containsText" or "notContainsText" or "beginsWith" or "endsWith" or "containsBlanks" or "notContainsBlanks" or "containsErrors" or "notContainsErrors":
                // Excel applies such a rule without its formula to no cell.
                return rule.Formulas.Count == 0 ? new NeverTest() : RuleFormula.Parse(rule.Formulas[0], Around(ranges));
            case "timePeriod":
                return PeriodTest.Of(Attribute(rule, "timePeriod"), today, _sheet.Date1904);
            default:
                return null;
        }
    }

    private RuleTest? CompareTestOf(ConditionalRule rule)
    {
        if (rule.Formulas.Count == 0 || Operand.Parse(rule.Formulas[0]) is not { } first)
        {
            return null;
        }

        if (rule.Operator is "between" or "notBetween")
        {
            if (rule.Formulas.Count < 2 || Operand.Parse(rule.Formulas[1]) is not { } second)
            {
                return null;
            }

            var isInOrder = first.Compare(second.ToValue(), _styles.Culture) >= 0;
            return new BetweenTest(isInOrder ? first : second, isInOrder ? second : first, rule.Operator == "notBetween");
        }

        Comparison? comparison = rule.Operator switch
        {
            "equal" => Comparison.Equal,
            "notEqual" => Comparison.NotEqual,
            "greaterThan" => Comparison.Greater,
            "greaterThanOrEqual" => Comparison.GreaterOrEqual,
            "lessThan" => Comparison.Less,
            "lessThanOrEqual" => Comparison.LessOrEqual,
            _ => null,
        };
        return comparison is { } known ? new CompareTest(known, first) : null;
    }

    private static StatisticRule? StatisticOf(ConditionalRule rule)
    {
        switch (rule.Type)
        {
            case "duplicateValues":
                return new DuplicateRule(false);
            case "uniqueValues":
                return new DuplicateRule(true);
            case "top10":
                return Integer(rule, "rank") is { } rank ? new TopRule(rank, Flag(rule, "percent", false), Flag(rule, "bottom", false)) : null;
            case "aboveAverage":
                return Integer(rule, "stdDev") is { } deviations and >= 0
                    ? new AverageRule(!Flag(rule, "aboveAverage", true), Flag(rule, "equalAverage", false), deviations)
                    : null;
            default:
                return null;
        }
    }

    private static CellRange Around(List<CellRange> ranges) => new(
        new CellRef(ranges.Min(r => r.First.Row), ranges.Min(r => r.First.Col)),
        new CellRef(ranges.Max(r => r.Last.Row), ranges.Max(r => r.Last.Col)));

    private static string? Attribute(ConditionalRule rule, string name)
    {
        foreach (var attribute in rule.OtherAttributes)
        {
            if (attribute.Prefix.Length == 0 && attribute.LocalName == name)
            {
                return attribute.Value;
            }
        }

        return null;
    }

    private static bool Flag(ConditionalRule rule, string name, bool missing) => Attribute(rule, name) switch
    {
        null => missing,
        "0" or "false" => false,
        _ => true,
    };

    /// <summary>A whole number, 0 for a missing one and null for one that cannot be read.</summary>
    private static int? Integer(ConditionalRule rule, string name) =>
        Attribute(rule, name) is not { } text ? 0
        : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number
        : null;

    /// <summary>
    /// A rule: its test, or the place of it among those that <see cref="Prepare"/> makes. <paramref name="Content"/> is the number of the first rule that
    /// says the same.
    /// </summary>
    private readonly record struct Rule(RuleTest? Test, int Result, int DxfId, bool StopIfTrue, int Content);

    /// <summary>The rules of a format that need all values of its ranges, and the places of their tests.</summary>
    private sealed record StatisticGroup(IReadOnlyList<CellRange> Ranges, List<StatisticRule> Rules, List<int> Results);

    private sealed record Results(RuleTest?[] Tests, int Skipped, long Cells);

    /// <summary>What decides which rules hold. A text is compared as an instance: the pool of the workbook keeps one, and comparing long ones takes long.</summary>
    private readonly record struct OutcomeKey(RuleList List, CellLook Look, CellValue Value)
    {
        public bool Equals(OutcomeKey other) =>
            ReferenceEquals(List, other.List) && ReferenceEquals(Look, other.Look) && Value.Kind == other.Value.Kind && Value.Error == other.Value.Error
            && Value.Number.Equals(other.Value.Number) && ReferenceEquals(Value.Text, other.Value.Text);

        public override int GetHashCode() => HashCode.Combine(
            RuntimeHelpers.GetHashCode(List),
            RuntimeHelpers.GetHashCode(Look),
            Value.Kind,
            Value.Error,
            Value.Number,
            Value.Text is null ? 0 : RuntimeHelpers.GetHashCode(Value.Text));
    }
}
