using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What the value of a cell with a formula is worth.</summary>
public enum CellState
{
    /// <summary>The value belongs to the formula and what it reads, as far as is known: that of a file counts until something it reads changes.</summary>
    Current,

    /// <summary>It is calculated by the next <see cref="Calculator.Run"/>.</summary>
    Waiting,

    /// <summary>The formula cannot be calculated; its value is the one of the file, and nothing it reads has changed since.</summary>
    NotSupported,

    /// <summary>The value does not belong to what the formula reads now: it cannot be calculated, or it was calculated from such a value.</summary>
    Stale,

    /// <summary>The formula reads itself, directly or through others. Its value is 0, or the one it had in a workbook with iterative calculation.</summary>
    Cycle,
}

/// <summary>
/// Keeps the results of the formulas of a workbook. It starts from the values of the file and calculates only what a change reaches; the results are those of a full
/// calculation. Whoever changes the workbook says so with <see cref="CellsChanged"/> or <see cref="Reset"/> and calls <see cref="Run"/> then. One thread uses it, the
/// one that uses the workbook. Array formulas of several cells and those that spill keep their values for now and are <see cref="CellState.Stale"/> after a change.
/// </summary>
public sealed partial class Calculator(Workbook workbook, CalcOptions options)
{
    /// <summary>How many rows <see cref="Prepare"/> reads before it asks whether to pause.</summary>
    private const int RowsPerCheck = 128;

