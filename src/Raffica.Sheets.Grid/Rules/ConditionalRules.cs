using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The colour rules of a sheet, for one capture and those after it in which the rules are the same (<see cref="For"/>). That and <see cref="Prepare"/> belong to the
/// thread that captures; everything else belongs to the thread that builds the frames.
/// </summary>
public sealed class ConditionalRules
{
    // No real file comes near these numbers; they keep the time of a frame in bounds for a file made to break them. What is above them is not applied.
    private const int MaxRules = 65_536;
    private const int MaxRanges = 131_072;
    private const int MaxRulesOfCell = 256;

    /// <summary>The characters that are looked at for all rules of one cell: a text of the longest length for eight rules that go through all of it.</summary>
    private const long MaxTextOfCell = 256 * 1024;

    /// <summary>Up to so many simple tests cost less than looking up what came out the last time.</summary>
    private const int FewTests = 8;

    /// <summary>So many answers of the engine, of two bits each, fit into what a result is kept by.</summary>
    private const int MaxAskedInKey = 32;

    /// <summary>For a number that has reached no icon of a set that hides the values.</summary>
    private static readonly CellDecoration s_hidden = new(null, null, 0, null) { HidesValue = true };

    private readonly CellStyles _styles;
    private readonly DateOnly _today;

    // The newest capture. Of the thread that captures, as what the groups below know of its cells.
    private GridSheet _sheet;

    /// <summary>All rules that can be applied, the most important first.</summary>
    private readonly List<Rule> _rules = [];

    /// <summary>The numbers of the rules of each format that has a place in the index, ascending.</summary>
    private readonly List<int[]> _groups = [];

    /// <summary>The first rule of each group that stops, by its number: where the group is left out, no rule behind it may be applied.</summary>
    private readonly List<int> _firstStops = [];
    private readonly List<StatisticGroup> _statistics = [];
    private readonly int _statisticCount;
    private readonly RuleIndex? _index;
    private readonly int _skipped;
    private readonly int _asked;

    private readonly FrameCache<OutcomeKey, Outcome> _outcomes = new(EqualityComparer<OutcomeKey>.Default);
    private readonly bool[] _crowdedOut;
    private readonly HashSet<int> _leftOut = [];
    private readonly NumberSet _sorted;
    private readonly NumberSet _sortedGroups;
    private readonly List<int> _gathered = [];
    private readonly HashSet<int> _contents = [];
    private readonly List<(int DxfId, uint Fill)> _changes = [];
    private readonly HashSet<int> _known = [];
    private Results? _results;
    private Results? _seenResults;
    private int _crowdedOutCount;
    private int _crowdedOutAsked;

