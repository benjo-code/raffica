using System.Numerics;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>The rules that hold for a cell, most important first. One instance for all cells of a rectangle that no range begins or ends in.</summary>
/// <param name="asked">The numbers that the rules of the engine among them have there (<see cref="FormulaRules"/>), in the same order.</param>
internal sealed class RuleList(int[] rules, bool readsText, int[] asked)
{
    public int[] Rules { get; } = rules;

    public bool ReadsText { get; } = readsText;

    public int[] Asked { get; } = asked;
}

/// <summary>
/// Finds the rules of a cell. The sheet is cut into bands of rows and each band into stretches of columns in which the same ranges hold; both are made
/// when a cell in them is first asked for, so a frame pays for what it shows. One thread.
/// </summary>
internal sealed class RuleIndex
{
    /// <summary>Entries that are kept for the bands and lists before all of them are dropped.</summary>
    private const int MaxKept = 4_000_000;

    /// <summary>So many ranges of one row are looked at; the least important of the others are left out.</summary>
    private const int MaxRangesOfRow = 4096;

    private readonly IReadOnlyList<(CellRange Range, int Format)> _ranges;
    private readonly Func<List<int>, int, RuleList> _listOf;
    private readonly Func<int, int> _leaveOut;
    private readonly NumberSet _sorted;
    private readonly SpanIndex _rows;
    private readonly int[] _rowStarts;
    private readonly Dictionary<int, Band> _bands = [];
    private readonly List<int> _found = [];
    private int _kept;

    // Where the last cell was.
    private int _firstRow = -1;
    private int _endRow = -1;
    private Band? _band;
    private int _firstColumn = -1;
    private int _endColumn = -1;
    private RuleList? _list;

    /// <param name="ranges">The ranges, each with the number of its group of rules, those of the most important group first.</param>
    /// <param name="listOf">Makes the list of the rules of some groups that stand before a number; a group can be named more than once.</param>
    /// <param name="leaveOut">Told of a group with a range that is one too many for its row; gives the number of the rule from which on nothing can be said there.</param>
    public RuleIndex(IReadOnlyList<(CellRange Range, int Format)> ranges, Func<List<int>, int, RuleList> listOf, Func<int, int> leaveOut)
    {
        _leaveOut = leaveOut;
        _sorted = new NumberSet(ranges.Count);
        _ranges = ranges;
        _listOf = listOf;
        _rows = new SpanIndex([.. ranges.Select((r, i) => (r.Range.First.Row, r.Range.Last.Row, i))]);
        _rowStarts = Starts(ranges.Select(r => (r.Range.First.Row, r.Range.Last.Row)));
    }

    public RuleList Of(CellRef cell)
    {
        if (cell.Row < _firstRow || cell.Row >= _endRow || _band is null)
        {
            var number = Slot(_rowStarts, cell.Row, out _firstRow, out _endRow);
            _band = BandOf(number, cell.Row);
            _list = null;
        }

        if (_list is null || cell.Col < _firstColumn || cell.Col >= _endColumn)
        {
            var number = Slot(_band.ColumnStarts, cell.Col, out _firstColumn, out _endColumn);
            _list = ListOf(_band, number, cell.Col);
        }

        return _list;
    }

    private Band BandOf(int number, int row)
    {
        if (_bands.TryGetValue(number, out var band))
        {
            return band;
        }

        _found.Clear();
        _rows.Find(row, _found);
        var end = int.MaxValue;
        if (_found.Count > MaxRangesOfRow)
        {
            _sorted.Take(_found);

            // The ranges of a group stand together.
            var last = -1;
            for (var i = MaxRangesOfRow; i < _found.Count; i++)
            {
                var group = _ranges[_found[i]].Format;
                if (group != last)
                {
                    end = Math.Min(end, _leaveOut(group));
                    last = group;
                }
            }

            _found.RemoveRange(MaxRangesOfRow, _found.Count - MaxRangesOfRow);
        }

        band = new Band(
            new SpanIndex([.. _found.Select(i => (_ranges[i].Range.First.Col, _ranges[i].Range.Last.Col, _ranges[i].Format))]),
            Starts(_found.Select(i => (_ranges[i].Range.First.Col, _ranges[i].Range.Last.Col))),
            end);
        Keep(_found.Count + 16);
        _bands.Add(number, band);
        return band;
    }

