using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Engine.Support;

internal enum EditKind
{
    Value,
    Formula,
    Emptied,
}

/// <summary>What was typed into a cell: a value, a formula in its file form without "=", or nothing, which empties the cell.</summary>
internal sealed record Edit(int Sheet, CellRef At, CellValue Value, string? Formula = null)
{
    public EditKind Kind => Formula is not null ? EditKind.Formula : Value.Kind == CellKind.Empty ? EditKind.Emptied : EditKind.Value;

    /// <summary>Changes the workbook and says so to its calculator; false when the cell belongs to an array formula, and nothing has changed then.</summary>
    public bool TryApply(Workbook workbook, Calculator calculator)
    {
        var sheet = workbook.Sheets[Sheet];
        if ((Formula is null ? sheet.SetValue(At, Value) : sheet.SetFormula(At, Formula)) == CellChange.PartOfArray)
        {
            return false;
        }

        calculator.CellsChanged(Sheet, new CellRange(At, At));
        return true;
    }
}

/// <summary>What was compared, so that a test can tell that it was not nothing.</summary>
internal sealed class OracleTally
{
    public int Comparisons { get; set; }

    /// <summary>The formulas compared, once for each comparison, and by what their value was worth.</summary>
    public Dictionary<CellState, long> Formulas { get; } = [];

    /// <summary>The spills of more than one cell compared.</summary>
    public long Spills { get; set; }

    /// <summary>How often the calculator said that a file saved now needs no calculation.</summary>
    public int SaidCurrent { get; set; }

    /// <summary>The cells left out: both calculators call them stale, and a formula that cannot be calculated kept another old value.</summary>
    public long KeptValues { get; set; }

    /// <summary>The cells left out of circles in a workbook with iterative calculation: they keep the value they had before the circle was closed.</summary>
    public long KeptInCircles { get; set; }

    /// <summary>The edits that a full calculation of the opened file had to make room for first.</summary>
    public long RoomMade { get; set; }

    public void Add(OracleTally other)
    {
        Comparisons += other.Comparisons;
        Spills += other.Spills;
        SaidCurrent += other.SaidCurrent;
        KeptValues += other.KeptValues;
        KeptInCircles += other.KeptInCircles;
        RoomMade += other.RoomMade;
        foreach (var (state, count) in other.Formulas)
        {
            Formulas[state] = Formulas.GetValueOrDefault(state) + count;
        }
    }

    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Comparisons} comparisons, formulas {string.Join(", ", Formulas.OrderBy(f => f.Key).Select(f => $"{f.Key} {f.Value}"))}, {Spills} spills, current {SaidCurrent}, kept values {KeptValues}, in circles {KeptInCircles}, room made {RoomMade}");
}

/// <summary>
/// Holds a workbook that was calculated change by change against a full calculation. No message has the content of a cell, only its kind.
/// </summary>
internal static class CalculationOracle
{
    private static readonly CalcOptions s_options = new(CultureInfo.InvariantCulture, () => new DateTime(2026, 6, 15, 12, 0, 0));

    public static Calculator NewCalculator(Workbook workbook) => new(workbook, s_options);

    public static void Run(Calculator calculator)
    {
        Assert.True(calculator.Run(() => false));
        Assert.Equal(0, calculator.Failures);
    }

    /// <summary>
    /// Opens the workbook again, makes the same edits, calculates everything, and compares every value (numbers by their bits), every state and every range of an array
    /// formula. Two differences are allowed and counted, both of values that no calculator calls current and that depend on what was there before by design: a formula
    /// that cannot be calculated keeps its last value, and what reads it is stale too; and the cells of a circle keep theirs with iterative calculation.
    /// Not allowed, but no new fault either: a stale spill that cannot be calculated keeps its last range too (the known limit in Calculator.Spills.cs). The seeds in
    /// use do not meet it.
    /// </summary>
    public static void AssertEqualToFull(Workbook incremental, Calculator calculator, Func<Workbook> reopen, IReadOnlyList<Edit> edits, string label, OracleTally tally)
    {
        var full = reopen();
        var fullCalculator = NewCalculator(full);
        Assert.True(fullCalculator.Prepare(() => false));
        foreach (var edit in edits)
        {
            if (!edit.TryApply(full, fullCalculator))
            {
                // An array formula still has the range of the file there. A calculation of the edits before this one takes it back.
                fullCalculator.MarkAll();
                Run(fullCalculator);
                Assert.True(edit.TryApply(full, fullCalculator), $"{label}: {Place(edit.Sheet, edit.At)} belongs to an array formula after a full calculation only.");
                tally.RoomMade++;
            }
        }

        fullCalculator.MarkAll();
        Run(fullCalculator);
        Compare(new Side(full, fullCalculator), new Side(incremental, calculator), label, tally);
    }