    /// <param name="sheet">The capture the rules are of.</param>
    /// <param name="styles">The looks of its workbook.</param>
    /// <param name="today">The day the rules about dates go by.</param>
    public ConditionalRules(GridSheet sheet, CellStyles styles, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(styles);
        _sheet = sheet;
        _styles = styles;
        _today = today;

        Formulas = FormulaRules.Of(sheet);
        var formats = sheet.ConditionalFormats
            .Select((f, i) => (Ranges: FormulaRules.InSheet(f.Ranges), f.Rules, Index: i))
            .Where(f => f.Ranges.Count > 0 && f.Rules.Count > 0)
            .ToList();
        var numbers = formats.ConvertAll(_ => new List<int>());
        var statistics = new Dictionary<int, StatisticGroup>();
        var around = new CellRange?[formats.Count];
        var same = new Dictionary<(RuleTest, int, bool), int>();

        // The order of the file decides between equal priorities.
        foreach (var (rule, place, format) in formats.SelectMany((f, i) => f.Rules.Select((r, n) => (Rule: r, Number: n, Format: i))).OrderBy(r => r.Rule.Priority))
        {
            var ranges = formats[format].Ranges;
            var statistic = StatisticOf(rule);
            var bounds = around[format] ??= FormulaRules.Around(ranges);
            var asked = Formulas.NumberOf(formats[format].Index, place);
            var test = asked >= 0 ? new AskedTest(asked) : statistic is null ? TestOf(rule, bounds, today) : null;
            if (statistic is ScaleRule { IsConstant: true } scale)
            {
                (statistic, test) = (null, scale.ConstantTest());
            }

            // A scale has no format of its own, even if the file names one.
            var dxfId = ScaleRule.IsScale(rule.Type) ? -1 : rule.DxfId ?? -1;
            var number = _rules.Count;
            if ((test is null && statistic is null) || number == MaxRules)
            {
                _skipped++;
                if (rule.StopIfTrue && number < MaxRules)
                {
                    // Where it holds nobody knows, so nothing behind it is applied to its cells: a colour that is missing is better than a wrong one.
                    _rules.Add(Rule.Unknown(number));
                    numbers[format].Add(number);
                }

                continue;
            }

            var (content, result) = (number, -1);
            if (statistic is not null)
            {
                if (!statistics.TryGetValue(format, out var group))
                {
                    statistics.Add(format, group = new StatisticGroup(formats[format].Rules, ranges));
                }

                result = _statisticCount++;
                group.Rules.Add(statistic);
                group.Results.Add(result);
            }
            else if (!same.TryAdd((test!, dxfId, rule.StopIfTrue), number))
            {
                content = same[(test!, dxfId, rule.StopIfTrue)];
            }

            _asked += asked >= 0 ? 1 : 0;
            _rules.Add(new Rule(test, result, dxfId, rule.StopIfTrue, content));
            numbers[format].Add(number);
        }

        _statistics.AddRange(statistics.Values);

        _sorted = new NumberSet(_rules.Count);
        _crowdedOut = new bool[_rules.Count];

        // The formats with the most important rules get the room there is.
        var placed = new List<(CellRange Range, int Group)>();
        foreach (var format in Enumerable.Range(0, formats.Count).Where(i => numbers[i].Count > 0).OrderBy(i => numbers[i].Min()))
        {
            if (placed.Count + formats[format].Ranges.Count > MaxRanges)
            {
                _skipped += numbers[format].Count(n => !_rules[n].IsUnknown);
                _asked -= numbers[format].Count(n => _rules[n].Test is AskedTest);
                if (numbers[format].FindIndex(n => _rules[n].StopIfTrue) is var stop and >= 0)
                {
                    var number = numbers[format][stop];
                    _rules[number] = Rule.Unknown(number);
                    placed.Add((around[format]!.Value, _groups.Count));
                    _groups.Add([number]);
                    _firstStops.Add(number);
                }

                continue;
            }

            foreach (var range in formats[format].Ranges)
            {
                placed.Add((range, _groups.Count));
            }

            // Copying cells leaves files with the same rule many times over: a copy behind the first one changes nothing.
            _firstStops.Add(numbers[format].FindIndex(n => _rules[n].StopIfTrue) is var first and >= 0 ? numbers[format][first] : int.MaxValue);
            _groups.Add(MostImportant(numbers[format], int.MaxValue));
        }

        _sortedGroups = new NumberSet(_groups.Count);
        _index = placed.Count > 0 ? new RuleIndex(placed, ListOf, LeaveOut) : null;
    }

    /// <summary>
    /// The rules of a capture. The object of the capture <paramref name="before"/> goes on when the rules are the same, and what it found out with it. What
    /// <see cref="Prepare"/> found out about a rule is used on until it runs again, also when the cells of the rule were moved.
    /// </summary>
    public static ConditionalRules For(GridSheet sheet, CellStyles styles, DateOnly today, ConditionalRules? before)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (before is not null && ReferenceEquals(before._styles, styles) && before._today == today && before._sheet.Date1904 == sheet.Date1904
            && ReferenceEquals(before._sheet.ConditionalFormats, sheet.ConditionalFormats))
        {
            before._sheet = sheet;
            return before;
        }

