using System.Collections;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// Takes the merges of a file that a grid can show: those inside the sheet that overlap none that stands before them in the file. Excel writes no others and
/// refuses a file that has them; shown all, each could be one more box over the whole view.
/// </summary>
internal static class MergeFilter
{
    /// <summary>The merges to show in their order. Of a valid file that is <paramref name="merges"/> itself.</summary>
    public static CellRange[] Disjoint(CellRange[] merges)
    {
        if (!Array.TrueForAll(merges, IsInSheet))
        {
            merges = Array.FindAll(merges, IsInSheet);
        }

        // Only merges that meet another one have to be compared in the order of the file, which takes memory.
        if (MeetAnother(merges) is not { } meets)
        {
            return merges;
        }

        var taken = new TakenCells();
        return [.. merges.Where((merge, i) => !meets[i] || taken.TryTake(merge))];
    }

    private static bool IsInSheet(CellRange merge) =>
        merge.First.Row >= 0 && merge.First.Col >= 0 && merge.First.Row <= merge.Last.Row && merge.First.Col <= merge.Last.Col
        && merge.Last.Row < CellRef.MaxRows && merge.Last.Col < CellRef.MaxColumns;

    /// <summary>Which merges overlap another one, null when none does.</summary>
    private static BitArray? MeetAnother(CellRange[] merges)
    {
        var order = new long[merges.Length];
        for (var i = 0; i < order.Length; i++)
        {
            order[i] = ((long)merges[i].First.Row << 32) | (uint)i;
        }

        Array.Sort(order);
        BitArray? meets = null;

        // Down the rows a merge meets those that begin above it or beside it.
        var rows = new LastRows();
        foreach (var entry in order)
        {
            var merge = merges[(int)entry];
            if (rows.Cover(merge.First.Row, merge.Last.Row, merge.First.Col, merge.Last.Col))
            {
                (meets ??= new BitArray(merges.Length))[(int)entry] = true;
            }
        }

        if (meets is null)
        {
            return null;
        }

        // Then up the rows, counted from the bottom, for the other one of each pair.
        rows = new LastRows();
        for (var i = order.Length - 1; i >= 0; i--)
        {
            var merge = merges[(int)order[i]];
            if (rows.Cover(CellRef.MaxRows - 1 - merge.Last.Row, CellRef.MaxRows - 1 - merge.First.Row, merge.First.Col, merge.Last.Col))
            {
                meets[(int)order[i]] = true;
            }
        }

        return meets;
    }

    /// <summary>The last covered row of each column, as a tree over the columns.</summary>
    private sealed class LastRows
    {
        // One past the last row, 0 for none: in all columns of a node, and in any of them.
        private readonly int[] _inAll = new int[2 * CellRef.MaxColumns];
        private readonly int[] _inAny = new int[2 * CellRef.MaxColumns];

        /// <summary>Covers the rows of some columns; true when the first of these rows was already covered in one of the columns.</summary>
        public bool Cover(int firstRow, int lastRow, int firstCol, int lastCol)
        {
            var isCovered = IsCovered(1, 0, CellRef.MaxColumns, firstRow, firstCol, lastCol);
            Cover(1, 0, CellRef.MaxColumns, lastRow + 1, firstCol, lastCol);
            return isCovered;
        }

        private bool IsCovered(int node, int from, int size, int row, int firstCol, int lastCol)
        {
            if (lastCol < from || firstCol >= from + size || _inAny[node] <= row)
            {
                return false;
            }

            var half = size / 2;
            return _inAll[node] > row || (firstCol <= from && lastCol >= from + size - 1)
                || IsCovered(2 * node, from, half, row, firstCol, lastCol)
                || IsCovered((2 * node) + 1, from + half, half, row, firstCol, lastCol);
        }

