using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The rows (<paramref name="isRows"/>) or columns of a sheet as steps for a key: those that are shown, and what the cells along a line hold. A step is 1 or -1.
/// The places are those of the grid, which ends a little behind the used cells and not at the limit of the format.
/// </summary>
internal readonly struct GridLines(GridSheet sheet, bool isRows)
{
    private readonly AxisIndex _axis = isRows ? sheet.Lines.Rows : sheet.Lines.Columns;

    public int Count => _axis.Count;

    /// <summary>The next shown line behind a place, -1 for none. The place may be outside the grid.</summary>
    public int Next(int from, int step)
    {
        if (step > 0)
        {
            var start = Math.Max(from, -1) + 1;
            var index = start < Count ? _axis.IndexAt(_axis.Offset(start)) : -1;
            return index >= start ? index : -1;
        }
        else
        {
            var end = Math.Min(from, Count);
            var index = end > 0 && _axis.Offset(end) is > 0 and var offset ? _axis.IndexAt(Math.BitDecrement(offset)) : -1;
            return index < end ? index : -1;
        }
    }

    /// <summary>The first shown line of the grid for a step of -1, the last one for 1; -1 when nothing is shown.</summary>
    public int End(int step) => step > 0 ? Next(Count, -1) : Next(-1, 1);

    /// <summary>The first shown line from <paramref name="first"/> on, or the last one before it when none follows.</summary>
    public int Near(int first) => Next(first - 1, 1) is >= 0 and var index ? index : End(1);

    /// <summary>
    /// Where Excel's Ctrl and an arrow lead from a line: to the last filled cell of a block, over a gap to the next filled one, without one to the end of the
    /// grid. Cells in hidden lines do not count. -1 when no shown line follows.
    /// </summary>
    /// <param name="from">The place to leave.</param>
    /// <param name="cross">The column to look at for rows, the row for columns.</param>
    /// <param name="isFilled">Whether the cell that is left is filled.</param>
    /// <param name="step">The direction.</param>
    public int Jump(int from, int cross, bool isFilled, int step)
    {
        var at = Next(from, step);
        if (at < 0)
        {
            return -1;
        }

        var isBlock = isFilled && IsFilled(at, cross);
        while (at >= 0)
        {
            // In a block the first empty cell, in a gap the first filled one.
            var found = Find(at, cross, !isBlock, step);
            if (found < 0)
            {
                break;
            }

            if (_axis.Size(found) > 0)
            {
                return isBlock ? Next(found, -step) : found;
            }

            at = Next(found, step);
        }

        return End(step);
    }

    private bool IsFilled(int line, int cross) => isRows ? sheet.Cells.IsFilled(line, cross) : sheet.Cells.IsFilled(cross, line);

    private int Find(int from, int cross, bool filled, int step)
    {
        var to = step > 0 ? Count - 1 : 0;
        if (isRows)
        {
            return sheet.Cells.FindRow(cross, from, to, filled);
        }

        for (var line = from; line >= 0 && line < Count; line += step)
        {
            if (IsFilled(line, cross) == filled)
            {
                return line;
            }
        }

        return -1;
    }
}