    private static void Compare(Side full, Side incremental, string label, OracleTally tally)
    {
        tally.Comparisons++;
        var kept = new HashSet<(int Sheet, CellRef At)>();
        var allCurrent = true;
        Assert.Equal(full.Workbook.Sheets.Count, incremental.Workbook.Sheets.Count);
        for (var sheet = 0; sheet < full.Workbook.Sheets.Count; sheet++)
        {
            foreach (var at in CellsOf(full.Workbook.Sheets[sheet], incremental.Workbook.Sheets[sheet]))
            {
                var (expected, actual) = (full.Workbook.Sheets[sheet].Cells.Get(at.Row, at.Col), incremental.Workbook.Sheets[sheet].Cells.Get(at.Row, at.Col));
                var (expectedState, actualState) = (full.Calculator.StateOf(sheet, at), incremental.Calculator.StateOf(sheet, at));
                var (expectedRange, actualRange) = (full.Calculator.SpillOf(sheet, at), incremental.Calculator.SpillOf(sheet, at));
                if (expectedState != actualState || expectedRange != actualRange || (!AreSame(expected, actual) && actualState != CellState.Stale && !(actualState == CellState.Cycle && incremental.IsIterative)))
                {
                    Assert.Fail($"{label}: {Place(sheet, at)} is {Describe(actual, actualState, actualRange)}, a full calculation gives {Describe(expected, expectedState, expectedRange)}, {(AreSame(expected, actual) ? "the same value" : "another value")}.");
                }

                if (!AreSame(expected, actual))
                {
                    kept.Add((sheet, at));
                }

                allCurrent &= actualState is CellState.Current or CellState.NotSupported;

                if (incremental.Workbook.Sheets[sheet].Cells.Formula(at.Row, at.Col) >= 0)
                {
                    tally.Formulas[actualState] = tally.Formulas.GetValueOrDefault(actualState) + 1;
                    tally.Spills += actualRange is { } range && range.First != range.Last ? 1 : 0;
                }
            }
        }

        // A cell of a circle has no other reason to give.
        foreach (var (sheet, at) in kept.Where(cell => incremental.Calculator.StateOf(cell.Sheet, cell.At) == CellState.Stale))
        {
            Assert.True(MayKeep(incremental, sheet, at, kept), $"{label}: {Place(sheet, at)} is stale and has another value than after a full calculation, though its formula and all it reads can be calculated.");
        }

        var inCircles = kept.Count(cell => incremental.Calculator.StateOf(cell.Sheet, cell.At) == CellState.Cycle);
        tally.KeptInCircles += inCircles;
        tally.KeptValues += kept.Count - inCircles;

        // Stale cells without a value too, which no cell above stands for.
        Assert.True(full.Calculator.NotCurrentCells == incremental.Calculator.NotCurrentCells, $"{label}: another number of cells that are not current.");
        Assert.Equal((0, 0), (full.Calculator.WaitingCells, incremental.Calculator.WaitingCells));
        Assert.True(full.Calculator.CachedValuesAreCurrent == incremental.Calculator.CachedValuesAreCurrent, $"{label}: only one of the calculators says that its values are current.");
        Assert.True(allCurrent || !incremental.Calculator.CachedValuesAreCurrent, $"{label}: all values are called current, and a cell is not.");
        tally.SaidCurrent += incremental.Calculator.CachedValuesAreCurrent ? 1 : 0;
    }

    // Whether the value of a stale cell may be an older one: its formula cannot be calculated from what it reads now, or it reads such a cell, or it is in a circle
    // of a workbook with iterative calculation.
    private static bool MayKeep(Side side, int sheet, CellRef at, HashSet<(int Sheet, CellRef At)> kept)
    {
        var anchor = side.AnchorOf(sheet, at);
        return side.ReadsOf(sheet, anchor) is not { } reads
            || reads.Any(read => kept.Any(cell => cell.Sheet == read.Sheet && read.Range.Contains(cell.At)))
            || (side.IsIterative && IsInCircle(side, sheet, anchor));
    }

