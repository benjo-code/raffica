using System.Numerics;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>
/// A set of cells of a workbook, a bit for each, in blocks of 1,024 rows of a column with a count for each block: rows that follow each other cost next to nothing,
/// and parts of a sheet without a cell of the set are passed over. The order of its cells is by column, then by row.
/// </summary>
internal sealed class CellBits
{
    private const int Shift = CellBlock.Shift;
    private const int Rows = CellBlock.Rows;
    private const int Words = Rows / 64;

    // By the value of the id of the sheet.
    private readonly List<BitColumn?[]> _sheets = [];

    public long Count { get; private set; }

    public bool Contains(SheetId sheet, CellRef cell) =>
        Count > 0 && ColumnAt(sheet, cell.Col)?.BlockAt(cell.Row >> Shift) is { } block && (block.Bits[(cell.Row & CellBlock.Mask) >> 6] >> (cell.Row & 63) & 1) != 0;

    public void Add(SheetId sheet, CellRef cell) => AddRows(new FormulaCells(sheet, cell.Col, cell.Row, cell.Row), null);

    public void Remove(SheetId sheet, CellRef cell)
    {
        if (Contains(sheet, cell))
        {
            var column = ColumnAt(sheet, cell.Col)!;
            var block = column.BlockAt(cell.Row >> Shift)!;
            block.Bits[(cell.Row & CellBlock.Mask) >> 6] &= ~(1UL << (cell.Row & 63));
            Change(column, block, -1);
        }
    }

    /// <summary>Adds rows of a column. Those that were not in the set go to <paramref name="added"/>, as few entries as there are pieces of them.</summary>
    public void AddRows(FormulaCells cells, List<FormulaCells>? added)
    {
        var column = ColumnOf(cells.Sheet, cells.Col);
        var (start, end) = (-1, -1);
        for (var i = cells.FirstRow >> Shift; i <= cells.LastRow >> Shift; i++)
        {
            var block = column.BlockOf(i);
            if (block.Count == Rows)
            {
                continue;
            }

            var (first, last) = (Math.Max(cells.FirstRow - (i << Shift), 0), Math.Min(cells.LastRow - (i << Shift), Rows - 1));
            for (var word = first >> 6; word <= last >> 6; word++)
            {
                var bits = Mask(word, first, last) & ~block.Bits[word];
                if (bits == 0)
                {
                    continue;
                }

                block.Bits[word] |= bits;
                Change(column, block, BitOperations.PopCount(bits));
                while (added is not null && bits != 0)
                {
                    var from = BitOperations.TrailingZeroCount(bits);
                    var length = BitOperations.TrailingZeroCount(~(bits >> from));
                    bits = from + length >= 64 ? 0 : bits & (ulong.MaxValue << (from + length));
                    var row = (i << Shift) + (word << 6) + from;
                    if (row != end + 1 || start < 0)
                    {
                        Report(start, end);
                        start = row;
                    }

                    end = row + length - 1;
                }
            }
        }

        Report(start, end);

        void Report(int from, int to)
        {
            if (from >= 0)
            {
                added?.Add(cells with { FirstRow = from, LastRow = to });
            }
        }
    }

