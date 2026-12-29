using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>Ranges cut into pieces and put together again.</summary>
internal static class Rectangles
{
    /// <summary>The first cell of all ranges together, which need not be in one of them. The formulas of a rule are those of this cell.</summary>
    public static CellRef Corner(IReadOnlyList<CellRange> ranges) => new(ranges.Min(range => range.First.Row), ranges.Min(range => range.First.Col));

    /// <summary>The cells that two ranges have in common, null without any.</summary>
    public static CellRange? Common(CellRange a, CellRange b) => !a.Overlaps(b) ? null : new CellRange(
        new CellRef(Math.Max(a.First.Row, b.First.Row), Math.Max(a.First.Col, b.First.Col)), new CellRef(Math.Min(a.Last.Row, b.Last.Row), Math.Min(a.Last.Col, b.Last.Col)));

    /// <summary>Whether no cell is in two of the ranges.</summary>
    public static bool AreApart(IReadOnlyCollection<CellRange> ranges)
    {
        // From top to bottom, with the last row of each column that one of them has had.
        var ends = new int[CellRef.MaxColumns];
        Array.Fill(ends, -1);
        foreach (var range in ranges.OrderBy(range => range.First.Row))
        {
            var columns = ends.AsSpan(range.First.Col, range.Columns);
            if (columns.ContainsAnyInRange(range.First.Row, int.MaxValue))
            {
                return false;
            }

            columns.Fill(range.Last.Row);
        }

        return true;
    }

    /// <summary>Whether a cell of one of the ranges is in one of the others too. Those of one list may overlap each other.</summary>
    public static bool AnyOverlap(IReadOnlyCollection<CellRange> ranges, IReadOnlyCollection<CellRange> others)
    {
        // As above, with the last row of each column for each of the two lists.
        var ends = new[] { new int[CellRef.MaxColumns], new int[CellRef.MaxColumns] };
        Array.ForEach(ends, rows => Array.Fill(rows, -1));
        foreach (var (range, list) in ranges.Select(range => (range, 0)).Concat(others.Select(range => (range, 1))).OrderBy(each => each.range.First.Row))
        {
            if (ends[1 - list].AsSpan(range.First.Col, range.Columns).ContainsAnyInRange(range.First.Row, int.MaxValue))
            {
                return true;
            }

            foreach (ref var end in ends[list].AsSpan(range.First.Col, range.Columns))
            {
                end = Math.Max(end, range.Last.Row);
            }
        }

        return false;
    }

    /// <summary>What is left of a range without another: above, on the left, on the right and below.</summary>
    public static List<CellRange> Without(CellRange range, CellRange cut)
    {
        if (!range.Overlaps(cut))
        {
            return [range];
        }

        var (top, bottom) = (Math.Max(range.First.Row, cut.First.Row), Math.Min(range.Last.Row, cut.Last.Row));
        var parts = new List<CellRange>();
        if (range.First.Row < top)
        {
            parts.Add(range with { Last = range.Last with { Row = top - 1 } });
        }

        if (range.First.Col < cut.First.Col)
        {
            parts.Add(new CellRange(new CellRef(top, range.First.Col), new CellRef(bottom, cut.First.Col - 1)));
        }

        if (range.Last.Col > cut.Last.Col)
        {
            parts.Add(new CellRange(new CellRef(top, cut.Last.Col + 1), new CellRef(bottom, range.Last.Col)));
        }

        if (range.Last.Row > bottom)
        {
            parts.Add(range with { First = range.First with { Row = bottom + 1 } });
        }

        return parts;
    }

    /// <summary>The same for a range that is cut into pieces between rows, from top to bottom.</summary>
    public static IEnumerable<CellRange> Without(CellRange range, List<CellRange> cuts)
    {
        // Only what is below a piece can meet the next one.
        var (low, high) = (0, cuts.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = cuts[middle].Last.Row < range.First.Row ? (middle + 1, high) : (low, middle);
        }

        for (; low < cuts.Count && cuts[low].First.Row <= range.Last.Row; low++)
        {
            var cut = cuts[low];
            if (!range.Overlaps(cut))
            {
                break;
            }

            var parts = Without(range, cut);
            var hasBelow = range.Last.Row > cut.Last.Row;
            foreach (var part in hasBelow ? parts[..^1] : parts)
            {
                yield return part;
            }

            if (!hasBelow)
            {
                yield break;
            }

            range = parts[^1];
        }

        yield return range;
    }

    /// <summary>The ranges, those that make a rectangle together as one.</summary>
    public static List<CellRange> Joined(IEnumerable<CellRange> ranges) => Joined(ranges.Select(range => (0, range)));

    /// <summary>The ranges, those of the same origin that make a rectangle together as one.</summary>
    public static List<CellRange> Joined(IEnumerable<(int Origin, CellRange Range)> pieces)
    {
        var joined = pieces.ToList();
        for (var before = joined.Count + 1; joined.Count < before && joined.Count > 1;)
        {
            before = joined.Count;
            joined = JoinedAlong(joined, rows: true);
            joined = JoinedAlong(joined, rows: false);
        }

        return [.. joined.Select(piece => piece.Range)];
    }

    private static List<(int Origin, CellRange Range)> JoinedAlong(List<(int Origin, CellRange Range)> pieces, bool rows)
    {
        // In the order of the ranges they come from; those of one that are beside each other follow each other.
        var ordered = rows
            ? pieces.OrderBy(p => p.Origin).ThenBy(p => p.Range.First.Col).ThenBy(p => p.Range.Last.Col).ThenBy(p => p.Range.First.Row)
            : pieces.OrderBy(p => p.Origin).ThenBy(p => p.Range.First.Row).ThenBy(p => p.Range.Last.Row).ThenBy(p => p.Range.First.Col);
        var joined = new List<(int Origin, CellRange Range)>();
        foreach (var piece in ordered)
        {
            if (joined.Count > 0 && joined[^1] is var last && last.Origin == piece.Origin && IsBehind(last.Range, piece.Range, rows))
            {
                joined[^1] = last with { Range = last.Range with { Last = piece.Range.Last } };
            }
            else
            {
                joined.Add(piece);
            }
        }

        return joined;
    }

    private static bool IsBehind(CellRange a, CellRange b, bool rows) => rows
        ? a.First.Col == b.First.Col && a.Last.Col == b.Last.Col && b.First.Row == a.Last.Row + 1
        : a.First.Row == b.First.Row && a.Last.Row == b.Last.Row && b.First.Col == a.Last.Col + 1;
}
