using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// The order of the calculation. A formula is calculated when nothing waits in the ranges its text has. If something does, that comes first, on a stack of its own.
// When all that is left there was begun already and waits in turn, the formula is calculated all the same: what it really reads decides. It then waits for the first
// waiting cell it reads and for nothing else, so each formula points to one other at most, and a ring of these is a circular reference. Which cells are in a ring
// does not depend on where the calculation begins: until its first waiting cell has a value, a formula cannot get past it.
public sealed partial class Calculator
{
    private readonly Stack<Frame> _stack = new();

    // The formulas that were begun and wait for others, and the cell that each of those that had to be calculated for it waits for, with whether it read a stale one
    // before: then another value there may lead somewhere else.
    private readonly CellBits _open = new();
    private readonly Dictionary<Cell, (Cell First, bool HasReadStale)> _waitsFor = [];
    private readonly Watcher _watcher = new();
    private (SheetId Sheet, CellRange Range) _view;
    private bool _isIterative;

    /// <summary>
    /// Calculates what waits, that in <paramref name="view"/> first; true when nothing waits any more. When <paramref name="pause"/> gives true because a change is
    /// waiting, it stops: a formula that was interrupted has its old value and begins anew the next time. The formulas are read before if they have not been yet.
    /// </summary>
    public bool Run(Func<bool> pause, SheetId viewSheet = default, CellRange view = default)
    {
        if (!RunView(pause, viewSheet, view))
        {
            return false;
        }

        do
        {
            // More than once when a range that has grown makes cells wait that were passed already.
            while (_waiting.Count > 0)
            {
                foreach (var sheet in workbook.Sheets)
                {
                    if (_waiting.Count > 0 && !Calculate(sheet.Id, s_wholeSheet, pause))
                    {
                        return false;
                    }
                }
            }
        }
        while (AskVolatile() || Decide() || AskPlaces() || AskCrowdedAgain());

        _edited = null;
        _undecided.Clear();
        EndRounds();
        _isRunning = false;
        return true;
    }

    /// <summary>
    /// Calculates what waits in <paramref name="view"/> and what that reads, and leaves the rest for a <see cref="Run"/>, which goes on from there. For a caller that has
    /// something else to do before the rest, such as a sheet to load; its cells can come out differently then, so <see cref="Reset"/> makes those wait again that read it.
    /// True when nothing waits in the view any more.
    /// </summary>
    public bool RunView(Func<bool> pause, SheetId viewSheet, CellRange view)
    {
        ArgumentNullException.ThrowIfNull(pause);
        if (!Prepare(pause))
        {
            return false;
        }

        Begin();
        if (_view != (viewSheet, view))
        {
            _view = (viewSheet, view);
            DropWalk();
        }

        _watcher.Begin(this, pause);
        if (!Unwind(pause))
        {
            return false;
        }

        // More than once when a range that has grown makes cells wait that were passed already.
        while (viewSheet != SheetId.None && _waiting.Any(viewSheet, view))
        {
            if (!Calculate(viewSheet, view, pause))
            {
                return false;
            }
        }

        return true;
    }

    private void Begin()
    {
        ReachUnfilled();
        if (_hasChanged && !_isRunning)
        {
            MarkDue();
            AskCrowded();
            if (_asksDoubts)
            {
                AskAllDoubtful();
            }

            Spread();
        }

        _isRunning = true;
        FollowSettings();
    }

    // The formulas that the change reaches whatever it was.
    private void MarkDue()
    {
        foreach (var cells in _volatile.Pieces().Concat(_blind.Pieces()))
        {
            Mark(cells);
        }

        _blind.Clear();
        _isDue = false;
    }

    private void FollowSettings() =>
        _isIterative = workbook.Calc.OtherAttributes.Any(a => a.Prefix.Length == 0 && a.LocalName == "iterate" && a.Value is "1" or "true");

    // The readers of a cell that gets its first value.
    private void ReachUnfilled()
    {
        if (_unfilled.Count > 0)
        {
            foreach (var cells in _unfilled.Pieces())
            {
                _edited?.AddRows(cells, null);
                Reach(cells);
            }

            _unfilled.Clear();
            Spread();
        }
    }

    // The volatile formulas again after ranges have changed; true when there are some.
    private bool AskVolatile()
    {
        if (!_hasMovedRanges)
        {
            return false;
        }

        _hasMovedRanges = false;
        MarkVolatile();
        return _waiting.Count > 0;
    }

