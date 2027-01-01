using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>What a formula shows that is typed while the user calculates by hand. Excel was asked on 2026-12-30 (<c>tools/excel-rule-probe.ps1 -Manual</c>).</summary>
public sealed class EnteredFormulaTests
{
    [Fact]
    public void AFormulaThatReadsNothingOldIsCurrentAtOnce()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1*2", 2).Open();
        book.Edit("D1", "=A1+100");

        Assert.True(Enter(book, "D1"));

        Assert.Equal("D1=101 Current, B1=2 Current", book.Show("D1", "B1"));
    }

    [Fact]
    public void AFormulaThatReadsAWaitingCellTakesItsOldValueAndWaitsOn()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1*2", 2).Fill("C1", "=B1+1", 3).Open();
        book.Edit("A1", 10);
        book.Edit("D1", "=B1+100");
        book.Edit("E1", "=C1+100");

        Assert.True(Enter(book, "D1:E1"));
        Assert.Equal("B1=2 Waiting, C1=3 Waiting, D1=102 Waiting, E1=103 Waiting", book.Show("B1", "C1", "D1", "E1"));

        book.Run();
        Assert.Equal("B1=20 Current, C1=21 Current, D1=120 Current, E1=121 Current", book.Show("B1", "C1", "D1", "E1"));
    }

    [Fact]
    public void AFormulaThatReadsWhatEveryChangeReachesTakesItsOldValueAndWaitsOn()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=INDIRECT(\"A1\")", 1).Fill("C1", "=B1+1", 2).Open();
        book.Edit("A1", 10);
        book.Edit("D1", "=C1+100");

        Assert.True(Enter(book, "D1"));
        Assert.Equal("B1=1 Waiting, C1=2 Waiting, D1=102 Waiting", book.Show("B1", "C1", "D1"));

        book.Run();
        Assert.Equal("B1=10 Current, C1=11 Current, D1=111 Current", book.Show("B1", "C1", "D1"));
    }

    [Theory]
    [InlineData("=INDIRECT(\"A1\")")]
    [InlineData("=CELL(\"row\",A1)")]
    public void WhatEveryChangeReachesIsSaidToWaitBeforeARun(string formula)
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", formula, 1).Fill("C1", "=B1+1", 2).Fill("D1", "=2+3", 5).Open();
        Assert.False(book.Calculator.HasNotCurrent);

        book.Edit("A1", 10);

        Assert.True(book.Calculator.HasNotCurrent);
        Assert.Equal([CalcBook.At("B1"), CalcBook.At("C1")], book.Calculator.NotCurrentIn(Nth(0), Range("A1:D1")).Keys.OrderBy(at => at.Col));
        Assert.Equal(2, book.Calculator.WaitingCells);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void WhatReadsATypedFormulaWaits()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1*2", 2).Fill("C1", "=B1+1", 3).Open();
        book.Edit("B1", "=A1*5");

        Assert.True(Enter(book, "B1"));

        Assert.Equal("B1=5 Current, C1=3 Waiting", book.Show("B1", "C1"));
    }

    [Fact]
    public void WhatHadNoValueBeforeTheEditIsLeftAlone()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1*2").Fill("C1", "=A1*3").Open();
        book.Edit("D1", "=A1*4");

        Assert.True(Enter(book, "C1:D1"));

        Assert.Equal("B1=- Waiting, C1=3 Current, D1=4 Current", book.Show("B1", "C1", "D1"));
    }

    [Fact]
    public void ATypedSpillSpills()
    {
        var book = new CalculatedBook().Fill("A1", 1).Open();
        book.EditDynamic("C1", "=SEQUENCE(3)");

        Assert.True(Enter(book, "C1"));

        Assert.Equal("C1=1 Current, C2=2 Current, C3=3 Current", book.Show("C1", "C2", "C3"));
    }

    [Fact]
    public void ATypedFormulaThatReadsItselfTakesWhatIsThere()
    {
        var book = new CalculatedBook().Open();
        book.Edit("A1", "=A1+1");

        Assert.True(Enter(book, "A1"));
        Assert.Equal(CellState.Waiting, book.State("A1"));

        book.Run();
        Assert.Equal("A1=0 Cycle", book.Show("A1"));
    }

    [Fact]
    public void AFormulaThatCannotBeCalculatedIsStale()
    {
        var book = new CalculatedBook().Open();
        book.Edit("A1", "=NOSUCHTHING(1)");

        Assert.True(Enter(book, "A1"));

        Assert.Equal("A1=#Name Stale", book.Show("A1"));
    }

    [Fact]
    public void APauseGoesOnWhereItWas()
    {
        var book = new CalculatedBook().Fill("A1", 1).Open();
        for (var row = 1; row <= 20; row++)
        {
            book.Edit("B" + row, "=$A$1+ROW()");
        }

        var asked = 0;
        Assert.False(book.Calculator.RunEntered(() => ++asked > 25, (Nth(0), Range("B1:B20"))));
        Assert.True(book.Calculator.HasEntered);
        Assert.Equal(CellKind.Empty, book["B20"].Kind);

        Assert.True(book.Calculator.RunEntered(() => false));
        Assert.False(book.Calculator.HasEntered);
        Assert.Equal("B1=2 Current, B20=21 Current", book.Show("B1", "B20"));
        Assert.Equal(0, book.Calculator.Failures);
    }

    [Fact]
    public void TheNextCellThatIsNotUpToDateIsFoundOnEverySheetAndRoundAgain()
    {
        var book = new CalculatedBook("One", "Two", "Three");
        foreach (var (cell, sheet) in new[] { ("B2", 0), ("B5", 0), ("C1", 0), ("A9", 2) })
        {
            book.Fill(cell, "=NOSUCHTHING(Two!A1)", 1, sheet);
        }

        book.Open();
        book.EditAndRun("A1", 5, sheet: 1);
        Assert.Equal(4, book.Calculator.NotCurrentCells);

        Assert.Equal((Nth(0), CalcBook.At("B2")), Next(0, "A1"));
        Assert.Equal((Nth(0), CalcBook.At("B5")), Next(0, "B2"));
        Assert.Equal((Nth(0), CalcBook.At("C1")), Next(0, "B5"));
        Assert.Equal((Nth(2), CalcBook.At("A9")), Next(0, "C1"));
        Assert.Equal((Nth(2), CalcBook.At("A9")), Next(1, "XFD1048576"));
        Assert.Equal((Nth(0), CalcBook.At("B2")), Next(2, "A9"));
        Assert.Equal((Nth(0), CalcBook.At("B2")), book.Calculator.NextNotCurrent(Nth(0), CalcBook.At("C1"), sheet => sheet == Nth(0)));
        Assert.Null(book.Calculator.NextNotCurrent(Nth(0), default, sheet => sheet == Nth(1)));

        (SheetId, CellRef)? Next(int sheet, string after) => book.Calculator.NextNotCurrent(Nth(sheet), CalcBook.At(after), _ => true);
    }

    // A view asks for hundreds of cells before the formulas are read. A sheet is gone through once for all of them, and again when something may have changed the answer.
    [Fact]
    public void ASheetIsGoneThroughOnceForAFormulaWithoutAValue()
    {
        var book = new CalculatedBook("One", "Two").Fill("A1", 1).Fill("B1", "=A1*2", 2).Fill("A1", "=One!A1", sheet: 1).Fill("B1", "=One!A1*2", 2, sheet: 1);
        for (var i = 0; i < 100; i++)
        {
            Assert.Null(Ask("B1"));
            Assert.Equal(1, Ask("A1")?.Number);
            Assert.False(book.Calculator.IsCurrent(Nth(1), CalcBook.At("A1")));
        }

        Assert.Equal(2, book.Calculator.ValueSearches);

        // Once the formulas are read, each value is known for itself.
        Assert.True(book.Calculator.Prepare(() => false));
        Assert.Equal((2, false), (Ask("B1")?.Number, book.Calculator.IsCurrent(Nth(1), CalcBook.At("A1"))));

        // The value is there now, and the formulas are to be read anew: what was found out before does not hold any more.
        book.Run();
        book.Reopen();
        var fresh = new Calculator(book.Workbook, new CalcOptions(System.Globalization.CultureInfo.InvariantCulture, () => book.Now));
        Assert.True(fresh.IsCurrent(Nth(1), CalcBook.At("A1")));
        Assert.True(fresh.IsCurrent(Nth(1), CalcBook.At("A1")));
        Assert.Equal(2, fresh.ValueSearches);

        CellValue? Ask(string cell) => book.Calculator.EvaluateFrom(Nth(0), CalcBook.At("D1"), "=" + cell, CalcBook.At("D1"));
    }

    [Fact]
    public void AfterAResetTheMissingValuesAreLookedForAgain()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1*2").Fill("C1", "=A1*3", 3);
        Assert.False(book.Calculator.IsCurrent(Nth(0), CalcBook.At("C1")));

        // As when a sheet was read: the value of B1 is there meanwhile, and nothing was changed.
        book.Workbook.Sheets[0].SetResult(CalcBook.At("B1"), CellValue.Num(2));
        book.Calculator.Reset();

        Assert.True(book.Calculator.IsCurrent(Nth(0), CalcBook.At("C1")));
        Assert.Equal(2, book.Calculator.ValueSearches);
    }

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("No range.", nameof(text));

    private static bool Enter(CalculatedBook book, string range)
    {
        var isDone = book.Calculator.RunEntered(() => false, (Nth(0), Range(range)));
        Assert.Equal(0, book.Calculator.Failures);
        return isDone;
    }
}
