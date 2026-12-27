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

    // The formulas that were begun and wait for others, and the cell that each of those that had to be calculated for it waits for.
    private readonly CellBits _open = new();
    private readonly Dictionary<Cell, Cell> _waitsFor = [];
    private readonly Watcher _watcher = new();
    private (int Sheet, CellRange Range) _view = (-1, default);
    private bool _isIterative;

    /// <summary>
    /// Calculates what waits, that in <paramref name="view"/> first; true when nothing waits any more. When <paramref name="pause"/> gives true because a change is
    /// waiting, it stops: a formula that was interrupted has its old value and begins anew the next time. The formulas are read before if they have not been yet.
    /// </summary>
    public bool Run(Func<bool> pause, int viewSheet = -1, CellRange view = default)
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
        if (!Unwind(pause) || (viewSheet >= 0 && !Calculate(viewSheet, view, pause)))
        {
            return false;
        }

        do
        {
            for (var sheet = 0; _waiting.Count > 0 && sheet < workbook.Sheets.Count; sheet++)
            {
                if (!Calculate(sheet, s_wholeSheet, pause))
                {
                    return false;
                }
            }
        }
        while (Decide());

        _edited = null;
        _undecided.Clear();
        _isRunning = false;
        return true;
    }

    private void Begin()
    {
        // The readers of a cell that gets its first value.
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

        if (_hasChanged && !_isRunning)
        {
            foreach (var cells in _volatile.Pieces().Concat(_blind.Pieces()))
            {
                Mark(cells);
            }

            _blind.Clear();
            _isDue = false;
            Spread();
        }

        _isRunning = true;
        _isIterative = workbook.Calc.OtherAttributes.Any(a => a.Prefix.Length == 0 && a.LocalName == "iterate" && a.Value is "1" or "true");
    }

    private void DropWalk()
    {
        _stack.Clear();
        _open.Clear();
        _waitsFor.Clear();
    }

    private bool Calculate(int sheet, CellRange range, Func<bool> pause)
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

            if (TreeOf(cell) is not { } tree)
            {
                // Whoever took the formula out has not said so.
                Done(cell);
            }
            else if (tree.NotSupported != NotSupported.None || workbook.Sheets[cell.Sheet].HasLostFormulas || _ranged.Contains(cell.Sheet, cell.At))
            {
                Refuse(cell);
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
                _open.Add(cell.Sheet, cell.At);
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

    // Calculates a formula, or finds out what it waits for; false for a pause.
    private bool Calculate(Cell cell, FormulaTree tree)
    {
        Evaluations++;
        _watcher.BeginFormula();
        var outcome = _evaluator.Calculate(tree, cell.Sheet, cell.At, _arrays.Contains(cell.Sheet, cell.At), _watcher, out var result);
        if (_watcher.WaitsFor is { } first)
        {
            // Whatever it gave came from old values.
            Wait(cell, first);
            return true;
        }

        switch (outcome)
        {
            case Outcome.Interrupted:
                return false;
            case Outcome.Refused:
                Refuse(cell);
                return true;
            default:
                Settle(cell, result![0, 0]);
                if (_watcher.HasReadStale)
                {
                    AddStale(cell);
                }

                return true;
        }
    }

    private void Wait(Cell cell, Cell first)
    {
        _open.Add(cell.Sheet, cell.At);
        _waitsFor[cell] = first;

        // To the end of what waits for each other. A cell whose own first cell has got its value meanwhile is calculated again to see what it waits for now.
        var at = first;
        while (at != cell)
        {
            _stack.Push(Frame.Of(at));
            if (!_waitsFor.TryGetValue(at, out var next) || !_waiting.Contains(next.Sheet, next.At))
            {
                return;
            }

            at = next;
        }

        var member = cell;
        do
        {
            var next = _waitsFor[member];
            var value = workbook.Sheets[member.Sheet].Cells.Get(member.At.Row, member.At.Col);
            Settle(member, _isIterative && value.Kind != CellKind.Empty ? value : CellValue.Num(0));
            _cycles.Add(member.Sheet, member.At);
            member = next;
        }
        while (member != cell);
    }

    // A formula without a result keeps its value.
    private void Refuse(Cell cell)
    {
        if (_lacksSheet && ReadsLacking(cell))
        {
            _lacking.Add(cell.Sheet, cell.At);
        }

        var worksheet = workbook.Sheets[cell.Sheet];
        var hasValue = worksheet.Cells.Get(cell.At.Row, cell.At.Col).Kind != CellKind.Empty;
        if (!hasValue && !worksheet.HasLostFormulas && !_ranged.Contains(cell.Sheet, cell.At))
        {
            Settle(cell, CellValue.Err(CellError.Name));
            AddStale(cell);
            return;
        }

        if (_edited is not null && !_edited.Contains(cell.Sheet, cell.At))
        {
            _undecided.Add(cell.Sheet, cell.At);
        }
        else
        {
            _cycles.Remove(cell.Sheet, cell.At);
            AddStale(cell);
        }

        Done(cell);
    }

    private void Settle(Cell cell, in CellValue value)
    {
        var worksheet = workbook.Sheets[cell.Sheet];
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
    }

    private void Done(Cell cell)
    {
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
        if (_moved.Count > 0)
        {
            foreach (var cells in _undecided.Pieces())
            {
                for (var row = cells.FirstRow; row <= cells.LastRow; row++)
                {
                    var cell = new Cell(cells.Sheet, new CellRef(row, cells.Col));
                    foreach (var reference in TreeOf(cell)?.References ?? [])
                    {
                        if (reference.TryResolve(cell.Sheet, cell.At, out var sheet, out var range) && _moved.Any(sheet, range))
                        {
                            Mark(cells with { FirstRow = row, LastRow = row });
                            break;
                        }
                    }
                }
            }

            _moved.Clear();
            Spread();
        }

        return _waiting.Count > before;
    }

    private readonly record struct Cell(int Sheet, CellRef At);

    // On the stack: a formula, or a range whose waiting cells from Next on are to be calculated.
    private readonly record struct Frame(int Sheet, CellRange Range, CellRef Next, bool IsCell)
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

        public bool IsInterrupted => (WaitsFor is not null && (_cells > MostCells || ++_questions > MostQuestions)) || _pause();

        public void Begin(Calculator owner, Func<bool> pause) => (_owner, _pause) = (owner, pause);

        public void BeginFormula() => (WaitsFor, HasReadStale, _cells, _questions) = (null, false, 0, 0);

        public void Reads(int sheet, CellRange range)
        {
            if (WaitsFor is null)
            {
                if (!_owner._waiting.TryFirst(sheet, range, range.First, null, out var first))
                {
                    // The value of a circular reference is what it should be, unless iterations would have given another one.
                    HasReadStale |= _owner._stale.Any(sheet, range) || (_owner._isIterative && _owner._cycles.Any(sheet, range));
                    return;
                }

                WaitsFor = new Cell(sheet, first);
            }

            _cells += (range.Last.Row - range.First.Row + 1L) * (range.Last.Col - range.First.Col + 1);
        }
    }
}
