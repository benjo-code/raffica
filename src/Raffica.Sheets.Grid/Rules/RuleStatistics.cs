using System.Globalization;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What a rule asks that depends on all values of its ranges.</summary>
internal abstract record StatisticRule;

/// <summary>The values that stand more than once in the ranges, or those that stand once.</summary>
internal sealed record DuplicateRule(bool Unique) : StatisticRule;

/// <summary>The highest or lowest numbers.</summary>
internal sealed record TopRule(int Rank, bool Percent, bool Bottom) : StatisticRule;

/// <summary>The numbers above or below the average, by so many standard deviations when <paramref name="Deviations"/> is not 0.</summary>
internal sealed record AverageRule(bool Below, bool Equal, int Deviations) : StatisticRule;

/// <summary>Works through the values of ranges. The work of one instance is limited, because a hostile file can lay any number of rules over the same cells.</summary>
internal sealed class RuleStatistics(GridSheet sheet, CultureInfo culture, CancellationToken token)
{
    private const int CheckEvery = 4096;

    /// <summary>The cells and ranges that are looked at for all rules of a sheet: two rules over all rows of 16 columns.</summary>
    private const long MaxWork = 32L * 1024 * 1024;

    private long _work;

    /// <summary>The cells that were looked at.</summary>
    public long Cells { get; private set; }

    /// <summary>
    /// The tests of the rules of some ranges, null for a rule that cannot be calculated: a formula in the ranges has no known result, a number is out of
    /// bounds, or it would take too long.
    /// </summary>
    public RuleTest?[] TestsOf(IReadOnlyList<CellRange> ranges, IReadOnlyList<StatisticRule> rules)
    {
        var tests = new RuleTest?[rules.Count];
        var values = new Values(culture, sheet.Date1904, rules.Any(r => r is DuplicateRule), rules.Any(r => r is not DuplicateRule));
        if (!Read(ranges, values))
        {
            return tests;
        }

        DuplicateTest? duplicates = null;
        var triedDuplicates = false;
        for (var i = 0; i < tests.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            switch (rules[i])
            {
                case DuplicateRule rule:
                    duplicates ??= triedDuplicates ? null : values.Duplicates(MaxWork, ref _work, token);
                    triedDuplicates = true;
                    tests[i] = duplicates is null ? null : duplicates with { Unique = rule.Unique };
                    break;
                case TopRule rule:
                    tests[i] = Top(values.SortedNumbers(), rule);
                    break;
                case AverageRule rule:
                    tests[i] = Average(values, rule);
                    break;
            }
        }

        return tests;
    }