    public void RemoveRange(SheetId sheet, CellRange range)
    {
        if (Count == 0 || sheet.Value >= _sheets.Count)
        {
            return;
        }

        var columns = _sheets[sheet.Value];
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, columns.Length - 1); col++)
        {
            if (columns[col] is not { Count: > 0 } column)
            {
                continue;
            }

            for (var i = range.First.Row >> Shift; i <= Math.Min(range.Last.Row >> Shift, column.Blocks.Length - 1); i++)
            {
                if (column.Blocks[i] is not { Count: > 0 } block)
                {
                    continue;
                }

                var (first, last) = (Math.Max(range.First.Row - (i << Shift), 0), Math.Min(range.Last.Row - (i << Shift), Rows - 1));
                for (var word = first >> 6; word <= last >> 6; word++)
                {
                    var bits = Mask(word, first, last) & block.Bits[word];
                    block.Bits[word] &= ~bits;
                    Change(column, block, -BitOperations.PopCount(bits));
                }
            }
        }
    }

    public bool Any(SheetId sheet, CellRange range) => TryFirst(sheet, range, range.First, null, out _);

    /// <summary>
    /// The first cell of the set in a range, from the cell <paramref name="from"/> of it on. The cells of <paramref name="except"/>, a part of this set, do not count.
    /// </summary>
    public bool TryFirst(SheetId sheet, CellRange range, CellRef from, CellBits? except, out CellRef cell)
    {
        cell = default;
        if (Count == 0 || sheet.Value >= _sheets.Count)
        {
            return false;
        }

        var columns = _sheets[sheet.Value];
        var lastColumn = Math.Min(range.Last.Col, columns.Length - 1);
        for (var col = from.Col; col <= lastColumn; col++)
        {
            if (columns[col] is not { Count: > 0 } column)
            {
                continue;
            }

            var others = except?.ColumnAt(sheet, col);
            var top = col == from.Col ? from.Row : range.First.Row;
            var lastBlock = Math.Min(range.Last.Row >> Shift, column.Blocks.Length - 1);
            for (var i = top >> Shift; i <= lastBlock; i++)
            {
                if (column.Blocks[i] is not { Count: > 0 } block)
                {
                    continue;
                }

                var other = others?.BlockAt(i);
                if (other?.Count == block.Count)
                {
                    continue;
                }

                var (first, last) = (Math.Max(top - (i << Shift), 0), Math.Min(range.Last.Row - (i << Shift), Rows - 1));
                for (var word = first >> 6; word <= last >> 6; word++)
                {
                    var bits = Mask(word, first, last) & block.Bits[word] & ~(other?.Bits[word] ?? 0);
                    if (bits != 0)
                    {
                        cell = new CellRef((i << Shift) + (word << 6) + BitOperations.TrailingZeroCount(bits), col);
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>The cells of the set in a range one by one. A cell that is taken out meanwhile does not come any more.</summary>
    public IEnumerable<CellRef> In(SheetId sheet, CellRange range)
    {
        var from = range.First;
        while (TryFirst(sheet, range, from, null, out var cell))
        {
            yield return cell;
            if (!TryNext(range, cell, out from))
            {
                yield break;
            }
        }
    }

    /// <summary>The cell behind one of a range, in the order of the set; false behind the last one.</summary>
    public static bool TryNext(CellRange range, CellRef cell, out CellRef next)
    {
        next = cell.Row < range.Last.Row ? cell with { Row = cell.Row + 1 } : new CellRef(range.First.Row, cell.Col + 1);
        return next.Col <= range.Last.Col;
    }

    /// <summary>All cells of the set, rows that follow each other as one entry.</summary>
    public List<FormulaCells> Pieces()
    {
        var pieces = new List<FormulaCells>();
        for (var sheet = 0; sheet < _sheets.Count; sheet++)
        {
            for (var col = 0; col < _sheets[sheet].Length; col++)
            {
                if (_sheets[sheet][col] is { Count: > 0 } column)
                {
                    AddPieces(new SheetId(sheet), col, column, pieces);
                }
            }
        }

        return pieces;
    }

    public CellBits Clone()
    {
        var clone = new CellBits { Count = Count };
        foreach (var columns in _sheets)
        {
            clone._sheets.Add([.. columns.Select(column => column?.Clone())]);
        }

        return clone;
    }

    public void Clear()
    {
        _sheets.Clear();
        Count = 0;
    }

    private static void AddPieces(SheetId sheet, int col, BitColumn column, List<FormulaCells> pieces)
    {
        var (start, end) = (-1, -1);
        for (var i = 0; i < column.Blocks.Length; i++)
        {
            for (var word = 0; word < Words && column.Blocks[i] is { Count: > 0 } block; word++)
            {
                for (var bits = block.Bits[word]; bits != 0;)
                {
                    var from = BitOperations.TrailingZeroCount(bits);
                    var length = BitOperations.TrailingZeroCount(~(bits >> from));
                    bits = from + length >= 64 ? 0 : bits & (ulong.MaxValue << (from + length));
                    var row = (i << Shift) + (word << 6) + from;
                    if (start >= 0 && row != end + 1)
                    {
                        pieces.Add(new FormulaCells(sheet, col, start, end));
                        start = -1;
                    }

                    (start, end) = (start < 0 ? row : start, row + length - 1);
                }
            }
        }

        if (start >= 0)
        {
            pieces.Add(new FormulaCells(sheet, col, start, end));
        }
    }

    // The bits of a word that the rows from first to last of its block have.
    private static ulong Mask(int word, int first, int last)
    {
        var mask = ulong.MaxValue;
        if (word == first >> 6)
        {
            mask <<= first & 63;
        }

        return word == last >> 6 ? mask & (ulong.MaxValue >> (63 - (last & 63))) : mask;
    }

    private void Change(BitColumn column, BitBlock block, int count)
    {
        block.Count += count;
        column.Count += count;
        Count += count;
    }

    private BitColumn? ColumnAt(SheetId sheet, int col) => sheet.Value < _sheets.Count && col < _sheets[sheet.Value].Length ? _sheets[sheet.Value][col] : null;

    private BitColumn ColumnOf(SheetId sheet, int col)
    {
        while (_sheets.Count <= sheet.Value)
        {
            _sheets.Add([]);
        }

        var columns = _sheets[sheet.Value];
        if (col >= columns.Length)
        {
            Array.Resize(ref columns, Math.Min(CellRef.MaxColumns, Math.Max(col + 1, 2 * columns.Length)));
            _sheets[sheet.Value] = columns;
        }

        return columns[col] ??= new BitColumn();
    }

    private sealed class BitBlock
    {
        public ulong[] Bits { get; init; } = new ulong[Words];

        public int Count { get; set; }
    }

    private sealed class BitColumn
    {
        public BitBlock?[] Blocks { get; private set; } = [];

        public int Count { get; set; }

        public BitBlock? BlockAt(int index) => index < Blocks.Length ? Blocks[index] : null;

        public BitBlock BlockOf(int index)
        {
            if (index >= Blocks.Length)
            {
                var blocks = Blocks;
                Array.Resize(ref blocks, Math.Min(CellRef.MaxRows >> Shift, Math.Max(index + 1, 2 * blocks.Length)));
                Blocks = blocks;
            }

            return Blocks[index] ??= new BitBlock();
        }

        public BitColumn Clone() => new()
        {
            Blocks = [.. Blocks.Select(block => block is null ? null : new BitBlock { Bits = [.. block.Bits], Count = block.Count })],
            Count = Count,
        };
    }
}
