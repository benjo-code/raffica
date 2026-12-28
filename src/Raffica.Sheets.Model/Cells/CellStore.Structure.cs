namespace Raffica.Sheets.Model;

// How cells go to other places when some are inserted or deleted.
public sealed partial class CellStore
{
    /// <summary>
    /// Moves the cells with their values, styles and formula ids as one change. The inserted ones are not there, and those that leave the sheet are gone. A block that keeps
    /// its place among the rows is used again and not copied. <see cref="RowCount"/> and <see cref="ColumnCount"/> do not go down.
    /// </summary>
    internal void Shift(ShiftPlaces places)
    {
        if (places.First >= (places.AlongRows ? RowCount : ColumnCount))
        {
            return;
        }

        var (area, count) = (places.Area, places.Count);
        var last = places.AlongRows ? Math.Min(area.Last.Col, ColumnCount - 1)
            : Math.Min(places.IsInsert ? ColumnCount - 1 + count : ColumnCount - 1, CellRef.MaxColumns - 1);
        var columns = (CellColumn?[])_columns.Clone();
        if (last >= columns.Length)
        {
            Array.Resize(ref columns, Math.Max(last + 1, columns.Length * 2));
        }

        for (var col = area.First.Col; col <= last; col++)
        {
            columns[col] = places.AlongRows ? ShiftedDown(CellGrid.ColumnAt(_columns, col), places) : ShiftedAcross(col, places);
        }

        _columns = columns;
        ColumnCount = Math.Max(ColumnCount, last + 1);
        RowCount = places is { AlongRows: true, IsInsert: true } && RowCount > places.First ? Math.Min(RowCount + count, CellRef.MaxRows) : RowCount;
        BlockCount = _columns.Sum(column => column?.Blocks.Count(block => block is not null) ?? 0);
        Revision++;
        FormulaRevision++;
    }

    private CellColumn? ShiftedDown(CellColumn? old, ShiftPlaces places)
    {
        if (old is null)
        {
            return null;
        }

        var rows = Math.Min((old.Blocks.Length << CellBlock.Shift) + (places.IsInsert ? places.Count : 0), CellRef.MaxRows);
        var blocks = new CellBlock?[(rows + CellBlock.Mask) >> CellBlock.Shift];
        Copy(old, 0, places.First, blocks, 0);
        var from = places.IsInsert ? places.First : places.First + places.Count;
        Copy(old, from, CellRef.MaxRows - from, blocks, places.IsInsert ? from + places.Count : places.First);
        return Of(blocks);
    }

    private CellColumn? ShiftedAcross(int col, ShiftPlaces places)
    {
        // The column that the cells of the area come from.
        var source = places.IsInsert ? col - places.Count : col + places.Count;
        var moved = source >= places.First && source < CellRef.MaxColumns ? CellGrid.ColumnAt(_columns, source) : null;
        if (places.IsWhole)
        {
            return moved;
        }

        var old = CellGrid.ColumnAt(_columns, col);
        var (first, end) = (places.Area.First.Row, places.Area.Last.Row + 1);
        var blocks = new CellBlock?[Math.Max(old?.Blocks.Length ?? 0, moved?.Blocks.Length ?? 0)];
        Copy(old, 0, first, blocks, 0);
        Copy(moved, first, end - first, blocks, first);
        Copy(old, end, CellRef.MaxRows - end, blocks, end);
        return Of(blocks);
    }

    private CellColumn? Of(CellBlock?[] blocks) => Array.TrueForAll(blocks, block => block is null) ? null : new CellColumn(_generation, blocks);

    /// <summary>Copies rows of a column into the blocks of a new one. A whole block that keeps its place among the rows is the same one there.</summary>
    private void Copy(CellColumn? source, int from, int count, CellBlock?[] target, int to)
    {
        var end = Math.Min((long)from + count, (long)(source?.Blocks.Length ?? 0) << CellBlock.Shift);
        end = Math.Min(end, from + ((long)target.Length << CellBlock.Shift) - to);
        while (from < end)
        {
            var (index, start) = (from & CellBlock.Mask, to & CellBlock.Mask);
            var length = (int)Math.Min(end - from, CellBlock.Rows - Math.Max(index, start));
            if (source!.Blocks[from >> CellBlock.Shift] is { } block)
            {
                ref var into = ref target[to >> CellBlock.Shift];
                if (length == CellBlock.Rows)
                {
                    into = block;
                }
                else
                {
                    into ??= new CellBlock(_generation);
                    Copy(block, index, into, start, length);
                }
            }

            (from, to) = (from + length, to + length);
        }
    }

    private static void Copy(CellBlock source, int from, CellBlock target, int to, int count)
    {
        Array.Copy(source.Kinds, from, target.Kinds, to, count);
        target.Numbers = Copied(source.Numbers, from, target.Numbers, to, count);
        target.Codes = Copied(source.Codes, from, target.Codes, to, count);

        // These two are needed only where one of them says something. A number may be 0, so its array is needed all the same.
        target.Styles = IsEmpty(source.Styles, from, count) ? target.Styles : Copied(source.Styles, from, target.Styles, to, count);
        target.Formulas = IsEmpty(source.Formulas, from, count) ? target.Formulas : Copied(source.Formulas, from, target.Formulas, to, count);
    }

    // The rows of a new block that are not copied are empty still, so there is nothing to clear.
    private static bool IsEmpty(int[]? source, int from, int count) => source is null || !source.AsSpan(from, count).ContainsAnyExcept(0);

    private static T[]? Copied<T>(T[]? source, int from, T[]? target, int to, int count)
    {
        if (source is null)
        {
            return target;
        }

        target ??= new T[CellBlock.Rows];
        Array.Copy(source, from, target, to, count);
        return target;
    }
}
