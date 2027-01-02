using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What the value of a cell with a formula is worth.</summary>
public enum CellState
{
    /// <summary>The value belongs to the formula and what it reads, as far as is known: that of a file counts until something it reads changes.</summary>
    Current,

    /// <summary>It is calculated by the next <see cref="Calculator.Run"/>.</summary>
    Waiting,

    /// <summary>The formula cannot be calculated; its value is the one of the file, which did not ask for a calculation, and nothing it reads has changed since.</summary>
    NotSupported,

    /// <summary>The value does not belong to what the formula reads now: it cannot be calculated, or it was calculated from such a value. Also of one that such a value led into a circle.</summary>
    Stale,

    /// <summary>The formula reads itself, directly or through others. Its value is 0, or the one it had in a workbook with iterative calculation.</summary>
    Cycle,
}

/// <summary>
/// Keeps the results of the formulas of a workbook. It starts from the values of the file and calculates only what a change reaches; the results are those of a full
/// calculation. One that asks for a full calculation when it is opened gets it with the first <see cref="Run"/>, and each sheet that is loaded later with the next;
/// what cannot be calculated is <see cref="CellState.Stale"/> there. Whoever changes the workbook says so with <see cref="CellsChanged"/> or <see cref="Reset"/> and
/// calls <see cref="Run"/> then; the names, the tables of loaded sheets and the list of sheets have to be there when it is made. One thread uses it, the one that uses
/// the workbook. A data table keeps its values and is <see cref="CellState.Stale"/> after a change. What a formula spills into may be merged or become a table: that is
/// a change of those cells too.
/// </summary>
public sealed partial class Calculator(Workbook workbook, CalcOptions options)
{
    /// <summary>How many rows <see cref="Prepare"/> reads before it asks whether to pause.</summary>
    private const int RowsPerCheck = 128;