    private void MarkVolatile()
    {
        _volatile.Pieces().ForEach(Mark);
        Spread();
    }

    private void DropWalk()
    {
        _stack.Clear();
        _open.Clear();
        _waitsFor.Clear();
    }

    private bool Calculate(SheetId sheet, CellRange range, Func<bool> pause)
    {
        foreach (var at in _waiting.In(sheet, range))
        {
            _stack.Push(Frame.Of(new Cell(sheet, at)));
            if (!Unwind(pause))
            {
                return false;
            }
        }

        return true;
    }

    // Calculates until nothing is left on the stack; false for a pause.
    private bool Unwind(Func<bool> pause)
    {
        while (_stack.TryPeek(out var frame))
        {
            if (pause())
            {
                return false;
            }

            if (!frame.IsCell)
            {
                // The next cell of a range that has not been begun.
                _stack.Pop();
                if (_waiting.TryFirst(frame.Sheet, frame.Range, frame.Next, _open, out var next))
                {
                    _stack.Push(frame with { Next = next });
                    _stack.Push(Frame.Of(new Cell(frame.Sheet, next)));
                }

                continue;
            }

            var cell = new Cell(frame.Sheet, frame.Next);
            if (!_waiting.Contains(cell.Sheet, cell.At))
            {
                _stack.Pop();
                continue;
            }

            if (OwnerOf(cell) is var owner && owner != cell)
            {
                _stack.Pop();
                _stack.Push(Frame.Of(owner));
                continue;
            }

            var array = ArrayAt(cell);
            if (TreeOf(cell) is not { } tree)
            {
                // Whoever took the formula out has not said so.
                Done(cell);
            }
            else if (tree.NotSupported != NotSupported.None || workbook.Sheet(cell.Sheet).HasLostFormulas || array is { CanCalculate: false })
            {
                if (!Refuse(cell))
                {
                    return false;
                }
            }
            else if (!PushWhatItReads(cell, tree) && !Calculate(cell, tree))
            {
                return false;
            }
        }

        return true;
    }

    private FormulaTree? TreeOf(Cell cell)
    {
        // Mostly the formula below the last one.
        if (_lastRun is not { } run || run.Sheet != cell.Sheet || run.Col != cell.At.Col || cell.At.Row < run.First || cell.At.Row > run.Last)
        {
            _lastRun = _graph.RunAt(cell.Sheet, cell.At);
        }

        return _lastRun?.Tree;
    }

    // Puts the waiting cells of the references that were not begun yet above the formula; false when there are none.
    private bool PushWhatItReads(Cell cell, FormulaTree tree)
    {
        var references = tree.References;
        var (isPushed, isOpen) = (false, false);
        for (var i = references.Count - 1; i >= 0; i--)
        {
            if (!references[i].TryResolve(cell.Sheet, cell.At, out var sheet, out var range) || !_waiting.TryFirst(sheet, range, range.First, null, out var first))
            {
                continue;
            }

            if (!isOpen)
            {
                Open(cell);
                isOpen = true;
            }

            if (_waiting.TryFirst(sheet, range, first, _open, out first))
            {
                _stack.Push(range.First == range.Last ? Frame.Of(new Cell(sheet, first)) : new Frame(sheet, range, first, IsCell: false));
                isPushed = true;
            }
        }

        return isPushed;
    }

    private void Open(Cell cell)
    {
        _open.Add(cell.Sheet, cell.At);
        if (ArrayAt(cell) is { HasOthers: true } array)
        {
            AddOthers(_open, array);
        }
    }

    // Calculates a formula, or finds out what it waits for; false for a pause.
    private bool Calculate(Cell cell, FormulaTree tree)
    {
        Evaluations++;
        _watcher.BeginFormula();
        var array = ArrayAt(cell);
        var outcome = _evaluator.Calculate(
            tree, cell.Sheet, cell.At, array is not null || _arrays.Contains(cell.Sheet, cell.At), _watcher, out var result, array is { IsDynamic: false } ? array.Range : null);
        if (_watcher.WaitsFor is { } first)
        {
            // Whatever it gave came from old values.
            Wait(cell, OwnerOf(first));
            return true;
        }

        switch (outcome)
        {
            case Outcome.Interrupted:
                return false;
            case Outcome.Refused:
                return Refuse(cell);
            case Outcome.Failed:
                return Refuse(cell, hasFailed: true);
            default:
                if (array is null)
                {
                    Settle(cell, result![0, 0]);
                }
                else if (Settle(array, result!, mayPause: true) == Settled.Paused)
                {
                    return false;
                }

                if (_watcher.HasReadStale)
                {
                    AddStale(cell);
                }

                return true;
        }
    }

