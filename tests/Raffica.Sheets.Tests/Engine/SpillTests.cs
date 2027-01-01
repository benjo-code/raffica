using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>What fills more than one cell. What Excel does is in Docs/sheets-excel-check.md, "What formulas give (5.3a)".</summary>
public sealed class SpillTests
{
    [Fact]
    public void ASpillGrowsAndShrinks()
    {
        var book = Hits().Open();

        book.EditAndRun("A3", 9);
        Assert.Equal("D2:D4", book.Spill("D2"));
        Assert.Equal("D2=5 Current, D3=9 Current, D4=7 Current, D5=- Current", book.Show("D2", "D3", "D4", "D5"));

        book.Edit("A3", 1);
        book.EditAndRun("A4", 1);
        Assert.Equal("D2", book.Spill("D2"));
        Assert.Equal("D2=5 Current, D3=- Current, D4=- Current", book.Show("D2", "D3", "D4"));

        Assert.True(book.Workbook.Sheets[0].IsDynamicArray(CalcBook.At("D2")));
        Assert.Equal(new CellExtra("1", null, false, null, null, null), book.Workbook.Sheets[0].Extras[CalcBook.At("D2")]);
        Assert.True(book.Calculator.CachedValuesAreCurrent);
        Assert.Equal(0, book.Calculator.WaitingCells);

        // Nothing is left that could stand in the way of another one.
        book.EditDynamic("C4", "=SEQUENCE(1,2)");
        book.Run();
        Assert.Equal("C4:D4", book.Spill("C4"));
    }

