using System.Numerics;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>Formulas with the same tree in rows that follow each other.</summary>
internal sealed class FormulaRun(SheetId sheet, int col, int first, int last, FormulaTree tree)
{
    public SheetId Sheet { get; } = sheet;

    public int Col { get; } = col;

    public int First { get; set; } = first;

    public int Last { get; set; } = last;

    public FormulaTree Tree { get; } = tree;

    /// <summary>One for each reference of the tree, for the <see cref="ReaderIndex"/> of the sheet it reads.</summary>
    public Reading[] Readings { get; } = tree.References.Count == 0 ? [] : new Reading[tree.References.Count];
}

/// <summary>
/// The runs of a column by their first row. They lie in blocks of 1,024 rows, so that a run between half a million others is put in and found as fast as the last one.
/// </summary>
internal sealed class RunColumn
{
    private const int Shift = 10;

    private readonly ulong[] _used = new ulong[CellRef.MaxRows >> Shift >> 6];
    private List<FormulaRun>?[] _blocks = [];

    public int Count { get; private set; }

    public void Insert(FormulaRun run)
    {
        var block = run.First >> Shift;
        if (block >= _blocks.Length)
        {
            Array.Resize(ref _blocks, Math.Min(CellRef.MaxRows >> Shift, Math.Max(block + 1, 2 * _blocks.Length)));
        }

        var runs = _blocks[block] ??= new List<FormulaRun>(1);
        runs.Insert(IndexFrom(runs, run.First), run);
        _used[block >> 6] |= 1UL << (block & 63);
        Count++;
    }

    /// <summary>Takes a run out, before its first row is changed.</summary>
    public void Remove(FormulaRun run)
    {
        var block = run.First >> Shift;
        var runs = _blocks[block]!;
        runs.RemoveAt(IndexFrom(runs, run.First));
        Count--;
        if (runs.Count == 0)
        {
            _blocks[block] = null;
            _used[block >> 6] &= ~(1UL << (block & 63));
        }
    }

    /// <summary>The run that a row is in, else the next one below it; null when there is none.</summary>
    public FormulaRun? AtOrBelow(int row) => Above(row + 1) is { } run && run.Last >= row ? run : From(row);

    /// <summary>The last run that begins above a row.</summary>
    public FormulaRun? Above(int row)
    {
        var block = row >> Shift;
        if (block < _blocks.Length && _blocks[block] is { } runs && IndexFrom(runs, row) is > 0 and var index)
        {
            return runs[index - 1];
        }

        // The nearest used block above this one.
        var word = block >> 6;
        var bits = word < _used.Length ? _used[word] & ((1UL << (block & 63)) - 1) : 0;
        while (bits == 0)
        {
            if (--word < 0)
            {
                return null;
            }

            bits = _used[word];
        }

        return _blocks[(word << 6) + BitOperations.Log2(bits)]![^1];
    }

    /// <summary>The first run that begins in a row or below it.</summary>
    public FormulaRun? From(int row)
    {
        var block = row >> Shift;
        if (block >= _blocks.Length)
        {
            return null;
        }

        if (_blocks[block] is { } runs && IndexFrom(runs, row) is var index && index < runs.Count)
        {
            return runs[index];
        }

        // The nearest used block below this one. Two shifts, because one by 64 does nothing.
        var word = block >> 6;
        var bits = _used[word] & (ulong.MaxValue << (block & 63) << 1);
        while (bits == 0)
        {
            if (++word == _used.Length)
            {
                return null;
            }

            bits = _used[word];
        }

        return _blocks[(word << 6) + BitOperations.TrailingZeroCount(bits)]![0];
    }

    // The place of the first run of a block that begins in the row or below it.
    private static int IndexFrom(List<FormulaRun> runs, int row)
    {
        var (low, high) = (0, runs.Count);
        while (low < high)
        {
            var middle = (low + high) >> 1;
            if (runs[middle].First < row)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
