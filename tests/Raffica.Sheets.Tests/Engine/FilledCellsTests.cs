using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>The cells that array formulas fill have a bound over the whole workbook, or a small file fills the memory and the workbook cannot be saved any more.</summary>
public sealed class FilledCellsTests
{
    [Fact]
    public void TheBoundLeavesAWorkbookThatCanBeSaved()
    {
        var options = new CalcOptions(CultureInfo.InvariantCulture, () => default);

        Assert.InRange(options.MaxCells, 1, XlsxLimits.Default.MaxCells);
        Assert.InRange(options.MaxCellBlocks, 1, XlsxLimits.Default.MaxCellBlocks);
    }

    [Fact]
    public void AnArrayWithoutRoomIsStaleUntilThereIsSome()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C1:C40", "=SEQUENCE(40)+A1").FillArray("D1:D40", "=A1+2").FillArray("E1:E40", "=A1+3", 77)
            .Fill("G1", "=E1+1", 78).Fill("G2", "=E40+1", 1).OpenWithRoomFor(100);

        book.Run();

        Assert.Equal("C40=41 Current, D40=3 Current, E1=77 Stale, E40=- Stale, G1=78 Stale, G2=1 Stale", book.Show("C40", "D40", "E1", "E40", "G1", "G2"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);

        // An edit that gives no room.
        book.EditAndRun("A1", 2);
        Assert.Equal("C40=42 Current, D40=4 Current, E1=77 Stale, G1=78 Stale", book.Show("C40", "D40", "E1", "G1"));

        book.EditAndRun("C1", null);
        Assert.Equal("C40=- Current, D40=4 Current, E1=5 Current, E40=5 Current, G1=6 Current, G2=6 Current", book.Show("C40", "D40", "E1", "E40", "G1", "G2"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASpillThatWouldGrowOverItKeepsItsCells(bool isReadAgain)
    {
        var book = new CalculatedBook().Fill("A1", 3).FillDynamic("C1:C3", "=SEQUENCE(A1)", 1, 2, 3).Fill("E1", "=SUM(C1#)", 6).Fill("E2", "=C2", 2).OpenWithRoomFor(50);

        book.EditAndRun("A1", 60);
        Assert.Equal("C1:C3", book.Spill("C1"));
        Assert.Equal("C1=1 Stale, C3=3 Stale, C4=- Current, E1=6 Stale, E2=2 Stale", book.Show("C1", "C3", "C4", "E1", "E2"));

        if (isReadAgain)
        {
            book.Calculator.Reset();
            book.Run();
            Assert.Equal(CellState.Stale, book.State("C1"));
        }

        book.EditAndRun("A1", 10);
        Assert.Equal("C1:C10", book.Spill("C1"));
        Assert.Equal("C1=1 Current, C10=10 Current, E1=55 Current, E2=2 Current", book.Show("C1", "C10", "E1", "E2"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsInTheCellsAlreadyCountsAndGivesRoomWhenItGoes(bool isReadAgain)
    {
        var book = new CalculatedBook("One", "Two").Fill("A1", 20).FillDynamic("C1", "=SEQUENCE(A1)");
        for (var row = 1; row <= 85; row++)
        {
            book.Fill($"B{row}", row, null, 1);
        }

        book.OpenWithRoomFor(100);
        book.Run();
        Assert.Equal("C1=#Name Stale, C2=- Current", book.Show("C1", "C2"));

        if (isReadAgain)
        {
            book.Calculator.Reset();
        }

        for (var row = 1; row <= 10; row++)
        {
            book.Edit($"B{row}", null, 1);
        }

        book.Run();
        Assert.Equal("C1=1 Current, C20=20 Current", book.Show("C1", "C20"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ABlockWithOneCellCountsWhole()
    {
        var book = new CalculatedBook().Fill("A1", 4).FillDynamic("C1", "=SEQUENCE(1,A1)").OpenWithRoomFor(10_000, 5);
        book.Run();
        Assert.Equal("C1:F1", book.Spill("C1"));

        book.EditAndRun("A1", 5);
        Assert.Equal("C1=1 Stale, F1=4 Stale, G1=- Current", book.Show("C1", "F1", "G1"));

        // A block that was emptied is none.
        book.EditAndRun("A1", 1);
        book.EditAndRun("H1", 7);
        book.EditAndRun("I1", 7);
        book.EditAndRun("A1", 3);
        Assert.Equal("C1=1 Stale", book.Show("C1"));
        book.EditAndRun("I1", null);
        Assert.Equal("C1:E1", book.Spill("C1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // C1 is first and has no room as long as D1 has its cells of before.
    [Fact]
    public void RoomThatAnotherOneGivesInTheSameCalculationIsUsed()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C1", "=SEQUENCE(IF(A1=1,2,60))").FillDynamic("D1", "=SEQUENCE(IF(A1=1,60,2))").Fill("F1", "=SUM(C1#)")
            .OpenWithRoomFor(100);
        book.Run();
        Assert.Equal(("C1:C2", "D1:D60"), (book.Spill("C1"), book.Spill("D1")));

        book.EditAndRun("A1", 2);

        Assert.Equal(("C1:C60", "D1:D2"), (book.Spill("C1"), book.Spill("D1")));
        Assert.Equal("F1=1830 Current", book.Show("F1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // Its own cells and those of a spill it goes before are free for it.
    [Fact]
    public void AResultOfAnotherShapeTakesThePlaceOfTheOneBefore()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C1", "=IF(A1=1,SEQUENCE(80),SEQUENCE(1,80))").OpenWithRoomFor(100);
        book.Run();
        Assert.Equal("C1:C80", book.Spill("C1"));

        book.EditAndRun("A1", 2);

        Assert.Equal("C1:CD1", book.Spill("C1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ACircleWithoutRoomIsStale()
    {
        var book = new CalculatedBook("One", "Two").FillArray("C1:C50", "=E1+1", 5).Fill("E1", "=C1+1", 6).Fill("F1", "=C1*2", 10);
        for (var row = 1; row <= 60; row++)
        {
            book.Fill($"B{row}", row, null, 1);
        }

        book.OpenWithRoomFor(100);
        book.Run();

        // It keeps a value that is no 0, so nothing may count on it.
        Assert.Equal(CellValue.Num(5), book["C1"]);
        Assert.Equal(CellState.Stale, book.State("F1"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    // 1,800 arrays of nine whole columns each, from a file of 60 KB: a bit for each of their cells alone would be 2 GB, three times.
    [Fact]
    public void ArraysWithoutRoomCostNextToNothing()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        const int count = 1_800;
        for (var i = 0; i < count; i++)
        {
            var at = new CellRef(0, i * 9);
            sheet.Cells.SetFormula(at.Row, at.Col, sheet.Formulas.Add(new CellFormula(FormulaKind.Array, "1", at, new CellRange(at, new CellRef(CellRef.MaxRows - 1, at.Col + 8)), [])));
        }

        workbook.MarkClean();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var calculator = new Calculator(workbook, new CalcOptions(CultureInfo.InvariantCulture, () => default) { MaxCells = 1_000_000 });
        Assert.True(calculator.Run(() => false));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100L * 1024 * 1024);
        Assert.Equal(0, calculator.Failures);
        Assert.Equal(CellState.Stale, calculator.StateOf(0, new CellRef(500_000, 9_000)));
        Assert.False(calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALargeResultIsWrittenWithPauses(bool isFull)
    {
        const int rows = 100_000;
        // Counted from the first cells of the result on.
        var mixed = 0;
        for (var pauseAt = 1; pauseAt < 60; pauseAt++)
        {
            var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C1", "=SEQUENCE(100000,3)*A1", 7).Fill("H1", "=SUM(C1#)", 7).Fill("H2", $"=E{rows}", 0).Open();
            book.Edit("A1", 2);
            if (isFull)
            {
                book.Calculator.MarkAll();
            }

            var left = pauseAt;
            var isDone = book.Calculator.Run(() => book["C2"].Kind != CellKind.Empty && --left == 0);
            if (!isDone)
            {
                Assert.False(book.Calculator.CachedValuesAreCurrent);
                Assert.Equal(CellState.Waiting, book.State("H1"));
                if (book[$"E{rows}"].Kind == CellKind.Empty)
                {
                    mixed++;
                    Assert.All((string[])["C1", "C2", "D7"], cell => Assert.Equal(CellState.Waiting, book.State(cell)));
                }

                // Another value now, so that what was written belongs to no formula any more.
                book.Edit("A1", 3);
                book.Run();
            }

            var factor = isDone ? 2 : 3;
            Assert.Equal((CellValue.Num(factor), CellValue.Num(factor * 300_000.0)), (book["C1"], book[$"E{rows}"]));
            Assert.Equal((CellValue.Num(factor * 45_000_150_000.0), CellValue.Num(factor * 300_000.0)), (book["H1"], book["H2"]));
            Assert.True(book.Calculator.CachedValuesAreCurrent);
            if (isDone)
            {
                break;
            }
        }

        // Every 16,384 of 300,000 cells.
        Assert.InRange(mixed, 15, 59);
    }

    // What a paused result took from another spill is not forgotten with it.
    [Fact]
    public void AChangeAfterAPauseLeavesNoValueOfBefore()
    {
        var (paused, mixed) = (0, 0);
        for (var pauseAt = 1; pauseAt < 100; pauseAt++)
        {
            var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 1).FillDynamic("C3", "=IF(A1=1,7,SEQUENCE(50000,2))").FillDynamic("D1", "=SEQUENCE(A2)+100").Fill("H1", "=SUM(D1#)")
                .Fill("H2", "=SUM(C3#)").Open();
            book.Run();
            book.Edit("A1", 2);
            book.Edit("A2", 5);
            var left = pauseAt;
            var isDone = book.Calculator.Run(() => book["C4"].Kind != CellKind.Empty && --left == 0);
            paused += isDone ? 0 : 1;
            mixed += !isDone && book["D50002"].Kind == CellKind.Empty ? 1 : 0;
            book.EditAndRun("A1", 1);

            Assert.Equal(("C3", "D1:D5"), (book.Spill("C3"), book.Spill("D1")));
            Assert.Equal("C3=7 Current, C4=- Current, D1=101 Current, D5=105 Current, D6=- Current, H1=515 Current, H2=7 Current", book.Show("C3", "C4", "D1", "D5", "D6", "H1", "H2"));
            Assert.True(book.Calculator.CachedValuesAreCurrent);
            if (isDone)
            {
                break;
            }
        }

        Assert.InRange(mixed, 6, paused);
        Assert.InRange(paused, 6, 98);
    }

    [Fact]
    public void AQuestionThatThrowsWhileAResultIsWrittenLosesNothing()
    {
        var thrown = 0;
        for (var throwAt = 1; throwAt < 100; throwAt++)
        {
            var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C1", "=SEQUENCE(60000,2)*A1", 7).Fill("H1", "=SUM(C1#)", 7).Open();
            book.Edit("A1", 2);
            var left = throwAt;
            var isDone = false;
            try
            {
                isDone = book.Calculator.Run(() => book["C2"].Kind != CellKind.Empty && --left == 0 ? throw new InvalidOperationException("asked") : false);
            }
            catch (InvalidOperationException e) when (e.Message == "asked")
            {
                thrown++;
                Assert.False(book.Calculator.CachedValuesAreCurrent);
            }

            book.Run();
            Assert.Equal("B1=- Current, H1=14400120000 Current", book.Show("B1", "H1"));
            Assert.True(book.Calculator.CachedValuesAreCurrent);
            if (isDone)
            {
                break;
            }
        }

        Assert.InRange(thrown, 7, 98);
    }
}
