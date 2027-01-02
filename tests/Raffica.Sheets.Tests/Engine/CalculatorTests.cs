using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class CalculatorTests
{
    private const int Long = 1_000_000;

    // The values of a file are wrong on purpose: they show what was calculated.
    [Fact]
    public void OpeningCalculatesNothing()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1+1", 77).Fill("C1", "=NOW()", 88).Fill("D1", "=B1+C1", 99).Open();

        Assert.True(book.Calculator.IsPrepared);
        Assert.Equal(0, book.Calculator.WaitingCells);
        Assert.True(book.Calculator.CachedValuesAreCurrent);
        book.Run();

        Assert.Equal("B1=77 Current, C1=88 Current, D1=99 Current", book.Show("B1", "C1", "D1"));
        Assert.Equal(0, book.Calculator.Evaluations);
        Assert.False(book.Workbook.Sheets[0].ResultsChanged);
        Assert.False(book.Workbook.Sheets[0].IsDirty);
    }

    [Fact]
    public void OnlyWhatAnEditReachesIsCalculated()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).Fill("B1", "=A1+1", 2).Fill("C1", "=SUM(A1:B1)", 3).Fill("B2", "=A2+1", 77).Fill("C2", "=B2+1", 88).Open();

        book.Edit("A1", 5);
        Assert.Equal(CellState.Waiting, book.State("B1"));
        Assert.Equal(2, book.Calculator.WaitingCells);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Run();

        Assert.Equal("B1=6 Current, C1=11 Current, B2=77 Current, C2=88 Current", book.Show("B1", "C1", "B2", "C2"));
        Assert.Equal(2, book.Calculator.Evaluations);
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void TheFirstEditNeedsNoFullCalculation()
    {
        var book = new CalculatedBook("Data", "Sums");
        for (var row = 1; row <= 2_000; row++)
        {
            book.Fill($"A{row}", row).Fill($"B{row}", $"=A{row}*2", row * 2);
        }

        book.Fill("A1", "=SUM(Data!B:B)", 4_002_000, 1).Open();
        book.EditAndRun("A1000", 0);

        Assert.Equal(2, book.Calculator.Evaluations);
        Assert.Equal(CellValue.Num(0), book["B1000"]);
        Assert.Equal(CellValue.Num(4_000_000), book["A1", 1]);
    }

    [Fact]
    public void AFormulaWithoutAStoredValueIsCalculated()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1+1").Fill("C1", "=B1*10", 77).Fill("D1", "=A1*5", 88).Open();

        Assert.Equal("B1=- Waiting, C1=77 Current, D1=88 Current", book.Show("B1", "C1", "D1"));
        Assert.Equal(1, book.Calculator.WaitingCells);
        book.Run();

        // What reads it was not calculated from this value either.
        Assert.Equal("B1=2 Current, C1=20 Current, D1=88 Current", book.Show("B1", "C1", "D1"));
        Assert.Equal(2, book.Calculator.Evaluations);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AChainOfAMillionCellsIsCalculated(bool isUpwards, bool isIndirect)
    {
        // Upwards the first formula needs all others; with INDIRECT nobody knows it before it is calculated.
        var length = isIndirect ? 20_000 : Long;
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var start = new CellRef(isUpwards ? length - 1 : 0, 0);
        sheet.SetValue(start, CellValue.Num(1));
        var formula = isIndirect ? "INDIRECT(\"A\"&ROW()+1)+1" : isUpwards ? "A2+1" : "A1+1";
        var anchor = new CellRef(isUpwards ? 0 : 1, 0);
        var id = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, formula, anchor, new CellRange(anchor, new CellRef(anchor.Row + length - 2, 0)), []));
        for (var i = 0; i < length - 1; i++)
        {
            sheet.Cells.SetFormula(anchor.Row + i, 0, id);
        }

        var calculator = new Calculator(workbook, new CalcOptions(System.Globalization.CultureInfo.InvariantCulture, () => default));
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    Assert.True(calculator.Run(() => false));
                    Assert.Equal(CellValue.Num(length), sheet.Cells.Get(length - 1 - start.Row, 0));

                    sheet.SetValue(start, CellValue.Num(11));
                    calculator.CellsChanged(Nth(0), new CellRange(start, start));
                    // What is volatile begins to wait with the run.
                    Assert.Equal(isIndirect ? 0 : length - 1, calculator.WaitingCells);
                    Assert.True(calculator.Run(() => false));
                }
                catch (Exception e)
                {
                    failure = e;
                }
            },
            256 * 1024);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
        Assert.Equal(CellValue.Num(length + 10), sheet.Cells.Get(length - 1 - start.Row, 0));
        Assert.True(calculator.CachedValuesAreCurrent);
        Assert.InRange(calculator.Evaluations, 2 * (length - 1), isIndirect ? 4 * length : 2 * (length - 1));
    }

    [Fact]
    public void VolatileCellsFollowEveryRunAndDirtyNothing()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=NOW()", 1).Fill("C1", "=B1+1", 2).Fill("D1", "=INDIRECT(\"A1\")", 77).Fill("E1", "=A1", 88).Open();
        book.Now = new DateTime(2026, 6, 15);
        book.Run();
        Assert.Equal(0, book.Calculator.Evaluations);

        book.Changed("Z9");
        Assert.Equal(0, book.Calculator.WaitingCells);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Run();
        Assert.Equal("B1=46188 Current, C1=46189 Current, D1=1 Current, E1=88 Current", book.Show("B1", "C1", "D1", "E1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.Now = book.Now.AddDays(1);
        book.Run();
        Assert.Equal("B1=46189 Current, C1=46190 Current", book.Show("B1", "C1"));
        Assert.Equal(6, book.Calculator.Evaluations);
        Assert.False(book.Workbook.Sheets[0].IsDirty);
        Assert.False(book.Workbook.ChangedCells);
    }

    [Fact]
    public void AnUnknownFunctionKeepsItsValueAndIsStaleAfterAnEditUpstream()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).Fill("B1", "=A1+1", 2).Fill("C1", "=MEDIAN(B1)", 2).Open();
        Assert.Equal(CellState.NotSupported, book.State("C1"));
        Assert.Equal(NotSupported.UnknownFunction, book.Calculator.ReasonOf(Nth(0), CalcBook.At("C1")));

        book.EditAndRun("A2", 3);
        Assert.Equal("C1=2 NotSupported", book.Show("C1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.EditAndRun("A1", 5);
        Assert.Equal("B1=6 Current, C1=2 Stale", book.Show("B1", "C1"));
        Assert.Equal(NotSupported.UnknownFunction, book.Calculator.ReasonOf(Nth(0), CalcBook.At("C1")));
        Assert.Equal(1, book.Calculator.NotCurrentCells);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ItsDependentsAreStaleToo()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=MEDIAN(A1)", 7).Fill("C1", "=B1+A1", 8).Fill("D1", "=C1*2", 16).Fill("E1", "=IF(A1>0,A1,B1)", 1).Open();

        book.EditAndRun("A1", 2);
        Assert.Equal("B1=7 Stale, C1=9 Stale, D1=18 Stale, E1=2 Current", book.Show("B1", "C1", "D1", "E1"));

        book.EditAndRun("B1", 5);
        Assert.Equal("B1=5 Current, C1=7 Current, D1=14 Current", book.Show("B1", "C1", "D1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // Excel knows the function and would show another value.
    [Fact]
    public void ATypedUnknownFunctionIsName()
    {
        var book = new CalculatedBook().Fill("A1", 1).Open();

        book.Edit("B1", "=MEDIAN(A1)");
        book.EditAndRun("C1", "=IFERROR(B1,3)");

        Assert.Equal("B1=#Name Stale, C1=3 Stale", book.Show("B1", "C1"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void WhatIsRefusedWhileItIsCalculatedKeepsItsValue()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("D1", "=_xlfn.XMATCH(1,A1:A1,A1)", 1).Fill("E1", "=D1", 1).Open();

        book.EditAndRun("A1", 3);
        Assert.Equal("D1=1 Stale, E1=1 Stale", book.Show("D1", "E1"));

        book.EditAndRun("A1", 1);
        Assert.Equal("D1=1 Current, E1=1 Current", book.Show("D1", "E1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData("=SUM(")]
    [InlineData("=SUM(Table1[x])")]
    [InlineData("=MEDIAN(1)+SUM(Sheet1:Sheet2!A1)")]
    [InlineData("=AVERAGEIF(C1:C9,1,D1)")]
    [InlineData("=RAND()")]
    [InlineData("=TOTAL(3)")]
    public void AFormulaThatDoesNotSayWhatItReadsIsStaleAfterAnyChange(string formula)
    {
        var book = new CalculatedBook("Sheet1", "Sheet2").Fill("A1", formula, 7).Fill("B1", "=A1+1", 8);
        book.Workbook.Names.Add(new DefinedName("TOTAL", null, "_xlfn.LAMBDA(_xlpm.x,_xlpm.x+Sheet1!$H$9)", false, []));
        book.Open();
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.Changed("H9");
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Run();

        Assert.Equal("A1=7 Stale, B1=8 Stale", book.Show("A1", "B1"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ADataTableAndWhatReadsItAreStaleAfterAnyChange()
    {
        var book = new CalculatedBook().Fill("B2", 1).Fill("B3", 2).Fill("C1", "=B3+1", 3).Fill("D1", "=E5", 0);
        var sheet = book.Workbook.Sheets[0];
        sheet.Cells.SetFormula(1, 1, sheet.Formulas.Add(new CellFormula(FormulaKind.DataTable, "", new CellRef(1, 1), new CellRange(new(1, 1), new(1_048_575, 1)), [])));
        book.Open();
        Assert.Equal(NotSupported.DataTable, book.Calculator.ReasonOf(Nth(0), new CellRef(1, 1)));

        book.Changed("Z9");
        book.Run();

        Assert.Equal("B2=1 Stale, B3=2 Stale, C1=3 Stale, D1=0 Current", book.Show("B2", "B3", "C1", "D1"));
    }

    [Fact]
    public void AnArrayFormulaOfOneCellAndALargerOneAreCalculated()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).FillArray("B1", "=SUM(A1:A2*A1:A2)", 5).FillArray("C1:C2", "=A1:A2*2", 2, 4).Fill("D1", "=C2+1", 5).Open();

        book.EditAndRun("A2", 3);

        Assert.Equal("B1=10 Current, C1=2 Current, C2=6 Current, D1=7 Current", book.Show("B1", "C1", "C2", "D1"));
        Assert.Equal(0, book.Calculator.NotCurrentCells);
    }

    [Fact]
    public void ANewArrayWithoutValuesIsCalculatedWithItsReaders()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).Fill("E1", "=D2+1", 1).Open();

        book.FillArray("D1:D2", "=A1:A2*2").Changed("D1:D2");
        book.Run();

        Assert.Equal("D1=2 Current, D2=4 Current, E1=5 Current", book.Show("D1", "D2", "E1"));
    }

    [Fact]
    public void ASheetWithLostFormulasIsNotWritten()
    {
        var book = new CalculatedBook("Lost", "Whole").Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("C1", "=A2", 0).Fill("A1", "=Lost!B1+Lost!A1", 3, 1).Fill("B1", "=A1", 3, 1);
        book.Workbook.Sheets[0].HasLostFormulas = true;
        book.Open();
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.EditAndRun("A1", 5);

        // C1 reads no cell that has changed as far as is known, but A2 may be one whose formula was lost.
        Assert.Equal("B1=2 Stale, C1=0 Stale", book.Show("B1", "C1"));
        Assert.False(book.Workbook.Sheets[0].ResultsChanged);
        Assert.Equal(CellValue.Num(7), book["A1", 1]);
        Assert.Equal(CellState.Stale, book.State("B1", 1));
    }

    [Fact]
    public void ACellWithALostFormulaMayBeOldAfterAnyChange()
    {
        var book = new CalculatedBook("Lost", "Whole").Fill("A1", 1);
        book.Workbook.Sheets[0].HasLostFormulas = true;
        book.Open();
        Assert.False(book.Calculator.HasUntoldIn(Nth(0), Editing.EditBook.Range("A1:B2")));

        book.EditAndRun("A1", 5, 1);

        Assert.Equal(0, book.Calculator.NotCurrentCells);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        Assert.True(book.Calculator.HasUnknown);
        Assert.Equal((true, false), (book.Calculator.HasUntoldIn(Nth(0), Editing.EditBook.Range("A1:B2")), book.Calculator.HasUntoldIn(Nth(1), Editing.EditBook.Range("A1:B2"))));
    }

    // The way from the change to these formulas can go through a cell whose formula nobody knows.
    [Fact]
    public void WhatReadsASheetWithLostFormulasIsStaleAfterAnyChange()
    {
        var book = new CalculatedBook("Whole", "Lost").Fill("A1", 1).Fill("B1", "=Lost!A1", 2).Fill("C1", "=B1+1", 3).Fill("D1", "=A1+1", 2).Fill("E1", "=MEDIAN(Lost!A1)", 2).Fill("F1", "=Rate", 2)
            .Fill("A1", 2, null, 1);
        book.Workbook.Names.Add(new DefinedName("Rate", null, "Lost!$A$1", false, []));
        book.Workbook.Sheets[1].HasLostFormulas = true;
        book.Reopen();
        book.Run();
        Assert.Equal("B1=2 Current, C1=3 Current, D1=2 Current, E1=2 NotSupported, F1=2 Current", book.Show("B1", "C1", "D1", "E1", "F1"));
        Assert.False(book.Calculator.HasUnknown);

        // Twice, and after the formulas are read again: they stay stale.
        for (var i = 0; i < 3; i++)
        {
            book.EditAndRun("A1", 5 + i);
            Assert.Equal($"B1=2 Stale, C1=3 Stale, D1={6 + i} Current, E1=2 Stale, F1=2 Stale", book.Show("B1", "C1", "D1", "E1", "F1"));
            Assert.Equal((4, true), (book.Calculator.NotCurrentCells, book.Calculator.HasUnknown));
            if (i == 1)
            {
                book.Calculator.Reset();
            }
        }

        // A formula that reads the sheet no more is current.
        book.EditAndRun("B1", "=A1");
        Assert.Equal("B1=7 Current, C1=8 Current", book.Show("B1", "C1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatReadsASheetThatCannotBeLoadedIsStaleAfterAnyChange(bool isKnownFirst)
    {
        var book = new CalculatedBook("Whole", "Damaged").Fill("A1", 1).Fill("B1", "=Damaged!A1", 2).Fill("C1", "=B1+1", 3).Fill("D1", "=A1+1", 2).FillArray("E1:E2", "=Damaged!A1:A2", 2, 2).Fill("F1", "=E2", 2);
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Open();
        if (isKnownFirst)
        {
            book.Calculator.CannotLoad(Nth(1));
            book.Run();
            Assert.Equal("B1=2 Current, E2=2 Current", book.Show("B1", "E2"));
            Assert.False(book.Calculator.HasUnknown);
            book.EditAndRun("A1", 5);
        }
        else
        {
            // As long as it can still be loaded nothing is said of what the change does not reach.
            book.EditAndRun("A1", 5);
            Assert.Equal("B1=2 Current", book.Show("B1"));
            book.Calculator.CannotLoad(Nth(1));
            book.Run();
        }

        Assert.Equal("B1=2 Stale, C1=3 Stale, D1=6 Current, E1=2 Stale, E2=2 Stale, F1=2 Stale", book.Show("B1", "C1", "D1", "E1", "E2", "F1"));
        Assert.Equal((false, true), (book.Calculator.CachedValuesAreCurrent, book.Calculator.HasUnknown));
    }

    // The second sheet is read later, as that of a large file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASheetThatIsLoadedLaterFollowsTheChangesBefore(bool isEditedFirst)
    {
        var book = new CalculatedBook("One", "Late").Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("C1", "=MEDIAN(A1)", 1).Fill("D1", "=A1+Late!H1", 5).Fill("E1", "=Late!H1", 77)
            .Fill("F1", "=Rate", 3).Fill("G1", "=A1").Fill("H1", 3)
            .Fill("A1", "=One!A1*2", 2, 1).Fill("B1", "=One!B1*2", 4, 1).Fill("C1", "=One!C1", 1, 1).Fill("D1", "=MEDIAN(One!A1)", 1, 1).Fill("E1", "=One!F1", 3, 1)
            .Fill("F1", "=One!G1", 9, 1).Fill("G1", "=H1", 88, 1).Fill("H1", 4, null, 1);
        book.Workbook.Names.Add(new DefinedName("Rate", null, "One!$H$1", false, []));
        book.Workbook.Sheets[1].IsLoaded = false;
        if (isEditedFirst)
        {
            book.Edit("A1", 5);
        }

        book.Open();
        if (!isEditedFirst)
        {
            book.Edit("A1", 5);
        }

        book.Run();
        Assert.Equal("B1=6 Current, D1=5 Stale, E1=77 Current", book.Show("B1", "D1", "E1"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Workbook.Names[0] = new DefinedName("Rate", null, "One!$A$1", false, []);
        book.Calculator.Reset();
        book.Run();

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        book.Run();

        Assert.Equal("B1=6 Current, C1=1 Stale, D1=9 Current, E1=77 Current, F1=5 Current, G1=5 Current", book.Show("B1", "C1", "D1", "E1", "F1", "G1"));
        string[] late = [.. "ABCDEFG".Select(col => $"{col}1={CalculatedBook.Text(book[$"{col}1", 1])} {book.State($"{col}1", 1)}")];

        // What nothing has reached keeps the value of the file.
        Assert.Equal(["A1=10 Current", "B1=12 Current", "C1=1 Stale", "D1=1 Stale", "E1=5 Current", "F1=5 Current", "G1=88 Current"], late);
    }

    // The sheet arrives while cells still wait: their readers there have not been seen yet.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatWaitsWhenASheetIsLoadedReachesItsReadersThere(bool isFull)
    {
        var book = new CalculatedBook("One", "Late").Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("C1", "=B1+1", 3).Fill("A1", "=One!C1", 3, 1).Fill("B1", "=A1*2", 6, 1);
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Open();
        if (isFull)
        {
            book.Calculator.MarkAll();
        }

        book.Edit("A1", 5);
        Assert.False(book.Calculator.Run(() => true));

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        Assert.True(book.Calculator.Prepare(() => false));
        Assert.Equal((CellState.Waiting, CellState.Waiting), (book.State("A1", 1), book.State("B1", 1)));
        book.Run();

        Assert.Equal((CellValue.Num(7), CellValue.Num(14)), (book["A1", 1], book["B1", 1]));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ANameThatChangesBeforeASheetIsLoadedReachesItsFormulas()
    {
        var book = new CalculatedBook("One", "Late").Fill("A1", 1).Fill("B1", 2).Fill("A1", "=Rate", 1, 1).Fill("B1", "=A1*2", 2, 1);
        book.Workbook.Names.Add(new DefinedName("Rate", null, "One!$A$1", false, []));
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Reopen();
        book.Workbook.Names[0] = new DefinedName("Rate", null, "One!$B$1", false, []);
        book.Calculator.Reset();
        book.Run();

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        book.Run();

        Assert.Equal((CellValue.Num(2), CellValue.Num(4)), (book["A1", 1], book["B1", 1]));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // What becomes stale at the end of a full calculation is not in the text of an INDIRECT that read it before.
    [Theory]
    [InlineData("INDIRECT(\"C1\")")]
    [InlineData("INDIRECT(\"C2\")")]
    [InlineData("OFFSET(A1,1,2)")]
    public void AFullCalculationTellsVolatileFormulasWhatIsStale(string formula)
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1+1", 77).Fill("C1", "=MEDIAN(B1)", 5).Fill("C2", "=C1+1", 6)
            .Fill("D1", "=" + formula, 6).Fill("E1", "=D1+1", 7).Fill("F1", "=INDIRECT(\"A1\")", 77).Open();

        book.Calculator.MarkAll();
        book.Run();

        Assert.Equal("B1=2 Current, C1=5 Stale, C2=6 Stale", book.Show("B1", "C1", "C2"));
        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("D1"), book.State("E1")));
        Assert.Equal("F1=1 Current", book.Show("F1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFullCalculationBeforeASheetIsLoadedReachesItToo(bool isPaused)
    {
        var book = new CalculatedBook("One", "Late").Fill("A1", 1).Fill("B1", "=A1+1", 77).Fill("C1", "=A1+2", 3).Fill("D1", "=Late!Z1", 5)
            .Fill("A1", "=One!B1", 77, 1).Fill("B1", "=MEDIAN(One!B1)", 77, 1).Fill("C1", "=MEDIAN(One!C1)", 3, 1).Fill("Z1", 6, null, 1);
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Open();
        book.Calculator.MarkAll();
        Assert.Equal(!isPaused, book.Calculator.Run(() => isPaused));

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        book.Run();

        Assert.Equal("B1=2 Current, D1=6 Current", book.Show("B1", "D1"));
        Assert.Equal(CellValue.Num(2), book["A1", 1]);
        Assert.Equal(CellState.Current, book.State("A1", 1));
        Assert.Equal(CellState.Stale, book.State("B1", 1));
        Assert.Equal(CellState.NotSupported, book.State("C1", 1));
    }

    [Fact]
    public void RemovingAFormulaRecalculatesItsReaders()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("C1", "=B1*10", 20).Open();

        book.EditAndRun("B1", null);
        Assert.Equal("B1=- Current, C1=0 Current", book.Show("B1", "C1"));

        var evaluations = book.Calculator.Evaluations;
        book.EditAndRun("A1", 5);
        Assert.Equal(evaluations, book.Calculator.Evaluations);
    }

    [Fact]
    public void RemovingAnArrayRecalculatesTheReadersOfItsResults()
    {
        foreach (var isPrepared in new[] { true, false })
        {
            var book = new CalculatedBook().FillArray("B1:B3", "=ROW(A1:A3)", 1, 2, 3).Fill("C1", "=SUM(B2:B3)", 5);
            book.Workbook.Sheets[0].Extras[new CellRef(0, 1)] = new CellExtra("1", null, false, null, null, null);
            if (isPrepared)
            {
                book.Open();
            }

            book.EditAndRun("B1", 7);

            Assert.Equal("B1=7 Current, B2=- Current, C1=0 Current", book.Show("B1", "B2", "C1"));
        }
    }

    [Fact]
    public void ResultsOnAnotherSheetMarkItForTheSave()
    {
        var book = new CalculatedBook("One", "Two", "Three").Fill("A1", 1).Fill("A1", "=One!A1+1", 2, 1).Fill("A1", "=One!B1", 0, 2).Open();

        book.EditAndRun("A1", 5);

        Assert.Equal(CellValue.Num(6), book["A1", 1]);
        Assert.Equal([false, true, false], book.Workbook.Sheets.Select(sheet => sheet.ResultsChanged));
        Assert.Equal([true, false, false], book.Workbook.Sheets.Select(sheet => sheet.IsDirty));
    }

    [Fact]
    public void ANameChangeRecalculatesItsReaders()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).Fill("B1", "=Rate*10", 10).Fill("C1", "=B1+1", 11).Fill("D1", "=A1", 77).Fill("E1", "=Late", CellValue.Err(CellError.Name));
        book.Workbook.Names.Add(new DefinedName("Rate", null, "Sheet1!$A$1", false, []));
        book.Open();
        book.Edit("A1", 1);

        book.Workbook.Names[0] = new DefinedName("Rate", null, "Sheet1!$A$2", false, []);
        book.Workbook.Names.Add(new DefinedName("Late", null, "5", false, []));
        book.Calculator.Reset();
        Assert.False(book.Calculator.IsPrepared);
        Assert.Equal(CellState.Waiting, book.State("D1"));
        book.Run();
        Assert.Equal("B1=20 Current, C1=21 Current, D1=1 Current, E1=5 Current", book.Show("B1", "C1", "D1", "E1"));

        var evaluations = book.Calculator.Evaluations;
        book.EditAndRun("A2", 3);
        Assert.Equal("B1=30 Current, C1=31 Current", book.Show("B1", "C1"));
        Assert.Equal(evaluations + 2, book.Calculator.Evaluations);
    }

    // A name that means something else reaches its formulas, supported or not, and no others.
    [Fact]
    public void AResetReachesOnlyWhatUsesAChangedName()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=MEDIAN(A1)", 7).Fill("C1", "=MEDIAN(Rate)", 7).Fill("D1", "=Other", 7).Fill("E1", "=RAND()", 7)
            .Fill("F1", "=Sheet1!A1", 7).Fill("G1", "=FOO(A1)", 7);
        book.Workbook.Names.Add(new DefinedName("Rate", null, "Sheet1!$A$1", false, []));
        book.Workbook.Names.Add(new DefinedName("Other", null, "Sheet1!$A$1", false, []));
        book.Reopen();

        // Nothing has changed.
        book.Calculator.Reset();
        book.Run();
        Assert.Equal(0, book.Calculator.Evaluations);
        Assert.Equal("B1=7 NotSupported, C1=7 NotSupported, E1=7 NotSupported", book.Show("B1", "C1", "E1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.Workbook.Names[0] = new DefinedName("RATE", null, "Sheet1!$A$2", false, []);
        book.Workbook.Names.Add(new DefinedName("foo", null, "_xlfn.LAMBDA(_xlpm.x,1)", false, []));
        book.Calculator.Reset();
        book.Run();

        Assert.Equal("B1=7 NotSupported, C1=7 Stale, D1=7 Current, E1=7 Stale, F1=7 Current, G1=7 Stale", book.Show("B1", "C1", "D1", "E1", "F1", "G1"));
    }

    [Fact]
    public void LoadingASheetIsNoChange()
    {
        var book = new CalculatedBook("One", "Late").Fill("A1", "=RAND()", 7).Fill("B1", "=NOW()", 7).Fill("C1", "=SUM(Tickets[a])", 7).Fill("D1", "=MEDIAN(Late!A1)", 7)
            .Fill("A1", "=RAND()", 7, 1);
        book.Workbook.Sheets[1].Tables.Add(new SheetTable(1, "Tickets", new CellRange(new(4, 0), new(6, 1)), true, false, ["a", "b"], null, "<table/>"));
        var late = book.Workbook.Sheets[1];
        var table = late.Tables[0];
        late.Tables.Clear();
        late.IsLoaded = false;
        book.Reopen();

        late.IsLoaded = true;
        late.Tables.Add(table);
        book.Calculator.Reset();
        book.Run();

        Assert.Equal((0, 0), (book.Calculator.Evaluations, book.Calculator.NotCurrentCells));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void WhatFollowsEveryChangeIsNotCurrentOnASheetThatIsLoadedAfterOne()
    {
        var book = new CalculatedBook("One", "Late").Fill("A1", "=RAND()", 7, 1);
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Open();
        book.EditAndRun("Z9", 1);

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        Assert.True(book.Calculator.Prepare(() => false));

        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Run();
        Assert.Equal(CellState.Stale, book.State("A1", 1));
    }

    [Fact]
    public void ASheetThatIsAddedIsFound()
    {
        var book = new CalculatedBook().Fill("A1", "=Later!A1+1", CellValue.Err(CellError.Ref)).Open();

        book.Workbook.AddSheet("Later").SetValue(default, CellValue.Num(4));
        book.Calculator.Reset();
        Assert.True(book.Calculator.Prepare(() => false));
        Assert.Equal(1, book.Calculator.WaitingCells);
        book.Run();
        Assert.Equal(1, book.Calculator.Evaluations);

        Assert.Equal("A1=5 Current", book.Show("A1"));
    }

    [Fact]
    public void AFullCalculationKeepsWhatCannotBeCalculatedUnlessWhatItReadsMoves()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("B2", "=A1+2", 77).Fill("C1", "=MEDIAN(B1)", 2).Fill("C2", "=MEDIAN(B2)", 77)
            .Fill("D1", "=C1", 2).Fill("D2", "=C2", 77).FillArray("E1:E2", "=B1:B2", 2, 77).Fill("F1", "=E2", 77).Open();

        book.Calculator.MarkAll();
        Assert.Equal(8, book.Calculator.WaitingCells);
        book.Run();

        Assert.Equal("B1=2 Current, B2=3 Current, C1=2 NotSupported, C2=77 Stale, D1=2 Current, D2=77 Stale", book.Show("B1", "B2", "C1", "C2", "D1", "D2"));
        Assert.Equal("E1=2 Current, E2=3 Current, F1=3 Current", book.Show("E1", "E2", "F1"));

        // What an edit has reached is stale in a full calculation too.
        var edited = new CalculatedBook().Fill("A1", 1).Fill("C1", "=MEDIAN(A1)", 1).Open();
        edited.Edit("A1", 1);
        edited.Calculator.MarkAll();
        edited.Run();
        Assert.Equal("C1=1 Stale", edited.Show("C1"));
    }

    [Fact]
    public void ANormalFormulaWithAnArrayGivesItsFirstValue()
    {
        var book = new CalculatedBook().Fill("A1", 1).Open();

        book.EditAndRun("B1", "={3,4}*A1");

        Assert.Equal("B1=3 Current, C1=- Current", book.Show("B1", "C1"));
    }

    [Fact]
    public void ALongTextIsCut()
    {
        var book = new CalculatedBook().Fill("A1", new string('x', 20_000)).Open();

        book.EditAndRun("B1", "=A1&A1");

        Assert.Equal(32_767, book["B1"].TextLength);
    }

    [Fact]
    public void ReversedRunningSumsAreFollowedInOneWalkEach()
    {
        // Each formula reads all below it, and the first one is asked first.
        var book = new CalculatedBook().Fill("A3000", 1);
        for (var row = 1; row < 3_000; row++)
        {
            book.Fill($"B{row}", $"=MAX(B{row + 1}:B$3000)+1");
        }

        book.Open();
        book.Run();

        Assert.Equal(CellValue.Num(2_999), book["B1"]);
        Assert.Equal(2_999, book.Calculator.Evaluations);
    }

    [Fact]
    public void EveryWorkbookOfTheCorpusIsCalculatedToItsEnd()
    {
        var checkedBooks = 0;
        foreach (var (id, workbook) in CorpusFormulas.Load())
        {
            var calculator = new Calculator(workbook, new CalcOptions(System.Globalization.CultureInfo.InvariantCulture, () => new DateTime(2026, 6, 15)));
            calculator.MarkAll();
            Assert.True(calculator.Run(() => false), id);
            Assert.Equal(0, calculator.WaitingCells);
            Assert.False(workbook.IsDirty, id);
            checkedBooks += calculator.Evaluations > 0 ? 1 : 0;
        }

        Assert.InRange(checkedBooks, 10, 1_000);
    }
}
