using System.Globalization;
using Raffica.Sheets.Engine.Values;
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

    /// <summary>
    /// The steps for all rules of a sheet: one for each value read, column of a range, number sorted or averaged and text compared with a pattern, and more
    /// for long texts and for rows without a value. Enough to read and sort the numbers in all rows of 15 columns.
    /// </summary>
    private const long MaxWork = 32L * 1024 * 1024;

    /// <summary>So many rows without a value cost what one with a value does.</summary>
    private const int EmptyRows = 16;

    /// <summary>So many characters of a text cost what a cell does.</summary>
    private const int TextLength = 8;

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
        if (_work > MaxWork || !Read(ranges, values))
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
                    tests[i] = Top(values.SortedNumbers(ref _work), rule);
                    break;
                case AverageRule rule:
                    tests[i] = Average(values, rule, ref _work);
                    break;
                case ScaleRule rule:
                    tests[i] = Scale(values, rule, ref _work);
                    break;
            }
        }

        return tests;
    }

    /// <summary>Reads each cell of the ranges once; false when the values are not all known or too many.</summary>
    private bool Read(IReadOnlyList<CellRange> ranges, Values values)
    {
        var isKnown = true;
        bool Visit(CellValue value)
        {
            _work += 1 + (value.TextLength / TextLength);
            if (++Cells % CheckEvery == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            isKnown &= value.Kind != CellKind.Empty;
            if (!isKnown || _work > MaxWork)
            {
                return false;
            }

            values.Add(value);
            return true;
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
            if (_work > MaxWork)
            {
                return false;
            }

            var next = 0;
            foreach (var (first, last) in found.Select(i => (ranges[i].First.Row, ranges[i].Last.Row)).Order())
            {
                if (last < next)
                {
                    continue;
                }

                // Overlapping ranges count a cell once.
                var (from, before) = (Math.Max(first, next), Cells);
                var looked = sheet.Cells.VisitColumn(col, from, last, Visit);
                _work += looked / EmptyRows;
                values.HasBlank |= Cells - before < last - from + 1;
                next = last + 1;
                if (!isKnown || _work > MaxWork)
                {
                    return false;
                }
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

    private static RuleTest? Average(Values values, AverageRule rule, ref long work)
    {
        var numbers = values.Numbers;

        // Excel leaves errors out of an average but has no deviation beside one.
        if (numbers.Count == 0 || (rule.Deviations > 0 && values.HasError))
        {
            return new NeverTest();
        }

        var (average, one) = values.Spread(ref work);
        var limit = average;
        if (rule.Deviations > 0)
        {
            var deviation = one * rule.Deviations;
            limit += rule.Below ? -deviation : deviation;
        }

        return double.IsFinite(limit) ? new NumberTest(limit, rule.Below, rule.Equal || rule.Deviations > 0) : null;
    }

    private static RuleTest? Scale(Values values, ScaleRule rule, ref long work)
    {
        if (values.Numbers.Count == 0)
        {
            return new NeverTest();
        }

        var limits = new double[rule.Thresholds.Length];
        for (var i = 0; i < limits.Length; i++)
        {
            var (kind, value, _) = rule.Thresholds[i];
            if (kind == ThresholdKind.Percentile && value is not (>= 0 and <= 100))
            {
                return null;
            }

            // The order of the steps is that of Excel: 14 percent of 100 is 14 to the last digit, and 0.14 times 100 is not.
            limits[i] = kind switch
            {
                ThresholdKind.Min => values.Min,
                ThresholdKind.Max => values.Max,
                ThresholdKind.AutoMin => Math.Min(0, values.Min),
                ThresholdKind.AutoMax => Math.Max(0, values.Max),
                ThresholdKind.Percent => values.Min + ((values.Max - values.Min) * value / 100),
                ThresholdKind.Percentile => Percentile(values.SortedNumbers(ref work), value),
                _ => value,
            };
            if (!double.IsFinite(limits[i]))
            {
                return null;
            }
        }

        return rule.TestOf(limits);
    }

    private static double Percentile(double[] sorted, double percent)
    {
        var place = (sorted.Length - 1) * percent / 100;
        var index = (int)place;
        return index + 1 < sorted.Length ? sorted[index] + ((sorted[index + 1] - sorted[index]) * (place - index)) : sorted[^1];
    }

    private sealed class Values(CultureInfo culture, bool date1904, bool counts, bool lists)
    {
        private readonly Dictionary<double, int> _numbers = [];
        private readonly Dictionary<string, int> _texts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<CellValue, int> _others = [];
        private double[]? _sorted;
        private (double, double)? _spread;

        public List<double> Numbers { get; } = [];

        public double Min { get; private set; } = double.PositiveInfinity;

        public double Max { get; private set; } = double.NegativeInfinity;

        public bool HasError { get; private set; }

        public bool HasBlank { get; set; }

        public void Add(in CellValue value)
        {
            HasError |= value.Kind == CellKind.Error;
            if (lists && value.Kind == CellKind.Number)
            {
                Numbers.Add(value.Number);
                Min = Math.Min(Min, value.Number);
                Max = Math.Max(Max, value.Number);
            }

            if (!counts)
            {
                return;
            }

            switch (value.Kind)
            {
                case CellKind.Number:
                    Count(_numbers, ExcelNumbers.Rounded(value.Number));
                    break;
                case CellKind.Text:
                    var text = value.Text!;
                    Count(_texts, ExcelText.Fold(text));
                    if (ExcelNumbers.TryRead(text, culture, date1904, out var number))
                    {
                        Count(_numbers, ExcelNumbers.Rounded(number));
                    }

                    break;
                default:
                    Count(_others, value);
                    break;
            }
        }

        public double[] SortedNumbers(ref long work)
        {
            if (_sorted is null)
            {
                work += Numbers.Count;
                _sorted = [.. Numbers];
                Array.Sort(_sorted);
            }

            return _sorted;
        }

        /// <summary>The average of the numbers and their standard deviation.</summary>
        public (double Average, double Deviation) Spread(ref long work)
        {
            if (_spread is null)
            {
                work += Numbers.Count;
                var average = Numbers.Sum() / Numbers.Count;
                _spread = (average, Math.Sqrt(Numbers.Sum(n => (n - average) * (n - average)) / Numbers.Count));
            }

            return _spread.Value;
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
                patterns.Add(text, text.Length > Operand.MaxText ? 0 : Matches(TextPattern.Parse(text, keepsTilde: true), sorted, most, ref work, token));
                if (work > most)
                {
                    return null;
                }

                token.ThrowIfCancellationRequested();
            }

            return new DuplicateTest(Repeated(_numbers), Repeated(_texts), Repeated(_others), patterns, HasBlank, false, culture, date1904);
        }

        /// <summary>How many cells have a text that the pattern stands for; no more than 2 are counted.</summary>
        private int Matches(TextPattern pattern, string[] sorted, long most, ref long work, CancellationToken token)
        {
            work++;
            if (pattern.Literal is { } literal)
            {
                return _texts.GetValueOrDefault(literal);
            }

            var prefix = pattern.Prefix;
            var at = Array.BinarySearch(sorted, prefix, StringComparer.OrdinalIgnoreCase);
            var count = 0;
            for (at = at < 0 ? ~at : at; at < sorted.Length && count < 2 && work <= most && sorted[at].StartsWith(prefix, StringComparison.OrdinalIgnoreCase); at++)
            {
                if (at % CheckEvery == 0)
                {
                    token.ThrowIfCancellationRequested();
                }

                work += 1 + (pattern.CostOf(sorted[at].Length) / TextLength);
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
                return Numbers.Contains(ExcelNumbers.Rounded(value.Number)) != Unique;
            case CellKind.Text:
                if (ExcelNumbers.TryRead(value.Text!, Culture, Date1904, out var number))
                {
                    return Numbers.Contains(ExcelNumbers.Rounded(number)) != Unique;
                }

                var text = ExcelText.Fold(value.Text!);
                return IsPattern(text) ? Patterns.GetValueOrDefault(text) is var count && (Unique ? count == 1 : count > 1)
                    : (Texts.Contains(text) || (text.Length == 0 && HasBlank)) != Unique;
            default:
                return Others.Contains(value) != Unique;
        }
    }
}
