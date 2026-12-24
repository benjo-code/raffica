using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>Makes ranges larger: until they cut no merge, or until they hold the filled cells around them.</summary>
internal static class SelectionGrowth
{
    // Merges looked at for one range. A real sheet needs two or three passes; a chain of merges made to need one for each of them is left cut.
    private const int MaxMergeLooks = 5_000_000;

    // Cells looked at for one region: about three passes over a table of a million rows and sixteen columns. Scattered cells reach it, and so can a dense
    // table near the limits of a sheet; Ctrl+A then takes the whole sheet at once.
    private const long MaxRegionLooks = 50_000_000;

    /// <summary>The smallest range around another one that takes in whole merges only.</summary>
    public static CellRange OverMerges(GridSheet sheet, CellRange range)
    {
        var merges = sheet.Merges;
        var hasGrown = true;
        for (var looks = 0L; hasGrown && looks < MaxMergeLooks; looks += merges.Count)
        {
            hasGrown = false;
            for (var i = 0; i < merges.Count; i++)
            {
                var merge = merges[i];
                if (merge.First.Row <= range.Last.Row && merge.Last.Row >= range.First.Row
                    && merge.First.Col <= range.Last.Col && merge.Last.Col >= range.First.Col
                    && !(range.Contains(merge.First) && range.Contains(merge.Last))
                    && MergeIndex.IsInSheet(merge))
                {
                    range = Around(range, merge);
                    hasGrown = true;
                }
            }
        }

        return range;
    }

    public static CellRange Around(CellRange a, CellRange b) => new(
        new CellRef(Math.Min(a.First.Row, b.First.Row), Math.Min(a.First.Col, b.First.Col)),
        new CellRef(Math.Max(a.Last.Row, b.Last.Row), Math.Max(a.Last.Col, b.Last.Col)));

    /// <summary>
    /// Excel's current region: the range grown until only empty cells touch it, corners included. Null when this takes too long.
    /// </summary>
    public static CellRange? ToRegion(GridSheet sheet, CellRange range)
    {
        var cells = sheet.Cells;
        var (top, left, bottom, right) = (range.First.Row, range.First.Col, range.Last.Row, range.Last.Col);
        var looks = 0L;
        for (var hasGrown = true; hasGrown;)
        {
            hasGrown = false;
            for (; IsColumnFilled(right + 1); right++)
            {
                hasGrown = true;
            }

            for (; IsColumnFilled(left - 1); left--)
            {
                hasGrown = true;
            }

            if (IsRowFilled(bottom + 1))
            {
                bottom = RunEnd(bottom + 1, CellRef.MaxRows - 1);
                hasGrown = true;
            }

            if (IsRowFilled(top - 1))
            {
                top = RunEnd(top - 1, 0);
                hasGrown = true;
            }

            if (looks > MaxRegionLooks)
            {
                return null;
            }
        }

        return new CellRange(new CellRef(top, left), new CellRef(bottom, right));

        bool IsColumnFilled(int col)
        {
            if (col < 0 || col >= cells.ColumnCount || looks > MaxRegionLooks)
            {
                return false;
            }

            var (from, to) = (Math.Max(0, top - 1), Math.Min(CellRef.MaxRows - 1, bottom + 1));
            var found = cells.FindRow(col, from, to, filled: true);
            looks += (found < 0 ? to : found) - from + 1;
            return found >= 0;
        }

        bool IsRowFilled(int row)
        {
            if (row is < 0 or >= CellRef.MaxRows)
            {
                return false;
            }

            var last = Math.Min(right + 1, cells.ColumnCount - 1);
            for (var col = Math.Max(0, left - 1); col <= last; col++)
            {
                looks++;
                if (cells.IsFilled(row, col))
                {
                    return true;
                }
            }

            return false;
        }

        // The filled cells below or above each column belong to the region, so a table takes one step and not one for each row.
        int RunEnd(int from, int limit)
        {
            var (end, step) = (from, limit >= from ? 1 : -1);
            for (var col = left; col <= Math.Min(right, cells.ColumnCount - 1); col++)
            {
                var empty = cells.FindRow(col, from, limit, filled: false);
                var last = empty < 0 ? limit : empty - step;
                looks += Math.Abs(last - from) + 1;
                end = step > 0 ? Math.Max(end, last) : Math.Min(end, last);
            }

            return end;
        }
    }
}