        private void Cover(int node, int from, int size, int end, int firstCol, int lastCol)
        {
            if (lastCol < from || firstCol >= from + size)
            {
                return;
            }

            _inAny[node] = Math.Max(_inAny[node], end);
            if (firstCol <= from && lastCol >= from + size - 1)
            {
                _inAll[node] = Math.Max(_inAll[node], end);
                return;
            }

            var half = size / 2;
            Cover(2 * node, from, half, end, firstCol, lastCol);
            Cover((2 * node) + 1, from + half, half, end, firstCol, lastCol);
        }
    }

    /// <summary>
    /// The cells of the merges taken so far, which come in any order: a tree over the rows, whose nodes know the columns that are taken in all of their rows
    /// and those that are taken in some.
    /// </summary>
    private sealed class TakenCells
    {
        private readonly Dictionary<int, Node> _nodes = [];

        public bool TryTake(CellRange merge)
        {
            if (IsTaken(1, 0, CellRef.MaxRows, merge))
            {
                return false;
            }

            Take(1, 0, CellRef.MaxRows, merge);
            return true;
        }

        private bool IsTaken(int node, int from, int size, CellRange merge)
        {
            if (merge.Last.Row < from || merge.First.Row >= from + size || !_nodes.TryGetValue(node, out var taken))
            {
                return false;
            }

            if (taken.InAllRows.Meets(merge.First.Col, merge.Last.Col))
            {
                return true;
            }

            if (!taken.InSomeRows.Meets(merge.First.Col, merge.Last.Col))
            {
                return false;
            }

            var half = size / 2;
            return (merge.First.Row <= from && merge.Last.Row >= from + size - 1)
                || IsTaken(2 * node, from, half, merge)
                || IsTaken((2 * node) + 1, from + half, half, merge);
        }

        private void Take(int node, int from, int size, CellRange merge)
        {
            if (merge.Last.Row < from || merge.First.Row >= from + size)
            {
                return;
            }

            if (!_nodes.TryGetValue(node, out var taken))
            {
                _nodes.Add(node, taken = new Node());
            }

            if (merge.First.Row <= from && merge.Last.Row >= from + size - 1)
            {
                taken.InAllRows.Add(merge.First.Col, merge.Last.Col);
                return;
            }

            taken.InSomeRows.Add(merge.First.Col, merge.Last.Col);
            var half = size / 2;
            Take(2 * node, from, half, merge);
            Take((2 * node) + 1, from + half, half, merge);
        }

        private sealed class Node
        {
            // Fields, because the sets are structs that change.
            public ColumnSet InAllRows;
            public ColumnSet InSomeRows;
        }
    }

    /// <summary>Columns as stretches in ascending order that do not touch, so there are never more than half as many as columns.</summary>
    private struct ColumnSet
    {
        private Stretch[]? _stretches;
        private int _count;

        public readonly bool Meets(int first, int last)
        {
            var at = FirstEndingAt(first);
            return at < _count && _stretches![at].First <= last;
        }

        public void Add(int first, int last)
        {
            // What touches the new stretch becomes a part of it.
            var from = FirstEndingAt(first - 1);
            var to = from;
            for (; to < _count && _stretches![to].First <= last + 1; to++)
            {
                (first, last) = (Math.Min(first, _stretches[to].First), Math.Max(last, _stretches[to].Last));
            }

            var count = _count + 1 - (to - from);
            if (count > (_stretches?.Length ?? 0))
            {
                Array.Resize(ref _stretches, _count == 0 ? 1 : 2 * _count);
            }

            Array.Copy(_stretches!, to, _stretches!, from + 1, _count - to);
            _stretches![from] = new Stretch((ushort)first, (ushort)last);
            _count = count;
        }

        /// <summary>The first stretch that ends at a column or behind it.</summary>
        private readonly int FirstEndingAt(int column)
        {
            var (low, high) = (0, _count);
            while (low < high)
            {
                var middle = (low + high) / 2;
                (low, high) = _stretches![middle].Last < column ? (middle + 1, high) : (low, middle);
            }

            return low;
        }

        private readonly record struct Stretch(ushort First, ushort Last);
    }
}
