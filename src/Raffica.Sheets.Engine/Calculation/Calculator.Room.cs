using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// How many cells array formulas may fill. A file of a few KB can have formulas for many times the cells that memory or a saved file has room for, so there is a bound over
// the whole workbook, with everything that is in its cells already. An array formula without room is as one that cannot be calculated: it keeps its value and is stale.
// It is asked again when there is room for it. Which of several gets the room depends on which is calculated first.
public sealed partial class Calculator
{
    // The cells of all arrays that have a bit per cell while they wait or are stale.
    private long _tracked;

    // The cells and blocks that are used on all sheets, null when that is not known. Counted only when a look at the blocks alone does not say that there is room, and
    // kept from then on by whatever a calculation changes: a count goes through all cells of the workbook. A change from outside drops it.
    private (long Cells, long Blocks)? _used;

    // The arrays without room with what they need, whether cells have come free since they were asked last, and how often they were asked in this calculation.
    private Dictionary<Cell, Need> _crowded = [];
    private bool _hasFreed;
    private int _crowdedRounds;

    // Those that were asked with the room that was held for them, until they have taken all of it.
    private readonly Dictionary<Cell, Need> _held = [];

    /// <summary>How often the used cells of all sheets were counted. The tests hold it against the number of calculations.</summary>
    internal long UsedCounts { get; private set; }

    /// <summary>The cells and blocks that are used as they are known now, null when they are to be counted.</summary>
    internal (long Cells, long Blocks)? KnownUsed => _used;

    // Puts the range of a formula into the count when that has room for it.
    private bool Track(ArrayCells array)
    {
        var area = AreaOf(array.Range);
        if (_tracked + area > options.MaxCells)
        {
            return false;
        }

        _tracked += area;
        return true;
    }

    // Whether an array may fill a range, before anything is written. The cells it has now are free for it, and so are those of the arrays that make way.
    private bool HasRoomToFill(ArrayCells array, CellRange range, List<ArrayCells> inTheWay)
    {
        var sheet = workbook.Sheet(array.Cell.Sheet);
        var need = new Need(AreaOf(range) - AreaOf(array.Range) - inTheWay.Sum(other => AreaOf(other.Range) - 1), 0, 0);
        var blocks = BlockAreaOf(range);
        var most = blocks + workbook.Sheets.Sum(s => (long)s.Cells.BlockCount);
        if (_used is null && _tracked + need.Tracked <= options.MaxCells && most <= options.MaxCellBlocks && (most * CellBlock.Rows) + RowsWithInfo() <= options.MaxCells)
        {
            return true;
        }

        var (usedCells, usedBlocks) = UsedIn(sheet, range);
        need = need with { Cells = AreaOf(range) - usedCells, Blocks = blocks - usedBlocks };
        foreach (var freed in inTheWay.Append(array))
        {
            var (cells, wholeBlocks) = FreedBy(sheet, freed, range);
            need = need with { Cells = need.Cells - cells, Blocks = need.Blocks - wholeBlocks };
        }

        if (!need.HasRoom(_tracked, Used(), options))
        {
            _crowded[array.Cell] = need;
            return false;
        }

        if (_held.TryGetValue(array.Cell, out var held) && need.Tracked >= held.Tracked && need.Cells >= held.Cells && need.Blocks >= held.Blocks)
        {
            _held.Remove(array.Cell);
        }

        return true;
    }

    // Counts the cells of a range that is about to be written whole.
    private void CountFilled(Worksheet worksheet, CellRange range)
    {
        if (_used is { } used)
        {
            var (cells, blocks) = UsedIn(worksheet, range);
            _used = (used.Cells + AreaOf(range) - cells, used.Blocks + BlockAreaOf(range) - blocks);
        }
    }

    // Gives the array formula of a cell another range in the model, which empties the cells it loses. Some of these are there still, for a style.
    private void MoveRange(Worksheet worksheet, CellRef anchor, CellRange old, CellRange range)
    {
        if (_used is not { } used)
        {
            worksheet.SetArrayRange(anchor, range);
            return;
        }

        var before = UsedBeyond(worksheet, old, range);
        worksheet.SetArrayRange(anchor, range);

        // A block without a used cell is not in the count, so it may not stay in memory either: nothing counts all cells again and lets go of it.
        foreach (var lost in Beyond(old, range))
        {
            worksheet.Cells.ReleaseEmptyBlocks(lost);
        }

        var after = UsedBeyond(worksheet, old, range);
        _used = (used.Cells + after.Cells - before.Cells, used.Blocks + after.Blocks - before.Blocks);
    }

    private static (long Cells, long Blocks) UsedBeyond(Worksheet worksheet, CellRange range, CellRange other)
    {
        // The parts have no column in common, so no block counts twice.
        var (cells, blocks) = (0L, 0L);
        foreach (var part in Beyond(range, other))
        {
            var (used, count) = UsedIn(worksheet, part);
            (cells, blocks) = (cells + used, blocks + count);
        }

        return (cells, blocks);
    }