    private void Wait(Cell cell, Cell first)
    {
        Open(cell);
        _waitsFor[cell] = (first, _watcher.HasReadStale);

        // To the end of what waits for each other. A cell whose own first cell has got its value meanwhile is calculated again to see what it waits for now.
        var at = first;
        while (at != cell)
        {
            _stack.Push(Frame.Of(at));
            if (!_waitsFor.TryGetValue(at, out var next) || !_waiting.Contains(next.First.Sheet, next.First.At))
            {
                return;
            }

            at = next.First;
        }

        if (!_isIterative && TryShrink(cell))
        {
            return;
        }

        // All of them before one is settled: a formula that gives up cells then lets others wait again, and nothing is known of who waits for whom any more.
        var members = new List<Cell>();
        var isStale = false;
        for (var member = cell; members.Count == 0 || member != cell;)
        {
            members.Add(member);
            (member, var hasReadStale) = _waitsFor[member];
            isStale |= hasReadStale;
        }

        members.ForEach(member => SettleCircle(member, isStale));
    }

    // Where a stale value led into the circle, nobody knows whether there is one: its cells are stale then, and so is what reads them.
    private void SettleCircle(Cell cell, bool isStale)
    {
        var value = workbook.Sheet(cell.Sheet).Cells.Get(cell.At.Row, cell.At.Col);
        var keeps = _isIterative && value.Kind != CellKind.Empty;
        var array = ArrayAt(cell);
        if (array is null)
        {
            Settle(cell, keeps ? value : CellValue.Num(0));
        }
        else if (keeps)
        {
            _stale.RemoveRange(cell.Sheet, array.Range);
            _cycles.RemoveRange(cell.Sheet, array.Range);
            Done(cell);
        }
        else
        {
            // Without a pause, which would leave half a circle. The value it keeps without room is not the one of a circle, so nothing may count on it.
            isStale |= Settle(array, new[,] { { CellValue.Num(0) } }, mayPause: false) == Settled.NoRoom;
        }

        if (isStale)
        {
            AddStale(cell);
        }
        else
        {
            AddRange(_cycles, cell.Sheet, array?.Range ?? OneCell(cell.At));
        }
    }

    // A formula without a result keeps its value. Of one that failed nothing is known, so its value counts for nothing. False for a pause.
    private bool Refuse(Cell cell, bool hasFailed = false)
    {
        if (_lacksSheet && ReadsLacking(cell))
        {
            _lacking.Add(cell.Sheet, cell.At);
        }

        var worksheet = workbook.Sheet(cell.Sheet);
        var hasValue = worksheet.Cells.Get(cell.At.Row, cell.At.Col).Kind != CellKind.Empty;
        var array = ArrayAt(cell);
        if (!hasValue && !worksheet.HasLostFormulas && array is null or { CanCalculate: true })
        {
            if (array is null)
            {
                Settle(cell, CellValue.Err(CellError.Name));
            }
            else if (Settle(array, new[,] { { CellValue.Err(CellError.Name) } }, mayPause: true) == Settled.Paused)
            {
                return false;
            }

            AddStale(cell);
            return true;
        }

        if (!hasFailed && _edited is not null && !_edited.Contains(cell.Sheet, cell.At))
        {
            _undecided.Add(cell.Sheet, cell.At);
        }
        else
        {
            _cycles.RemoveRange(cell.Sheet, array?.Range ?? OneCell(cell.At));
            AddStale(cell);
        }

        Done(cell);
        return true;
    }

    private void Settle(Cell cell, in CellValue value)
    {
        var worksheet = workbook.Sheet(cell.Sheet);
        if ((_edited is not null || _lacksSheet) && worksheet.Cells.Get(cell.At.Row, cell.At.Col) != value)
        {
            if (_edited?.Contains(cell.Sheet, cell.At) == false)
            {
                _moved.Add(cell.Sheet, cell.At);
            }

            if (_lacksSheet)
            {
                _missedResults.Add(cell.Sheet, cell.At);
            }
        }

        worksheet.SetResult(cell.At, value);
        _stale.Remove(cell.Sheet, cell.At);
        _cycles.Remove(cell.Sheet, cell.At);
        Done(cell);
    }

