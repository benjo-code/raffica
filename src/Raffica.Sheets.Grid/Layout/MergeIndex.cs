using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// Finds the merge that covers a cell: a tree over the row bands, in which a merge of any height stands at few nodes, and in each node the columns cut into
/// stretches that do not overlap. A lookup costs the same for a merge of the whole sheet and for a hundred thousand small ones.
/// </summary>
internal sealed class MergeIndex
{
    // The number of leaves of the tree: one for each row of a sheet.
    private const int Leaves = CellRef.MaxRows;

    private readonly Dictionary<int, Stretch[]> _nodes = [];

    public MergeIndex(IReadOnlyList<CellRange> merges)
    {
        var lists = new Dictionary<int, List<CellRange>>();

        // By first column, which every list then keeps.
        foreach (var merge in merges.Where(IsInSheet).OrderBy(m => m.First.Col))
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

        foreach (var (node, list) in lists)
        {
            _nodes.Add(node, Cut(list));
        }
    }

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
                var middle = (low + high) / 2;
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

    private static bool IsInSheet(CellRange merge) =>
        merge.First.Row >= 0 && merge.First.Col >= 0 && merge.First.Row <= merge.Last.Row && merge.First.Col <= merge.Last.Col
        && merge.Last.Row < CellRef.MaxRows && merge.Last.Col < CellRef.MaxColumns;

    private static void Add(Dictionary<int, List<CellRange>> lists, int node, CellRange merge)
    {
        if (!lists.TryGetValue(node, out var list))
        {
            lists.Add(node, list = []);
        }

        list.Add(merge);
    }

    // Merges of a hostile file overlap: a column then belongs to the one that starts first.
    private static Stretch[] Cut(List<CellRange> merges)
    {
        var stretches = new List<Stretch>(merges.Count);
        var covered = -1;
        foreach (var merge in merges)
        {
            if (merge.Last.Col > covered)
            {
                stretches.Add(new Stretch(Math.Max(merge.First.Col, covered + 1), merge.Last.Col, merge));
                covered = merge.Last.Col;
            }
        }

        return [.. stretches];
    }

    private readonly record struct Stretch(int First, int Last, CellRange Merge);
}