    [Fact]
    public void AReaderOfTheRangeFollows()
    {
        var book = Hits().Fill("F1", "=SUM(D2#)", 12).Fill("F2", "=SUM(D:D)", 12).Fill("F3", "=D4", 0).Fill("F4", "=D3+1", 8).Fill("F5", "=ROWS(D2#)", 2).Fill("G1", "=F1", 12)
            .Fill("F6", "=SUM(D9:D12)", 0).Open();

        book.Edit("A3", 9);
        Assert.Equal(CellState.Waiting, book.State("D3"));
        book.Run();
        Assert.Equal(
            "F1=21 Current, F2=21 Current, F3=7 Current, F4=10 Current, F5=3 Current, G1=21 Current, F6=0 Current",
            book.Show("F1", "F2", "F3", "F4", "F5", "G1", "F6"));

        book.Edit("A3", 1);
        book.EditAndRun("A4", 1);
        Assert.Equal("F1=5 Current, F2=5 Current, F3=0 Current, F4=1 Current, F5=1 Current, G1=5 Current", book.Show("F1", "F2", "F3", "F4", "F5", "G1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ReadersOfNewCellsAreCalculatedWhereverTheyStand()
    {
        // The sizes follow each other from right to left, against the order of the columns, and nothing says so before the ranges have grown.
        var book = new CalculatedBook().Fill("A1", 1);
        const int Length = 40;
        for (var i = 0; i < Length; i++)
        {
            var before = new CellRef(1, Length - i + 1).ToString()[..^1];
            book.FillDynamic(new CellRef(1, Length - i).ToString(), i == 0 ? "=SEQUENCE(A1)" : $"=SEQUENCE(COUNT({before}3:{before}99)+1)", 1);
        }

        book.Fill("A3", "=SUM(B2:B99)", 1).Open();
        book.EditAndRun("A1", 5);

        Assert.Equal("B2:B6", book.Spill("B2"));
        Assert.Equal("A3=15 Current", book.Show("A3"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ABlockedSpillShowsSpillAndComesBack()
    {
        var book = Hits().Fill("F1", "=SUM(D2#)", 12).Fill("F2", "=SUM(D2:D9)", 12).Fill("F3", "=ISERROR(D2)", false).Fill("D4", "in the way").Open();

        book.EditAndRun("A3", 9);
        Assert.Equal("D2", book.Spill("D2"));
        Assert.Equal("D2=#Spill Current, D3=- Current, D4=\"in the way\" Current", book.Show("D2", "D3", "D4"));
        Assert.Equal("F1=#Spill Current, F2=#Spill Current, F3=TRUE Current", book.Show("F1", "F2", "F3"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        // Nothing of the anchor is told: only the cell that was in the way.
        book.EditAndRun("D4", null);
        Assert.Equal("D2:D4", book.Spill("D2"));
        Assert.Equal("D2=5 Current, D3=9 Current, D4=7 Current, F1=21 Current, F2=21 Current, F3=FALSE Current", book.Show("D2", "D3", "D4", "F1", "F2", "F3"));
    }

    [Theory]
    [InlineData("=\"\"")]
    [InlineData("=1/0")]
    [InlineData("")]
    [InlineData(false)]
    public void AnyValueAndAnyFormulaIsInTheWay(object value)
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("D3", value).Open();
        book.EditDynamic("D2", "=SEQUENCE(A1+1)");
        book.Run();
        Assert.Equal("D2=#Spill Current", book.Show("D2"));

        // One cell has nothing in its way.
        book.EditAndRun("A1", 0);
        Assert.Equal("D2=1 Current", book.Show("D2"));
        Assert.Equal("D2", book.Spill("D2"));
    }

    [Fact]
    public void ACellWithNothingButAStyleIsNotInTheWay()
    {
        var book = new CalculatedBook();
        book.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        book.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 1, 0, 0, "<xf/>"));
        book.Workbook.Sheets[0].SetStyle(CalcBook.At("D3"), 1);
        book.Open();

        book.EditDynamic("D2", "=SEQUENCE(3)");
        book.Run();

        Assert.Equal("D2:D4", book.Spill("D2"));
        Assert.Equal(1, book.Workbook.Sheets[0].Cells.Style(2, 3));
    }

    [Fact]
    public void AMergeIsInTheWay()
    {
        var book = new CalculatedBook().Fill("A1", 3).FillDynamic("D2:D4", "=SEQUENCE(A1)", 1, 2, 3).Open();
        var merge = new CellRange(CalcBook.At("D4"), CalcBook.At("E5"));

        book.Workbook.Sheets[0].Merges.Add(merge);
        book.Changed("D4:E5");
        book.Run();
        Assert.Equal("D2=#Spill Current, D3=- Current", book.Show("D2", "D3"));

        book.Workbook.Sheets[0].Merges.Clear();
        book.Changed("D4:E5");
        book.Run();
        Assert.Equal("D2:D4", book.Spill("D2"));

        // The result of one cell is at home in a merged one.
        book.Workbook.Sheets[0].Merges.Add(new CellRange(CalcBook.At("D2"), CalcBook.At("E2")));
        book.Changed("D2:E2");
        book.EditAndRun("A1", 1);
        Assert.Equal("D2=1 Current", book.Show("D2"));
        book.EditAndRun("A1", 2);
        Assert.Equal("D2=#Spill Current", book.Show("D2"));
    }

    [Fact]
    public void ATableIsInTheWayEvenWhereItIsEmpty()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("D4", "head").FillDynamic("D2", "=SEQUENCE(A1)", 1).FillDynamic("F5", "=SEQUENCE(A1)", 1);
        book.Workbook.Sheets[0].Tables.Add(new SheetTable(1, "Table1", new CellRange(CalcBook.At("E3"), CalcBook.At("F9")), true, false, ["a", "b"], null, "<table/>"));
        book.Open();

        book.EditAndRun("A1", 2);

        // Below the first one is nothing but the head beside the table.
        Assert.Equal("D2:D3", book.Spill("D2"));
        Assert.Equal("F5=#Spill Current", book.Show("F5"));
    }

    [Fact]
    public void ManyMergesAreLookedAtOnce()
    {
        var book = new CalculatedBook().Fill("A1", 1);
        for (var i = 0; i < 2_000; i++)
        {
            book.Workbook.Sheets[0].Merges.Add(new CellRange(new CellRef(i, 20), new CellRef(i, 21)));
        }

        for (var i = 2; i < 200; i++)
        {
            book.FillDynamic($"D{i}", i == 77 ? "=SEQUENCE(1,A1+20)" : "=SEQUENCE(1,A1)", 1);
        }

        book.Open();
        book.EditAndRun("A1", 2);

        Assert.Equal("D77=#Spill Current, D78=1 Current, E78=2 Current", book.Show("D77", "D78", "E78"));
        Assert.InRange(book.Calculator.SpillLooks, 1, 60_000);
    }

    [Fact]
    public void ASpillOffTheSheetIsSpill()
    {
        var book = new CalculatedBook().Fill("A1", 2).FillDynamic("D1048575:D1048576", "=SEQUENCE(A1)", 1, 2).FillDynamic("XFD3", "=SEQUENCE(1,A1)", 1).Open();

        book.EditAndRun("A1", 3);
        Assert.Equal("D1048575=#Spill Current, D1048576=- Current, XFD3=#Spill Current", book.Show("D1048575", "D1048576", "XFD3"));

        book.EditAndRun("A1", 1);
        Assert.Equal("D1048575=1 Current, XFD3=1 Current", book.Show("D1048575", "XFD3"));

        book.EditAndRun("A1", 1_048_576);
        Assert.Equal("D1048575=#Spill Current", book.Show("D1048575"));
    }

    [Fact]
    public void ASpillFromTheFileIsNotRewrittenOnOpen()
    {
        // Values that the formula would not give: what the file says counts until something changes.
        var book = new CalculatedBook().Fill("A1", 3).FillDynamic("D2:D4", "=SEQUENCE(A1)", 7, 8, 9).Fill("F1", "=SUM(D2#)", 24).Fill("Z1", 1).Open();

        book.Run();
        book.EditAndRun("Z1", 2);

        Assert.Equal("D2=7 Current, D3=8 Current, D4=9 Current, F1=24 Current", book.Show("D2", "D3", "D4", "F1"));
        Assert.Equal(0, book.Calculator.Evaluations);
        Assert.False(book.Workbook.Sheets[0].ResultsChanged);
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ABlockedSpillOfAFileComesBackAfterTheFirstChange()
    {
        // Excel writes #VALUE! with value metadata for #SPILL!, Sheets does without, and nothing says what was in the way.
        foreach (var (error, metadata) in new[] { (CellError.Value, "1"), (CellError.Value, null), (CellError.Spill, null) })
        {
            var book = new CalculatedBook().FillDynamic("D2", "=SEQUENCE(3)", CellValue.Err(error)).Fill("D3", "x");
            book.Workbook.Sheets[0].Extras[CalcBook.At("D2")] = new CellExtra("1", metadata, false, null, null, null);
            book.Open();
            book.Run();
            Assert.Equal(0, book.Calculator.Evaluations);

            book.EditAndRun("D3", null);

            Assert.Equal("D2:D4", book.Spill("D2"));
            Assert.Equal("D2=1 Current, D3=2 Current, D4=3 Current", book.Show("D2", "D3", "D4"));
        }
    }

    [Fact]
    public void AnOldArrayKeepsItsRange()
    {
        var workbook = CorpusFormulas.Load().Single(b => b.Id == "generated-formulas").Workbook;
        var calculator = new Calculator(workbook, new CalcOptions(CultureInfo.InvariantCulture, () => new DateTime(2026, 6, 15)));
        var data = workbook.Sheets.Single(s => s.Name == "Data");
        var formulas = workbook.Sheets.Single(s => s.Formulas.Ranged.Any(id => s.Formulas[id].Range?.ToString() == "C4:C6"));

        data.SetValue(CalcBook.At("A3"), CellValue.Num(100));
        calculator.CellsChanged(data.Id, new CellRange(CalcBook.At("A3"), CalcBook.At("A3")));
        Assert.True(calculator.Run(() => false));

        Assert.Equal(new CellRange(CalcBook.At("C4"), CalcBook.At("C6")), calculator.SpillOf(formulas.Id, CalcBook.At("C4")));
        for (var row = 0; row < 3; row++)
        {
            Assert.Equal(CellValue.Num(data.Cells.Get(1 + row, 0).Number + 10), formulas.Cells.Get(3 + row, 2));
            Assert.Equal(CellState.Current, calculator.StateOf(formulas.Id, new CellRef(3 + row, 2)));
        }
    }

    [Theory]
    [InlineData("=A1*10", "10 10 10 10 10 10")]
    [InlineData("=B1:C1*A1", "2 3 2 3 2 3")]
    [InlineData("=A1:A3*A1", "1 1 4 4 7 7")]
    [InlineData("=A1:B2*A1", "1 2 4 5 #NA #NA")]
    [InlineData("=A1:C5*A1", "1 2 4 5 7 8")]
    [InlineData("=Z1:Z3", "0 0 0 0 0 0")]
    [InlineData("=A1/0", "#Div0 #Div0 #Div0 #Div0 #Div0 #Div0")]
    [InlineData("=FILTER(A1:A3,A1:A3>99)", "#Calc #Calc #Calc #Calc #Calc #Calc")]
    [InlineData("=ROW()", "5 5 6 6 7 7")]
    [InlineData("=COLUMN()", "4 5 4 5 4 5")]
    [InlineData("=SUM(ROW())", "18 18 18 18 18 18")]
    [InlineData("=INDEX(A1:A3,ROW()-4)", "1 1 4 4 7 7")]
    [InlineData("=IF(ROW()=6,A1,COLUMN())", "4 5 1 1 4 5")]
    public void AnOldArrayFillsItsRange(string formula, string expected)
    {
        var book = new CalculatedBook().Fill("A1", 5).Fill("B1", 2).Fill("C1", 3).Fill("A2", 4).Fill("B2", 5).Fill("C2", 6).Fill("A3", 7).Fill("B3", 8).Fill("C3", 9)
            .FillArray("D5:E7", formula, 9, 9, 9, 9, 9, 9).Fill("G1", "=E7", 9).Open();

        book.EditAndRun("A1", 1);
        book.Calculator.MarkAll();
        book.Run();

        string[] cells = ["D5", "E5", "D6", "E6", "D7", "E7"];
        Assert.Equal(expected, string.Join(' ', cells.Select(c => CalculatedBook.Text(book[c]))));
        Assert.All(cells, c => Assert.Equal(CellState.Current, book.State(c)));
        Assert.Equal("D5:E7", book.Spill("D5"));
        Assert.Equal(book["E7"], book["G1"]);
    }

    [Fact]
    public void TheRowOfAFormulaThatSpillsIsOneNumber()
    {
        var book = new CalculatedBook().Open();
        book.EditDynamic("D2", "=SEQUENCE(3)*ROW()");
        book.Run();
        Assert.Equal("D2=2 Current, D3=4 Current, D4=6 Current", book.Show("D2", "D3", "D4"));
    }

    [Fact]
    public void AnArrayWithoutValuesIsCalculated()
    {
        // Typed, or from a program that writes no results. Its cells are empty, and so may only some of them be.
        foreach (var stored in new object[][] { [], [2], [2, 4] })
        {
            var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).Fill("A3", 3).FillArray("C1:C3", "=A1:A3*2", stored).Fill("E1", "=C3+1", 1).Fill("E2", "=SUM(C1#)", 1).Open();
            Assert.Equal(CellState.Waiting, book.State("C3"));
            Assert.Equal(1, book.Calculator.WaitingCells);
            Assert.False(book.Calculator.CachedValuesAreCurrent);

            book.Run();

            Assert.Equal("C1=2 Current, C2=4 Current, C3=6 Current, E1=7 Current, E2=12 Current", book.Show("C1", "C2", "C3", "E1", "E2"));
            Assert.True(book.Calculator.CachedValuesAreCurrent);
        }
    }

    [Fact]
    public void AnArrayThatCannotBeCalculatedKeepsItsValuesAndIsFlagged()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 2).FillArray("C1:C2", "=MEDIAN(A1:A2)*A1:A2", 7, 8).FillDynamic("D1:D2", "=MEDIAN(A1:A2)*A1:A2", 7, 8)
            .Fill("E1", "=C2+D2", 16).FillArray("F1:F2", "=MEDIAN(1)").Fill("G1", "=F2", 0).Open();

        book.EditAndRun("A1", 5);

        Assert.Equal("C1=7 Stale, C2=8 Stale, D1=7 Stale, D2=8 Stale, E1=16 Stale", book.Show("C1", "C2", "D1", "D2", "E1"));
        Assert.Equal("F1=#Name Stale, F2=#Name Stale, G1=#Name Stale", book.Show("F1", "F2", "G1"));
        Assert.Equal("D1:D2", book.Spill("D1"));
        Assert.Equal(NotSupported.UnknownFunction, book.Calculator.ReasonOf(Nth(0), CalcBook.At("C2")));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ASheetWithLostFormulasGetsNoSpill()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C1:C2", "=SEQUENCE(A1+1)", 1, 2).FillArray("D1:D2", "=A1:A2").Fill("E1", "=SUM(C1#)", 3);
        book.Workbook.Sheets[0].HasLostFormulas = true;
        book.Open();

        book.EditAndRun("A1", 4);

        Assert.Equal("C1:C2", book.Spill("C1"));
        Assert.Equal("C1=1 Stale, C2=2 Stale, E1=3 Stale, D1=- Stale", book.Show("C1", "C2", "E1", "D1"));
        Assert.False(book.Workbook.Sheets[0].ResultsChanged);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void WhereTwoSpillsWantTheSameCellsTheOneThatHasThemKeepsThem()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 4).FillDynamic("C4", "=SEQUENCE(1,A1)", 1).FillDynamic("D2:D5", "=SEQUENCE(A2)", 1, 2, 3, 4).Open();

        book.EditAndRun("A1", 3);
        Assert.Equal("C4=#Spill Current, D4=3 Current", book.Show("C4", "D4"));

        // Both change: the first one asks for the place before the other has left it.
        book.EditAndRun("A2", 2);
        Assert.Equal("C4=1 Current, D4=2 Current, E4=3 Current, D3=2 Current", book.Show("C4", "D4", "E4", "D3"));

        book.EditAndRun("A2", 4);
        Assert.Equal("D2=#Spill Current, D3=- Current, D4=2 Current", book.Show("D2", "D3", "D4"));

        book.Calculator.MarkAll();
        book.Run();
        Assert.Equal("D2=#Spill Current, C4=1 Current, D4=2 Current", book.Show("D2", "C4", "D4"));
    }

    [Fact]
    public void WhoGetsAFreePlaceDoesNotDependOnWhereTheCalculationBegins()
    {
        foreach (var view in new[] { "A1:B9", "D2", "C4", "G1" })
        {
            var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C4", "=SEQUENCE(1,A1)", 1).FillDynamic("D2", "=SEQUENCE(A1)", 1).Fill("G1", "=SUM(D2:D5)", 1)
                .Fill("G2", "=SUM(C4:F4)", 1).Open();
            book.Edit("A1", 4);
            Assert.True(CellRange.TryParse(view, out var cells));
            Assert.True(book.Calculator.Run(() => false, Nth(0), cells));

            Assert.Equal("C4=1 Current, D4=2 Current, D2=#Spill Current, D3=- Current, G1=#Spill Current, G2=10 Current", book.Show("C4", "D4", "D2", "D3", "G1", "G2"));
            Assert.True(book.Calculator.CachedValuesAreCurrent);
        }
    }

    [Fact]
    public void TwoSpillsInEachOthersWayEnd()
    {
        // Each has four cells as long as the other one does not reach into its row or column.
        var book = new CalculatedBook().Fill("A1", 0).Fill("G1", "=SUM(D3:D9)", 0)
            .FillDynamic("B4", "=SEQUENCE(1,IF(ISNUMBER(D3),2,1)+A1*0)", 1).FillDynamic("D2", "=SEQUENCE(IF(ISNUMBER(C4),1,4)+A1*0)", 1).Open();

        book.EditAndRun("A1", 1);

        // D2 wants D3 to the end, and may get it in another program.
        Assert.Equal("B4=#Spill Stale, C4=- Current, D2=#Spill Stale, D3=- Stale", book.Show("B4", "C4", "D2", "D3"));
        Assert.Equal(0, book.Calculator.WaitingCells);
        Assert.InRange(book.Calculator.Evaluations, 32, 200);
        Assert.False(book.Calculator.CachedValuesAreCurrent);

        // It is tried anew by the next change.
        book.EditAndRun("B4", 7);
        Assert.Equal("B4=7 Current, D2:D5", book.Show("B4") + ", " + book.Spill("D2"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData("=COUNT(D3:D9)+2")]
    [InlineData("=COUNT(D3:D9)+1")]
    [InlineData("=COUNT(D2#)+1")]
    public void ASizeThatDependsOnItselfIsNeverShownAsCurrentUnlessItFits(string size)
    {
        var book = new CalculatedBook().Fill("A1", 1).Open();
        book.Edit("F1", size);
        book.EditDynamic("D2", "=SEQUENCE(F1)");
        book.Run();

        Assert.Equal(0, book.Calculator.WaitingCells);
        if (book.State("D2") == CellState.Current && book.State("F1") == CellState.Current)
        {
            Assert.Equal(CalculatedBook.Text(book["F1"]), CalculatedBook.Text(book.Calculator.Evaluate(Nth(0), CalcBook.At("F1"), size[1..], isArray: false)[0, 0]));
            var spill = book.Calculator.SpillOf(Nth(0), CalcBook.At("D2"))!.Value;
            Assert.Equal(book["F1"].Number, spill.Last.Row - spill.First.Row + 1);
        }
        else
        {
            Assert.False(book.Calculator.CachedValuesAreCurrent);
        }
    }

    [Fact]
    public void ARangeThatShrinksCanEndACircle()
    {
        // F1 reads the range as long as it is there. Without it there is no circle, and a workbook that was calculated anew shows none.
        var book = new CalculatedBook().Fill("A1", 0).FillDynamic("D2:D4", "=SEQUENCE(F1)", 1, 2, 3).Fill("F1", "=IF(A1=1,SUM(D3:D9)*0+1,3)", 3).Open();

        book.EditAndRun("A1", 1);

        Assert.Equal("D2=1 Current, D3=- Current, F1=1 Current", book.Show("D2", "D3", "F1"));
        Assert.Equal("D2", book.Spill("D2"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void AnOldArrayThatReadsItselfIsACycle()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillArray("C1:C3", "=C1:C3+A1", 1, 1, 1).Fill("E1", "=C2+1", 2).Open();

        book.EditAndRun("A1", 2);

        Assert.Equal("C1=0 Cycle, C2=0 Cycle, C3=0 Cycle, E1=1 Current", book.Show("C1", "C2", "C3", "E1"));

        // The circle may go through one of the other cells.
        book = new CalculatedBook().Fill("A1", 1).FillArray("C1:C3", "=A1+F1", 1, 1, 1).Fill("F1", "=C2", 0).Open();
        book.EditAndRun("A1", 2);
        Assert.Equal("C1=0 Cycle, C2=0 Cycle, C3=0 Cycle, F1=0 Cycle", book.Show("C1", "C2", "C3", "F1"));
    }

    [Fact]
    public void WithIterationsACircleKeepsItsSpill()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("D2:D3", "=SEQUENCE(2)*F1*A1", 5, 10).Fill("F1", "=D3", 10).Open();
        book.Workbook.Calc = book.Workbook.Calc with { OtherAttributes = [new RawAttr("", "iterate", "", "1")] };

        book.EditAndRun("A1", 2);

        Assert.Equal("D2=5 Cycle, D3=10 Cycle, F1=10 Cycle", book.Show("D2", "D3", "F1"));
        Assert.Equal("D2:D3", book.Spill("D2"));
    }

    [Fact]
    public void ACellThatIsTypedOverTheAnchorTakesTheSpillWithIt()
    {
        var book = new CalculatedBook().FillDynamic("D2:D4", "=SEQUENCE(3)", 1, 2, 3).FillDynamic("C3", "=SEQUENCE(1,2)", CellValue.Err(CellError.Spill)).Fill("F1", "=SUM(D3:D9)", 5).Open();
        book.Changed("C3");
        book.Run();
        Assert.Equal("C3=#Spill Current", book.Show("C3"));

        book.EditAndRun("D2", 7);

        Assert.Equal("D2=7 Current, C3=1 Current, D3=2 Current, D4=- Current, F1=2 Current", book.Show("D2", "C3", "D3", "D4", "F1"));
        Assert.Null(book.Spill("D2"));
        Assert.Null(book.Spill("D3"));
        Assert.Equal("C3:D3", book.Spill("C3"));
    }

    [Fact]
    public void TheHashBehindAnOldArrayIsItsRange()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillArray("C1:D3", "=A1:B3+1", 1, 1, 1, 1, 1, 1).Fill("F1", "=SUM(C1#)", 6).Fill("F2", "=SUM(C2#)", 0).Open();

        book.EditAndRun("A1", 4);

        Assert.Equal("F1=10 Current", book.Show("F1"));
        book.Changed("F2");
        book.Run();
        Assert.Equal("F2=#Ref Current", book.Show("F2"));
    }

    [Fact]
    public void AFullCalculationKnowsWhichCellsOfASpillMoved()
    {
        // MEDIAN is not calculated: it is stale when what it reads got another value, and only then.
        var book = new CalculatedBook().Fill("A1", 3).FillDynamic("D2:D4", "=SEQUENCE(A1)", 1, 2, 99).Fill("F1", "=MEDIAN(D2:D3)", 1.5).Fill("F2", "=MEDIAN(D4)", 99).Fill("G1", "=F2", 99).Open();

        book.Calculator.MarkAll();
        Assert.Equal(4, book.Calculator.WaitingCells);
        book.Run();

        Assert.Equal("D4=3 Current, F1=1.5 NotSupported, F2=99 Stale, G1=99 Stale", book.Show("D4", "F1", "F2", "G1"));

        // Cells that a range has gained or lost moved too.
        book = new CalculatedBook().FillDynamic("D2:D3", "=SEQUENCE(3)", 1, 2).Fill("F1", "=MEDIAN(D4)", 0).FillDynamic("E2:E3", "=SEQUENCE(1)", 1, 2).Fill("F2", "=MEDIAN(E3)", 2).Open();
        book.Calculator.MarkAll();
        book.Run();
        Assert.Equal("D4=3 Current, F1=0 Stale, E3=- Current, F2=2 Stale", book.Show("D4", "F1", "E3", "F2"));
    }

    [Fact]
    public void APausedCalculationEndsTheSame()
    {
        for (var stop = 1; stop < 12; stop++)
        {
            var book = Hits().Fill("F1", "=SUM(D2#)", 12).FillDynamic("H1:H2", "=D2#*2", 10, 14).Fill("J1", "=SUM(H:H)", 24).Open();
            book.Edit("A3", 9);
            var asked = 0;
            Assert.False(book.Calculator.Run(() => ++asked == stop));
            book.Edit("A2", 8);
            book.Run();

            Assert.Equal("D2=8 Current, D4=7 Current, F1=24 Current, H3=14 Current, J1=48 Current", book.Show("D2", "D4", "F1", "H3", "J1"));
            Assert.Equal("H1:H3", book.Spill("H1"));
            Assert.True(book.Calculator.CachedValuesAreCurrent);
        }
    }

    // Between the last formula and the second look at the volatile ones nothing waits, and yet a file must not be saved as calculated.
    [Fact]
    public void APauseBeforeTheVolatileFormulasAreAskedAgainIsNotTheEnd()
    {
        var pauses = 0;
        for (var steps = 1; steps < 40; steps++)
        {
            var book = Hits().Fill("F1", "=SUM(INDIRECT(\"D4:D9\"))", 0).Open();
            book.Edit("A3", 9);
            var left = steps;
            pauses += book.Calculator.Run(() => left-- == 0, Nth(0), new CellRange(CalcBook.At("F1"), CalcBook.At("F1"))) ? 0 : 1;

            Assert.True(!book.Calculator.CachedValuesAreCurrent || CalculatedBook.Text(book["F1"]) == "7", $"After {steps} steps.");
        }

        Assert.InRange(pauses, 5, 38);
    }

    [Fact]
    public void AResetKeepsWhatWaits()
    {
        var book = Hits().Fill("F1", "=SUM(D3:D9)", 7).Open();
        book.Edit("A3", 9);
        book.Calculator.Reset();
        Assert.True(book.Calculator.Prepare(() => false));
        Assert.Equal(CellState.Waiting, book.State("D3"));
        Assert.Equal(2, book.Calculator.WaitingCells);
        book.Run();
        Assert.Equal("D3=9 Current, D4=7 Current, F1=16 Current", book.Show("D3", "D4", "F1"));

        // What a blocked formula wants is not in the workbook, so it is asked again.
        book.EditAndRun("D5", "x");
        book.EditAndRun("A5", 9);
        Assert.Equal("D2=#Spill Current", book.Show("D2"));
        book.Calculator.Reset();
        book.EditAndRun("D5", null);
        Assert.Equal("D2:D5", book.Spill("D2"));
    }

    [Fact]
    public async Task ASaveHoldsTheSpill()
    {
        var entry = Path.Combine(TestData.Root, "testdata", "sheets-corpus");
        var path = CorpusCheck.Resolve(entry, CorpusManifest.Load(entry).Files.Single(f => f.Id == "generated-dynamic-arrays").Path)!;
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var calculator = new Calculator(file.Workbook, new CalcOptions(CultureInfo.InvariantCulture, () => new DateTime(2026, 6, 15)));
        var sheet = file.Workbook.Sheets[0];
        void Edit(string cell, CellValue value)
        {
            Assert.Equal(CellChange.Changed, sheet.SetValue(CalcBook.At(cell), value));
            calculator.CellsChanged(Nth(0), new CellRange(CalcBook.At(cell), CalcBook.At(cell)));
        }

        Edit("A3", CellValue.Str("new"));
        Edit("B3", CellValue.Num(50));
        Assert.True(calculator.Run(() => false));
        Assert.True(calculator.CachedValuesAreCurrent);
        Assert.Equal("D2:D6", calculator.SpillOf(Nth(0), CalcBook.At("D2")).ToString());
        Assert.Equal("F2:G6", calculator.SpillOf(Nth(0), CalcBook.At("F2")).ToString());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));
        saved.AssertHolds(file.Workbook);
        Assert.False(saved.Report!.FullCalcOnLoad);
        Assert.Contains("ref=\"F2:G6\"", saved.Text("xl/worksheets/sheet1.xml"), StringComparison.Ordinal);

        // And one that is blocked.
        Edit("D7", CellValue.Str("x"));
        Edit("A4", CellValue.Str("newer"));
        Assert.True(calculator.Run(() => false));
        Assert.Equal(CellValue.Err(CellError.Spill), sheet.Cells.Get(1, 3));
        saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));
        Assert.Contains("ref=\"D2\"", saved.Text("xl/worksheets/sheet1.xml"), StringComparison.Ordinal);
        Assert.True(saved.Report!.FullCalcOnLoad);

        // It reads as #VALUE!, until the full calculation that the file asks for.
        using var again = saved.Open();
        Assert.Equal(["sheet 1 D2: value"], WorkbookComparer.Differences(file.Workbook, again.Workbook));
        calculator = new Calculator(again.Workbook, new CalcOptions(CultureInfo.InvariantCulture, () => new DateTime(2026, 6, 15)));
        Assert.True(calculator.Run(() => false));
        Assert.Equal(CellValue.Err(CellError.Spill), again.Workbook.Sheets[0].Cells.Get(1, 3));
        Assert.True(calculator.CachedValuesAreCurrent);
        sheet = again.Workbook.Sheets[0];
        Edit("D7", default);
        Assert.True(calculator.Run(() => false));
        Assert.Equal("D2:D7", calculator.SpillOf(Nth(0), CalcBook.At("D2")).ToString());
    }

