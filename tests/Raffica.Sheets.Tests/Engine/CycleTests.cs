using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class CycleTests
{
    [Fact]
    public void TwoCellsAreZeroAndFlagged()
    {
        var book = new CalculatedBook().Fill("A1", "=B1+1").Fill("B1", "=A1+1").Fill("C1", "=A1+5").Open();

        book.Run();

        Assert.Equal("A1=0 Cycle, B1=0 Cycle, C1=5 Current", book.Show("A1", "B1", "C1"));
        Assert.Equal(2, book.Calculator.NotCurrentCells);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ABranchNotTakenIsNoCycle()
    {
        var book = new CalculatedBook().Fill("A1", "=IF(TRUE,1,A1)").Fill("B1", "=IF(C1>0,1,B2)").Fill("B2", "=B1+1").Fill("C1", 1).Open();

        book.Run();
        Assert.Equal("A1=1 Current, B1=1 Current, B2=2 Current", book.Show("A1", "B1", "B2"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.EditAndRun("C1", 0);
        Assert.Equal("B1=0 Cycle, B2=0 Cycle", book.Show("B1", "B2"));

        book.EditAndRun("C1", 1);
        Assert.Equal("B1=1 Current, B2=2 Current", book.Show("B1", "B2"));
    }

    [Fact]
    public void ASumOverItselfIsACycle()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).Fill("A3", "=SUM(A1:A5)").Fill("B1", "=SUM(A:A)").Open();

        book.Run();

        Assert.Equal("A3=0 Cycle, B1=3 Current", book.Show("A3", "B1"));
    }

    [Fact]
    public void RowsOfItselfIsNone()
    {
        var book = new CalculatedBook().Fill("A3", "=ROWS(A1:A5)").Fill("B3", "=SUMIF(C1:C2,1,B1)").Fill("B1", 4).Fill("C1", 1).Open();

        book.Run();

        Assert.Equal("A3=5 Current, B3=4 Current", book.Show("A3", "B3"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void BreakingACycleHeals()
    {
        var book = new CalculatedBook().Fill("A1", "=B1+1").Fill("B1", "=A1+1").Fill("C1", "=A1+5").Open();
        book.Run();

        book.EditAndRun("B1", 7);

        Assert.Equal("A1=8 Current, B1=7 Current, C1=13 Current", book.Show("A1", "B1", "C1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ACycleThroughIndirectIsFound()
    {
        var book = new CalculatedBook().Fill("A1", "=INDIRECT(\"B1\")+1").Fill("B1", "=C1").Fill("C1", "=INDIRECT(\"A1\")").Fill("D1", "=INDIRECT(\"D1\")").Open();

        book.Run();

        Assert.Equal("A1=0 Cycle, B1=0 Cycle, C1=0 Cycle, D1=0 Cycle", book.Show("A1", "B1", "C1", "D1"));
    }

    // Ten formulas that read others and themselves, some through an IF that a value decides. However the cells are begun, the same ones are circular.
    [Fact]
    public void TheStartDoesNotMatter()
    {
        var random = new Random(4242);
        var (cycles, tails) = (0, 0);
        for (var round = 0; round < 300; round++)
        {
            var formulas = Enumerable.Range(1, 10).Select(_ => RandomFormula(random)).ToArray();
            string[] cells = [.. Enumerable.Range(1, 10).Select(row => $"A{row}")];
            string? expected = null;
            for (var order = 0; order < 6; order++)
            {
                var book = new CalculatedBook().Fill("B1", 1);
                if (order == 0)
                {
                    // All at once, and the values of a file.
                    for (var i = 0; i < 10; i++)
                    {
                        book.Fill(cells[i], formulas[i], random.Next(5));
                    }

                    book.Open();
                    book.Calculator.MarkAll();
                    book.Run();
                }
                else
                {
                    // One after another in any order, calculated between some of them; the view begins anywhere.
                    book.Open();
                    int[] places = [.. Enumerable.Range(0, 10)];
                    random.Shuffle(places);
                    foreach (var i in places)
                    {
                        book.Edit(cells[i], formulas[i]);
                        if (random.Next(order) == 0)
                        {
                            RunFrom(book, random.Next(10));
                        }
                    }

                    RunFrom(book, random.Next(10));
                }

                var shown = book.Show(cells);
                expected ??= shown;
                Assert.True(expected == shown, $"round {round}, order {order}: {string.Join(" ", formulas)}{Environment.NewLine}{expected}{Environment.NewLine}{shown}");
            }

            cycles += expected!.Contains("Cycle", StringComparison.Ordinal) ? 1 : 0;
            tails += expected.Contains("Cycle", StringComparison.Ordinal) && expected.Contains("Current", StringComparison.Ordinal) ? 1 : 0;
        }

        Assert.InRange(cycles, 50, 295);
        Assert.InRange(tails, 50, 295);
    }

    [Fact]
    public void ALongRingIsFoundOnce()
    {
        var book = new CalculatedBook();
        for (var row = 1; row <= 5_000; row++)
        {
            book.Fill($"A{row}", $"=A{(row % 5_000) + 1}+1").Fill($"B{row}", $"=A{row}+1");
        }

        book.Open();
        book.Run();

        Assert.Equal(5_000, book.Calculator.NotCurrentCells);
        Assert.Equal("A1=0 Cycle, A5000=0 Cycle, B2500=1 Current", book.Show("A1", "A5000", "B2500"));
        Assert.InRange(book.Calculator.Evaluations, 10_000, 15_000);
    }

    [Fact]
    public void WithIterationTheValuesStay()
    {
        var book = new CalculatedBook().Fill("X1", 1).Fill("A1", "=B1/2+X1", 1.9).Fill("B1", "=A1", 1.8).Fill("C1", "=A1+5", 6.9).Fill("D1", "=X1+1", 2);
        book.Workbook.Calc = new CalcSettings(false, false, [new RawAttr("", "iterate", "", "1")]);
        book.Open();

        book.EditAndRun("X1", 2);

        // The value of the formula that reads them is one of values that are too old.
        Assert.Equal("A1=1.9 Cycle, B1=1.8 Cycle, C1=6.9 Stale, D1=3 Current", book.Show("A1", "B1", "C1", "D1"));
        Assert.Equal(3, book.Calculator.NotCurrentCells);
        Assert.Equal((true, false), (book.Calculator.HasUntoldIn(Nth(0), Editing.EditBook.Range("A1:D1")), book.Calculator.HasUntoldIn(Nth(0), Editing.EditBook.Range("C1:D1"))));
    }

    // Excel has 1 in D2 and 10 and 11 in the others: no circle. MEDIAN is not calculated.
    [Theory]
    [InlineData(false, "F4=0 Stale, G4=1 Stale")]
    [InlineData(true, "F4=9 Stale, G4=10 Stale")]
    public void ACircleThatAStaleValueLedIntoIsNotKnownToBeOne(bool iterates, string expected)
    {
        var book = new CalculatedBook().Fill("A1", 9).Fill("B6", 10).Fill("D2", "=MEDIAN(A1)", 9).Fill("F4", "=IF(D2>4,F4,B6)", 9).Fill("G4", "=F4+1", 10).Open();
        book.Workbook.Calc = new CalcSettings(false, false, iterates ? [new RawAttr("", "iterate", "", "1")] : []);

        book.EditAndRun("A1", 1);

        Assert.Equal("D2=9 Stale, " + expected, book.Show("D2", "F4", "G4"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);

        // It is one, or none, when the value is known.
        book.EditAndRun("D2", 9);
        Assert.Equal(CellState.Cycle, book.State("F4"));
        book.EditAndRun("D2", 1);
        Assert.Equal("F4=10 Current, G4=11 Current", book.Show("F4", "G4"));
    }

    // One of three reads the value, before it goes on to the next: from wherever the calculation begins, all of them are stale, and so is a circle behind them.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(0, 2)]
    [InlineData(0, 4)]
    public void EveryCellOfSuchACircleIsStale(int row, int col)
    {
        var book = new CalculatedBook().Fill("A1", 9).Fill("A2", "=MEDIAN(A1)", 9).Fill("B1", "=B2", 1).Fill("B2", "=IF(A2>4,B3,5)", 1).Fill("B3", "=B1", 1).Fill("C1", "=IF(B1=0,C1,5)", 1)
            .Fill("E1", "=E1+1", 1).Fill("E2", "=E1+1", 1).Open();
        book.Changed("A1:E2");
        var at = new CellRef(row, col);

        Assert.True(book.Calculator.Run(() => false, Nth(0), new CellRange(at, at)));

        Assert.Equal("B1=0 Stale, B2=0 Stale, B3=0 Stale, C1=0 Stale, E1=0 Cycle, E2=1 Current", book.Show("B1", "B2", "B3", "C1", "E1", "E2"));
    }

    private static void RunFrom(CalculatedBook book, int row) => Assert.True(book.Calculator.Run(() => false, Nth(0), new CellRange(new CellRef(row, 0), new CellRef(row, 0))));

    private static string RandomFormula(Random random)
    {
        string Cell() => $"A{random.Next(1, 14)}";
        return random.Next(9) switch
        {
            0 => $"={Cell()}+1",
            1 => $"={Cell()}+{Cell()}",
            2 => $"=IF({Cell()}>1,{Cell()},{Cell()})",
            3 => $"=IF(B1=1,{Cell()}+2,{Cell()})",
            4 => $"=SUM(A{random.Next(1, 5)}:A{random.Next(5, 9)})",
            5 => $"=INDIRECT(\"{Cell()}\")+3",
            6 => $"=INDEX(A1:A10,MOD({Cell()},10)+1)",
            7 => $"=IF(ROWS({Cell()})=1,4,{Cell()})",
            _ => $"={random.Next(9)}+B1",
        };
    }
}