    private void AddStale(Cell cell)
    {
        _stale.Add(cell.Sheet, cell.At);
        if (_lacksSheet)
        {
            _missedResults.Add(cell.Sheet, cell.At);
        }

        if (ArrayAt(cell) is { HasOthers: true, CanCalculate: true } array)
        {
            MarkStale(array);
            Miss(cell.Sheet, array.Range);
        }
    }

    private void Done(Cell cell)
    {
        if (ArrayAt(cell) is { } array)
        {
            Release(array);
            if (array.IsDynamic && (array.HasOthers || array.Wanted is not null))
            {
                _placed.Add(cell);
            }
        }

        _waiting.Remove(cell.Sheet, cell.At);

        // The next change may reach it again before a full calculation has ended.
        _edited?.Remove(cell.Sheet, cell.At);
        _open.Remove(cell.Sheet, cell.At);
        _waitsFor.Remove(cell);
    }

    // After a full calculation: a formula without a result that reads something with another value now is stale, and what reads it has to know. True when some are.
    private bool Decide()
    {
        var before = _waiting.Count;
        if (_moved.Count + _movedArrays.Count > 0)
        {
            foreach (var cells in _undecided.Pieces())
            {
                for (var row = cells.FirstRow; row <= cells.LastRow; row++)
                {
                    var cell = new Cell(cells.Sheet, new CellRef(row, cells.Col));
                    var tree = TreeOf(cell);
                    foreach (var reference in tree?.References ?? [])
                    {
                        if (reference.TryResolve(cell.Sheet, cell.At, out var sheet, out var range)
                            && (_moved.Any(sheet, range) || (tree!.ReadsSpills && _movedArrays.Any(sheet, range))))
                        {
                            Mark(cells with { FirstRow = row, LastRow = row });
                            break;
                        }
                    }
                }
            }

            _moved.Clear();
            _movedArrays.Clear();
            Spread();
            if (_waiting.Count > before)
            {
                // What these read is not known.
                MarkVolatile();
            }
        }

        return _waiting.Count > before;
    }

    private readonly record struct Cell(SheetId Sheet, CellRef At);

    // On the stack: a formula, or a range whose waiting cells from Next on are to be calculated.
    private readonly record struct Frame(SheetId Sheet, CellRange Range, CellRef Next, bool IsCell)
    {
        public static Frame Of(Cell cell) => new(cell.Sheet, default, cell.At, IsCell: true);
    }

    /// <summary>Sees whether a formula reads a cell that waits, or one that is stale.</summary>
    private sealed class Watcher : IReadWatcher
    {
        // A formula that is found to wait goes on to its end when that is near: an exception costs more.
        private const int MostCells = 1_000;
        private const int MostQuestions = 50;

        private Calculator _owner = null!;
        private Func<bool> _pause = null!;
        private long _cells;
        private int _questions;

        /// <summary>The first waiting cell of the formula.</summary>
        public Cell? WaitsFor { get; private set; }

        public bool HasReadStale { get; private set; }

        public bool IsInterrupted => (WaitsFor is not null && (_cells > MostCells || ++_questions > MostQuestions)) || IsPaused();

        public bool IsAsked { get; private set; }

        public void Begin(Calculator owner, Func<bool> pause) => (_owner, _pause) = (owner, pause);

        /// <summary>Asks the caller whether to pause.</summary>
        public bool IsPaused()
        {
            // It stays asked when the question throws.
            IsAsked = true;
            var isPaused = _pause();
            IsAsked = false;
            return isPaused;
        }

        public void BeginFormula() => (IsAsked, WaitsFor, HasReadStale, _cells, _questions) = (false, null, false, 0, 0);

        public void Reads(SheetId sheet, CellRange range)
        {
            if (WaitsFor is null)
            {
                if (!_owner._waiting.TryFirst(sheet, range, range.First, null, out var first))
                {
                    // The value of a circular reference is what it should be, unless iterations would have given another one.
                    HasReadStale |= _owner.HasStale(sheet, range) || (_owner._isIterative && _owner._cycles.Any(sheet, range)) || _owner.MayBeOld(sheet);
                    return;
                }

                WaitsFor = new Cell(sheet, first);
            }

            _cells += (range.Last.Row - range.First.Row + 1L) * (range.Last.Col - range.First.Col + 1);
        }
    }
}
