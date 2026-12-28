using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// Formulas that fill more than their own cell. The other cells of such a range have no formula: they wait, are stale and are in a circle together with the cell that
// has it, so whatever reads one of them waits for that one. A formula of the older kind has a fixed range. One that spills gets the range of its result where that has
// room, else it shows #SPILL! and what it wants is remembered: a cell that comes free there makes it wait again. A range that grows makes the readers of its new
// cells wait, which nothing has said before, so parts of the sheets may be calculated more than once in a run. Whether a formula has room can depend on another one
// whose range is not known, because that one is stale. Then its own place is in doubt: it is stale too, and so are the cells it wants.
// Known limit: a stale one may also be larger than it is here. The cells beside it that it would have then, and what has spilled there, are not marked.
// Known limit: two in each other's way that keep each other in doubt go on to be stale after an edit that ends the doubt, until all formulas are asked for (MarkAll).
public sealed partial class Calculator
{
    /// <summary>How often a range may change, or get into doubt and out of it, in one calculation. Excel stops earlier, with values that do not belong to each other.</summary>
    private const int MostRounds = 32;

    /// <summary>How often merged cells and tables are gone through before they get an index.</summary>
    private const int MostScans = 16;

    /// <summary>How many cells of a result are written before it is asked whether to pause.</summary>
    private const int CellsPerCheck = 16_384;

    // The cells that wait with the array formula that fills them.
    private readonly CellBits _filledWaiting = new();

    // The ranges with more than one cell, and those that a formula with #SPILL! wants.
    private RangeIndex _filled = new();
    private RangeIndex _wanted = new();
    private readonly Dictionary<int, Obstacles> _obstacles = [];

    // Those of these that are wanted by a formula whose place is in doubt, how many such formulas there are, and those that Reset has lost sight of with their cells.
    private RangeIndex _doubted = new();
    private int _doubts;
    private readonly List<(Cell Cell, CellRange Range)> _lostDoubts = [];

    // Whether the next calculation asks all that are in doubt again.
    private bool _asksDoubts;

    // The arrays that were calculated since it was asked last whose place is in doubt.
    private readonly HashSet<Cell> _placed = [];

    // The arrays that are stale and too large for a bit per cell, with their ranges. The cells that are there have one all the same.
    private readonly HashSet<Cell> _largeStale = [];
    private readonly RangeIndex _largeStaleRanges = new();

    // The arrays whose range has changed since the calculation began, and those to calculate again after one has changed.
    private readonly List<ArrayCells> _changedArrays = [];
    private readonly List<ArrayCells> _toMark = [];

    // Whether cells have got into a range or out of one since the volatile formulas were calculated. What these read is not known, so they are asked once more.
    private bool _hasMovedRanges;

    /// <summary>How many ranges were compared with the cells asked for so far. The tests hold it against the number of array formulas.</summary>
    internal long SpillLooks => _filled.Examined + _wanted.Examined + _obstacles.Values.Sum(obstacles => obstacles.Examined);

