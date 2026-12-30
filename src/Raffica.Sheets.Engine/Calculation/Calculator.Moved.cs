using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// What is known of cells goes with them when others are inserted or deleted, or when they are moved.
public sealed partial class Calculator
{
    /// <summary>
    /// Says that cells went to other places, after it was done and with the formulas rewritten already. What waits, is stale or in a circle is so at its new place, and the
    /// formulas are to be read again as after <see cref="Reset"/>. Every cell that may be another one now counts as changed: the formulas there are calculated, because
    /// one can tell where it is, and so is what reads these cells, because "A:A" is the same text with other cells in it. For formulas elsewhere with another text
    /// <see cref="CellsChanged"/> is to be called. A shift is taken back with the one that goes the other way.
    /// </summary>
    public void Moved(Shift shift)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)shift.Sheet, (uint)workbook.Sheets.Count, nameof(shift));
        var places = new MovedPlaces(shift);
        Reset();

        // All new sets first, so that a failure leaves the old ones as they were.
        CellBits[] before = [_waiting, _unfilled, _stale, _cycles, _filledWaiting, _moved, _movedArrays, _undecided, _missedResults, _lacking, _entered];
        var after = Array.ConvertAll(before, places.Of);
        var edited = _edited is null ? null : places.Of(_edited);
        var (placed, large, crowded) = (places.Of(_placed), places.Of(_largeStale), new Dictionary<Cell, Need>());
        foreach (var (cell, need) in _crowded)
        {
            if (places.TryMove(cell, out var to))
            {
                crowded[to] = need;
            }
        }

        var doubts = new List<(Cell, CellRange)>();
        foreach (var (cell, range) in _lostDoubts)
        {
            if (places.TryMove(cell, out var to))
            {
                doubts.Add((to, range));
            }
        }

        (_waiting, _unfilled, _stale, _cycles, _filledWaiting) = (after[0], after[1], after[2], after[3], after[4]);
        (_moved, _movedArrays, _undecided, _missedResults, _lacking) = (after[5], after[6], after[7], after[8], after[9]);
        _entered = after[10];
        _enteredRanges.Clear();
        (_edited, _placed, _crowded, _lostDoubts) = (edited, placed, crowded, doubts);
        _held.Clear();
        (_largeStale, _largeStaleRanges) = ([], new RangeIndex());
        foreach (var cell in large)
        {
            // One that is gone has left its cells among the stale ones.
            if (SpillOf(cell.Sheet, cell.At) is { } range)
            {
                _largeStale.Add(cell);
                _largeStaleRanges.Set(cell.Sheet, cell.At, range);
            }
        }

        foreach (var (sheet, range) in places.Changed)
        {
            CellsChanged(sheet, range);
        }
    }

    /// <summary>Where the cells of a workbook go.</summary>
    private sealed class MovedPlaces
    {
        private readonly Shift _shift;
        private readonly ShiftPlaces _places;
        private readonly CellRange _target;
        private readonly int _toSheet;

        public MovedPlaces(Shift shift)
        {
            _shift = shift;
            if (shift.Kind != ShiftKind.Move)
            {
                _places = new ShiftPlaces(shift);
                Changed = [(shift.Sheet, _places.Region)];
                return;
            }

            _toSheet = shift.ToSheet < 0 ? shift.Sheet : shift.ToSheet;
            _target = new CellRange(shift.To, new CellRef(shift.To.Row + shift.Area.Rows - 1, shift.To.Col + shift.Area.Columns - 1));
            Changed = [(shift.Sheet, shift.Area), (_toSheet, _target)];
        }

        /// <summary>The cells that may be others afterwards.</summary>
        public IReadOnlyList<(int Sheet, CellRange Range)> Changed { get; }

        public bool TryMove(Cell cell, out Cell to)
        {
            to = cell;
            if (_shift.Kind != ShiftKind.Move)
            {
                var stays = cell.Sheet != _shift.Sheet;
                var at = cell.At;
                var isThere = stays || _places.TryMove(cell.At, out at);
                to = cell with { At = at };
                return isThere;
            }

            if (cell.Sheet == _shift.Sheet && _shift.Area.Contains(cell.At))
            {
                to = new Cell(_toSheet, new CellRef(cell.At.Row + _target.First.Row - _shift.Area.First.Row, cell.At.Col + _target.First.Col - _shift.Area.First.Col));
                return true;
            }

            return cell.Sheet != _toSheet || !_target.Contains(cell.At);
        }

        public HashSet<Cell> Of(HashSet<Cell> cells)
        {
            var moved = new HashSet<Cell>();
            foreach (var cell in cells)
            {
                if (TryMove(cell, out var to))
                {
                    moved.Add(to);
                }
            }

            return moved;
        }

        public CellBits Of(CellBits cells)
        {
            var moved = cells.Clone();
            if (cells.Count == 0)
            {
                return moved;
            }

            foreach (var (sheet, range) in Changed)
            {
                moved.RemoveRange(sheet, range);
            }

            var pieces = new List<CellRange>();
            foreach (var cell in cells.Pieces())
            {
                var range = RangeOf(cell);
                if (_shift.Kind == ShiftKind.Move)
                {
                    if (cell.Sheet == _shift.Sheet && range.Overlaps(_shift.Area))
                    {
                        var part = Common(range, _shift.Area);
                        var (rows, columns) = (_target.First.Row - _shift.Area.First.Row, _target.First.Col - _shift.Area.First.Col);
                        moved.AddRows(new FormulaCells(_toSheet, cell.Col + columns, part.First.Row + rows, part.Last.Row + rows), null);
                    }
                }
                else if (cell.Sheet == _shift.Sheet && range.Overlaps(_places.Region))
                {
                    pieces.Clear();
                    _places.Move(range, pieces);
                    foreach (var piece in pieces)
                    {
                        moved.AddRows(new FormulaCells(cell.Sheet, piece.First.Col, piece.First.Row, piece.Last.Row), null);
                    }
                }
            }

            return moved;
        }
    }
}