    private static readonly CellRange s_wholeSheet = new(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1));

    private FormulaEvaluator _evaluator = new(workbook, options);
    private int _failuresBefore;
    private FormulaGraph _graph = new();
    private FormulaRun? _lastRun;

    // The cells to calculate. A cell that reads a waiting one waits too, but for the readers of _unfilled, which are found by the next Run.
    private CellBits _waiting = new();
    private CellBits _unfilled = new();
    private CellBits _stale = new();
    private CellBits _cycles = new();

    // The formulas that every change reaches: those that are calculated, and those that are stale from then on, which are reached once: they cannot be calculated, or read
    // a sheet with formulas that nobody knows.
    private readonly CellBits _volatile = new();
    private readonly CellBits _blind = new();

    // Array formulas: of one cell, and those that fill others or may do so.
    private readonly CellBits _arrays = new();
    private readonly CellBits _ranged = new();
    private readonly Dictionary<Cell, ArrayCells> _ranges = [];

    // A full calculation until its end: the waiting cells that a change has reached (null when there is none, and all have been), those that got another value without
    // that, the arrays that have such a cell or another range, by their first cell, and the formulas without a result, whose values count unless something they read is
    // among these.
    private CellBits? _edited;
    private CellBits _moved = new();
    private CellBits _movedArrays = new();
    private CellBits _undecided = new();

    // The ranges of the array formulas of all sheets while the formulas are not read, for the state of the cells they fill. Null when no one has asked.
    private RangeIndex? _unreadArrays;

    // Where Prepare is, and what it does at its end.
    private readonly List<(SheetId Sheet, CellRange Range)> _changes = [];
    private readonly List<FormulaCells> _named = [];
    private (SheetId Sheet, int Col, int Row) _next;
    private bool _marksAll;

    // The sheets whose formulas the file wants to have calculated and that were not there yet: all at first, those that are loaded later at the end.
    private readonly HashSet<SheetId> _uncalculated = workbook.Calc.AsksForCalculation ? [.. workbook.Sheets.Select(sheet => sheet.Id)] : [];

    // The sheets in which every formula has a value, while the formulas are not read: what is found out by looking at them all.
    private readonly HashSet<SheetId> _valued = [];

    // Whether one has a formula without a value, found out in the same way: until the formulas are read, or something is changed.
    private bool _lacksValues;

    // What the names meant when the formulas were read last, and those that mean something else since then.
    private WorkbookNames _names = new(workbook);
    private readonly HashSet<string> _changedNames = new(StringComparer.OrdinalIgnoreCase);

    // Whether there was a change at all, whether the volatile formulas have to follow one, and whether a Run was paused and nothing has changed since.
    private bool _hasChanged = workbook.Calc.AsksForCalculation;
    private bool _isDue = workbook.Calc.AsksForCalculation;
    private bool _isRunning;

    // Whether a sheet has formulas that are not known here, so that any change may reach them, and whether that is one that can still be loaded. What has changed
    // meanwhile is kept for the formulas of that one: ranges, and cells that were reached or got another result. The last are the formulas that could not read its cells.
    private bool _hasUnread;
    private bool _lacksSheet;
    private readonly HashSet<SheetId> _unloadable = [];
    private readonly HashSet<(SheetId Sheet, CellRange Range)> _missedRanges = [];
    private CellBits _missedResults = new();
    private CellBits _lacking = new();

    private readonly Stack<(SheetId Sheet, CellRange Range)> _spread = new();
    private readonly List<FormulaCells> _found = [];
    private readonly List<FormulaCells> _added = [];

    /// <summary>
    /// Whether the formulas have been read. Before that it is not known which of them a change has reached, so after one <see cref="StateOf"/> says of all that they wait.
    /// </summary>
    public bool IsPrepared { get; private set; }

    /// <summary>
    /// The number of formulas the next <see cref="Run"/> calculates, without the volatile ones and what reads these. Before <see cref="Prepare"/> only those that are
    /// known.
    /// </summary>
    public long WaitingCells => _waiting.Count - _filledWaiting.Count;

    /// <summary>The number of cells whose value is not the one Excel would show: stale ones and those of a circular reference.</summary>
    public int NotCurrentCells => (int)Math.Min(int.MaxValue, _stale.Count + _cycles.Count);

    /// <summary>Those of <see cref="NotCurrentCells"/> with a former value, because they cannot be calculated or go by a cell that cannot. One of a circular reference has the value 0, as in Excel.</summary>
    public int StaleCells => (int)Math.Min(int.MaxValue, _stale.Count);

    /// <summary>Whether every formula has the value it should have, so that no program needs to calculate when it opens the saved file.</summary>
    public bool CachedValuesAreCurrent =>
        IsPrepared && _edited is null && _waiting.Count + _placed.Count == 0 && NotCurrentCells == 0 && !HasDue
        && !(_hasMovedRanges && _volatile.Count > 0) && !HasUnknown;

    // Whether formulas have to follow a change that are not among those that wait yet.
    private bool HasDue => _isDue && _volatile.Count + _blind.Count > 0;

    /// <summary>
    /// Whether values may be old of which nobody can say it, because something has changed and a sheet is not loaded or has cells whose formulas were lost. It is found
    /// out by <see cref="Prepare"/>. The formulas that read such a sheet are <see cref="CellState.Stale"/> then, one that is still to be loaded excepted
    /// (<see cref="CannotLoad"/>); a cell whose formula was lost looks like one that never had any.
    /// </summary>
    public bool HasUnknown => _hasChanged && _hasUnread;

    /// <summary>
    /// Says that a sheet can never be loaded, whose formulas any change may reach: what reads the sheet is <see cref="CellState.Stale"/> after a change. It is a
    /// <see cref="Reset"/> too, the first time.
    /// </summary>
    public void CannotLoad(SheetId sheet)
    {
        _ = workbook.Sheet(sheet);
        if (_unloadable.Add(sheet))
        {
            Reset();
        }
    }

    /// <summary>How often a formula was calculated, those that had to wait for another cell included.</summary>
    internal long Evaluations { get; private set; }

    /// <summary>
    /// How often the calculation of a formula ended in an exception that nobody expected, since the calculator was made. Its cell is <see cref="CellState.Stale"/>, so no
    /// value is wrong, but each is a fault of the engine: tests and tools fail when there is one.
    /// </summary>
    public int Failures => _failuresBefore + _evaluator.Failures;

    /// <summary>
    /// Reads the formulas of the sheets that are loaded, without changing a value. When <paramref name="pause"/> gives true it stops and goes on there the next time;
    /// true at the end. Nothing waits then but formulas without a value, what was changed meanwhile, and everything when the file asks for a full calculation.
    /// </summary>
    public bool Prepare(Func<bool> pause)
    {
        ArgumentNullException.ThrowIfNull(pause);
        if (IsPrepared)
        {
            return true;
        }

        // Before the first formula is read, which can be one that reads the last sheet.
        foreach (var sheet in workbook.Sheets)
        {
            _lacksSheet |= IsLacking(sheet);
            _hasUnread |= IsLacking(sheet) || IsUnknown(sheet);
        }

        // By their ids and not by their places, so that it goes on with the same sheet after a pause.
        for (; _next.Sheet.Value <= workbook.LastId.Value; _next = (new SheetId(_next.Sheet.Value + 1), 0, 0))
        {
            if (!workbook.TrySheet(_next.Sheet, out var sheet))
            {
                continue;
            }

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

        // Here and not in the first formula that compares texts, which an edit would wait for.
        if (_graph.RunCount > 0)
        {
            ExcelText.Prepare(options.Culture);
        }

        IsPrepared = true;
        (_unreadArrays, _lacksValues) = (null, false);
        foreach (var (sheet, range) in _changes)
        {
            SpreadLostArrays(sheet, range);
            Apply(sheet, range);
            Miss(sheet, range);
        }

        CatchUp();

        foreach (var (cell, range) in _lostDoubts)
        {
            _named.Add(new FormulaCells(cell.Sheet, cell.At.Col, cell.At.Row, cell.At.Row));
            _spread.Push((cell.Sheet, range));
        }

        _lostDoubts.Clear();

        // Some of these may have been taken out by a change.
        var formulas = new List<FormulaCells>();
        _named.ForEach(cells => _graph.FormulasIn(cells.Sheet, RangeOf(cells), formulas));
        formulas.ForEach(Mark);
        Spread();
        _changes.Clear();
        _named.Clear();
        var loaded = _uncalculated.Where(id => workbook.TrySheet(id, out var sheet) && !IsLacking(sheet)).ToList();
        _uncalculated.ExceptWith(loaded);
        _returned.RemoveWhere(id => !workbook.TrySheet(id, out var sheet) || !IsLacking(sheet));
        if (_marksAll)
        {
            _marksAll = false;
            WaitForAll();
        }

        // Not one of the values of these counts, as if a change had reached them all: a file asks for the calculation also because one that cannot be calculated is old.
        var wanted = new List<FormulaCells>();
        loaded.ForEach(sheet => _graph.FormulasIn(sheet, s_wholeSheet, wanted));
        wanted.ForEach(Mark);
        Spread();
        return true;
    }

    /// <summary>
    /// Says that values or formulas of a range were changed, after it was done. The formulas there and all that read the range, directly or through others, wait then.
    /// For rows that were hidden or shown it is to be called with their cells, because SUBTOTAL leaves hidden ones out.
    /// </summary>
    public void CellsChanged(SheetId sheet, CellRange range)
    {
        _ = workbook.Sheet(sheet);
        if (!s_wholeSheet.Contains(range.First) || !s_wholeSheet.Contains(range.Last))
        {
            throw new ArgumentOutOfRangeException(nameof(range), "The range is not on a sheet.");
        }

        Change();
        if (IsPrepared)
        {
            Apply(sheet, range);
            Miss(sheet, range);
        }
        else
        {
            _changes.Add((sheet, range));
        }
    }

    /// <summary>
    /// Says that names, tables or the list of sheets have changed, or that a sheet was loaded: the formulas are to be read again. What waits goes on to wait. The
    /// formulas with a name that means something else now wait then too, and those of a loaded sheet that an earlier change reaches. To load a sheet is no change
    /// itself; all its formulas wait only when the file asks for a full calculation.
    /// </summary>
    public void Reset()
    {
        var names = new WorkbookNames(workbook);
        _hasChanged |= names.AddChanges(_names, _changedNames);
        _names = names;
        Stop();

        // The volatile formulas of a sheet that was loaded follow the changes before.
        _isDue |= _hasChanged;
        _failuresBefore += _evaluator.Failures;
        (_evaluator, _graph) = (new FormulaEvaluator(workbook, options), new FormulaGraph());
        _volatile.Clear();
        _blind.Clear();
        _arrays.Clear();
        foreach (var array in _ranges.Values)
        {
            Release(array);
            if (array.IsDoubtful)
            {
                _lostDoubts.Add((array.Cell, array.Wanted ?? array.Range));
            }
        }

        _ranged.Clear();
        _ranges.Clear();
        FollowSheets();
        (_tracked, _used) = (0, null);
        (_filled, _wanted, _doubted, _doubts) = (new RangeIndex(), new RangeIndex(), new RangeIndex(), 0);
        _named.Clear();
        _next = default;

        // A full calculation that has not ended takes in a sheet that was loaded, and begins again for that.
        _marksAll |= _lacksSheet && _edited is not null;
        (_hasUnread, _lacksSheet) = (false, false);
        IsPrepared = false;
        (_unreadArrays, _lacksValues) = (null, false);
    }

    /// <summary>
    /// Makes every formula wait. One that cannot be calculated keeps its value and what it is worth, unless something that it reads gets another value.
    /// </summary>
    public void MarkAll()
    {
        Change();
        _asksDoubts = true;
        if (IsPrepared)
        {
            WaitForAll();
        }
        else
        {
            _marksAll = true;
        }
    }

    /// <summary>
    /// Lets the next <see cref="Run"/> calculate the formulas whose results can change without a cell that changes, such as NOW, and what reads them, as it does after an
    /// edit. For who asks for a calculation by hand.
    /// </summary>
    public void Renew() => Change();

    /// <summary>
    /// Lets the formulas wait now that every change reaches, such as INDIRECT and NOW, and what reads them. The next <see cref="Run"/> does it by itself; this is for who
    /// calculates only when the user asks, and has to know until then what is not up to date. It costs what there is of them after a change, and nothing a second time.
    /// </summary>
    public void FindWaiting()
    {
        if (IsPrepared && HasDue)
        {
            MarkDue();
            Spread();
        }
    }

    /// <summary>
    /// The cells of a range whose value is not what it should be, each with its state: <see cref="CellState.Waiting"/>, <see cref="CellState.Stale"/> or
    /// <see cref="CellState.Cycle"/>, as <see cref="StateOf"/> says it. It costs what there is of them, and next to nothing when there is none in the workbook.
    /// </summary>
    /// <param name="sheet">The sheet of the range.</param>
    /// <param name="range">The cells that are asked for.</param>
    /// <param name="allWait">
    /// Whether every formula of the range that is current as far as is known is said to wait: for a caller that has sheets still to load, whose formulas a change can have
    /// reached, and through them any other.
    /// </param>
    public IReadOnlyDictionary<CellRef, CellState> NotCurrentIn(SheetId sheet, CellRange range, bool allWait = false)
    {
        _ = workbook.Sheet(sheet);
        var found = new Dictionary<CellRef, CellState>();
        if (!HasNotCurrent && !allWait)
        {
            return found;
        }

        FindWaiting();
        foreach (var cells in (ReadOnlySpan<CellBits>)[_waiting, _cycles, _stale])
        {
            foreach (var at in cells.In(sheet, range))
            {
                AddState(at);
            }
        }

        // Cells that arrays fill, or want to, of which not each one is noted.
        var filled = (_largeStale.Count > 0 ? _largeStaleRanges.Keys(sheet, range).Select(at => SpillOf(sheet, at)) : [])
            .Concat(_doubts > 0 ? _doubted.Keys(sheet, range).Select(at => _ranges.TryGetValue(new Cell(sheet, at), out var array) ? array.Wanted ?? array.Range : (CellRange?)null) : []);
        foreach (var part in filled.OfType<CellRange>().ToList())
        {
            AddStates(part);
        }

        if (allWait || (!IsPrepared && _hasChanged))
        {
            // Which ones the change reaches is not known yet.
            var cells = workbook.Sheet(sheet).Cells;
            for (var col = range.First.Col; col <= Math.Min(range.Last.Col, cells.ColumnCount - 1); col++)
            {
                for (var row = range.First.Row; row <= Math.Min(range.Last.Row, cells.RowCount - 1); row++)
                {
                    if (cells.BlockAt(row, col) is not { Formulas: not null } block)
                    {
                        row |= CellBlock.Mask;
                    }
                    else if (block.FormulaAt(row & CellBlock.Mask) >= 0)
                    {
                        AddState(new CellRef(row, col), isResult: true);
                    }
                }
            }

            foreach (var (_, results) in workbook.Sheet(sheet).ArrayRanges())
            {
                AddStates(results, areResults: true);
            }
        }

        return found;

        void AddStates(CellRange part, bool areResults = false)
        {
            for (var row = Math.Max(part.First.Row, range.First.Row); row <= Math.Min(part.Last.Row, range.Last.Row); row++)
            {
                for (var col = Math.Max(part.First.Col, range.First.Col); col <= Math.Min(part.Last.Col, range.Last.Col); col++)
                {
                    AddState(new CellRef(row, col), areResults);
                }
            }
        }

        void AddState(CellRef at, bool isResult = false)
        {
            if (!found.ContainsKey(at) && StateOf(sheet, at) is var state)
            {
                if (state is CellState.Waiting or CellState.Stale or CellState.Cycle)
                {
                    found.Add(at, state);
                }
                else if (isResult && allWait)
                {
                    found.Add(at, CellState.Waiting);
                }
            }
        }
    }

    /// <summary>Whether <see cref="NotCurrentIn"/> can find anything anywhere. False says that every value of the workbook is what it should be as far as is known.</summary>
    public bool HasNotCurrent => _waiting.Count + _cycles.Count + _stale.Count + _largeStale.Count + _doubts > 0 || HasDue || (!IsPrepared && _hasChanged);

    /// <summary>
    /// Whether a range can have old values that no state calls old, for who gives values away without their formulas. After any change these are all of a sheet with lost
    /// formulas, as a result there looks like a value that was typed; and with iterative calculation those of a <see cref="CellState.Cycle"/>, which stay what they were.
    /// </summary>
    public bool HasUntoldIn(SheetId sheet, CellRange range)
    {
        var worksheet = workbook.Sheet(sheet);
        return (_hasChanged && worksheet.HasLostFormulas) || (_isIterative && _cycles.Any(sheet, range));
    }

    /// <summary>
    /// What the value of a cell is worth; <see cref="CellState.Current"/> for one without a formula. After a change every formula waits until <see cref="Prepare"/> has
    /// found the ones that the change reaches.
    /// </summary>
    public CellState StateOf(SheetId sheet, CellRef at)
    {
        FindWaiting();
        return _waiting.Contains(sheet, at) ? CellState.Waiting
            : _cycles.Contains(sheet, at) ? CellState.Cycle
            : HasStale(sheet, OneCell(at)) ? CellState.Stale
            : !IsPrepared && _hasChanged && IsResult(sheet, at) ? CellState.Waiting
            : ReasonOf(sheet, at) != NotSupported.None ? CellState.NotSupported
            : CellState.Current;
    }

    /// <summary>
    /// Why the formula of a cell can never be calculated, from its text alone. It is None for a <see cref="CellState.Stale"/> cell that only reads another one, or
    /// whose formula meets something at the values it reads now that Sheets does not calculate.
    /// </summary>
    public NotSupported ReasonOf(SheetId sheet, CellRef at)
    {
        if (_graph.TreeAt(sheet, at) is { } tree)
        {
            return tree.NotSupported;
        }

        // Before the formulas were read the text of this one tells as much.
        if (!IsPrepared && workbook.Sheet(sheet).Cells.Formula(at.Row, at.Col) is >= 0 and var id)
        {
            return _evaluator.Trees.OfFormula(sheet, id).NotSupported;
        }

        // A cell that an array formula fills has no other reason than that one.
        return _filled.Keys(sheet, OneCell(at)).Select(anchor => _graph.TreeAt(sheet, anchor)?.NotSupported ?? NotSupported.None).FirstOrDefault();
    }

    /// <summary>
    /// What a formula in its file form, without "=", gives in a cell, from the values the cells have now: one value, or the rows and columns of an array formula.
    /// Nothing is written. One that cannot be calculated gives #NAME?.
    /// </summary>
    public CellValue[,] Evaluate(SheetId sheet, CellRef at, string formula, bool isArray) => _evaluator.Evaluate(sheet, at, formula, isArray);

    // Whether a cell has a formula or is filled by one, while these are not read yet: from the sheet itself.
    private bool IsResult(SheetId sheet, CellRef at)
    {
        if (workbook.Sheet(sheet).Cells.Formula(at.Row, at.Col) >= 0)
        {
            return true;
        }

        if (_unreadArrays is null)
        {
            _unreadArrays = new RangeIndex();
            foreach (var each in workbook.Sheets)
            {
                foreach (var (id, range) in each.ArrayRanges())
                {
                    if (range.First != range.Last)
                    {
                        _unreadArrays.Set(each.Id, each.Formulas.At(id).Anchor, range);
                    }
                }
            }
        }

        return _unreadArrays.Keys(sheet, OneCell(at)).Count > 0;
    }

    private static CellRange RangeOf(FormulaCells cells) => new(new CellRef(cells.FirstRow, cells.Col), new CellRef(cells.LastRow, cells.Col));

    private void Change()
    {
        // What waits already is not marked again, so a formula in doubt would not hear of it.
        _asksDoubts |= _isRunning;
        (_hasChanged, _isDue, _used) = (true, true, null);
        (_unreadArrays, _lacksValues) = (null, false);
        Stop();
    }

    private void Stop()
    {
        _isRunning = false;
        _lastRun = null;
        DropWalk();
        EndRounds();
    }

    private bool IsLacking(Worksheet sheet) => !sheet.IsLoaded && sheet.Kind == SheetKind.Cells && !_unloadable.Contains(sheet.Id);

    // Whether a change can have reached cells of a sheet without a way to know it, now and later.
    private bool IsUnknown(Worksheet sheet) => sheet.HasLostFormulas || (!sheet.IsLoaded && _unloadable.Contains(sheet.Id));

    // Whether a sheet can have old values without a formula to say so.
    private bool MayBeOld(SheetId sheet) => _hasChanged && _hasUnread && workbook.Sheet(sheet).HasLostFormulas;

    private void Miss(SheetId sheet, CellRange range)
    {
        if (_lacksSheet)
        {
            _missedRanges.Add((sheet, range));
        }
    }

    // What changed while a sheet was not loaded reaches the formulas of the sheets that are there now. The others are reached a second time, which costs time only.
    private void CatchUp()
    {
        foreach (var missed in _missedRanges)
        {
            _spread.Push(missed);
        }

        foreach (var cells in _missedResults.Pieces())
        {
            _spread.Push((cells.Sheet, RangeOf(cells)));
        }

        foreach (var cells in _lacking.Pieces())
        {
            for (var row = cells.FirstRow; row <= cells.LastRow; row++)
            {
                var cell = new Cell(cells.Sheet, new CellRef(row, cells.Col));
                if (!ReadsLacking(cell))
                {
                    _lacking.Remove(cell.Sheet, cell.At);
                    if (TreeOf(cell) is not null)
                    {
                        Mark(cells with { FirstRow = row, LastRow = row });
                    }
                }
            }
        }

        if (!_lacksSheet)
        {
            _missedRanges.Clear();
            _missedResults.Clear();
            _changedNames.Clear();
        }
    }

    // Whether the formula of a cell has a reference to a sheet that is not loaded.
    private bool ReadsLacking(Cell cell)
    {
        foreach (var reference in TreeOf(cell)?.References ?? [])
        {
            if (reference.TryResolve(cell.Sheet, cell.At, out var sheet, out _) && IsLacking(workbook.Sheet(sheet)))
            {
                return true;
            }
        }

        return false;
    }

    // Reads the formulas of a range again and marks them and what reads the range.
    private void Apply(SheetId sheet, CellRange range)
    {
        // The arrays there, and those whose results or wanted cells are.
        var filling = _filled.Keys(sheet, range).Where(anchor => !range.Contains(anchor)).ToList();
        var wanting = _wanted.Keys(sheet, range).Where(anchor => !range.Contains(anchor)).ToList();
        foreach (var anchor in _ranged.In(sheet, range).ToList().Concat(filling))
        {
            ForgetArray(sheet, anchor);
        }

        _graph.Remove(sheet, range);
        foreach (var cells in (ReadOnlySpan<CellBits?>)[_waiting, _unfilled, _stale, _cycles, _volatile, _blind, _arrays, _ranged, _edited, _moved, _movedArrays, _undecided, _lacking, _entered])
        {
            cells?.RemoveRange(sheet, range);
        }

        var worksheet = workbook.Sheet(sheet);
        for (var col = range.First.Col; worksheet.IsLoaded && col <= Math.Min(range.Last.Col, worksheet.Cells.ColumnCount - 1); col++)
        {
            ReadFormulas(sheet, col, range.First.Row, Math.Min(range.Last.Row, worksheet.Cells.RowCount - 1));
        }

        filling.ForEach(anchor => ReadFormulas(sheet, anchor.Col, anchor.Row, anchor.Row));
        var formulas = new List<FormulaCells>();
        _graph.FormulasIn(sheet, range, formulas);
        filling.Concat(wanting).ToList().ForEach(anchor => _graph.FormulasIn(sheet, OneCell(anchor), formulas));
        formulas.ForEach(Mark);
        _spread.Push((sheet, range));
        Spread();
    }

    private void ReadFormulas(SheetId sheet, int col, int first, int last)
    {
        var worksheet = workbook.Sheet(sheet);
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
            var array = worksheet.Formulas.At(id).More is { Kind: FormulaKind.Array or FormulaKind.DataTable } more ? AddArray(sheet, at, more) : null;
            if (block!.Kinds[index] == (byte)CellKind.Empty || (array is { HasOthers: true } && HasEmptyCell(worksheet, array.Range)))
            {
                _waiting.Add(sheet, at);
                _unfilled.Add(sheet, at);
            }

            if (array is { CanCalculate: true } && _waiting.Contains(sheet, at))
            {
                WaitWith(array);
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
        else if (_hasUnread && tree.References.Any(reference => IsUnknown(workbook.Sheet(reference.Sheet == SheetId.None ? cells.Sheet : reference.Sheet))))
        {
            _blind.AddRows(cells, null);
        }

        if (!IsPrepared && (_returned.Contains(cells.Sheet) || (_changedNames.Count > 0 && tree.Names.Any(_changedNames.Contains))))
        {
            _named.Add(cells);
        }
    }

    // An array that was taken out before Prepare came to it: its results went with it. The formula itself stays in the table of the sheet.
    private void SpreadLostArrays(SheetId sheet, CellRange range)
    {
        var worksheet = workbook.Sheet(sheet);
        foreach (var id in worksheet.Formulas.Ranged)
        {
            ref readonly var formula = ref worksheet.Formulas.At(id);
            if (range.Contains(formula.Anchor) && formula.More!.Range is { } results && worksheet.Cells.Formula(formula.Anchor.Row, formula.Anchor.Col) != id)
            {
                ForgetArray(sheet, formula.Anchor);
                ForgetStates(new Cell(sheet, formula.Anchor), results);
                Miss(sheet, results);
                _spread.Push((sheet, results));
            }
        }
    }

    private void WaitForAll()
    {
        if (_edited is null)
        {
            _edited = _waiting.Clone();
            _filledWaiting.Pieces().ForEach(cells => _edited.RemoveRange(cells.Sheet, RangeOf(cells)));
        }

        var formulas = new List<FormulaCells>();
        foreach (var sheet in workbook.Sheets)
        {
            _graph.FormulasIn(sheet.Id, s_wholeSheet, formulas);
        }

        formulas.ForEach(cells => _waiting.AddRows(cells, null));
        foreach (var array in _ranges.Values.Where(array => array.CanCalculate && _waiting.Contains(array.Cell.Sheet, array.Cell.At)))
        {
            WaitWith(array);
        }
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

            Reach(added);
        }
    }

    // Goes on from formulas that wait now to what reads them.
    private void Reach(FormulaCells cells)
    {
        _spread.Push((cells.Sheet, RangeOf(cells)));
        if (_lacksSheet)
        {
            // It may wait still when the sheet comes, and is not gone through again then.
            _missedResults.AddRows(cells, null);
        }

        foreach (var anchor in _ranged.In(cells.Sheet, RangeOf(cells)))
        {
            var array = _ranges[new Cell(cells.Sheet, anchor)];
            if (!array.HasOthers)
            {
                continue;
            }

            if (array.CanCalculate)
            {
                WaitWith(array);
            }
            else
            {
                MarkStale(array);
            }

            Miss(cells.Sheet, array.Range);
            _spread.Push((cells.Sheet, array.Range));
        }
    }

    // Step by step to the formulas that read what has changed, those that read these, and so on. Each piece of cells is gone through once.
    private void Spread()
    {
        do
        {
            while (_spread.TryPop(out var changed))
            {
                _found.Clear();
                _graph.Dependents(changed.Sheet, changed.Range, _found);
                foreach (var cells in _found)
                {
                    Mark(cells);
                }

                if (_doubts > 0)
                {
                    AskDoubtful(changed.Sheet, changed.Range);
                }
            }

            _toMark.ForEach(Mark);
            _toMark.Clear();
        }
        while (_spread.Count > 0);
    }
}