    private RuleList ListOf(Band band, int number, int col)
    {
        if (band.Lists.TryGetValue(number, out var list))
        {
            return list;
        }

        _found.Clear();
        band.Columns.Find(col, _found);
        list = _listOf(_found, band.End);
        Keep(list.Rules.Length + 8);
        band.Lists.Add(number, list);
        return list;
    }

    private void Keep(int size)
    {
        _kept += size;
        if (_kept > MaxKept)
        {
            _kept = size;
            foreach (var band in _bands.Values)
            {
                band.Lists.Clear();
            }

            _bands.Clear();
        }
    }

    /// <summary>Every place where one of the spans begins or one has ended, in order.</summary>
    private static int[] Starts(IEnumerable<(int First, int Last)> spans)
    {
        var starts = new HashSet<int>();
        foreach (var (first, last) in spans)
        {
            starts.Add(first);
            starts.Add(last + 1);
        }

        int[] sorted = [.. starts];
        Array.Sort(sorted);
        return sorted;
    }

    /// <summary>The number of the stretch between two starts that a place is in, and the stretch.</summary>
    private static int Slot(int[] starts, int at, out int first, out int end)
    {
        var next = Array.BinarySearch(starts, at);
        next = next < 0 ? ~next : next + 1;
        first = next == 0 ? 0 : starts[next - 1];
        end = next == starts.Length ? int.MaxValue : starts[next];
        return next;
    }

    private sealed class Band(SpanIndex columns, int[] columnStarts, int end)
    {
        public SpanIndex Columns { get; } = columns;

        public int[] ColumnStarts { get; } = columnStarts;

        /// <summary>The number of the first rule that is not applied in the band.</summary>
        public int End { get; } = end;

        public Dictionary<int, RuleList> Lists { get; } = [];
    }
}

/// <summary>Finds the spans that hold a place without looking at the others: sorted by their start, as a tree that knows the last end below each node.</summary>
internal sealed class SpanIndex
{
    private readonly (int First, int Last, int Item)[] _spans;
    private readonly int[] _most;

    public SpanIndex((int First, int Last, int Item)[] spans)
    {
        _spans = spans;
        Array.Sort(_spans);
        _most = new int[spans.Length];
        Most(0, spans.Length - 1);
    }

    public void Find(int at, List<int> items) => Find(0, _spans.Length - 1, at, items);

    private int Most(int low, int high)
    {
        if (low > high)
        {
            return -1;
        }

        var middle = low + ((high - low) / 2);
        return _most[middle] = Math.Max(_spans[middle].Last, Math.Max(Most(low, middle - 1), Most(middle + 1, high)));
    }

    private void Find(int low, int high, int at, List<int> items)
    {
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (_most[middle] < at)
            {
                return;
            }

            Find(low, middle - 1, at, items);
            var (first, last, item) = _spans[middle];
            if (first > at)
            {
                return;
            }

            if (last >= at)
            {
                items.Add(item);
            }

            low = middle + 1;
        }
    }
}

/// <summary>Puts numbers below a limit in order, each once, in a time that grows with their count and not with its logarithm.</summary>
internal sealed class NumberSet(int limit)
{
    private readonly ulong[] _bits = new ulong[(limit + 63) / 64];

    /// <summary>Sorts the numbers and drops repeated ones.</summary>
    public void Take(List<int> numbers)
    {
        foreach (var number in numbers)
        {
            _bits[number >> 6] |= 1UL << (number & 63);
        }

        numbers.Clear();
        for (var i = 0; i < _bits.Length; i++)
        {
            for (var word = _bits[i]; word != 0; word &= word - 1)
            {
                numbers.Add((i << 6) + BitOperations.TrailingZeroCount(word));
            }

            _bits[i] = 0;
        }
    }
}