    // Goes on from what the formula reads until it comes back to it.
    private static bool IsInCircle(Side side, int sheet, CellRef start)
    {
        var seen = new HashSet<(int, CellRef)>();
        var next = new Stack<(int Sheet, CellRef At)>([(sheet, start)]);
        while (next.TryPop(out var cell))
        {
            foreach (var read in side.ReadsOf(cell.Sheet, cell.At) ?? [])
            {
                foreach (var at in side.NotCurrentFormulas(read.Sheet, read.Range))
                {
                    if ((read.Sheet, at) == (sheet, start))
                    {
                        return true;
                    }

                    if (seen.Add((read.Sheet, at)))
                    {
                        next.Push((read.Sheet, at));
                    }
                }
            }
        }

        return false;
    }

    private static IEnumerable<CellRef> CellsOf(Worksheet one, Worksheet other)
    {
        for (var col = 0; col < Math.Max(one.Cells.ColumnCount, other.Cells.ColumnCount); col++)
        {
            for (var top = 0; top < Math.Max(one.Cells.RowCount, other.Cells.RowCount); top += CellBlock.Rows)
            {
                var (first, second) = (one.Cells.BlockAt(top, col), other.Cells.BlockAt(top, col));
                for (var index = 0; index < CellBlock.Rows && (first ?? second) is not null; index++)
                {
                    if (first?.IsUsed(index) == true || second?.IsUsed(index) == true)
                    {
                        yield return new CellRef(top + index, col);
                    }
                }
            }
        }
    }

    // CellValue compares -0 and 0 as equal.
    private static bool AreSame(in CellValue a, in CellValue b) =>
        a == b && (a.Kind != CellKind.Number || BitConverter.DoubleToInt64Bits(a.Number) == BitConverter.DoubleToInt64Bits(b.Number));

    private static string Place(int sheet, CellRef at) => string.Create(CultureInfo.InvariantCulture, $"sheet {sheet + 1} {at}");

    private static string Describe(in CellValue value, CellState state, CellRange? range) =>
        (value.Kind == CellKind.Error ? "error " + value.Error : value.Kind.ToString()) + " " + state + (range is { } spill ? " over " + spill : "");

    private sealed class Side(Workbook workbook, Calculator calculator)
    {
        private readonly FormulaEvaluator _evaluator = new(workbook, s_options);

        public Workbook Workbook => workbook;

        public Calculator Calculator => calculator;

        public bool IsIterative { get; } = workbook.Calc.OtherAttributes.Any(a => a is { LocalName: "iterate", Value: "1" or "true" });

        /// <summary>The cell whose formula fills a cell, that one itself mostly.</summary>
        public CellRef AnchorOf(int sheet, CellRef at)
        {
            var worksheet = workbook.Sheets[sheet];
            return worksheet.Cells.Formula(at.Row, at.Col) >= 0
                ? at
                : worksheet.Formulas.Ranged.Select(id => worksheet.Formulas[id].Anchor).First(anchor => calculator.SpillOf(sheet, anchor)?.Contains(at) == true);
        }

        /// <summary>The cells that a formula reads with the values there are now; null when it cannot be calculated from them.</summary>
        public List<(int Sheet, CellRange Range)>? ReadsOf(int sheet, CellRef at)
        {
            var id = workbook.Sheets[sheet].Cells.Formula(at.Row, at.Col);
            var formula = workbook.Sheets[sheet].Formulas[id];
            var reads = new Reads();
            var fills = formula.Kind == FormulaKind.Array && !workbook.Sheets[sheet].IsDynamicArray(at) ? formula.Range : null;
            return _evaluator.Calculate(_evaluator.Trees.OfFormula(sheet, id), sheet, at, formula.Kind == FormulaKind.Array, reads, out _, fills) == Outcome.Calculated ? reads.Ranges : null;
        }

        /// <summary>The formulas with cells in a range that are stale or in a circle.</summary>
        public IEnumerable<CellRef> NotCurrentFormulas(int sheet, CellRange range)
        {
            var cells = workbook.Sheets[sheet].Cells;
            for (var row = range.First.Row; row <= Math.Min(range.Last.Row, cells.RowCount - 1); row++)
            {
                for (var col = range.First.Col; col <= Math.Min(range.Last.Col, cells.ColumnCount - 1); col++)
                {
                    if (calculator.StateOf(sheet, new CellRef(row, col)) is CellState.Stale or CellState.Cycle)
                    {
                        yield return AnchorOf(sheet, new CellRef(row, col));
                    }
                }
            }
        }

        private sealed class Reads : IReadWatcher
        {
            public List<(int Sheet, CellRange Range)> Ranges { get; } = [];

            public bool IsInterrupted => false;

            void IReadWatcher.Reads(int sheet, CellRange range) => Ranges.Add((sheet, range));
        }
    }
}
