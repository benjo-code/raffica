using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class CalculatorPauseTests
{
    private const int Rows = 40;
    private const int Seed = 4242;

    private static readonly CalcOptions s_options = new(CultureInfo.InvariantCulture, () => new DateTime(2026, 6, 15));

    [Fact]
    public void AnEditInTheMiddleEndsLikeAFullCalculation()
    {
        var random = new Random(Seed);
        var (paused, kinds) = (0, new HashSet<int>());
        for (var n = 0; n < 50; n++)
        {
            var (edits, seed) = (new List<Action<Workbook, Calculator?>>(), random.Next());
            var workbook = Book(seed);
            var calculator = new Calculator(workbook, s_options);
            Assert.True(calculator.Run(() => false));

            // Many formulas wait, the calculation is stopped after n of them, and the next edits come.
            for (var step = 0; step < 8; step++)
            {
                var edit = RandomEdit(random, step, kinds);
                edits.Add(edit);
                edit(workbook, calculator);
                var end = calculator.Evaluations + (n * 3);
                paused += calculator.Run(() => calculator.Evaluations >= end) ? 0 : 1;
            }

            Assert.True(calculator.Run(() => false));

            var fresh = Book(seed);
            edits.ForEach(edit => edit(fresh, null));
            var full = new Calculator(fresh, s_options);
            full.MarkAll();
            Assert.True(full.Run(() => false));
            AssertEqual(fresh, full, workbook, calculator, $"n {n}");
        }

        Assert.InRange(paused, 150, 400);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], kinds.Order());
    }

    [Fact]
    public void AnEditInAPausedFullCalculationReachesWhatWasCalculated()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("C1", "=1+1", 2).Fill("D1", "=C1+1", 3).Open();
        book.Edit("A1", 2);
        book.Calculator.MarkAll();
        Assert.False(book.Calculator.Run(() => book["B1"] == CellValue.Num(3)));

        book.Edit("A1", 10);
        Assert.Equal(CellState.Waiting, book.State("B1"));
        Assert.False(book.Calculator.Run(() => book["B1"] == CellValue.Num(11)));
        book.EditAndRun("A1", 20);

        Assert.Equal("B1=21 Current, C1=2 Current, D1=3 Current", book.Show("B1", "C1", "D1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // Z1 has another value than in the file, so Y1 is stale, which is found at the end only.
    [Fact]
    public void AnUnfinishedFullCalculationIsNotCurrent()
    {
        var unfinished = 0;
        for (var n = 1; n < 40; n++)
        {
            var book = new CalculatedBook().Fill("A1", "=IF(TRUE,1,B1)", 1).Fill("B1", "=A1+1", 2).Fill("C1", 5).Fill("Z1", "=C1*1", 4).Fill("Y1", "=MEDIAN(Z1)", 9).Open();
            book.Calculator.MarkAll();
            Assert.True(CellRange.TryParse("Y1:Z1", out var view));
            var left = n;
            if (!book.Calculator.Run(() => left-- <= 0, Nth(0), view))
            {
                Assert.False(book.Calculator.CachedValuesAreCurrent);
                unfinished += book.Calculator.WaitingCells == 0 ? 1 : 0;
            }

            book.Run();
            Assert.Equal("Z1=5 Current, Y1=9 Stale", book.Show("Z1", "Y1"));
        }

        Assert.InRange(unfinished, 1, 39);
    }

    [Fact]
    public void TheViewIsCalculatedFirst()
    {
        var book = new CalculatedBook("One", "Two").Fill("A1", 1);
        for (var row = 1; row <= 1_000; row++)
        {
            book.Fill($"B{row}", $"=$A$1+{row}", 0).Fill($"B{row}", $"=One!$A$1+{row}", 0, 1);
        }

        // One cell of the view needs one that is not in it.
        book.Fill("C500", "=B900", 0, 1).Open();
        book.Edit("A1", 2);
        Assert.True(CellRange.TryParse("A496:Z500", out var view));

        Assert.False(book.Calculator.Run(() => book["C500", 1] != CellValue.Num(0), Nth(1), view));

        Assert.Equal(CellValue.Num(498), book["B496", 1]);
        Assert.Equal(CellValue.Num(502), book["B500", 1]);
        Assert.Equal(CellValue.Num(902), book["C500", 1]);
        Assert.Equal(1_994, book.Calculator.WaitingCells);
        Assert.Equal(CellState.Waiting, book.State("B1"));
        Assert.Equal(CellState.Waiting, book.State("B501", 1));

        // Another view goes first after a pause.
        Assert.True(CellRange.TryParse("B1000", out view));
        Assert.False(book.Calculator.Run(() => book["B1000"] != CellValue.Num(0), Nth(0), view));
        Assert.Equal(CellState.Current, book.State("B1000"));
        Assert.Equal(1_993, book.Calculator.WaitingCells);
    }

    // The system reads the order with the first comparison, and that took longer than any formula an edit reaches.
    [Fact]
    public void TheOrderOfTextsIsReadBeforeTheFirstEdit()
    {
        var culture = new WatchedCulture();
        var options = new CalcOptions(culture, () => new DateTime(2026, 6, 15));
        Assert.True(new Calculator(new CalculatedBook().Fill("A1", 1).Open().Workbook, options).Prepare(() => false));
        Assert.Equal(0, culture.Asked);

        var workbook = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1+1", 2).Open().Workbook;
        Assert.True(new Calculator(workbook, options).Prepare(() => false));
        Assert.InRange(culture.Asked, 1, 10);
    }

    private sealed class WatchedCulture() : CultureInfo("en-US", useUserOverride: false)
    {
        public int Asked { get; private set; }

        public override CompareInfo CompareInfo
        {
            get
            {
                Asked++;
                return base.CompareInfo;
            }
        }
    }

    [Fact]
    public void AnEditBeforePrepareIsDoneIsNotLost()
    {
        var random = new Random(Seed);
        // Four columns with formulas on each of two sheets.
        for (var stop = 0; stop < 8; stop++)
        {
            var workbook = Book(Seed);
            var start = new Calculator(workbook, s_options);
            Assert.True(start.Run(() => false));

            var calculator = new Calculator(workbook, s_options);
            var asked = 0;
            Assert.False(calculator.Prepare(() => asked++ >= stop));
            Assert.False(calculator.IsPrepared);

            var edits = new List<Action<Workbook, Calculator?>>();
            for (var step = 0; step < 5; step++)
            {
                edits.Add(RandomEdit(random, step, []));
                edits[^1](workbook, calculator);
            }

            Assert.False(calculator.CachedValuesAreCurrent);
            Assert.True(calculator.Prepare(() => false));
            Assert.InRange(calculator.WaitingCells, 1, 10_000);
            Assert.True(calculator.Run(() => false));

            var fresh = Book(Seed);
            edits.ForEach(edit => edit(fresh, null));
            var full = new Calculator(fresh, s_options);
            full.MarkAll();
            Assert.True(full.Run(() => false));
            AssertEqual(fresh, full, workbook, calculator, $"stop {stop}");
        }
    }

    [Fact]
    public void ALongFormulaAsksOftenEnough()
    {
        // 200 columns of 3,000 rows: 200,000 cells in each band of rows.
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        for (var col = 1; col <= 200; col++)
        {
            for (var row = 0; row < 3_000; row++)
            {
                sheet.Cells.Fill(row, col, CellKind.Number, 1, 0, 0, -1);
            }
        }

        foreach (var formula in new[] { "SUM(B1:GS3000)", "COUNT(B1:GS3000)", "SUM((B1:GS3000)*1)", "COUNTIF(B1:GS3000,1)" })
        {
            sheet.Cells.SetFormula(0, 0, sheet.Formulas.Add(new CellFormula(FormulaKind.Array, formula, default, new CellRange(default, default), [])));
            sheet.SetResult(default, default);
            var calculator = new Calculator(workbook, s_options);
            Assert.True(calculator.Prepare(() => false));
            var asked = 0;
            Assert.True(calculator.Run(() => asked++ < 0));
            Assert.Equal(CellValue.Num(600_000), sheet.Cells.Get(0, 0));
            Assert.InRange(asked, 600_000 / 65_536, 10_000);

            // It begins anew after an interruption, with its old value till then.
            sheet.SetResult(default, CellValue.Num(7));
            calculator.CellsChanged(Nth(0), default);
            asked = 0;
            Assert.False(calculator.Run(() => asked++ == 5));
            Assert.Equal(CellValue.Num(7), sheet.Cells.Get(0, 0));
            Assert.Equal(CellState.Waiting, calculator.StateOf(Nth(0), default));
            Assert.True(calculator.Run(() => false));
            Assert.Equal(CellValue.Num(600_000), sheet.Cells.Get(0, 0));
        }
    }

    [Fact]
    public void APausedRunDoesNotBeginTheVolatileFormulasAnew()
    {
        var book = new CalculatedBook().Fill("A1", "=TODAY()", 0);
        for (var row = 2; row <= 100; row++)
        {
            book.Fill($"A{row}", $"=A{row - 1}+1", 0);
        }

        book.Open();
        book.Changed("Z1");
        for (var row = 5; row <= 95; row += 5)
        {
            Assert.False(book.Calculator.Run(() => book[$"A{row}"] != CellValue.Num(0)));
            Assert.Equal(100 - row, book.Calculator.WaitingCells);
        }

        Assert.True(book.Calculator.Run(() => false));
        Assert.Equal(100, book.Calculator.Evaluations);
        Assert.Equal(0, book.Calculator.WaitingCells);
    }

    // Three columns of formulas over one of constants, on two sheets, that read up, down, across, in ranges and in circles.
    private static Workbook Book(int seed)
    {
        var random = new Random(seed);
        var workbook = new Workbook();
        for (var s = 0; s < 2; s++)
        {
            var sheet = workbook.AddSheet("Sheet" + (s + 1));
            for (var row = 0; row < Rows; row++)
            {
                sheet.SetValue(new CellRef(row, 0), CellValue.Num(random.Next(10)));
                for (var col = 1; col < 5; col++)
                {
                    if (random.Next(6) > 0)
                    {
                        sheet.SetFormula(new CellRef(row, col), RandomFormula(random));
                    }
                }
            }
        }

        return workbook;
    }

    private static string RandomFormula(Random random)
    {
        string Cell() => (random.Next(5) == 0 ? "Sheet2!" : "") + $"{"AAABCDE"[random.Next(7)]}{random.Next(1, Rows + 1)}";
        var row = random.Next(1, Rows - 5);
        return random.Next(12) switch
        {
            0 or 1 => $"{Cell()}+{Cell()}",
            2 => $"IF({Cell()}>4,{Cell()},{Cell()})",
            3 => $"SUM(A{row}:B{row + random.Next(6)})",
            4 => $"SUM(Sheet2!A{row}:A{row + 5})",
            5 => $"COUNTIF(A1:A{Rows},{Cell()})",
            6 => $"INDEX(A1:D{Rows},MOD(ABS({Cell()}),{Rows})+1,2)",
            7 => $"INDIRECT(\"C\"&MOD(ABS({Cell()}),{Rows})+1)",
            8 => $"IFERROR(1/{Cell()},\"none\")",
            9 => $"ROWS(B1:B{row})+{Cell()}",
            10 => $"MAX(E{row}:E{row + 3},1)",
            _ => $"{Cell()}*2",
        };
    }

    private static Action<Workbook, Calculator?> RandomEdit(Random random, int step, HashSet<int> kinds)
    {
        var (sheet, row, col) = (random.Next(4) == 0 ? 1 : 0, random.Next(Rows), random.Next(5));
        var (number, formula) = (random.Next(10), RandomFormula(random));

        // The first ones reach many formulas.
        var kind = step == 0 ? 0 : random.Next(7);
        kinds.Add(kind);
        return (workbook, calculator) =>
        {
            var target = workbook.Sheets[sheet];
            var first = new CellRef(row, col);
            var range = new CellRange(first, first);
            switch (kind)
            {
                case 0:
                    target.SetValue(range.First, CellValue.Num(number));
                    break;
                case 1:
                    target.SetFormula(range.First, formula);
                    break;
                case 2:
                    target.SetValue(range.First, default);
                    break;
                case 3:
                    range = new CellRange(first, new CellRef(row + 5, col + 1));
                    for (var i = 0; i < 12; i++)
                    {
                        target.SetValue(new CellRef(row + (i / 2), col + (i % 2)), CellValue.Num(number + i));
                    }

                    break;
                case 5:
                    calculator?.MarkAll();
                    return;
                case 6:
                    calculator?.Reset();
                    return;
                default:
                    range = new CellRange(default, new CellRef(Rows / 2, 0));
                    for (var i = 0; i <= Rows / 2; i++)
                    {
                        target.SetValue(new CellRef(i, 0), CellValue.Num((number * i) % 11));
                    }

                    break;
            }

            calculator?.CellsChanged(Nth(sheet), range);
        };
    }

    private static void AssertEqual(Workbook expected, Calculator full, Workbook actual, Calculator calculator, string what)
    {
        foreach (var sheet in expected.Sheets)
        {
            for (var row = 0; row < Rows + 6; row++)
            {
                for (var col = 0; col < 7; col++)
                {
                    var at = new CellRef(row, col);
                    var (left, right) = (sheet.Cells.Get(row, col), actual.Sheets[sheet.Index].Cells.Get(row, col));
                    Assert.True(
                        left == right && full.StateOf(sheet.Id, at) == calculator.StateOf(sheet.Id, at),
                        $"{what}, {sheet.Name}!{at}: {CalculatedBook.Text(left)} {full.StateOf(sheet.Id, at)}, but {CalculatedBook.Text(right)} {calculator.StateOf(sheet.Id, at)}");
                }
            }
        }

        Assert.Equal(full.NotCurrentCells, calculator.NotCurrentCells);
        AssertNotCurrentIn(actual, calculator);
    }

    // Asked for a range and cell by cell, the answer is the same.
    private static void AssertNotCurrentIn(Workbook workbook, Calculator calculator)
    {
        var count = 0;
        foreach (var sheet in workbook.Sheets)
        {
            var range = new CellRange(new CellRef(3, 1), new CellRef(Rows + 6, 7));
            var states = Enumerable.Range(3, Rows + 4).SelectMany(row => Enumerable.Range(1, 7).Select(col => new CellRef(row, col)))
                .Select(cell => (cell, State: calculator.StateOf(sheet.Id, cell)))
                .Where(cell => cell.State is CellState.Waiting or CellState.Stale or CellState.Cycle)
                .ToDictionary(cell => cell.cell, cell => cell.State);
            Assert.Equal(states.OrderBy(cell => (cell.Key.Row, cell.Key.Col)), calculator.NotCurrentIn(sheet.Id, range).OrderBy(cell => (cell.Key.Row, cell.Key.Col)));

            // Or every formula waits that is not worth less, with the cells that arrays fill.
            var results = workbook.Sheets[sheet.Index].ArrayRanges().Select(array => array.Range).ToList();
            var all = calculator.NotCurrentIn(sheet.Id, range, allWait: true);
            Assert.All(states, cell => Assert.Equal(cell.Value, all[cell.Key]));
            Assert.All(all.Keys.Except(states.Keys), cell => Assert.Equal(CellState.Waiting, all[cell]));
            Assert.All(
                Enumerable.Range(3, Rows + 4).SelectMany(row => Enumerable.Range(1, 7).Select(col => new CellRef(row, col))),
                cell => Assert.Equal(states.ContainsKey(cell) || sheet.Cells.Formula(cell.Row, cell.Col) >= 0 || results.Exists(array => array.Contains(cell)), all.ContainsKey(cell)));
            count += calculator.NotCurrentIn(sheet.Id, new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1))).Count;
        }

        Assert.Equal(calculator.HasNotCurrent, count > 0);
    }

    [Fact]
    public void AViewIsCalculatedAndTheRestIsLeft()
    {
        var book = new CalculatedBook().Fill("A1", 1);
        for (var row = 1; row <= 300; row++)
        {
            book.Fill($"B{row}", $"=A1+{row}", 1 + row);
        }

        book.Fill("C300", "=B299*2", 600).Open();
        book.Edit("A1", 10);

        var view = new CellRange(new CellRef(295, 2), new CellRef(299, 2));
        Assert.True(book.Calculator.RunView(() => false, Nth(0), view));

        Assert.Equal("C300=618 Current, B299=309 Current, B300=301 Waiting, B1=2 Waiting", book.Show("C300", "B299", "B300", "B1"));
        Assert.Empty(book.Calculator.NotCurrentIn(Nth(0), view));
        Assert.Equal(299, book.Calculator.NotCurrentIn(Nth(0), new CellRange(new CellRef(0, 1), new CellRef(299, 1))).Count);
        book.Run();
        Assert.Equal(("B300=310 Current", false), (book.Show("B300"), book.Calculator.HasNotCurrent));
    }

    [Fact]
    public void RenewCalculatesTheVolatileCells()
    {
        var book = new CalculatedBook().Fill("A1", "=NOW()", 5).Fill("B1", "=A1*0+1", 1).Fill("C1", "=1+1", 7).Open();
        book.Run();
        Assert.Equal("A1=5 Current, B1=1 Current, C1=7 Current", book.Show("A1", "B1", "C1"));

        book.Calculator.Renew();
        book.Run();

        Assert.NotEqual(CellValue.Num(5), book["A1"]);
        Assert.Equal("B1=1 Current, C1=7 Current", book.Show("B1", "C1"));
    }

    [Fact]
    public void TheReasonOfAFormulaIsKnownBeforeTheOthersAreRead()
    {
        var book = new CalculatedBook().Fill("A1", "=NOSUCH(1)", 5).Fill("B1", "=1+1", 2);

        Assert.Equal(NotSupported.None, book.Calculator.ReasonOf(Nth(0), new CellRef(0, 1)));
        Assert.NotEqual(NotSupported.None, book.Calculator.ReasonOf(Nth(0), default));
        Assert.False(book.Calculator.IsPrepared);
    }
}