    private static readonly CellRange s_wholeSheet = new(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1));

    private FormulaEvaluator _evaluator = new(workbook, options);
    private FormulaGraph _graph = new();
    private FormulaRun? _lastRun;

    // The cells to calculate. A cell that reads a waiting one waits too, but for the readers of _unfilled, which are found by the next Run.
    private CellBits _waiting = new();
    private readonly CellBits _unfilled = new();
    private readonly CellBits _stale = new();
    private readonly CellBits _cycles = new();

    // The formulas that every change reaches: those that are calculated, and those that cannot be, which are reached once and are stale from then on.
    private readonly CellBits _volatile = new();
    private readonly CellBits _blind = new();

    // Array formulas: of one cell, and those with other cells for their results.
    private readonly CellBits _arrays = new();
    private readonly CellBits _ranged = new();
    private readonly Dictionary<(int Sheet, CellRef Anchor), CellRange> _ranges = [];

    // A full calculation: the waiting cells that a change has reached (null when all have been), those that got another value without that, and the formulas without a
    // result, whose values count unless something they read is among these.
    private CellBits? _edited;
    private readonly CellBits _moved = new();
    private readonly CellBits _undecided = new();

    // Where Prepare is, and what it does at its end.
    private readonly List<(int Sheet, CellRange Range)> _changes = [];
    private readonly List<FormulaCells> _named = [];
    private (int Sheet, int Col, int Row) _next;
    private bool _marksAll;
    private bool _namesChanged;

    // Whether there was a change at all, whether the volatile formulas have to follow one, and whether a Run was paused and nothing has changed since.
    private bool _hasChanged;
    private bool _isDue;
    private bool _isRunning;

    // Whether a sheet has formulas that are not known here: any change may reach them.
    private bool _hasUnread;

    private readonly Stack<(int Sheet, CellRange Range)> _spread = new();
    private readonly List<FormulaCells> _found = [];
    private readonly List<FormulaCells> _added = [];

    /// <summary>Whether the formulas have been read. Before that only what waits from before is known.</summary>
    public bool IsPrepared { get; private set; }

    /// <summary>The number of cells the next <see cref="Run"/> calculates, without the volatile ones and what reads these.</summary>
    public long WaitingCells => _waiting.Count;

    /// <summary>The number of cells whose value is not the one Excel would show: stale ones and those of a circular reference.</summary>
    public int NotCurrentCells => (int)Math.Min(int.MaxValue, _stale.Count + _cycles.Count);

    /// <summary>Whether every formula has the value it should have, so that no program needs to calculate when it opens the saved file.</summary>
    public bool CachedValuesAreCurrent =>
        IsPrepared && _waiting.Count == 0 && NotCurrentCells == 0 && !(_isDue && _volatile.Count + _blind.Count > 0) && !(_hasChanged && _hasUnread);

    /// <summary>How often a formula was calculated, those that had to wait for another cell included.</summary>
    internal long Evaluations { get; private set; }

    /// <summary>
    /// Reads the formulas of the sheets that are loaded, without changing a value. When <paramref name="pause"/> gives true it stops and goes on there the next time;
    /// true at the end. Nothing waits then but formulas without a value and what was changed meanwhile.
    /// </summary>
    public bool Prepare(Func<bool> pause)
    {
        ArgumentNullException.ThrowIfNull(pause);
        if (IsPrepared)
        {
            return true;
        }

        for (; _next.Sheet < workbook.Sheets.Count; _next = (_next.Sheet + 1, 0, 0))
        {
            var sheet = workbook.Sheets[_next.Sheet];
            _hasUnread |= sheet.HasLostFormulas || (!sheet.IsLoaded && sheet.Kind == SheetKind.Cells);
            for (; sheet.IsLoaded && _next.Col < sheet.Cells.ColumnCount; _next = (_next.Sheet, _next.Col + 1, 0))
            {
                while (_next.Row < sheet.Cells.RowCount)
                {
                    if (sheet.Cells.BlockAt(_next.Row, _next.Col)?.Formulas is null)
                    {
                        _next.Row = (_next.Row | CellBlock.Mask) + 1;
                        continue;
                    }

                    if (pause())
                    {
                        return false;
                    }

                    ReadFormulas(_next.Sheet, _next.Col, _next.Row, _next.Row + RowsPerCheck - 1);
                    _next.Row += RowsPerCheck;
                }
            }
        }

        IsPrepared = true;
        foreach (var (sheet, range) in _changes)
        {
            SpreadLostArrays(sheet, range);
            Apply(sheet, range);
        }

        if (_namesChanged)
        {
            var formulas = new List<FormulaCells>();
            _named.ForEach(cells => _graph.FormulasIn(cells.Sheet, RangeOf(cells), formulas));
            formulas.ForEach(Mark);
        }

        Spread();
        _changes.Clear();
        _named.Clear();
        _namesChanged = false;
        if (_marksAll)
        {
            _marksAll = false;
            WaitForAll();
        }

        return true;
    }

    /// <summary>
    /// Says that values or formulas of a range were changed, after it was done. The formulas there and all that read the range, directly or through others, wait then.
    /// For rows that were hidden or shown it is to be called with their cells, because SUBTOTAL leaves hidden ones out.
    /// </summary>
    public void CellsChanged(int sheet, CellRange range)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)sheet, (uint)workbook.Sheets.Count, nameof(sheet));
        if (!s_wholeSheet.Contains(range.First) || !s_wholeSheet.Contains(range.Last))
        {
            throw new ArgumentOutOfRangeException(nameof(range), "The range is not on a sheet.");
        }

        Change();
        if (IsPrepared)
        {
            Apply(sheet, range);
        }
        else
        {
            _changes.Add((sheet, range));
        }
    }

    /// <summary>
    /// Says that names, tables or the list of sheets have changed, or that a sheet was loaded: the formulas are to be read again. What waits goes on to wait, and the
    /// formulas with names wait then too. The sheets that were there have to be in their places still.
    /// </summary>
    public void Reset()
    {
        Change();
        if (IsPrepared)
        {
            // A formula that named what was not there does not say so once it is.
            var formulas = AllFormulas();
            _named.AddRange(formulas.Where(cells => _graph.TreeAt(cells.Sheet, new CellRef(cells.FirstRow, cells.Col))!.UsesNames));
        }

        (_evaluator, _graph) = (new FormulaEvaluator(workbook, options), new FormulaGraph());
        _volatile.Clear();
        _blind.Clear();
        _arrays.Clear();
        _ranged.Clear();
        _next = default;
        _hasUnread = false;
        _namesChanged = true;
        IsPrepared = false;
    }

    /// <summary>
    /// Makes every formula wait. One that cannot be calculated keeps its value and what it is worth, unless something that it reads gets another value.
    /// </summary>
    public void MarkAll()
    {
        Change();
        if (IsPrepared)
        {
            WaitForAll();
        }
        else
        {
            _marksAll = true;
        }
    }

    /// <summary>What the value of a cell is worth; <see cref="CellState.Current"/> for one without a formula.</summary>
    public CellState StateOf(int sheet, CellRef at) =>
        _waiting.Contains(sheet, at) ? CellState.Waiting
        : _cycles.Contains(sheet, at) ? CellState.Cycle
        : _stale.Contains(sheet, at) ? CellState.Stale
        : ReasonOf(sheet, at) != NotSupported.None ? CellState.NotSupported
        : CellState.Current;

    /// <summary>
    /// Why the formula of a cell can never be calculated, from its text alone. It is None for a <see cref="CellState.Stale"/> cell that only reads another one, or
    /// whose formula meets something at the values it reads now that Sheets does not calculate.
    /// </summary>
    public NotSupported ReasonOf(int sheet, CellRef at) => _graph.TreeAt(sheet, at)?.NotSupported ?? NotSupported.None;

    /// <summary>
    /// What a formula in its file form, without "=", gives in a cell, from the values the cells have now: one value, or the rows and columns of an array formula.
    /// Nothing is written. One that cannot be calculated gives #NAME?.
    /// </summary>
    public CellValue[,] Evaluate(int sheet, CellRef at, string formula, bool isArray) => _evaluator.Evaluate(sheet, at, formula, isArray);

    private static CellRange RangeOf(FormulaCells cells) => new(new CellRef(cells.FirstRow, cells.Col), new CellRef(cells.LastRow, cells.Col));

    private void Change()
    {
        (_hasChanged, _isDue, _isRunning) = (true, true, false);
        _lastRun = null;
        DropWalk();
    }

    // Reads the formulas of a range again and marks them and what reads the range.
    private void Apply(int sheet, CellRange range)
    {
        if (_ranged.Any(sheet, range))
        {
            foreach (var anchor in _ranged.In(sheet, range).ToList())
            {
                ForgetArray(sheet, anchor);
            }
        }

        _graph.Remove(sheet, range);
        foreach (var cells in (ReadOnlySpan<CellBits?>)[_waiting, _unfilled, _stale, _cycles, _volatile, _blind, _arrays, _ranged, _edited, _moved, _undecided])
        {
            cells?.RemoveRange(sheet, range);
        }

        var worksheet = workbook.Sheets[sheet];
        for (var col = range.First.Col; worksheet.IsLoaded && col <= Math.Min(range.Last.Col, worksheet.Cells.ColumnCount - 1); col++)
        {
            ReadFormulas(sheet, col, range.First.Row, Math.Min(range.Last.Row, worksheet.Cells.RowCount - 1));
        }

        var formulas = new List<FormulaCells>();
        _graph.FormulasIn(sheet, range, formulas);
        formulas.ForEach(Mark);
        _spread.Push((sheet, range));
        Spread();
    }

    private void ReadFormulas(int sheet, int col, int first, int last)
    {
        var worksheet = workbook.Sheets[sheet];
        FormulaTree? tree = null;
        var start = first;
        for (var row = first; row <= last; row++)
        {
            var block = worksheet.Cells.BlockAt(row, col);
            var index = row & CellBlock.Mask;
            var id = block?.FormulaAt(index) ?? -1;
            var next = id < 0 ? null : _evaluator.Trees.OfFormula(sheet, id);
            if (next != tree)
            {
                AddFormulas(new FormulaCells(sheet, col, start, row - 1), tree);
                (tree, start) = (next, row);
            }

            if (id < 0)
            {
                // To the end of a block without formulas.
                row = block?.Formulas is null ? row | CellBlock.Mask : row;
                continue;
            }

            var at = new CellRef(row, col);
            if (worksheet.Formulas.At(id).More is { Kind: FormulaKind.Array or FormulaKind.DataTable } more)
            {
                AddArray(sheet, at, more);
            }

            if (block!.Kinds[index] == (byte)CellKind.Empty)
            {
                _waiting.Add(sheet, at);
                _unfilled.Add(sheet, at);
            }
        }

        AddFormulas(new FormulaCells(sheet, col, start, last), tree);
    }

    private void AddFormulas(FormulaCells cells, FormulaTree? tree)
    {
        if (tree is null)
        {
            return;
        }

        _graph.Add(cells, tree);
        if (tree.IsVolatile)
        {
            (tree.NotSupported == NotSupported.None ? _volatile : _blind).AddRows(cells, null);
        }

        if (tree.UsesNames && !IsPrepared)
        {
            _named.Add(cells);
        }
    }

    private void AddArray(int sheet, CellRef at, FormulaMore formula)
    {
        var range = formula.Range ?? new CellRange(at, at);
        if (formula.Kind == FormulaKind.Array && range.First == range.Last && !workbook.Sheets[sheet].IsDynamicArray(at))
        {
            _arrays.Add(sheet, at);
            return;
        }

        _ranged.Add(sheet, at);
        _ranges[(sheet, at)] = range;
    }

    // An array that was taken out before Prepare came to it: its results went with it. The formula itself stays in the table of the sheet.
    private void SpreadLostArrays(int sheet, CellRange range)
    {
        var worksheet = workbook.Sheets[sheet];
        foreach (var id in worksheet.Formulas.Ranged)
        {
            ref readonly var formula = ref worksheet.Formulas.At(id);
            if (range.Contains(formula.Anchor) && formula.More!.Range is { } results && worksheet.Cells.Formula(formula.Anchor.Row, formula.Anchor.Col) != id)
            {
                ForgetArray(sheet, formula.Anchor);
                _spread.Push((sheet, results));
            }
        }
    }

    // An array whose first cell was changed may be gone with all its results.
    private void ForgetArray(int sheet, CellRef anchor)
    {
        if (_ranges.Remove((sheet, anchor), out var results))
        {
            _ranged.Remove(sheet, anchor);
            _stale.RemoveRange(sheet, results);
            _spread.Push((sheet, results));

            // Cells with a formula of their own do not belong to it.
            var formulas = new List<FormulaCells>();
            _graph.FormulasIn(sheet, results, formulas);
            formulas.ForEach(Mark);
        }
    }

    private void WaitForAll()
    {
        _edited ??= _waiting.Clone();
        foreach (var cells in AllFormulas())
        {
            _waiting.AddRows(cells, null);
        }
    }

    private List<FormulaCells> AllFormulas()
    {
        var formulas = new List<FormulaCells>();
        for (var sheet = 0; sheet < workbook.Sheets.Count; sheet++)
        {
            _graph.FormulasIn(sheet, s_wholeSheet, formulas);
        }

        return formulas;
    }

    // Makes formulas wait whose result may be another one now. What reads them is marked by Spread.
    private void Mark(FormulaCells cells)
    {
        _added.Clear();
        (_edited ?? _waiting).AddRows(cells, _added);
        foreach (var added in _added)
        {
            if (_edited is not null)
            {
                _waiting.AddRows(added, null);
            }

            _spread.Push((added.Sheet, RangeOf(added)));
            if (_ranged.Any(added.Sheet, RangeOf(added)))
            {
                foreach (var anchor in _ranged.In(added.Sheet, RangeOf(added)))
                {
                    // The results of an array have no formula to wait with, so they are stale at once.
                    var results = _ranges[(added.Sheet, anchor)];
                    MarkStale(added.Sheet, results);
                    _spread.Push((added.Sheet, results));
                }
            }
        }
    }

    // Step by step to the formulas that read what has changed, those that read these, and so on. Each piece of cells is gone through once.
    private void Spread()
    {
        while (_spread.TryPop(out var changed))
        {
            _found.Clear();
            _graph.Dependents(changed.Sheet, changed.Range, _found);
            foreach (var cells in _found)
            {
                Mark(cells);
            }
        }
    }

    // Only cells that are there: the range of a file may be as large as the sheet.
    private void MarkStale(int sheet, CellRange range)
    {
        var cells = workbook.Sheets[sheet].Cells;
        var lastRow = Math.Min(range.Last.Row, cells.RowCount - 1);
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, cells.ColumnCount - 1); col++)
        {
            for (var row = range.First.Row; row <= lastRow; row = (row | CellBlock.Mask) + 1)
            {
                if (cells.BlockAt(row, col) is not null)
                {
                    _stale.AddRows(new FormulaCells(sheet, col, row, Math.Min(row | CellBlock.Mask, lastRow)), null);
                }
            }
        }
    }
}
