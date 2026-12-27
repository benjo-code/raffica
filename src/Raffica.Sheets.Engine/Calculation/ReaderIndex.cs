using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What a run reads through one of its references: all rows and columns of all its formulas together, and where the index has it.</summary>
internal struct Reading
{
    public int Top;
    public int Bottom;
    public int Left;
    public int Right;

    /// <summary>The sizes of its tiles as powers of two; 0 rows when the index does not have it.</summary>
    public byte RowShift;
    public byte ColumnShift;

    // Its places in the lists of its tiles: the upper left one, the one to the right, and the two below.
    private Places _places;

    public readonly bool IsIndexed => RowShift != 0;

    /// <summary>Its place in the list of a tile that it reaches into.</summary>
    public int this[int tileRow, int tileColumn]
    {
        readonly get => _places[Place(tileRow, tileColumn)];
        set => _places[Place(tileRow, tileColumn)] = value;
    }

    private readonly int Place(int tileRow, int tileColumn) => (2 * (tileRow - (Top >> RowShift))) + tileColumn - (Left >> ColumnShift);

    [System.Runtime.CompilerServices.InlineArray(4)]
    private struct Places
    {
        private int _first;
    }
}

/// <summary>
/// Finds the runs that read cells of one sheet. The sheet is laid out in tiles of many sizes, from 64 rows and one column up, each twice the one before. A reading
/// is in the smallest size of which it needs no more than two tiles each way, four at most: a cell, a column of a million rows and a table of a hundred columns
/// cost the same, and a change looks only at tiles of the readings that are near it or as large as their distance.
/// </summary>
internal sealed class ReaderIndex
{
    private const int LeastRowShift = 6;
    private const int RowShifts = 15;
    private const int ColumnBits = 14;

    private readonly Layer?[] _layers = new Layer?[RowShifts * (ColumnBits + 1)];
    private readonly List<Layer> _used = [];

    /// <summary>Puts a reading where its rows and columns are now. Without rows it is taken out.</summary>
    public void Update(FormulaRun run, int index, int top, int bottom)
    {
        ref var reading = ref run.Readings[index];
        var rowShift = top > bottom ? 0 : ShiftOf(top, bottom, LeastRowShift);
        if (rowShift != reading.RowShift || top >> rowShift != reading.Top >> rowShift || bottom >> rowShift != reading.Bottom >> rowShift)
        {
            if (reading.IsIndexed)
            {
                Remove(run, index);
            }

            (reading.Top, reading.Bottom) = (top, bottom);
            if (rowShift != 0)
            {
                reading.RowShift = (byte)rowShift;
                reading.ColumnShift = (byte)ShiftOf(reading.Left, reading.Right, 0);
                Insert(run, index);
            }

            return;
        }

        (reading.Top, reading.Bottom) = (top, bottom);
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

    private static void Readers(Layer layer, Tile tile, int tileRow, int tileColumn, in CellRange changed, List<FormulaCells> into)
    {
        foreach (var (run, index) in tile.Entries)
        {
            ref readonly var reading = ref run.Readings[index];
            if (reading.Top > changed.Last.Row || reading.Bottom < changed.First.Row || reading.Left > changed.Last.Col || reading.Right < changed.First.Col)
            {
                continue;
            }

            // A reading of several tiles counts in the one with the upper left corner of what it shares with the change.
            if (Math.Max(reading.Top, changed.First.Row) >> layer.RowShift != tileRow || Math.Max(reading.Left, changed.First.Col) >> layer.ColumnShift != tileColumn)
            {
                continue;
            }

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

    private void Insert(FormulaRun run, int index)
    {
        ref var reading = ref run.Readings[index];
        ref var layer = ref _layers[((reading.RowShift - LeastRowShift) * (ColumnBits + 1)) + reading.ColumnShift];
        if (layer is null)
        {
            layer = new Layer(reading.RowShift, reading.ColumnShift);
            _used.Add(layer);
        }

        for (var row = reading.Top >> reading.RowShift; row <= reading.Bottom >> reading.RowShift; row++)
        {
            for (var column = reading.Left >> reading.ColumnShift; column <= reading.Right >> reading.ColumnShift; column++)
            {
                if (!layer.Tiles.TryGetValue(Key(row, column), out var tile))
                {
                    tile = new Tile();
                    layer.Tiles.Add(Key(row, column), tile);
                }

                reading[row, column] = tile.Add(run, index);
            }
        }
    }

    private void Remove(FormulaRun run, int index)
    {
        ref var reading = ref run.Readings[index];
        var layer = _layers[((reading.RowShift - LeastRowShift) * (ColumnBits + 1)) + reading.ColumnShift]!;
        for (var row = reading.Top >> reading.RowShift; row <= reading.Bottom >> reading.RowShift; row++)
        {
            for (var column = reading.Left >> reading.ColumnShift; column <= reading.Right >> reading.ColumnShift; column++)
            {
                var tile = layer.Tiles[Key(row, column)];
                var place = reading[row, column];

                // The last entry of the list takes the place of the one that goes.
                if (tile.RemoveAt(place) is ({ } moved, var movedIndex))
                {
                    moved.Readings[movedIndex][row, column] = place;
                }

                if (tile.Entries.Length == 0)
                {
                    layer.Tiles.Remove(Key(row, column));
                }
            }
        }

        reading.RowShift = 0;
        if (layer.Tiles.Count == 0)
        {
            _used.Remove(layer);
            _layers[((layer.RowShift - LeastRowShift) * (ColumnBits + 1)) + layer.ColumnShift] = null;
        }
    }

    private static int Key(int tileRow, int tileColumn) => (tileRow << ColumnBits) | tileColumn;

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

    /// <summary>The tiles of one size that something is in.</summary>
    private sealed class Layer(int rowShift, int columnShift)
    {
        public int RowShift { get; } = rowShift;

        public int ColumnShift { get; } = columnShift;

        public Dictionary<int, Tile> Tiles { get; } = [];
    }

    private sealed class Tile
    {
        private (FormulaRun? Run, int Index)[] _entries = new (FormulaRun?, int)[1];
        private int _count;

        public ReadOnlySpan<(FormulaRun Run, int Index)> Entries => _entries.AsSpan(0, _count)!;

        public int Add(FormulaRun run, int index)
        {
            if (_count == _entries.Length)
            {
                Array.Resize(ref _entries, 2 * _count);
            }

            _entries[_count] = (run, index);
            return _count++;
        }

        /// <summary>Gives the entry that stands at the place now, if there is one.</summary>
        public (FormulaRun? Run, int Index) RemoveAt(int place)
        {
            var last = _entries[--_count];
            _entries[_count] = default;
            if (place == _count)
            {
                return default;
            }

            _entries[place] = last;
            return last;
        }
    }
}