        var rules = new ConditionalRules(sheet, styles, today);
        if (before is not null && ReferenceEquals(before._styles, styles))
        {
            rules.TakeOver(before);
        }

        return rules;
    }

    /// <summary>Whether there is nothing for <see cref="Prepare"/> to do: what it found out belongs to the cells of the newest capture.</summary>
    public bool IsPrepared => _statistics.Count == 0 || !_sheet.IsComplete || _statistics.TrueForAll(IsUpToDate);

    /// <summary>The rules that need answers of the engine: <see cref="Apply"/> takes them.</summary>
    public FormulaRules Formulas { get; }

    /// <summary>
    /// The rules that are not applied by who has no answers of the engine, at least not everywhere: all that need some (<see cref="Formulas"/>), those of an unknown type
    /// or icon set, and those that cannot be calculated or are too many. It can grow with
    /// <see cref="Prepare"/>, and in a sheet with hundreds of rules for one cell or
    /// thousands of ranges in one row, or with very long texts, also when that cell is shown.
    /// </summary>
    public int SkippedRules => SkippedWith(null) + _asked - Volatile.Read(ref _crowdedOutAsked);

    /// <summary>The same for who has answers, or waits for them. The rules that wait are not among these.</summary>
    public int SkippedWith(RuleAnswers? answers) =>
        _skipped + (Volatile.Read(ref _results)?.Skipped ?? 0) + Volatile.Read(ref _crowdedOutCount) + (IsOfThese(answers) ? answers!.Skipped : 0);

    /// <summary>The cells that <see cref="Prepare"/> has looked at, all its calls together.</summary>
    internal long PreparedCells => Volatile.Read(ref _results)?.Cells ?? 0;

    /// <summary>
    /// Works out what the rules about duplicates, top values, averages and scales need to know of all their cells. Until then, and for a sheet that is not read
    /// to its end, they colour nothing. Slow; the result is there at once when it is done. Rules about ranges in which no value has changed since the last time are not
    /// gone through again. What was done before a cancellation counts.
    /// </summary>
    public void Prepare(CancellationToken token)
    {
        if (IsPrepared)
        {
            return;
        }

        var statistics = new RuleStatistics(_sheet, _styles.Culture, token);
        var isDone = false;
        try
        {
            foreach (var group in _statistics.Where(group => !IsUpToDate(group)))
            {
                (group.Tests, group.Of) = (statistics.TestsOf(group.Ranges, group.Rules), _sheet.Cells);
                isDone = true;
            }
        }
        finally
        {
            if (isDone)
            {
                PublishResults(PreparedCells + statistics.Cells);
            }
        }
    }

    /// <summary>
    /// For who could not prepare them: the rules that are not prepared colour nothing, instead of what they knew of former values, and are among
    /// <see cref="SkippedRules"/>. They can be prepared again as soon as a value has changed.
    /// </summary>
    public void GiveUp()
    {
        if (IsPrepared)
        {
            return;
        }

        foreach (var group in _statistics.Where(group => !IsUpToDate(group)))
        {
            (group.Tests, group.Of) = (new RuleTest?[group.Rules.Count], _sheet.Cells);
        }

        PublishResults(PreparedCells);
    }

    private bool IsUpToDate(StatisticGroup group)
    {
        if (group.Of is not { } cells || (!ReferenceEquals(cells, _sheet.Cells) && !group.Ranges.TrueForAll(range => _sheet.Cells.HasSameValues(cells, range))))
        {
            return false;
        }

        // The next comparison starts from here.
        group.Of = _sheet.Cells;
        return true;
    }

    // Of the same rules at another place, or beside others, until they are prepared.
    private void TakeOver(ConditionalRules before)
    {
        var known = new Dictionary<IReadOnlyList<ConditionalRule>, StatisticGroup>(ReferenceEqualityComparer.Instance);
        before._statistics.ForEach(group => known.TryAdd(group.Source, group));
        var isTaken = false;
        foreach (var group in _statistics)
        {
            if (known.GetValueOrDefault(group.Source) is { Tests: { } tests } old && old.Rules.Count == group.Rules.Count)
            {
                (group.Tests, group.Of) = (tests, old.Ranges.SequenceEqual(group.Ranges) ? old.Of : null);
                isTaken = true;
            }
        }

        if (isTaken)
        {
            PublishResults(before.PreparedCells);
        }
    }

    private void PublishResults(long cells)
    {
        var (tests, skipped) = (new RuleTest?[_statisticCount], 0);
        foreach (var group in _statistics)
        {
            for (var i = 0; group.Tests is { } found && i < found.Length; i++)
            {
                tests[group.Results[i]] = found[i];
                skipped += found[i] is null ? 1 : 0;
            }
        }

        Volatile.Write(ref _results, new Results(tests, skipped, cells));
    }

    /// <summary>
    /// The look of a cell with what the rules change, where a rule with a lower priority number goes first for each property. A rule that is
    /// not known to hold or not, and would stop those behind it, stops them. The same look and the same rules that hold give the same instance.
    /// <paramref name="decoration"/> is what a rule draws besides, null for nothing. Without <paramref name="answers"/> to <see cref="Formulas"/>, or with those to other
    /// ones, nothing is known of the rules that need them.
    /// </summary>
    public CellLook Apply(CellLook look, CellRef cell, in CellValue value, out CellDecoration? decoration, RuleAnswers? answers = null)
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

        answers = IsOfThese(answers) ? answers : null;
        if (list.Asked.Length > MaxAskedInKey || (list.Rules.Length <= FewTests && (!list.ReadsText || value.Kind == CellKind.Empty)))
        {
            (look, decoration) = OutcomeOf(look, list, value, results, cell, answers);
            return look;
        }

        var states = 0UL;
        for (var i = 0; answers is not null && i < list.Asked.Length; i++)
        {
            states |= (ulong)answers.StateOf(list.Asked[i], cell) << (2 * i);
        }

        var key = new OutcomeKey(list, look, value, states);
        if (!_outcomes.TryGet(key, out var outcome))
        {
            outcome = OutcomeOf(look, list, value, results, cell, answers);
            _outcomes.Add(key, outcome);
        }

        (look, decoration) = outcome;
        return look;
    }

    /// <summary>Makes room for what a view with so many cells needs, so that the next frame finds it.</summary>
    internal void Reserve(int cells) => _outcomes.Limit = FrameCache<OutcomeKey, Outcome>.LimitFor(cells);

    private bool IsOfThese(RuleAnswers? answers) => answers is not null && ReferenceEquals(answers.Of, Formulas);

    private Outcome OutcomeOf(CellLook look, RuleList list, in CellValue value, Results? results, CellRef cell, RuleAnswers? answers)
    {
        _changes.Clear();
        _known.Clear();
        ColorScaleTest? scale = null;
        DecorationTest? bar = null;
        DecorationTest? icon = null;
        var hidesValue = false;
        var left = MaxTextOfCell;
        foreach (var number in list.Rules)
        {
            var rule = _rules[number];
            var test = rule.IsUnknown ? null : rule.Test ?? results?.Tests[rule.Result];
            if (test is not null && value.Text is { } text && (left -= test.CostOf(text.Length)) < 0)
            {
                CrowdOut(number);
                test = null;
            }

            var asked = test is AskedTest { Number: var place } ? answers?.StateOf(place, cell) ?? RuleState.Unknown : (RuleState?)null;
            if (test is null || asked == RuleState.Unknown)
            {
                // Whether it holds is not known, at least not yet.
                if (rule.StopIfTrue)
                {
                    break;
                }

                continue;
            }

            if (asked == RuleState.No || (asked is null && !test.Matches(value, _styles.Culture)))
            {
                continue;
            }

            switch (test)
            {
                case ColorScaleTest colors when scale is null:
                    scale = colors;
                    _changes.Add((-1, colors.ColorAt(value.Number)));
                    break;
                case DecorationTest drawn:
                    // The first rule that draws decides about the text, whatever it draws.
                    hidesValue = bar is null && icon is null ? drawn.HidesValue : hidesValue;
                    if (drawn is IconTest)
                    {
                        icon ??= drawn;
                    }
                    else
                    {
                        bar ??= drawn;
                    }

                    break;
            }

            // A format that an earlier rule has set already changes nothing more.
            if (rule.DxfId >= 0 && _known.Add(rule.DxfId))
            {
                _changes.Add((rule.DxfId, 0));
            }

            if (rule.StopIfTrue)
            {
                break;
            }
        }

        // The last word is that of the most important rule.
        for (var i = _changes.Count - 1; i >= 0; i--)
        {
            var (dxfId, fill) = _changes[i];
            look = dxfId < 0 ? _styles.WithFill(look, fill) : _styles.WithDifferential(look, dxfId);
        }

        return new Outcome(look, Decoration(bar?.DecorationOf(value.Number), icon?.DecorationOf(value.Number), hidesValue));
    }

    private static CellDecoration? Decoration(CellDecoration? bar, CellDecoration? icon, bool hidesValue)
    {
        var both = bar is null ? icon : icon is null ? bar : bar with { Icon = icon.Icon, IconColor = icon.IconColor };
        return both is null ? hidesValue ? s_hidden : null
            : both.HidesValue == hidesValue ? both
            : both with { HidesValue = hidesValue };
    }

    /// <summary>The rules of some groups with a number below <paramref name="end"/>.</summary>
    private RuleList ListOf(List<int> groups, int end)
    {
        _sortedGroups.Take(groups);
        _gathered.Clear();
        foreach (var group in groups)
        {
            _gathered.AddRange(_groups[group]);
        }

        _sorted.Take(_gathered);
        var rules = MostImportant(_gathered, end);
        return new RuleList(
            rules,
            Array.Exists(rules, r => _rules[r].Test?.ReadsText ?? !_rules[r].IsUnknown),
            [.. rules.Select(r => _rules[r].Test).OfType<AskedTest>().Select(test => test.Number)]);
    }

    /// <summary>The rules that can matter to a cell, of a list in order: no copies, none behind one that stops all others, and not too many.</summary>
    private int[] MostImportant(List<int> sorted, int end)
    {
        _contents.Clear();
        var rules = new List<int>();
        for (var i = 0; i < sorted.Count && sorted[i] < end; i++)
        {
            var rule = _rules[sorted[i]];
            if (!_contents.Add(rule.Content))
            {
                continue;
            }

            if (rules.Count == MaxRulesOfCell)
            {
                _contents.Remove(rule.Content);
                CrowdOut(CollectionsMarshal.AsSpan(sorted)[i..]);
                break;
            }

            rules.Add(sorted[i]);
            if (rule.IsUnknown)
            {
                break;
            }
        }

        return [.. rules];
    }

    private int LeaveOut(int group)
    {
        if (_leftOut.Add(group))
        {
            _contents.Clear();
            CrowdOut(_groups[group]);
        }

        return _firstStops[group];
    }

    /// <summary>Counts rules that are not applied, but not the copies of those that are.</summary>
    private void CrowdOut(ReadOnlySpan<int> rules)
    {
        foreach (var rule in rules)
        {
            if (!_contents.Contains(_rules[rule].Content))
            {
                CrowdOut(rule);
            }
        }
    }

    private void CrowdOut(int rule)
    {
        if (!_crowdedOut[rule] && !_rules[rule].IsUnknown)
        {
            _crowdedOut[rule] = true;
            Volatile.Write(ref _crowdedOutCount, _crowdedOutCount + 1);
            if (_rules[rule].Test is AskedTest)
            {
                Volatile.Write(ref _crowdedOutAsked, _crowdedOutAsked + 1);
            }
        }
    }

    private RuleTest? TestOf(ConditionalRule rule, CellRange bounds, DateOnly today)
    {
        switch (rule.Type)
        {
            case "cellIs":
                return CompareTestOf(rule);
            case "containsText" or "notContainsText" or "beginsWith" or "endsWith" or "containsBlanks" or "notContainsBlanks" or "containsErrors" or "notContainsErrors":
                // Excel applies such a rule without its formula to no cell.
                return rule.Formulas.Count == 0 ? new NeverTest() : RuleFormula.Parse(rule.Formulas[0], bounds);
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

        if (FormulaRules.IsRange(rule.Operator))
        {
            if (rule.Formulas.Count < 2 || Operand.Parse(rule.Formulas[1]) is not { } second)
            {
                return null;
            }

            return BetweenTest.Of(first, second, rule.Operator == "notBetween", _styles.Culture);
        }

        return FormulaRules.ComparisonOf(rule.Operator) is { } known ? new CompareTest(known, first) : null;
    }

    private StatisticRule? StatisticOf(ConditionalRule rule)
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
            case var type when ScaleRule.IsScale(type):
                return ScaleRule.Parse(rule, _styles);
            default:
                return null;
        }
    }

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
    private readonly record struct Rule(RuleTest? Test, int Result, int DxfId, bool StopIfTrue, int Content)
    {
        /// <summary>Whether nobody can say where the rule holds. Such a rule is here only when it stops those behind it.</summary>
        public bool IsUnknown => Test is null && Result < 0;

        public static Rule Unknown(int number) => new(null, -1, -1, true, number);
    }

    /// <summary>The rules of a format that need all values of its ranges, and the places of their tests.</summary>
    private sealed class StatisticGroup(IReadOnlyList<ConditionalRule> source, List<CellRange> ranges)
    {
        /// <summary>All rules of the format, as the model has them.</summary>
        public IReadOnlyList<ConditionalRule> Source { get; } = source;

        public List<CellRange> Ranges { get; } = ranges;

        public List<StatisticRule> Rules { get; } = [];

        public List<int> Results { get; } = [];

        /// <summary>What <see cref="Prepare"/> made of the rules, null before.</summary>
        public RuleTest?[]? Tests { get; set; }

        /// <summary>The cells the tests are of, null when they are those of other places.</summary>
        public CellSnapshot? Of { get; set; }
    }

    private sealed record Results(RuleTest?[] Tests, int Skipped, long Cells);

    /// <summary>What the rules make of a cell.</summary>
    private readonly record struct Outcome(CellLook Look, CellDecoration? Decoration);

    /// <summary>
    /// What decides which rules hold. A text is compared as an instance, because comparing long ones takes long: the pool of the workbook gives the same one
    /// while it was asked for lately, and another one only means that the rules are asked again.
    /// </summary>
    private readonly record struct OutcomeKey(RuleList List, CellLook Look, CellValue Value, ulong States)
    {
        public bool Equals(OutcomeKey other) =>
            ReferenceEquals(List, other.List) && ReferenceEquals(Look, other.Look) && States == other.States && Value.Kind == other.Value.Kind && Value.Error == other.Value.Error
            && Value.Number.Equals(other.Value.Number) && ReferenceEquals(Value.Text, other.Value.Text);

        public override int GetHashCode() => HashCode.Combine(
            RuntimeHelpers.GetHashCode(List),
            RuntimeHelpers.GetHashCode(Look),
            States,
            Value.Kind,
            Value.Error,
            Value.Number,
            Value.Text is null ? 0 : RuntimeHelpers.GetHashCode(Value.Text));
    }
}
