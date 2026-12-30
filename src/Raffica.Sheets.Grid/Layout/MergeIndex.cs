using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// Finds the merge that covers a cell: a tree over the row bands, in which a merge of any height stands at few nodes, and in each node the columns cut into
/// stretches. A lookup costs the same for a merge of the whole sheet and for a hundred thousand small ones.
/// </summary>
internal sealed class MergeIndex
{
    // The number of leaves of the tree: one for each row of a sheet.
    private const int Leaves = CellRef.MaxRows;

    private readonly Dictionary<int, Stretch[]> _nodes = [];

    public MergeIndex(CellRange[] merges)
    {
        merges = MergeFilter.Disjoint(merges);
        Merges = Array.AsReadOnly(merges);
        foreach (var merge in merges)
        {
            End = (Math.Max(End.Rows, merge.Last.Row + 1), Math.Max(End.Columns, merge.Last.Col + 1));
        }

        var lists = new Dictionary<int, List<Stretch>>();

        // Merges in one node share its rows, so by first column their stretches are in order.
        foreach (var merge in merges.OrderBy(m => m.First.Col))
        {
            for (int low = Leaves + merge.First.Row, high = Leaves + merge.Last.Row + 1; low < high; low >>= 1, high >>= 1)
            {
                if ((low & 1) != 0)
                {
                    Add(lists, low++, merge);
                }

                if ((high & 1) != 0)
                {
                    Add(lists, --high, merge);
                }
            }
        }

        foreach (var (node, stretches) in lists)
        {
            _nodes.Add(node, [.. stretches]);
        }
    }

    /// <summary>One past the last row and column that belongs to a merge.</summary>
    public (int Rows, int Columns) End { get; }

    /// <summary>The merges of the file without those outside the sheet and those that overlap an earlier one: a cell belongs to one merge at most.</summary>
    public IReadOnlyList<CellRange> Merges { get; }

    public CellRange? Find(CellRef cell)
    {
        if (_nodes.Count == 0 || (uint)cell.Row >= Leaves)
        {
            return null;
        }

        for (var node = Leaves + cell.Row; node > 0; node >>= 1)
        {
            if (!_nodes.TryGetValue(node, out var stretches))
            {
                continue;
            }

            var (low, high) = (0, stretches.Length - 1);
            while (low <= high)
            {
                var middle = low + ((high - low) / 2);
                var stretch = stretches[middle];
                if (cell.Col < stretch.First)
                {
                    high = middle - 1;
                }
                else if (cell.Col > stretch.Last)
                {
                    low = middle + 1;
                }
                else
                {
                    return stretch.Merge;
                }
            }
        }

        return null;
    }

    private static void Add(Dictionary<int, List<Stretch>> lists, int node, CellRange merge)
    {
        if (!lists.TryGetValue(node, out var stretches))
        {
            lists.Add(node, stretches = new List<Stretch>(1));
        }

        stretches.Add(new Stretch(merge.First.Col, merge.Last.Col, merge));
    }

    private readonly record struct Stretch(int First, int Last, CellRange Merge);
}
