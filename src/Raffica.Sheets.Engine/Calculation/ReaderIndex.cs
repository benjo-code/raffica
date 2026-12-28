using System.Runtime.CompilerServices;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What a run reads through one of its references: the columns, the same for all its formulas, and where the index has it.</summary>
internal struct Reading
{
    public int Left;
    public int Right;

    /// <summary>The cells of all its formulas together, null when they read none.</summary>
    public ReadRange? Range;

    /// <summary>Its place in the list of that range.</summary>
    public int Place;
}

/// <summary>A range that is read, with all the readings of the very same one: a table that every formula of a sheet looks into is here once.</summary>
internal sealed class ReadRange(CellRange cells, byte rowShift, byte columnShift)
{
    private (FormulaRun? Run, int Index)[] _readings = new (FormulaRun?, int)[1];

    // Its places in the lists of its tiles: the upper left one, the one to the right, and the two below.
    private Places _places;

    public CellRange Cells { get; private set; } = cells;

    /// <summary>The cells that it was made with, by which the index knows it.</summary>
    public CellRange Key { get; } = cells;

    /// <summary>The sizes of its tiles as powers of two.</summary>
    public byte RowShift { get; } = rowShift;

    public byte ColumnShift { get; } = columnShift;

    public int Count { get; private set; }

    public ReadOnlySpan<(FormulaRun Run, int Index)> Readings => _readings.AsSpan(0, Count)!;

    /// <summary>Its place in the list of a tile that it reaches into.</summary>
    public int this[int tileRow, int tileColumn]
    {
        get => _places[Place(tileRow, tileColumn)];
        set => _places[Place(tileRow, tileColumn)] = value;
    }

    /// <summary>Gives it other rows where that changes none of its tiles; false when it does.</summary>
    public bool TryMove(CellRange cells)
    {
        if (ReaderIndex.RowShiftOf(cells) != RowShift || cells.First.Row >> RowShift != Cells.First.Row >> RowShift || cells.Last.Row >> RowShift != Cells.Last.Row >> RowShift)
        {
            return false;
        }

        Cells = cells;
        return true;
    }

    public void Add(FormulaRun run, int index)
    {
        if (Count == _readings.Length)
        {
            Array.Resize(ref _readings, 2 * Count);
        }

        ref var reading = ref run.Readings[index];
        (reading.Range, reading.Place) = (this, Count);
        _readings[Count++] = (run, index);
    }

    public void Remove(FormulaRun run, int index)
    {
        // The last one of the list takes the place of the one that goes.
        ref var reading = ref run.Readings[index];
        var (moved, movedIndex) = _readings[--Count];
        _readings[reading.Place] = (moved, movedIndex);
        moved!.Readings[movedIndex].Place = reading.Place;
        _readings[Count] = default;
        reading.Range = null;
    }

    private int Place(int tileRow, int tileColumn) => (2 * (tileRow - (Cells.First.Row >> RowShift))) + tileColumn - (Cells.First.Col >> ColumnShift);

    [InlineArray(4)]
    private struct Places
    {
        private int _first;
    }
}

/// <summary>
/// Finds the runs that read cells of one sheet. The sheet is laid out in tiles of many sizes, from 64 rows and one column up, each twice the one before. A range
/// is in the smallest size of which it needs no more than two tiles each way, four at most: a cell, a column of a million rows and a table of a hundred columns
/// cost the same. A change looks at the tiles it lies in, there at the ranges that have its columns, and only at the readings of those that have its cells: what
/// is read beside it costs nothing for each reader, or following a chain beside a table would take the square of its length.
/// </summary>
internal sealed class ReaderIndex
{
    private const int LeastRowShift = 6;
    private const int RowShifts = 15;
    private const int ColumnBits = 14;

    // By the cells they were made with. One that has moved since is not found by those it has now: a second one is made then, which is slower and not wrong.
    private readonly Dictionary<CellRange, ReadRange> _ranges = [];
    private readonly Layer?[] _layers = new Layer?[RowShifts * (ColumnBits + 1)];
    private readonly List<Layer> _used = [];