    [Fact]
    public void TenThousandAnchorsDoNotCostTenThousandLooksPerEdit()
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 1);
        for (var i = 0; i < 10_000; i++)
        {
            // Two columns of spills with a row between, one in ten without its place.
            var row = 3 * (i / 2);
            var col = 3 + (4 * (i % 2));
            var cells = new CellRange(new CellRef(row, col), new CellRef(row + 1, col + 1));
            if (i % 10 == 9)
            {
                book.FillDynamic(cells.First.ToString(), "=SEQUENCE(A2+1,2)", CellValue.Err(CellError.Spill)).Fill(cells.Last.ToString(), "x");
            }
            else
            {
                book.FillDynamic(cells.ToString(), i == 5_000 ? "=SEQUENCE(A1+1,2)" : "=SEQUENCE(A2+1,2)", 1, 2, 3, 4);
            }
        }

        // The first change asks those without a place what they want.
        book.Open();
        book.EditAndRun("Z7", 0);
        var before = book.Calculator.SpillLooks;
        book.EditAndRun("A1", 2);
        Assert.Equal(CellValue.Num(6), book.Workbook.Sheets[0].Cells.Get(7_502, 4));

        book.EditAndRun("A1", 1);
        book.EditAndRun("Z7", 1);
        Assert.InRange(book.Calculator.SpillLooks - before, 1, 1_000);
    }

    [Fact]
    public void AnArrayThatOverlapsAnotherOneIsNotTouched()
    {
        // No program writes this. Neither knows which cells are its own.
        var book = new CalculatedBook().Fill("A1", 1).FillArray("C2:E2", "=A1*2", 2, 2, 2).FillArray("D1:D3", "=A1*3", 3, 3, 3).Fill("G1", "=D3", 3).Open();

        book.EditAndRun("A1", 2);

        Assert.Equal("C2=2 Stale, E2=2 Stale, D1=3 Stale, D3=3 Stale, G1=3 Stale", book.Show("C2", "E2", "D1", "D3", "G1"));
    }

    [Fact]
    public void AFormulaInsideAnOldArrayLeavesItAsItIs()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillArray("C1:C3", "=A1:A3", 1, 1, 1);
        book.Workbook.Sheets[0].Cells.SetFormula(1, 2, book.Workbook.Sheets[0].Formulas.Add(new CellFormula(FormulaKind.Normal, "A1+7", CalcBook.At("C2"), null, [])));
        book.Open();

        book.EditAndRun("A1", 2);

        Assert.Equal("C1=1 Stale, C2=9 Current, C3=1 Stale", book.Show("C1", "C2", "C3"));
    }

    // D2# has a reference to D2 alone, whose value is the same before and after.
    [Theory]
    [InlineData("D2:D3", 1, 2)]
    [InlineData("D2:D5", 1, 2, 3, 9)]
    [InlineData("D2:D6", 1, 2, 3, 4, 5)]
    public void AFullCalculationTellsReadersOfTheHashThatTheSpillChanged(string range, params int[] stored)
    {
        var book = new CalculatedBook().FillDynamic(range, "=SEQUENCE(4)", [.. stored.Cast<object>()]).Fill("F1", "=MEDIAN(D2#)", 2).Fill("G1", "=F1+1", 3).Open();

        book.Calculator.MarkAll();
        book.Run();

        Assert.Equal("F1=2 Stale, G1=3 Stale", book.Show("F1", "G1"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData("D2:D4", 1, 2, 99)]
    [InlineData("D2:D3", 1, 2)]
    [InlineData("D2:D5", 1, 2, 3, 96)]
    public void ASheetThatIsLoadedLaterFollowsTheSpill(string range, params int[] stored)
    {
        var book = new CalculatedBook("One", "Late").FillDynamic(range, "=SEQUENCE(3)", [.. stored.Cast<object>()]).Fill("A1", "=SUM(One!D2#)", 102, 1);
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Open();
        book.Calculator.MarkAll();
        book.Run();

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        book.Run();

        Assert.Equal((CellValue.Num(6), CellState.Current), (book["A1", 1], book.State("A1", 1)));
    }

    // The text of an array that was replaced long ago is still in the table of the sheet.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatStandsWhereAnArrayWasOnceStaysStale(bool isArray)
    {
        var book = new CalculatedBook().Fill("A1", 1).Fill("A2", 3).FillDynamic("D2:D4", "=SEQUENCE(3)", 1, 2, 3).Fill("G1", "=D3+1", 3).Fill("G2", "=D4+1", 4).Open();
        book.EditAndRun("D2", 7);
        if (isArray)
        {
            book.FillArray("D3:D4", "=MEDIAN(A1:A2)", 2, 2);
        }
        else
        {
            book.Fill("D3", "=MEDIAN(A1:A2)", 2);
        }

        book.Changed("D3:D4");
        book.Run();
        book.EditAndRun("A1", 9);
        var before = book.Show("D3", "D4", "G1", "G2");
        Assert.Equal(isArray ? "D3=2 Stale, D4=2 Stale, G1=3 Stale, G2=3 Stale" : "D3=2 Stale, D4=- Current, G1=3 Stale, G2=1 Current", before);

        book.Calculator.Reset();
        book.EditAndRun("D2", 8);

        Assert.Equal(before, book.Show("D3", "D4", "G1", "G2"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void AnArrayThatGoesLeavesTheStateOfTheOneThatOverlappedIt()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("C2:E2", "=A1*2", 2, 2, 2).FillArray("D1:D3", "=A1*3", 3, 3, 3).Fill("G1", "=D2", 3).Open();
        book.EditAndRun("A1", 2);

        book.EditAndRun("C2", 5);

        Assert.Equal("C2=5 Current, D1=3 Stale, D2=- Stale, D3=3 Stale, G1=0 Stale", book.Show("C2", "D1", "D2", "D3", "G1"));
    }

    // The first cell of the spill decides whether what reads "#" is in a circle, and its value is too old.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACircleThroughASpillThatAStaleValueLedIntoIsStale(bool iterates)
    {
        var book = new CalculatedBook().Fill("A1", 9).Fill("B1", "=MEDIAN(A1)", 9).Fill("B2", 10).FillDynamic("D2:D3", "=IF(B1>4,F1,B2)*{1;1}", 10, 10).Fill("F1", "=SUM(D2#)", 20)
            .Fill("G1", "=F1+1", 21).Open();
        book.Workbook.Calc = book.Workbook.Calc with { OtherAttributes = iterates ? [new RawAttr("", "iterate", "", "1")] : [] };

        book.EditAndRun("A1", 1);

        Assert.Equal((CellState.Stale, CellState.Stale, CellState.Stale, CellState.Stale), (book.State("B1"), book.State("D2"), book.State("F1"), book.State("G1")));
    }

    [Fact]
    public void ASheetThatIsLoadedLaterKnowsOfAnArrayThatWasTakenOutBeforeTheFormulasWereRead()
    {
        var book = new CalculatedBook("One", "Late").FillDynamic("D2:D4", "=SEQUENCE(3)", 1, 2, 3).Fill("A1", "=SUM(One!D3:D9)", 5, 1);
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Workbook.MarkClean();
        book.EditAndRun("D2", 7);

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        book.Run();

        Assert.Equal((CellValue.Num(0), CellState.Current), (book["A1", 1], book.State("A1", 1)));
    }

    [Fact]
    public void ASpillThatBeginsWithTheSpillErrorOfAnotherCellIsWhole()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("B1", "=SEQUENCE(1,2)*A1", CellValue.Err(CellError.Spill)).Fill("C1", "x").Fill("B2", 5).Fill("B3", 6)
            .FillDynamic("H2:H4", "=B1:B3*A1", CellValue.Err(CellError.Spill), 5, 6).Fill("J1", "=ROWS(H2#)", 3).Fill("J2", "=COUNT(H2#)", 2).Fill("J3", "=ROWS(B1#)", 1).Open();

        book.EditAndRun("A1", 2);

        Assert.Equal("H2=#Spill Current, H3=10 Current, J1=3 Current, J2=2 Current, J3=1 Current", book.Show("H2", "H3", "J1", "J2", "J3"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArrayWithoutValuesOnASheetWithLostFormulasIsStaleInEveryCell(bool hasFirst)
    {
        var book = new CalculatedBook("Lost", "Whole").Fill("A1", 1).FillArray("C1:D2", "=A1:B2", hasFirst ? [1] : []).Fill("A1", "=Lost!D1+1", 1, 1).Fill("A2", "=SUM(Lost!D2:D9)", 0, 1);
        book.Workbook.Sheets[0].HasLostFormulas = true;
        book.Open();

        book.Run();

        Assert.Equal((CellState.Stale, CellState.Stale, CellState.Stale, CellState.Stale), (book.State("C1"), book.State("D1"), book.State("C2"), book.State("D2")));
        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("A1", 1), book.State("A2", 1)));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void ArraysThatOverlapWithoutValuesAreStaleInEveryCell()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillArray("C1:D3", "=A1+1").FillArray("D2:E4", "=A1+2").Fill("G1", "=E4+1", 1).Fill("G2", "=D1+1", 1).Open();

        book.Run();

        Assert.Equal("D1=- Stale, D3=- Stale, E4=- Stale, G1=1 Stale, G2=1 Stale", book.Show("D1", "D3", "E4", "G1", "G2"));
    }

    [Fact]
    public void AnArrayThatIsTooLargeIsStaleInEveryCell()
    {
        var book = new CalculatedBook("One", "Two").FillDynamic("C1:XFD1048576", "=A1+1").Fill("A1", "=One!AA500000+1", 1, 1).Fill("A2", "=SUM(One!ZZ7:ZZ9)", 0, 1).Fill("A3", "=One!B7+1", 1, 1).Open();
        book.Run();

        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("C1"), book.State("AA500000")));
        Assert.Equal((CellState.Stale, CellState.Stale, CellState.Current), (book.State("A1", 1), book.State("A2", 1), book.State("A3", 1)));

        // It is known after the formulas are read again, and gone with the array.
        book.Calculator.Reset();
        book.Changed("ZZ8");
        book.Run();
        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("AA500000"), book.State("A2", 1)));
        book.EditAndRun("C1", 5);
        Assert.Equal((CellState.Current, CellState.Current, CellState.Current), (book.State("AA500000"), book.State("A1", 1), book.State("A2", 1)));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void AnArrayThatIsTakenOutBeforeTheFormulasAreReadLeavesNothingStale()
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("D1:D2", "=MEDIAN(A1)*A1:A2", 7, 8).Fill("F1", "=SUM(D1:D2)", 15).Open();
        book.EditAndRun("A1", 2);
        Assert.Equal("D2=8 Stale, F1=15 Stale", book.Show("D2", "F1"));

        book.Calculator.Reset();
        book.EditAndRun("D1", 3);

        Assert.Equal("D1=3 Current, D2=- Current, F1=3 Current", book.Show("D1", "D2", "F1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("D2")]
    [InlineData("F1")]
    [InlineData("C3")]
    [InlineData("D4")]
    public void ACircleWithIterationsThatFreesCellsEnds(string? first)
    {
        var book = new CalculatedBook().Fill("A1", 1).FillDynamic("D2:D4", "=SEQUENCE(3)*F1").Fill("F1", "=D3").FillDynamic("C3", "=SEQUENCE(1,2)*A1", CellValue.Err(CellError.Spill)).Open();
        book.Workbook.Calc = book.Workbook.Calc with { OtherAttributes = [new RawAttr("", "iterate", "", "1")] };
        var view = first is null ? default : new CellRange(CalcBook.At(first), CalcBook.At(first));

        book.Changed("A1");
        Assert.True(book.Calculator.Run(() => false, first is null ? SheetId.None : Nth(0), view));

        // Which of the values iterations end with is not known, so the circle is marked, and nobody knows then whether C3 has room. It has its cells still, and all the
        // same wherever the calculation began.
        Assert.Equal(("D2:D4", "C3"), (book.Spill("D2"), book.Spill("C3")));
        Assert.Equal("D2=2 Cycle, D3=4 Cycle, D4=6 Cycle, F1=2 Cycle, C3=#Spill Stale", book.Show("D2", "D3", "D4", "F1", "C3"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    // Excel writes #VALUE! for #SPILL! and #CALC!, and so does Sheets, which asks for a full calculation then.
    [Fact]
    public void AFileThatAsksForAFullCalculationGetsOne()
    {
        var book = Flagged(new CalculatedBook().Fill("A1", 1).Fill("A2", 2).Fill("B1", "=SUM(FILTER(A1:A3,A1:A3>9))", CellValue.Err(CellError.Value))
            .FillDynamic("D1", "=SEQUENCE(3)", CellValue.Err(CellError.Value)).Fill("D2", "x"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        Assert.Equal(CellState.Waiting, book.State("B1"));

        book.Run();

        Assert.Equal("B1=#Calc Current, D1=#Spill Current", book.Show("B1", "D1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        // Once: the workbook says so still. Only the formula without room is asked again after its text was read.
        var evaluations = book.Calculator.Evaluations;
        book.Calculator.Reset();
        book.Run();
        Assert.Equal(evaluations + 1, book.Calculator.Evaluations);
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASheetThatIsLoadedLaterGetsTheFullCalculationOfTheFileToo(bool isDone)
    {
        var book = new CalculatedBook("One", "Late").Fill("A1", 1).Fill("B1", "=Late!C1+1", 77).Fill("B2", "=B1", 77)
            .Fill("A1", 5, null, 1).Fill("C1", "=A1*2", 77, 1).Fill("C2", "=MEDIAN(A1)", 5, 1).Fill("C3", "=MEDIAN(C1)", 77, 1).Fill("C4", "=C3+1", 78, 1);
        book.Workbook.Sheets[1].IsLoaded = false;
        Flagged(book);
        Assert.Equal(isDone, book.Calculator.Run(() => !isDone));
        Assert.False(book.Calculator.CachedValuesAreCurrent);

        book.Workbook.Sheets[1].IsLoaded = true;
        book.Calculator.Reset();
        book.Run();

        Assert.Equal("B1=11 Current, B2=11 Current", book.Show("B1", "B2"));
        Assert.Equal((CellValue.Num(10), CellState.Current), (book["C1", 1], book.State("C1", 1)));
        Assert.Equal((CellState.Stale, CellState.Stale, CellState.Stale), (book.State("C2", 1), book.State("C3", 1), book.State("C4", 1)));

        var evaluations = book.Calculator.Evaluations;
        book.Calculator.Reset();
        book.Run();
        Assert.Equal(evaluations, book.Calculator.Evaluations);
    }

    // A save asks for the calculation when such a value is an old one, and the file does not say which.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFormulaThatCannotBeCalculatedIsStaleInAFileThatAsksForACalculation(bool marksAll)
    {
        var book = Flagged(new CalculatedBook().Fill("A1", 9).Fill("B1", "=MEDIAN(A1)", 3).Fill("B2", "=B1*2", 6).Fill("B3", "=A1+1", 77));
        if (marksAll)
        {
            book.Calculator.MarkAll();
        }

        book.Run();

        Assert.Equal("B1=3 Stale, B2=6 Stale, B3=10 Current", book.Show("B1", "B2", "B3"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    // Excel calculates a file with forceFullCalc whenever it opens it, and one with calcCompleted="0" not at all.
    [Theory]
    [InlineData("forceFullCalc", "1", "B1=10 Current, B2=3 Stale")]
    [InlineData("forceFullCalc", "true", "B1=10 Current, B2=3 Stale")]
    [InlineData("forceFullCalc", "0", "B1=77 Current, B2=3 NotSupported")]
    [InlineData("calcCompleted", "0", "B1=77 Current, B2=3 NotSupported")]
    public void AFileIsCalculatedWhenItIsOpenedWhereExcelDoesSo(string attribute, string value, string expected)
    {
        var book = new CalculatedBook().Fill("A1", 9).Fill("B1", "=A1+1", 77).Fill("B2", "=MEDIAN(A1)", 3);
        book.Workbook.Calc = book.Workbook.Calc with { OtherAttributes = [new RawAttr("", attribute, "", value)] };
        book = book.Reopen();

        book.Run();

        Assert.Equal(expected, book.Show("B1", "B2"));
    }

    private static CalculatedBook Flagged(CalculatedBook book)
    {
        book.Workbook.Calc = book.Workbook.Calc with { FullCalcOnLoad = true };
        return book.Reopen();
    }

    // Two numbers above 4 in A2:A5, and a third one to come.
    private static CalculatedBook Hits() =>
        new CalculatedBook().Fill("A2", 5).Fill("A3", 1).Fill("A4", 7).Fill("A5", 2).FillDynamic("D2:D3", "=_xlfn._xlws.FILTER(A2:A9,A2:A9>4)", 5, 7);
}