    /// <summary>Reads each cell of the ranges once; false when the values are not all known or too many.</summary>
    private bool Read(IReadOnlyList<CellRange> ranges, Values values)
    {
        var isKnown = true;
        void Visit(CellValue value)
        {
            if (++Cells % CheckEvery == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            isKnown &= value.Kind != CellKind.Empty;
            if (isKnown)
            {
                values.Add(value);
            }
        }

        var columns = new SpanIndex([.. ranges.Select((r, i) => (r.First.Col, r.Last.Col, i))]);
        var found = new List<int>();
        values.HasBlank = ranges.Any(r => r.Last.Col >= sheet.Cells.ColumnCount);
        var lastColumn = Math.Min(ranges.Max(r => r.Last.Col), sheet.Cells.ColumnCount - 1);
        for (var col = ranges.Min(r => r.First.Col); col <= lastColumn; col++)
        {
            found.Clear();
            columns.Find(col, found);
            _work += 1 + found.Count;
            var next = 0;
            foreach (var (first, last) in found.Select(i => (ranges[i].First.Row, ranges[i].Last.Row)).Order())
            {
                if (last < next)
                {
                    continue;
                }

                // Overlapping ranges count a cell once.
                var (from, before) = (Math.Max(first, next), Cells);
                sheet.Cells.VisitColumn(col, from, last, Visit);
                values.HasBlank |= Cells - before < last - from + 1;
                _work += Cells - before;
                next = last + 1;
                if (!isKnown)
                {
                    return false;
                }
            }

            if (_work > MaxWork)
            {
                return false;
            }

            token.ThrowIfCancellationRequested();
        }

        return true;
    }

    private static RuleTest Top(double[] numbers, TopRule rule)
    {
        if (numbers.Length == 0)
        {
            return new NeverTest();
        }

        // A rank below 1 takes all numbers, and a share always takes one.
        var count = rule.Percent ? Math.Max(1, (long)numbers.Length * rule.Rank / 100) : rule.Rank < 1 ? numbers.Length : rule.Rank;
        var index = (int)Math.Min(count, numbers.Length) - 1;
        return new NumberTest(rule.Bottom ? numbers[index] : numbers[^(index + 1)], rule.Bottom, true);
    }

    private static RuleTest? Average(Values values, AverageRule rule)
    {
        var numbers = values.Numbers;

        // Excel leaves errors out of an average but has no deviation beside one.
        if (numbers.Count == 0 || (rule.Deviations > 0 && values.HasError))
        {
            return new NeverTest();
        }

        var average = numbers.Sum() / numbers.Count;
        var limit = average;
        if (rule.Deviations > 0)
        {
            var deviation = Math.Sqrt(numbers.Sum(n => (n - average) * (n - average)) / numbers.Count) * rule.Deviations;
            limit += rule.Below ? -deviation : deviation;
        }

        return double.IsFinite(limit) ? new NumberTest(limit, rule.Below, rule.Equal || rule.Deviations > 0) : null;
    }

    private sealed class Values(CultureInfo culture, bool date1904, bool counts, bool lists)
    {
        private readonly Dictionary<double, int> _numbers = [];
        private readonly Dictionary<string, int> _texts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<CellValue, int> _others = [];
        private double[]? _sorted;

        public List<double> Numbers { get; } = [];

        public bool HasError { get; private set; }

        public bool HasBlank { get; set; }

        public void Add(in CellValue value)
        {
            HasError |= value.Kind == CellKind.Error;
            if (lists && value.Kind == CellKind.Number)
            {
                Numbers.Add(value.Number);
            }

            if (!counts)
            {
                return;
            }

            switch (value.Kind)
            {
                case CellKind.Number:
                    Count(_numbers, RuleNumbers.Rounded(value.Number));
                    break;
                case CellKind.Text:
                    Count(_texts, RuleText.Fold(value.Text!));
                    if (RuleNumbers.TryRead(value.Text!, culture, date1904, out var number))
                    {
                        Count(_numbers, RuleNumbers.Rounded(number));
                    }

                    break;
                default:
                    Count(_others, value);
                    break;
            }
        }

        public double[] SortedNumbers()
        {
            if (_sorted is null)
            {
                _sorted = [.. Numbers];
                Array.Sort(_sorted);
            }

            return _sorted;
        }

        /// <summary>The values that stand more than once; null when a text with wildcards takes too long, which Excel compares as a pattern with all others.</summary>
        public DuplicateTest? Duplicates(long most, ref long work, CancellationToken token)
        {
            var patterns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string[]? sorted = null;
            foreach (var text in _texts.Keys)
            {
                if (!DuplicateTest.IsPattern(text))
                {
                    continue;
                }

                if (sorted is null)
                {
                    sorted = [.. _texts.Keys];
                    Array.Sort(sorted, StringComparer.OrdinalIgnoreCase);
                }

                // A longer text is no pattern that Excel takes.
                patterns.Add(text, text.Length > Operand.MaxText ? 0 : Matches(TextPattern.Parse(text, keepsTilde: true), sorted, ref work));
                if (work > most)
                {
                    return null;
                }

                token.ThrowIfCancellationRequested();
            }

            return new DuplicateTest(Repeated(_numbers), Repeated(_texts), Repeated(_others), patterns, HasBlank, false, culture, date1904);
        }

        /// <summary>How many cells have a text that the pattern stands for; no more than 2 are counted.</summary>
        private int Matches(TextPattern pattern, string[] sorted, ref long work)
        {
            work++;
            if (pattern.Literal is { } literal)
            {
                return _texts.GetValueOrDefault(literal);
            }

            var prefix = pattern.Prefix;
            var at = Array.BinarySearch(sorted, prefix, StringComparer.OrdinalIgnoreCase);
            var count = 0;
            for (at = at < 0 ? ~at : at; at < sorted.Length && count < 2 && sorted[at].StartsWith(prefix, StringComparison.OrdinalIgnoreCase); at++)
            {
                work += 1 + (sorted[at].Length / 16);
                count += pattern.Matches(sorted[at]) ? _texts[sorted[at]] : 0;
            }

            return count;
        }

        private static void Count<T>(Dictionary<T, int> counts, T key)
            where T : notnull => System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(counts, key, out _)++;

        private static HashSet<T> Repeated<T>(Dictionary<T, int> counts)
            where T : notnull => new(counts.Where(c => c.Value > 1).Select(c => c.Key), counts.Comparer);
    }
}

/// <summary>
/// Whether a value stands more than once in the ranges of its rule, or only once, as COUNTIF counts: a text that reads as a number counts as that number,
/// a text with wildcards counts all texts it stands for, and the empty text counts the empty cells too. An empty cell is neither.
/// </summary>
internal sealed record DuplicateTest(
    HashSet<double> Numbers,
    HashSet<string> Texts,
    HashSet<CellValue> Others,
    Dictionary<string, int> Patterns,
    bool HasBlank,
    bool Unique,
    CultureInfo Culture,
    bool Date1904) : RuleTest
{
    public override bool ReadsText => true;

    public static bool IsPattern(string text) => text.AsSpan().ContainsAny('*', '?', '~');

    public override bool Matches(in CellValue value, CultureInfo culture)
    {
        switch (value.Kind)
        {
            case CellKind.Empty:
                return false;
            case CellKind.Number:
                return Numbers.Contains(RuleNumbers.Rounded(value.Number)) != Unique;
            case CellKind.Text:
                if (RuleNumbers.TryRead(value.Text!, Culture, Date1904, out var number))
                {
                    return Numbers.Contains(RuleNumbers.Rounded(number)) != Unique;
                }

                var text = RuleText.Fold(value.Text!);
                return IsPattern(text) ? Patterns.GetValueOrDefault(text) is var count && (Unique ? count == 1 : count > 1)
                    : (Texts.Contains(text) || (text.Length == 0 && HasBlank)) != Unique;
            default:
                return Others.Contains(value) != Unique;
        }
    }
}