    /// <summary>How many ranges and readings were compared with a change so far.</summary>
    public long Examined { get; private set; }

    /// <summary>Puts a reading where its rows and columns are now. Without rows it is taken out.</summary>
    public void Update(FormulaRun run, int index, int top, int bottom)
    {
        ref var reading = ref run.Readings[index];
        var cells = new CellRange(new CellRef(top, reading.Left), new CellRef(bottom, reading.Right));
        if (reading.Range is { } old)
        {
            if (old.Cells == cells)
            {
                return;
            }

            // A run that is filled row by row, whose range grows with it: nothing else is touched, or loading a file would take three times as long.
            if (old.Count == 1 && top <= bottom && old.TryMove(cells))
            {
                return;
            }

            old.Remove(run, index);
            if (old.Count == 0)
            {
                Remove(old);
            }
        }

        if (top > bottom)
        {
            return;
        }

        if (!_ranges.TryGetValue(cells, out var range) || range.Cells != cells)
        {
            range = new ReadRange(cells, (byte)RowShiftOf(cells), (byte)ShiftOf(reading.Left, reading.Right, 0));
            Insert(range);
        }

        range.Add(run, index);
    }

    /// <summary>The formulas that read a cell of the range, once for each reference that does.</summary>
    public void Readers(in CellRange changed, List<FormulaCells> into)
    {
        foreach (var layer in _used)
        {
            var (top, bottom) = (changed.First.Row >> layer.RowShift, changed.Last.Row >> layer.RowShift);
            var (left, right) = (changed.First.Col >> layer.ColumnShift, changed.Last.Col >> layer.ColumnShift);
            if ((long)(bottom - top + 1) * (right - left + 1) > layer.Tiles.Count)
            {
                foreach (var (key, tile) in layer.Tiles)
                {
                    var (row, column) = (key >> ColumnBits, key & ((1 << ColumnBits) - 1));
                    if (row >= top && row <= bottom && column >= left && column <= right)
                    {
                        Readers(layer, tile, row, column, changed, into);
                    }
                }

                continue;
            }

            for (var row = top; row <= bottom; row++)
            {
                for (var column = left; column <= right; column++)
                {
                    if (layer.Tiles.TryGetValue(Key(row, column), out var tile))
                    {
                        Readers(layer, tile, row, column, changed, into);
                    }
                }
            }
        }
    }

    private void Readers(Layer layer, List<Band> tile, int tileRow, int tileColumn, in CellRange changed, List<FormulaCells> into)
    {
        Examined += tile.Count;
        foreach (var band in tile)
        {
            // A range of several tiles counts in the one with the upper left corner of what it shares with the change.
            if (band.Left > changed.Last.Col || band.Right < changed.First.Col || Math.Max(band.Left, changed.First.Col) >> layer.ColumnShift != tileColumn)
            {
                continue;
            }

            Examined += band.Ranges.Count;
            foreach (var range in band.Ranges)
            {
                var (top, bottom) = (range.Cells.First.Row, range.Cells.Last.Row);
                if (top <= changed.Last.Row && bottom >= changed.First.Row && Math.Max(top, changed.First.Row) >> layer.RowShift == tileRow)
                {
                    Readers(range, changed, into);
                }
            }
        }
    }

    private void Readers(ReadRange range, in CellRange changed, List<FormulaCells> into)
    {
        Examined += range.Count;
        foreach (var (run, index) in range.Readings)
        {
            var row = run.First;
            while (ReferenceRows.Next(run.Tree.References[index], ref row, run.Last, out var piece))
            {
                if (piece.TryReaders(changed.First.Row, changed.Last.Row, out var first, out var last))
                {
                    into.Add(new FormulaCells(run.Sheet, run.Col, first, last));
                }
            }
        }
    }