    private static long BlockAreaOf(CellRange range) =>
        (range.Last.Col - range.First.Col + 1L) * ((range.Last.Row >> CellBlock.Shift) - (range.First.Row >> CellBlock.Shift) + 1);

    private long RowsWithInfo() => workbook.Sheets.Sum(sheet => (long)sheet.RowInfos.Count);

    private (long Cells, long Blocks) Used()
    {
        if (_used is { } known)
        {
            return known;
        }

        UsedCounts++;
        var (cells, blocks) = (RowsWithInfo(), 0L);
        foreach (var sheet in workbook.Sheets)
        {
            var (used, count) = sheet.Cells.CountUsed();
            (cells, blocks) = (cells + used, blocks + count);
        }

        _used = (cells, blocks);
        return (cells, blocks);
    }

    // The cells of a range that are there, and the blocks it touches that have a cell, in the range or beside it.
    private static (long Cells, long Blocks) UsedIn(Worksheet worksheet, CellRange range)
    {
        var (cells, blocks) = (0L, 0L);
        foreach (var (block, _, first, last) in BlocksOf(worksheet, range))
        {
            var used = block.CountUsed();
            blocks += used > 0 ? 1 : 0;
            for (var row = first; used > 0 && row <= last; row++)
            {
                cells += block.IsUsed(row & CellBlock.Mask) ? 1 : 0;
            }
        }

        return (cells, blocks);
    }

    // What an array gives back when it leaves its range for that of a result: cells that have nothing but the value it put there, and blocks without another cell.
    private static (long Cells, long Blocks) FreedBy(Worksheet worksheet, ArrayCells array, CellRange result)
    {
        var (cells, blocks) = (0L, 0L);
        foreach (var (block, col, first, last) in array.IsDynamic ? BlocksOf(worksheet, array.Range) : [])
        {
            var freed = 0;
            for (var row = first; row <= last; row++)
            {
                var index = row & CellBlock.Mask;
                freed += block.Kinds[index] != 0 && (block.Styles is null || block.Styles[index] == 0) && block.FormulaAt(index) < 0 && !result.Contains(new CellRef(row, col)) ? 1 : 0;
            }

            var isInResult = Overlap(result, new CellRange(new CellRef(first & ~CellBlock.Mask, col), new CellRef(first | CellBlock.Mask, col)));
            (cells, blocks) = (cells + freed, blocks + (freed > 0 && !isInResult && freed == block.CountUsed() ? 1 : 0));
        }

        return (cells, blocks);
    }

    // Makes the arrays wait for which there is room now; true when there are some.
    private bool AskCrowded()
    {
        _hasFreed = false;
        _held.Clear();
        if (_crowded.Count == 0)
        {
            return false;
        }

        var (tracked, used) = (_tracked, Used());
        var asked = new List<ArrayCells>();
        foreach (var (cell, need) in _crowded.OrderBy(entry => (workbook.Sheet(entry.Key.Sheet).Index, entry.Key.At.Col, entry.Key.At.Row)).ToList())
        {
            if (!_ranges.TryGetValue(cell, out var array))
            {
                _crowded.Remove(cell);
            }
            else if (need.HasRoom(tracked, used, options))
            {
                (tracked, used) = (tracked + need.Tracked, (used.Cells + need.Cells, used.Blocks + need.Blocks));
                _crowded.Remove(cell);
                _held[cell] = need;
                asked.Add(array);
            }
        }

        foreach (var array in asked)
        {
            // Not one whose value is still that of the file, which nothing has reached.
            if (array.IsTracked || Admit(array))
            {
                Mark(array);
            }
        }

        Spread();
        return asked.Count > 0;
    }

    // As above when cells have come free in this calculation, or when one that was asked took less than was held for it, which kept others from being asked. Two that
    // give each other room and take it again have an end.
    private bool AskCrowdedAgain() => (_hasFreed || _held.Count > 0) && _crowdedRounds++ < MostRounds && AskCrowded();

    // Gives an array that was too much when it was read its place in the count. True when it is stale.
    private bool Admit(ArrayCells array)
    {
        array.IsTracked = Track(array);
        array.CanCalculate = IsCalculable(array);
        return RemoveLargeStale(array.Cell) || _stale.Contains(array.Cell.Sheet, array.Cell.At);
    }

    private bool RemoveLargeStale(Cell cell)
    {
        if (!_largeStale.Remove(cell))
        {
            return false;
        }

        _largeStaleRanges.Remove(cell.Sheet, cell.At);
        return true;
    }

    /// <summary>What an array formula without room needs: cells that have a bit, and cells and blocks that are used.</summary>
    private readonly record struct Need(long Tracked, long Cells, long Blocks)
    {
        // What needs no more than there is always has room, also in a workbook that has more than the bound when it is opened.
        public bool HasRoom(long tracked, (long Cells, long Blocks) used, CalcOptions options) =>
            (Tracked <= 0 || tracked + Tracked <= options.MaxCells) && (Cells <= 0 || used.Cells + Cells <= options.MaxCells) && (Blocks <= 0 || used.Blocks + Blocks <= options.MaxCellBlocks);
    }
}