    /// <summary>
    /// The cells that the array formula of a cell fills now: that cell alone when it shows #SPILL!, and null when it has no array formula of its own. A formula that
    /// waits has the range of its last result.
    /// </summary>
    public CellRange? SpillOf(int sheet, CellRef anchor)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sheet, (uint)workbook.Sheets.Count, nameof(sheet));
        var worksheet = workbook.Sheets[sheet];
        var id = worksheet.Cells.Formula(anchor.Row, anchor.Col);
        if (id < 0)
        {
            return null;
        }

        ref readonly var formula = ref worksheet.Formulas.At(id);
        return formula is { More: { Kind: FormulaKind.Array } array } && formula.Anchor == anchor ? array.Range ?? OneCell(anchor) : null;
    }

    private static CellRange OneCell(CellRef at) => new(at, at);

    private static long AreaOf(CellRange range) => (range.Last.Row - range.First.Row + 1L) * (range.Last.Col - range.First.Col + 1);

    private static bool Overlap(CellRange a, CellRange b) =>
        a.First.Row <= b.Last.Row && b.First.Row <= a.Last.Row && a.First.Col <= b.Last.Col && b.First.Col <= a.Last.Col;

    private static CellRange Common(CellRange a, CellRange b) => new(
        new CellRef(Math.Max(a.First.Row, b.First.Row), Math.Max(a.First.Col, b.First.Col)),
        new CellRef(Math.Min(a.Last.Row, b.Last.Row), Math.Min(a.Last.Col, b.Last.Col)));

    // What a range has beyond another one that begins in the same cell: to the right of it, and below it.
    private static IEnumerable<CellRange> Beyond(CellRange range, CellRange other)
    {
        if (range.Last.Col > other.Last.Col)
        {
            yield return range with { First = range.First with { Col = other.Last.Col + 1 } };
        }

        if (range.Last.Row > other.Last.Row)
        {
            yield return new CellRange(range.First with { Row = other.Last.Row + 1 }, range.Last with { Col = Math.Min(range.Last.Col, other.Last.Col) });
        }
    }

    private ArrayCells? ArrayAt(Cell cell) => _ranged.Contains(cell.Sheet, cell.At) ? _ranges[cell] : null;

    private Cell OwnerOf(Cell cell)
    {
        if (!_filledWaiting.Contains(cell.Sheet, cell.At))
        {
            return cell;
        }

        foreach (var anchor in _filled.Keys(cell.Sheet, OneCell(cell.At)))
        {
            var owner = new Cell(cell.Sheet, anchor);
            if (_ranges[owner].CanCalculate)
            {
                return owner;
            }
        }

        throw new InvalidOperationException("A cell waits for an array formula that is gone.");
    }

    // The array formula of a cell that was read; null for one of a single cell that does not spill.
    private ArrayCells? AddArray(int sheet, CellRef at, FormulaMore formula)
    {
        var worksheet = workbook.Sheets[sheet];
        var range = formula.Range ?? OneCell(at);
        var isDynamic = worksheet.IsDynamicArray(at);
        if (formula.Kind == FormulaKind.Array && range.First == range.Last && !isDynamic)
        {
            _arrays.Add(sheet, at);
            return null;
        }

        var array = new ArrayCells(new Cell(sheet, at), isDynamic)
        {
            Range = range,
            IsFormula = formula.Kind == FormulaKind.Array,
        };
        array.IsTracked = AreaOf(range) <= ValueArray.MaxValues && Track(array);
        if (range.First != range.Last)
        {
            // Two array formulas with the same cell are of no program. Which one it belongs to is not known, so both keep what they have.
            foreach (var other in _filled.Keys(sheet, range).Select(anchor => _ranges[new Cell(sheet, anchor)]))
            {
                Release(other);
                other.CanCalculate = false;
            }

            _filled.Set(sheet, at, range);
        }

        array.CanCalculate = IsCalculable(array);
        _ranged.Add(sheet, at);
        _ranges[array.Cell] = array;
        if (array.IsTracked ? RemoveLargeStale(array.Cell) : AreaOf(range) <= ValueArray.MaxValues)
        {
            // With a place in the count now it is stale only because it had none.
            MarkStale(array);
            _crowded[array.Cell] = new Need(array.IsTracked ? 0 : AreaOf(range), 0, 0);
        }

        // A file does not say what a formula wanted that had no room, nor that it had none: its #VALUE! may be #SPILL!.
        if (isDynamic && range.First == range.Last && worksheet.Cells.Get(at.Row, at.Col) is { Kind: CellKind.Error, Error: CellError.Spill or CellError.Value })
        {
            _blind.Add(sheet, at);
        }

        return array;
    }

    private bool IsCalculable(ArrayCells array)
    {
        var (sheet, at) = array.Cell;
        var worksheet = workbook.Sheets[sheet];
        return array is { IsFormula: true, IsTracked: true } && array.Range.First == at && !worksheet.HasLostFormulas && !HasOtherFormula(worksheet, array.Range)
            && (!array.HasOthers || _filled.Keys(sheet, array.Range).TrueForAll(anchor => anchor == at));
    }

    private static bool HasOtherFormula(Worksheet worksheet, CellRange range)
    {
        foreach (var (block, col, first, last) in BlocksOf(worksheet, range))
        {
            for (var row = first; block.Formulas is not null && row <= last; row++)
            {
                if (block.FormulaAt(row & CellBlock.Mask) >= 0 && new CellRef(row, col) != range.First)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasEmptyCell(Worksheet worksheet, CellRange range)
    {
        for (var col = range.First.Col; col <= range.Last.Col; col++)
        {
            for (var row = range.First.Row; row <= range.Last.Row; row++)
            {
                if (worksheet.Cells.BlockAt(row, col) is not { } block || block.Kinds[row & CellBlock.Mask] == (byte)CellKind.Empty)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The blocks that a range has cells in, with the column and the first and last row of the range there.
    private static IEnumerable<(CellBlock Block, int Col, int First, int Last)> BlocksOf(Worksheet worksheet, CellRange range)
    {
        var lastRow = Math.Min(range.Last.Row, worksheet.Cells.RowCount - 1);
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, worksheet.Cells.ColumnCount - 1); col++)
        {
            for (var row = range.First.Row; row <= lastRow; row = (row | CellBlock.Mask) + 1)
            {
                if (worksheet.Cells.BlockAt(row, col) is { } block)
                {
                    yield return (block, col, row, Math.Min(row | CellBlock.Mask, lastRow));
                }
            }
        }
    }

    // The other cells of an array wait as its first one does.
    private void WaitWith(ArrayCells array)
    {
        AddOthers(_waiting, array);
        AddOthers(_filledWaiting, array);
    }

    private static void AddOthers(CellBits cells, ArrayCells array)
    {
        foreach (var range in Beyond(array.Range, OneCell(array.Cell.At)))
        {
            AddRange(cells, array.Cell.Sheet, range);
        }
    }

    private static void AddRange(CellBits cells, int sheet, CellRange range)
    {
        for (var col = range.First.Col; col <= range.Last.Col; col++)
        {
            cells.AddRows(new FormulaCells(sheet, col, range.First.Row, range.Last.Row), null);
        }
    }

    private void Release(ArrayCells array)
    {
        if (!array.CanCalculate)
        {
            // Its other cells do not wait with it, and one may have a formula of its own.
            return;
        }

        foreach (var range in Beyond(array.Range, OneCell(array.Cell.At)))
        {
            _waiting.RemoveRange(array.Cell.Sheet, range);
            _filledWaiting.RemoveRange(array.Cell.Sheet, range);
            _open.RemoveRange(array.Cell.Sheet, range);
        }
    }

    // An array whose first cell was changed may be gone with all its results.
    private void ForgetArray(int sheet, CellRef anchor)
    {
        if (!_ranges.Remove(new Cell(sheet, anchor), out var array))
        {
            return;
        }

        Release(array);
        SetDoubt(array, false);
        Want(array, null);
        _crowded.Remove(array.Cell);
        _tracked -= array.IsTracked ? AreaOf(array.Range) : 0;
        _hasFreed = true;
        _used = null;
        _ranged.Remove(sheet, anchor);
        _filled.Remove(sheet, anchor);
        ForgetStates(array.Cell, array.Range);
        Miss(sheet, array.Range);
        _spread.Push((sheet, array.Range));
        MarkWanting(sheet, array.Range);

        // Cells with a formula of their own do not belong to it.
        var formulas = new List<FormulaCells>();
        _graph.FormulasIn(sheet, array.Range, formulas);
        formulas.ForEach(Mark);
    }

    // The cells that an array which is gone had. Those with a formula of their own and those of another array keep what is known of them.
    private void ForgetStates(Cell anchor, CellRange range)
    {
        var sheet = anchor.Sheet;
        RemoveLargeStale(anchor);
        foreach (var cells in (ReadOnlySpan<CellBits>)[_stale, _cycles])
        {
            foreach (var at in cells.In(sheet, range))
            {
                if (_graph.TreeAt(sheet, at) is null && _filled.Keys(sheet, OneCell(at)).Count == 0)
                {
                    cells.Remove(sheet, at);
                }
            }
        }
    }

    private bool HasStale(int sheet, CellRange range) =>
        _stale.Any(sheet, range) || (_largeStale.Count > 0 && _largeStaleRanges.Keys(sheet, range).Count > 0)
        || (_doubts > 0 && _doubted.Keys(sheet, range).Count > 0 && (range.First != range.Last || IsFree(sheet, range.First)));

    // What is in a cell already stays there, unless it was spilled: then its formula is in doubt too.
    private bool IsFree(int sheet, CellRef at)
    {
        var cells = workbook.Sheets[sheet].Cells;
        return cells.Formula(at.Row, at.Col) < 0 && cells.Get(at.Row, at.Col).Kind == CellKind.Empty && _filled.Keys(sheet, OneCell(at)).Count == 0;
    }

    // The other cells of an array too, whether they have a value or not. What a file says can be larger than any result, up to the whole sheet, and be there many times.
    private void MarkStale(ArrayCells array)
    {
        var range = array.Range;
        if (array.IsTracked)
        {
            AddRange(_stale, array.Cell.Sheet, range);
            return;
        }

        if (_largeStale.Add(array.Cell))
        {
            _largeStaleRanges.Set(array.Cell.Sheet, array.Cell.At, range);
        }

        foreach (var (_, col, first, last) in BlocksOf(workbook.Sheets[array.Cell.Sheet], range))
        {
            _stale.AddRows(new FormulaCells(array.Cell.Sheet, col, first, last), null);
        }
    }

    // The formulas that would spill if these cells were free.
    private void MarkWanting(int sheet, CellRange range)
    {
        foreach (var anchor in _wanted.Keys(sheet, range))
        {
            Mark(_ranges[new Cell(sheet, anchor)]);
        }
    }

    private void Mark(ArrayCells array) => Mark(new FormulaCells(array.Cell.Sheet, array.Cell.At.Col, array.Cell.At.Row, array.Cell.At.Row));

    private void Want(ArrayCells array, CellRange? range)
    {
        if (array.Wanted != range)
        {
            array.Wanted = range;
            if (range is { } wanted)
            {
                _wanted.Set(array.Cell.Sheet, array.Cell.At, wanted);
            }
            else
            {
                _wanted.Remove(array.Cell.Sheet, array.Cell.At);
            }
        }
    }

    // Puts a result into the cells of an array formula. Without room for it the formula keeps its value and is stale. After a pause it waits still, with all its cells,
    // some of which have a new value then.
    private Settled Settle(ArrayCells array, CellValue[,] result, bool mayPause)
    {
        var (sheet, at) = array.Cell;
        var range = array.Range;
        CellRange? wanted = null;
        var inTheWay = new List<ArrayCells>();
        if (array.IsDynamic)
        {
            var place = PlaceOf(array, result, inTheWay, out wanted);
            if (place is { } other && other != range && array.Rounds >= MostRounds)
            {
                EndQuarrel();
            }

            if (array.IsUnsteady)
            {
                (place, wanted) = (null, WantedInAll(array, wanted));
            }

            if (place is null)
            {
                result = new[,] { { CellValue.Err(CellError.Spill) } };
                inTheWay.Clear();
            }
            else
            {
                wanted = null;
            }

            range = place ?? OneCell(at);
        }

        if (range.First != range.Last && !HasRoomToFill(array, range, inTheWay))
        {
            KeepWithoutRoom(array);
            return Settled.NoRoom;
        }

        foreach (var other in inTheWay)
        {
            _spread.Push((sheet, other.Range));
            SetRange(other, OneCell(other.Cell.At));
            _toMark.Add(other);
        }

        SetRange(array, range);
        if (array.Wanted != wanted)
        {
            SetDoubt(array, false);
            Want(array, wanted);
        }

        if (array.IsUnsteady)
        {
            SetDoubt(array, true);
        }
        else if (wanted is null && !array.HasOthers)
        {
            // A single cell, or no room on the sheet: no other formula has a say in that. AskPlaces does not come to it.
            SetDoubt(array, false);
        }

        if (range.First != range.Last)
        {
            CountFilled(workbook.Sheets[sheet], range);
        }

        _crowded.Remove(array.Cell);
        var isWritten = false;
        try
        {
            isWritten = Write(array, result, mayPause);
        }
        finally
        {
            if (!isWritten)
            {
                WaitAgain(array);
            }
        }

        if (!isWritten)
        {
            return Settled.Paused;
        }

        _stale.RemoveRange(sheet, range);
        _cycles.RemoveRange(sheet, range);
        Done(array.Cell);
        if (array.IsDoubtful)
        {
            AddStale(array.Cell);
        }

        // Only now, because it may be among those that wait again.
        SpreadMoved();
        return Settled.Done;
    }

    private void SpreadMoved()
    {
        if (_toMark.Count > 0 || _spread.Count > 0)
        {
            _hasMovedRanges = true;

            // Who was found to wait for whom may be over.
            _waitsFor.Clear();
            Spread();
        }
    }

    // A result that was written in part: the next calculation begins the formula anew. Its cells have values of two calculations until then, so nothing counts as if no
    // change had reached it.
    private void WaitAgain(ArrayCells array)
    {
        // It counts whole, and only a part of it is there.
        _used = null;
        WaitWith(array);
        if (_edited is not null)
        {
            Mark(array);
        }

        SpreadMoved();
    }

    private void KeepWithoutRoom(ArrayCells array)
    {
        var (sheet, at) = array.Cell;
        var worksheet = workbook.Sheets[sheet];
        if (worksheet.Cells.Get(at.Row, at.Col).Kind == CellKind.Empty)
        {
            worksheet.PutResult(at, CellValue.Err(CellError.Name));
        }

        _cycles.RemoveRange(sheet, array.Range);
        AddStale(array.Cell);
        Done(array.Cell);
    }

    // What reads "D2#" has a reference to D2 only, so a change of any cell or of the range is known by that one.
    private void AddMoved(ArrayCells array)
    {
        var (sheet, at) = array.Cell;
        if (_edited?.Contains(sheet, at) == false)
        {
            // A change that has reached the formula has reached what reads it.
            _movedArrays.Add(sheet, at);
        }

        if (_lacksSheet)
        {
            _missedResults.Add(sheet, at);
        }
    }

    // False for a pause.
    private bool Write(ArrayCells array, CellValue[,] result, bool mayPause)
    {
        var ((sheet, _), range) = (array.Cell, array.Range);
        var worksheet = workbook.Sheets[sheet];
        var (rows, columns) = (result.GetLength(0), result.GetLength(1));

        var hasMoved = _edited?.Contains(sheet, array.Cell.At) == false;
        var (hasChanged, isPaused, written) = (false, false, 0);
        for (var row = range.First.Row; !isPaused && row <= range.Last.Row; row++)
        {
            for (var col = range.First.Col; !isPaused && col <= range.Last.Col; col++)
            {
                // A single value, row or column repeats, and where there is nothing it is #N/A. A formula that spills has the range of its result.
                var (r, c) = (rows == 1 ? 0 : row - range.First.Row, columns == 1 ? 0 : col - range.First.Col);
                var value = r < rows && c < columns ? result[r, c] : CellValue.Err(CellError.NA);
                var at = new CellRef(row, col);
                if ((hasMoved || _lacksSheet) && worksheet.Cells.Get(row, col) != value)
                {
                    hasChanged = true;
                    if (hasMoved)
                    {
                        _moved.Add(sheet, at);
                    }

                    if (_lacksSheet)
                    {
                        _missedResults.Add(sheet, at);
                    }
                }

                worksheet.PutResult(at, value);
                isPaused = mayPause && ++written % CellsPerCheck == 0 && _watcher.IsPaused();
            }
        }

        if (hasChanged)
        {
            AddMoved(array);
        }

        return !isPaused;
    }

    // Gives an array another range. The cells it loses are empty then. Those that want them, and those that read the new ones, are calculated again.
    private void SetRange(ArrayCells array, CellRange range)
    {
        var ((sheet, at), old) = (array.Cell, array.Range);
        if (old == range)
        {
            return;
        }

        if (array.Rounds++ == 0)
        {
            array.Before = old;
            _changedArrays.Add(array);
        }

        Release(array);
        AddMoved(array);
        _tracked += AreaOf(range) - AreaOf(old);
        _hasFreed |= !range.Contains(old.Last);
        var hasMoved = _edited?.Contains(sheet, at) == false;
        foreach (var lost in Beyond(old, range))
        {
            _stale.RemoveRange(sheet, lost);
            _cycles.RemoveRange(sheet, lost);
            if (hasMoved)
            {
                AddRange(_moved, sheet, lost);
            }

            _toMark.AddRange(_wanted.Keys(sheet, lost).Where(anchor => anchor != at).Select(anchor => _ranges[new Cell(sheet, anchor)]));
        }

        foreach (var gained in Beyond(range, old))
        {
            _spread.Push((sheet, gained));
        }

        Miss(sheet, old);
        Miss(sheet, range);
        MoveRange(workbook.Sheets[sheet], at, old, range);
        array.Range = range;
        if (range.First == range.Last)
        {
            _filled.Remove(sheet, at);
        }
        else
        {
            _filled.Set(sheet, at, range);
        }
    }

    // The range of a result, null without room for it. Then "wanted" are the cells that would have to be free; none where the sheet is too small.
    private CellRange? PlaceOf(ArrayCells array, CellValue[,] result, List<ArrayCells> inTheWay, out CellRange? wanted)
    {
        wanted = null;
        var at = array.Cell.At;
        var (rows, columns) = (result.GetLength(0), result.GetLength(1));
        if (rows == 1 && columns == 1)
        {
            return OneCell(at);
        }

        if (rows > CellRef.MaxRows - at.Row || columns > CellRef.MaxColumns - at.Col)
        {
            return null;
        }

        var range = new CellRange(at, new CellRef(at.Row + rows - 1, at.Col + columns - 1));
        wanted = range;
        return HasRoom(array, range, inTheWay) ? range : null;
    }

    private bool HasRoom(ArrayCells array, CellRange range, List<ArrayCells> inTheWay)
    {
        var (sheet, at) = array.Cell;
        foreach (var anchor in _filled.Keys(sheet, range).Where(anchor => anchor != at))
        {
            var other = _ranges[new Cell(sheet, anchor)];
            if (!GoesBefore(array, other, Common(range, other.Range)))
            {
                return false;
            }

            inTheWay.Add(other);
        }

        return !IsTaken(array, range, inTheWay);
    }

    // Whether a range has something else than arrays, or than those given here.
    private bool IsTaken(ArrayCells array, CellRange range, List<ArrayCells> others)
    {
        var worksheet = workbook.Sheets[array.Cell.Sheet];
        if (IsObstructed(worksheet, range))
        {
            return true;
        }

        foreach (var (block, col, first, last) in BlocksOf(worksheet, range))
        {
            // Below the cells it has already.
            for (var row = col <= array.Range.Last.Col ? Math.Max(first, array.Range.Last.Row + 1) : first; row <= last; row++)
            {
                if ((block.Kinds[row & CellBlock.Mask] != (byte)CellKind.Empty || block.FormulaAt(row & CellBlock.Mask) >= 0)
                    && !others.Any(other => other.Range.Contains(new CellRef(row, col))))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The cells that a formula whose place is not asked for any more has wanted so far. Each time there are more, what reads them is calculated again, and that may give
    // it another size once more. So after a while it is all that it could ever want.
    private static CellRange? WantedInAll(ArrayCells array, CellRange? wanted)
    {
        if (array.Wanted is not { } known || wanted is not { } range)
        {
            return array.Wanted ?? wanted;
        }

        if (known.Contains(range.Last))
        {
            return known;
        }

        return array.Doubts++ < 2 * MostRounds
            ? known with { Last = new CellRef(Math.Max(known.Last.Row, range.Last.Row), Math.Max(known.Last.Col, range.Last.Col)) }
            : known with { Last = s_wholeSheet.Last };
    }

    // At the end of a calculation, when it is known who is stale: true when a formula is to be calculated again because its place is in doubt, or is no longer.
    private bool AskPlaces()
    {
        var asked = new HashSet<Cell>();
        foreach (var cell in _placed)
        {
            if (_ranges.TryGetValue(cell, out var array))
            {
                asked.Add(cell);
                if (array.HasOthers && IsUnsure(array))
                {
                    asked.UnionWith(_wanted.Keys(cell.Sheet, array.Range).Select(anchor => new Cell(cell.Sheet, anchor)));
                }
            }
        }

        _placed.Clear();
        var hasMore = false;
        foreach (var cell in asked)
        {
            var array = _ranges[cell];
            var isDoubtful = IsInDoubt(array);
            if (isDoubtful == array.IsDoubtful)
            {
                continue;
            }

            if (!isDoubtful && array.Doubts >= MostRounds)
            {
                // One that goes on to change its mind stays in doubt.
                _blind.Add(cell.Sheet, cell.At);
                continue;
            }

            if (array.Doubts++ == 0)
            {
                _changedArrays.Add(array);
            }

            // A size that is another one each time, as from the clock, takes it out of doubt and brings it back without end.
            if (array.Doubts > MostRounds)
            {
                GiveUp(array);
            }

            SetDoubt(array, isDoubtful);
            Mark(array);
            hasMore = true;
        }

        if (hasMore)
        {
            Spread();
            MarkVolatile();
        }

        return hasMore;
    }

    // Whether only arrays whose range is not known keep a formula from its cells, or whether it has cells that such a one would get before it.
    private bool IsInDoubt(ArrayCells array)
    {
        var (sheet, at) = array.Cell;
        if (array.IsUnsteady)
        {
            return true;
        }

        if (array.Wanted is not { } wanted)
        {
            return _doubts > 0 && array is { IsDynamic: true, HasOthers: true } && _doubted.Keys(sheet, array.Range).Any(anchor => anchor != at);
        }

        var others = new List<ArrayCells>();
        var isInDoubt = false;
        foreach (var anchor in _filled.Keys(sheet, wanted).Where(anchor => anchor != at))
        {
            // The first cell of another one is taken whatever that one gives.
            var other = _ranges[new Cell(sheet, anchor)];
            if (!GoesBefore(array, other, Common(wanted, other.Range)))
            {
                if (wanted.Contains(anchor) || !IsUnsure(other))
                {
                    return false;
                }

                isInDoubt = true;
            }

            others.Add(other);
        }

        return isInDoubt && !IsTaken(array, wanted, others);
    }

    private bool IsUnsure(ArrayCells array) =>
        array.IsDynamic && (HasStale(array.Cell.Sheet, OneCell(array.Cell.At)) || (_isIterative && _cycles.Contains(array.Cell.Sheet, array.Cell.At)));

    private void SetDoubt(ArrayCells array, bool isDoubtful)
    {
        if (array.IsDoubtful == isDoubtful)
        {
            return;
        }

        array.IsDoubtful = isDoubtful;
        _doubts += isDoubtful ? 1 : -1;
        if (array.Wanted is not { } wanted)
        {
            return;
        }

        var (sheet, at) = array.Cell;
        if (isDoubtful)
        {
            _doubted.Set(sheet, at, wanted);
        }
        else
        {
            _doubted.Remove(sheet, at);
        }

        Miss(sheet, wanted);
        _spread.Push((sheet, wanted));
        foreach (var other in _filled.Keys(sheet, wanted).Select(anchor => _ranges[new Cell(sheet, anchor)]))
        {
            if (isDoubtful)
            {
                _placed.Add(other.Cell);
            }
            else if (other.IsDoubtful)
            {
                AskAgain(other);
            }
        }
    }

    // The formulas in doubt that want cells of a range where something has changed.
    private void AskDoubtful(int sheet, CellRange range)
    {
        foreach (var array in _wanted.Keys(sheet, range).Select(anchor => _ranges[new Cell(sheet, anchor)]).Where(array => array.IsDoubtful))
        {
            AskAgain(array);
        }
    }

    // Two in each other's way keep each other in doubt, also when nothing else is unknown any more. So all of them are asked where it is not known what has changed.
    private void AskAllDoubtful()
    {
        _asksDoubts = false;
        if (_doubts > 0)
        {
            _ranges.Values.Where(array => array.IsDoubtful).ToList().ForEach(AskAgain);
        }
    }

    // As if nothing were known of its place, but not when that was asked in this calculation: two could go on to put each other in doubt.
    private void AskAgain(ArrayCells array)
    {
        if (array.Doubts == 0)
        {
            SetDoubt(array, false);
        }

        _toMark.Add(array);
    }

    // Whether an array may take cells from another one. Who had them before the calculation has them still, as in Excel. What both have got since then goes to the
    // one that stands before the other, by column and row, or it would depend on where the calculation began.
    private static bool GoesBefore(ArrayCells array, ArrayCells other, CellRange cells) =>
        other is { IsDynamic: true, CanCalculate: true }
        && !Overlap(other.Before ?? other.Range, cells)
        && (Overlap(array.Before ?? array.Range, cells) || (array.Cell.At.Col, array.Cell.At.Row).CompareTo((other.Cell.At.Col, other.Cell.At.Row)) < 0);

    // Whether a range has a cell of merged ones or of a table, even an empty one.
    private bool IsObstructed(Worksheet worksheet, CellRange range)
    {
        if (worksheet.Merges.Count + worksheet.Tables.Count == 0)
        {
            return false;
        }

        if (!_obstacles.TryGetValue(worksheet.Index, out var obstacles))
        {
            _obstacles[worksheet.Index] = obstacles = new Obstacles();
        }

        return obstacles.Any(worksheet, range);
    }

    // Two that take each other's cells again and again have no end. Which of them would be left with some depends on where they began, so all of the quarrel stop.
    private void EndQuarrel()
    {
        foreach (var array in _changedArrays.Where(array => array.Rounds >= MostRounds / 2 && array is { IsUnsteady: false, IsDynamic: true }))
        {
            GiveUp(array);
            _toMark.Add(array);
        }
    }

    // The next change tries it anew.
    private void GiveUp(ArrayCells array)
    {
        (array.IsUnsteady, array.Doubts) = (true, Math.Max(array.Doubts, MostRounds));
        _blind.Add(array.Cell.Sheet, array.Cell.At);
    }

    // A circle that goes through the cells a formula has spilled into may be over with another size: it is calculated as if it had not spilled yet. False when no
    // formula of the circle has.
    private bool TryShrink(Cell cell)
    {
        var arrays = new List<ArrayCells>();
        var member = cell;
        do
        {
            if (ArrayAt(member) is { IsDynamic: true, HasOthers: true } array)
            {
                arrays.Add(array);
            }

            member = _waitsFor[member].First;
        }
        while (member != cell);

        foreach (var array in arrays)
        {
            SetRange(array, OneCell(array.Cell.At));
            if (array.Rounds > MostRounds)
            {
                EndQuarrel();
            }
        }

        if (arrays.Count > 0)
        {
            _hasMovedRanges = true;
            _waitsFor.Clear();
            Spread();
        }

        return arrays.Count > 0;
    }

    private void EndRounds()
    {
        _changedArrays.ForEach(array => (array.Rounds, array.Before, array.Doubts, array.IsUnsteady) = (0, null, 0, false));
        _changedArrays.Clear();
        _toMark.Clear();
        _crowdedRounds = 0;
        _held.Clear();
    }

    private enum Settled
    {
        Done,
        NoRoom,
        Paused,
    }

    /// <summary>An array formula or data table and the cells it fills.</summary>
    private sealed class ArrayCells(Cell cell, bool isDynamic)
    {
        public Cell Cell { get; } = cell;

        /// <summary>Whether its range is that of its result.</summary>
        public bool IsDynamic { get; } = isDynamic;

        /// <summary>False for a data table.</summary>
        public bool IsFormula { get; init; }

        /// <summary>Whether its cells are in the count of those that have a bit each. One that is not keeps its values.</summary>
        public bool IsTracked { get; set; }

        /// <summary>False for one that keeps its values whatever its formula is, so that they are stale after a change.</summary>
        public bool CanCalculate { get; set; }

        /// <summary>The cells it fills now.</summary>
        public CellRange Range { get; set; }

        /// <summary>The cells it would fill if they were free.</summary>
        public CellRange? Wanted { get; set; }

        /// <summary>How often its range has changed since the calculation began, and the range before the first time.</summary>
        public int Rounds { get; set; }

        public CellRange? Before { get; set; }

        /// <summary>Whether it is not known if it has room, and how often that was said since the calculation began.</summary>
        public bool IsDoubtful { get; set; }

        public int Doubts { get; set; }

        /// <summary>Whether one of both was too often. Until the end of the calculation it has #SPILL! then and is in doubt, with all the cells it wants from there on.</summary>
        public bool IsUnsteady { get; set; }

        public bool HasOthers => Range.First != Range.Last;
    }

    /// <summary>The merged cells and tables of a sheet. They are gone through one by one until that is done often.</summary>
    private sealed class Obstacles
    {
        private long _revision = -1;
        private int _scans;
        private long _examined;
        private RangeIndex? _index;

        public long Examined => _examined + (_index?.Examined ?? 0);

        public bool Any(Worksheet worksheet, CellRange range)
        {
            if (_revision != worksheet.Revision)
            {
                (_revision, _scans, _examined, _index) = (worksheet.Revision, 0, Examined, null);
            }

            var ranges = worksheet.Merges.Concat(worksheet.Tables.Select(table => table.Range));
            if (_scans++ < MostScans)
            {
                foreach (var obstacle in ranges)
                {
                    _examined++;
                    if (Overlap(obstacle, range))
                    {
                        return true;
                    }
                }

                return false;
            }

            if (_index is null)
            {
                _index = new RangeIndex();
                foreach (var (i, obstacle) in ranges.Index())
                {
                    // Known by a number.
                    _index.Set(0, new CellRef(i % CellRef.MaxRows, i / CellRef.MaxRows), obstacle);
                }
            }

            return _index.Keys(0, range).Count > 0;
        }
    }
}