    private void Insert(ReadRange range)
    {
        _ranges[range.Key] = range;
        ref var layer = ref _layers[LayerOf(range.RowShift, range.ColumnShift)];
        if (layer is null)
        {
            layer = new Layer(range.RowShift, range.ColumnShift);
            _used.Add(layer);
        }

        var (first, last) = (range.Cells.First, range.Cells.Last);
        for (var row = first.Row >> range.RowShift; row <= last.Row >> range.RowShift; row++)
        {
            for (var column = first.Col >> range.ColumnShift; column <= last.Col >> range.ColumnShift; column++)
            {
                if (!layer.Tiles.TryGetValue(Key(row, column), out var tile))
                {
                    tile = new List<Band>(1);
                    layer.Tiles.Add(Key(row, column), tile);
                }

                var index = IndexOf(tile, range);
                if (index < 0)
                {
                    index = tile.Count;
                    tile.Add(new Band(first.Col, last.Col, new List<ReadRange>(1)));
                }

                var ranges = tile[index].Ranges;
                range[row, column] = ranges.Count;
                ranges.Add(range);
            }
        }
    }

    private void Remove(ReadRange range)
    {
        if (_ranges.GetValueOrDefault(range.Key) == range)
        {
            _ranges.Remove(range.Key);
        }

        var layer = _layers[LayerOf(range.RowShift, range.ColumnShift)]!;
        var (first, last) = (range.Cells.First, range.Cells.Last);
        for (var row = first.Row >> range.RowShift; row <= last.Row >> range.RowShift; row++)
        {
            for (var column = first.Col >> range.ColumnShift; column <= last.Col >> range.ColumnShift; column++)
            {
                var tile = layer.Tiles[Key(row, column)];
                var index = IndexOf(tile, range);
                var ranges = tile[index].Ranges;

                // The last one of the list takes the place of the one that goes.
                var place = range[row, column];
                ranges[place] = ranges[^1];
                ranges[place][row, column] = place;
                ranges.RemoveAt(ranges.Count - 1);
                if (ranges.Count > 0)
                {
                    continue;
                }

                tile.RemoveAt(index);
                if (tile.Count == 0)
                {
                    layer.Tiles.Remove(Key(row, column));
                }
            }
        }

        if (layer.Tiles.Count == 0)
        {
            _used.Remove(layer);
            _layers[LayerOf(layer.RowShift, layer.ColumnShift)] = null;
        }
    }

    // The band of a tile with the very columns of a range.
    private static int IndexOf(List<Band> tile, ReadRange range)
    {
        for (var i = 0; i < tile.Count; i++)
        {
            if (tile[i].Left == range.Cells.First.Col && tile[i].Right == range.Cells.Last.Col)
            {
                return i;
            }
        }

        return -1;
    }

    private static int LayerOf(int rowShift, int columnShift) => ((rowShift - LeastRowShift) * (ColumnBits + 1)) + columnShift;

    private static int Key(int tileRow, int tileColumn) => (tileRow << ColumnBits) | tileColumn;

    /// <summary>The size of the tiles of a range along the rows.</summary>
    public static int RowShiftOf(in CellRange cells) => ShiftOf(cells.First.Row, cells.Last.Row, LeastRowShift);

    // The smallest size of a tile of which two are enough.
    private static int ShiftOf(int first, int last, int least)
    {
        var shift = least;
        while ((last >> shift) - (first >> shift) > 1)
        {
            shift++;
        }

        return shift;
    }

    /// <summary>The ranges of a tile that have the same columns.</summary>
    private readonly record struct Band(int Left, int Right, List<ReadRange> Ranges);

    /// <summary>The tiles of one size that something is in.</summary>
    private sealed class Layer(int rowShift, int columnShift)
    {
        public int RowShift { get; } = rowShift;

        public int ColumnShift { get; } = columnShift;

        public Dictionary<int, List<Band>> Tiles { get; } = [];
    }
}
