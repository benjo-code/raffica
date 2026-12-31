using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// What somebody wants to know beside the calculation: what the formula of a colour rule gives, what a formula gives that was typed while the user calculates by hand,
// and where the next cell is that has not the value it should have.
public sealed partial class Calculator
{
    // What was entered and has no value yet: the ranges until the formulas were read, then the cells.
    private readonly List<(int Sheet, CellRange Range)> _enteredRanges = [];
    private CellBits _entered = new();

    /// <summary>
    /// What a formula of a colour rule gives in the cell <paramref name="at"/>: the first value of its result, as Excel takes it, calculated as an array formula from the
    /// values the cells have now. Nothing is written. Null when it reads something that is not current or not loaded, when it cannot be calculated, and for a pause.
    /// </summary>
    /// <param name="sheet">The sheet of the cells.</param>
    /// <param name="at">The cell that asks.</param>
    /// <param name="formula">The formula in its file form, with or without "=".</param>
    /// <param name="anchor">The cell the formula is written for: its references move from there to <paramref name="at"/>, and from one edge of the sheet to the other.</param>
    public CellValue? EvaluateFrom(int sheet, CellRef at, string formula, CellRef anchor) => EvaluateFrom(sheet, at, formula, anchor, () => false, out _);

    /// <param name="pause">Asked while it calculates; true ends it without an answer.</param>
    /// <param name="allWait">Whether no formula is taken for current, as with <see cref="NotCurrentIn"/>.</param>
    /// <param name="isRefused">Whether Sheets does not calculate it, and will not when more is calculated or read.</param>
    internal CellValue? EvaluateFrom(int sheet, CellRef at, string formula, CellRef anchor, Func<bool> pause, out bool isRefused, bool allWait = false)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sheet, (uint)workbook.Sheets.Count, nameof(sheet));
        ArgumentNullException.ThrowIfNull(pause);
        FollowSettings();
        FindWaiting();
        var watcher = new CurrentOnly(this, pause, allWait);
        var outcome = _evaluator.Calculate(_evaluator.Trees.OfMoving(sheet, anchor, formula), sheet, at, isArray: true, watcher, out var result);

        // While a sheet is still to be read a formula can be refused for lack of it, and has an answer later.
        isRefused = outcome is Outcome.Refused or Outcome.Failed && !workbook.Sheets.Any(IsLacking);
        return outcome == Outcome.Calculated && !watcher.HasReadOld ? result![0, 0] : null;
    }

    /// <summary>Whether <see cref="EvaluateFrom(int, CellRef, string, CellRef)"/> can have an answer for a formula, as far as its text tells.</summary>
    internal bool IsSupported(int sheet, string formula, CellRef anchor) =>
        _evaluator.Trees.OfMoving(sheet, anchor, formula) is { NotSupported: NotSupported.None, UnknownFunction: null };

    /// <summary>Whether the value of a cell is the one it should be, as far as anybody can tell.</summary>
    internal bool IsCurrent(int sheet, CellRef at, bool allWait = false)
    {
        FindWaiting();
        return !CanBeOld(sheet, OneCell(at), allWait);
    }

    /// <summary>Whether a <see cref="RunEntered"/> was paused that has something left to do.</summary>
    public bool HasEntered => _enteredRanges.Count > 0 || _entered.Count > 0;

    /// <summary>
    /// Gives formulas without a value one, for a workbook that is calculated when the user asks: Excel calculates what was typed all the same, from the values the cells
    /// have then, and nothing else. A formula that reads a waiting cell goes on to wait. True at the end, false for a pause: the next call goes on there.
    /// </summary>
    /// <param name="changed">The ranges of an edit. What has no value elsewhere, as in a file without values, stays as it is.</param>
    public bool RunEntered(Func<bool> pause, params IEnumerable<(int Sheet, CellRange Range)> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        _enteredRanges.AddRange(changed);
        if (!Prepare(pause))
        {
            return false;
        }

        foreach (var (sheet, range) in _enteredRanges)
        {
            foreach (var at in _unfilled.In(sheet, range))
            {
                _entered.Add(sheet, at);
            }
        }

        _enteredRanges.Clear();
        ReachUnfilled();
        FollowSettings();
        DropWalk();
        _watcher.Begin(this, pause);
        try
        {
            for (var sheet = 0; _entered.Count > 0 && sheet < workbook.Sheets.Count; sheet++)
            {
                foreach (var at in _entered.In(sheet, s_wholeSheet))
                {
                    if (!Enter(new Cell(sheet, at), pause))
                    {
                        return false;
                    }

                    _entered.Remove(sheet, at);
                }
            }

            return true;
        }
        finally
        {
            DropWalk();
        }
    }

    /// <summary>
    /// The next cell of those that <see cref="NotCurrentCells"/> counts: behind <paramref name="after"/> on its sheet, then on the sheets that follow, and from the first one
    /// on again. A sheet is gone through column by column. Null when there is none on a sheet that <paramref name="isShown"/>.
    /// </summary>
    public (int Sheet, CellRef Cell)? NextNotCurrent(int sheet, CellRef after, Func<int, bool> isShown)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sheet, (uint)workbook.Sheets.Count, nameof(sheet));
        ArgumentNullException.ThrowIfNull(isShown);
        for (var step = 0; step <= workbook.Sheets.Count; step++)
        {
            var index = (sheet + step) % workbook.Sheets.Count;
            CellRef from = default;
            if (!isShown(index) || (step == 0 && !CellBits.TryNext(s_wholeSheet, after, out from)))
            {
                continue;
            }

            CellRef? next = null;
            foreach (var cells in (ReadOnlySpan<CellBits>)[_stale, _cycles])
            {
                if (cells.TryFirst(index, s_wholeSheet, from, null, out var found) && (next is not { } best || (found.Col, found.Row).CompareTo((best.Col, best.Row)) < 0))
                {
                    next = found;
                }
            }

            if (next is { } cell)
            {
                return (index, cell);
            }
        }

        return null;
    }

    // False for a pause.
    private bool Enter(Cell cell, Func<bool> pause)
    {
        if (pause())
        {
            return false;
        }

        if (!_waiting.Contains(cell.Sheet, cell.At) || OwnerOf(cell) != cell)
        {
            return true;
        }

        if (ArrayAt(cell) is null && !workbook.Sheets[cell.Sheet].HasLostFormulas && TreeOf(cell) is { NotSupported: NotSupported.None } tree && ReadsWaiting(cell, tree))
        {
            // A value from old ones, which the next Run replaces as if it had never been.
            var isArray = _arrays.Contains(cell.Sheet, cell.At);
            var outcome = _evaluator.Calculate(tree, cell.Sheet, cell.At, isArray, new Pausing(pause), out var result);
            if (outcome == Outcome.Calculated)
            {
                workbook.Sheets[cell.Sheet].SetResult(cell.At, result![0, 0]);
            }

            return outcome != Outcome.Interrupted;
        }

        // It becomes current, or stale. What an array reads is calculated for it: without that nobody knows which cells it fills.
        _stack.Push(Frame.Of(cell));
        return Unwind(pause);
    }

    private bool ReadsWaiting(Cell cell, FormulaTree tree)
    {
        foreach (var reference in tree.References)
        {
            if (reference.TryResolve(cell.Sheet, cell.At, out var sheet, out var range) && _waiting.Any(sheet, range))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lets a formula read whatever there is.</summary>
    private sealed class Pausing(Func<bool> pause) : IReadWatcher
    {
        public bool IsInterrupted => pause();

        public void Reads(int sheet, CellRange range)
        {
        }
    }

    /// <summary>Ends a formula that reads a value which is not known to be the right one.</summary>
    private sealed class CurrentOnly(Calculator owner, Func<bool> pause, bool allWait) : IReadWatcher
    {
        public bool HasReadOld { get; private set; }

        public bool IsInterrupted => HasReadOld || pause();

        public void Reads(int sheet, CellRange range) => HasReadOld |= owner.CanBeOld(sheet, range, allWait);
    }

    private bool CanBeOld(int sheet, CellRange range, bool allWait)
    {
        var worksheet = workbook.Sheets[sheet];
        if (!worksheet.IsLoaded || _waiting.Any(sheet, range) || HasStale(sheet, range) || HasUntoldIn(sheet, range))
        {
            return true;
        }

        // Before the formulas were read nobody knows which ones a change has reached, or one that has no value yet.
        return (allWait || (!IsPrepared && (_hasChanged || LacksValues()))) && MayHoldResult(sheet, range);
    }

    // Whether a formula fills a cell of the range. More cells than a few are not looked at: they may when the sheet has formulas.
    private bool MayHoldResult(int sheet, CellRange range)
    {
        const int Few = 64;
        var worksheet = workbook.Sheets[sheet];
        if (worksheet.Formulas.Count == 0)
        {
            return false;
        }

        if ((range.Last.Row - range.First.Row + 1L) * (range.Last.Col - range.First.Col + 1) > Few)
        {
            return true;
        }

        for (var row = range.First.Row; row <= range.Last.Row; row++)
        {
            for (var col = range.First.Col; col <= range.Last.Col; col++)
            {
                var at = new CellRef(row, col);
                if (IsPrepared ? worksheet.Cells.Formula(row, col) >= 0 || _filled.Keys(sheet, OneCell(at)).Count > 0 : IsResult(sheet, at))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>For tests: how many sheets were gone through for a formula without a value.</summary>
    internal int ValueSearches { get; private set; }

    // Whether a sheet that is there has a formula without a value. Each is gone through once, also the one that has: only a calculation gives a formula its value, and
    // that begins with the formulas read.
    private bool LacksValues()
    {
        if (_lacksValues)
        {
            return true;
        }

        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.IsLoaded && sheet.Formulas.Count > 0 && !_valued.Contains(sheet.Index))
            {
                ValueSearches++;
                if (LacksValue(sheet.Cells))
                {
                    _lacksValues = true;
                    return true;
                }

                _valued.Add(sheet.Index);
            }
        }

        return false;

        static bool LacksValue(CellStore cells)
        {
            for (var col = 0; col < cells.ColumnCount; col++)
            {
                for (var row = 0; row < cells.RowCount; row += CellBlock.Rows)
                {
                    if (cells.BlockAt(row, col) is not { Formulas: { } formulas } block)
                    {
                        continue;
                    }

                    for (var i = 0; i < formulas.Length; i++)
                    {
                        if (block.Kinds[i] == (byte)CellKind.Empty && block.FormulaAt(i) >= 0)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
