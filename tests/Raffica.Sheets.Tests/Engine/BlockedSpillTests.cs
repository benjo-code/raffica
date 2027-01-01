using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>
/// An array formula without room because of another one whose size nobody knows: that one is stale. Whether #SPILL! is right there is not known either.
/// </summary>
public sealed class BlockedSpillTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WhatAStaleSpillBlocksIsStale(bool isBlockedBefore, bool isFull)
    {
        // The array that is in the way cannot be calculated itself.
        var book = new CalculatedBook().Fill("A1", 2).Fill("A2", 2).FillDynamic("D2:D4", "=SEQUENCE(MEDIAN(A1:A2)+1)", 1, 2, 3)
            .Fill("G1", "=IF(ISERROR(C4),1,2)", 2).Fill("G2", "=IF(ISERROR(INDIRECT(\"C4\")),1,2)", 2).Fill("G3", "=ROWS(C4#)", 1).Open();
        if (isBlockedBefore)
        {
            book.EditDynamic("C4", "=SEQUENCE(1,2)");
            book.Run();
            Assert.Equal("C4=#Spill Current, G1=1 Current, G2=1 Current", book.Show("C4", "G1", "G2"));
        }

        book.Edit("A1", 1);
        book.Edit("A2", 1);
        if (!isBlockedBefore)
        {
            book.EditDynamic("C4", "=SEQUENCE(1,2)");
        }

        if (isFull)
        {
            book.Calculator.MarkAll();
        }

        book.Run();

        Assert.Equal("D2=1 Stale, D4=3 Stale, C4=#Spill Stale", book.Show("D2", "D4", "C4"));
        Assert.Equal((CellState.Stale, CellState.Stale, CellState.Stale), (book.State("G1"), book.State("G2"), book.State("G3")));

        // It goes on to be so, without another look at it for a change elsewhere.
        var evaluations = book.Calculator.Evaluations;
        book.EditAndRun("H9", 1);
        Assert.Equal(evaluations + 1, book.Calculator.Evaluations);
        Assert.Equal("C4=#Spill Stale", book.Show("C4"));

        book.Calculator.Reset();
        book.Run();
        Assert.Equal("C4=#Spill Stale, G1=1 Stale, G2=1 Stale", book.Show("C4", "G1", "G2"));
    }

    [Theory]
    [InlineData(1, "D2=1 Current, D3=2 Current, D4=2 Current, C4=1 Current, G1=2 Current, H4=3 Current")]
    [InlineData(2, "D2=1 Current, D3=2 Current, D4=3 Current, C4=#Spill Current, G1=1 Current, H4=1 Current")]
    public void WhenTheSpillInTheWayIsKnownAgainTheOtherIsAskedAgain(int size, string expected)
    {
        var book = Blocked();
        Assert.Equal("B1=2 Stale, D4=3 Stale, C4=#Spill Stale, G1=1 Stale", book.Show("B1", "D4", "C4", "G1"));

        book.EditAndRun("B1", size);

        Assert.Equal(expected, book.Show("D2", "D3", "D4", "C4", "G1", "H4"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void WhenTheSpillInTheWayGoesTheOtherHasRoom()
    {
        var book = Blocked();

        book.EditAndRun("D2", null);

        Assert.Equal("C4=1 Current, D4=2 Current, E4=3 Current, G1=2 Current", book.Show("C4", "D4", "E4", "G1"));
    }

    // The cells it would have are known, so what reads one of them does not know its value either.
    [Fact]
    public void WhatItWouldFillIsStaleToo()
    {
        var book = Blocked();

        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("H4"), book.State("H5")));
        Assert.Equal(CellState.Stale, book.State("E4"));
        Assert.Equal(CellState.Current, book.State("F4"));
        Assert.Equal("H6=1 Current", book.Show("H6"));

        // The formula is taken out: nothing would fill them any more.
        book.EditAndRun("C4", null);
        Assert.Equal("E4=- Current, H4=1 Current, H5=1 Current, G1=2 Current", book.Show("E4", "H4", "H5", "G1"));
    }

    [Theory]
    [InlineData("a value")]
    [InlineData("a formula")]
    [InlineData("merged cells")]
    [InlineData("an array of the older kind")]
    [InlineData("the first cell of the spill")]
    public void ASpillThatHasNoRoomInAnyCaseIsCurrent(string obstacle)
    {
        var book = Blocked(edit: book =>
        {
            switch (obstacle)
            {
                case "a value":
                    book.Fill("E4", 5);
                    break;
                case "a formula":
                    book.Fill("E4", "=B1", 5);
                    break;
                case "merged cells":
                    book.Workbook.Sheets[0].Merges.Add(new CellRange(CalcBook.At("E4"), CalcBook.At("E5")));
                    break;
                case "an array of the older kind":
                    book.FillArray("E3:E4", "=B1:B2", 1, 1);
                    break;
                default:
                    book.Fill("C1", "=SEQUENCE(2,2)", 1).FillDynamic("C2", "=SEQUENCE(1,2)", CellValue.Err(CellError.Spill));
                    break;
            }
        });

        var cell = obstacle == "the first cell of the spill" ? "C2" : "C4";
        Assert.Equal($"{cell}=#Spill Current", book.Show(cell));
        Assert.Equal(CellState.Stale, book.State("D4"));

        if (obstacle == "a value")
        {
            Assert.Equal("G1=1 Current", book.Show("G1"));
            book.EditAndRun("E4", null);
            Assert.Equal("C4=#Spill Stale, G1=1 Stale", book.Show("C4", "G1"));
            book.EditAndRun("E4", 5);
            Assert.Equal("C4=#Spill Current, G1=1 Current", book.Show("C4", "G1"));
        }
    }

    // Both are new, and the one further to the left would take the cells of the other one.
    [Fact]
    public void ASpillThatHasTheCellsAsLongAsTheOtherHasNoRoomIsStale()
    {
        var book = Blocked(edit: book => book.FillDynamic("E3", "=SEQUENCE(2)"));

        Assert.Equal("C4=#Spill Stale, E3=1 Stale, E4=2 Stale", book.Show("C4", "E3", "E4"));

        book.EditAndRun("B1", 2);
        Assert.Equal("C4=#Spill Current, E3=1 Current, E4=2 Current", book.Show("C4", "E3", "E4"));
    }

    // One blocks the next: the first is stale, so the second may have room or not, and so on.
    [Fact]
    public void AChainOfBlockedSpillsIsStale()
    {
        var book = new CalculatedBook().Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("D2:D4", "=SEQUENCE(B1+1)", 1, 2, 3).Open();
        book.Edit("A1", 1);
        book.Run();
        book.EditDynamic("C4", "=SEQUENCE(1,2)");
        book.Edit("H1", "=IF(ISERROR(C4),1,2)");
        book.EditDynamic("J2", "=SEQUENCE(H1+1)");
        book.Run();
        book.EditDynamic("I3", "=SEQUENCE(1,2)");
        book.Run();
        Assert.Equal("C4=#Spill Stale, H1=1 Stale, J3=2 Stale, I3=#Spill Stale", book.Show("C4", "H1", "J3", "I3"));

        book.EditAndRun("B1", 1);
        Assert.Equal("C4=1 Current, H1=2 Current, J4=3 Current, I3=#Spill Current", book.Show("C4", "H1", "J4", "I3"));
    }

    // The size of the one in the way depends on whether the other has room.
    [Fact]
    public void ASpillThatReadsTheOneItBlocksIsKnownAgainToo()
    {
        var book = new CalculatedBook().Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("D2:D4", "=SEQUENCE(IF(ISERROR(C4),B1+1,3))", 1, 2, 3)
            .FillDynamic("C4", "=SEQUENCE(1,2)", CellValue.Err(CellError.Spill)).Open();
        book.EditAndRun("A1", 3);
        Assert.Equal("D2=1 Stale, D4=3 Stale, C4=#Spill Stale", book.Show("D2", "D4", "C4"));

        book.EditAndRun("B1", 2);
        Assert.Equal("D2=1 Current, D4=3 Current, C4=#Spill Current", book.Show("D2", "D4", "C4"));
    }

    // What a circle with iterations has filled is not what Excel would have.
    [Fact]
    public void ACircleWithIterationsInTheWayIsAsStaleAsForAReader()
    {
        var book = new CalculatedBook().FillDynamic("D2:D4", "=SEQUENCE(3)+F1*0", 1, 2, 3).Fill("F1", 0).Open();
        book.Workbook.Calc = book.Workbook.Calc with { OtherAttributes = [new RawAttr("", "iterate", "", "1")] };
        book.EditDynamic("C4", "=SEQUENCE(1,2)");
        book.Run();
        Assert.Equal("C4=#Spill Current", book.Show("C4"));

        book.EditAndRun("F1", "=D3");
        Assert.Equal("D2=1 Cycle, D4=3 Cycle, C4=#Spill Stale", book.Show("D2", "D4", "C4"));

        book.EditAndRun("F1", 0);
        Assert.Equal("D2=1 Current, D4=3 Current, C4=#Spill Current", book.Show("D2", "D4", "C4"));
    }

    // The size comes from the clock, which goes on each time it is read. The formula has it itself, or from another cell.
    [Theory]
    [InlineData("grows", false)]
    [InlineData("grows", true)]
    [InlineData("one or the other", false)]
    [InlineData("one or the other", true)]
    [InlineData("a single cell or not", false)]
    [InlineData("a single cell or not", true)]
    [InlineData("anything", false)]
    [InlineData("anything", true)]
    [InlineData("past the edge of the sheet or not", true)]
    [InlineData("has room or not", true)]
    public void ASpillThatWantsAnotherSizeEachTimeComesToAnEnd(string sizes, bool isInACell)
    {
        var (random, reads, last) = (new Random(7), 0, 0);
        int Next() => sizes switch
        {
            "grows" => 2 + ++reads,
            "one or the other" => 2 + (++reads % 2),
            "a single cell or not" => 1 + (++reads % 2),
            "has room or not" => 2 + (++reads % 2),
            "past the edge of the sheet or not" => ++reads % 2 == 0 ? 20_000 : 3,
            _ => random.Next(2, 16_000),
        };
        var book = new CalculatedBook().Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("D2:D4", "=SEQUENCE(B1+1)", 1, 2, 3)
            .Fill("G1", "=IF(ISERROR(C4),1,2)", 2).Fill("H1", "=SUM(C4:XFD4)", 3).Fill("H2", "=SUM(INDIRECT(\"D4:E4\"))", 3)
            .Fill("H3", "=SUM(E4:F4)", 0).Fill("A9", 3).Open();
        book.EditAndRun("A1", 1);
        book.Clock = () => new DateTime(2026, 1, 1).AddDays(last = Next());
        var size = sizes == "has room or not" ? "IF(A9=3,1,2),IF(A9=3,3,1)" : "1,A9";
        book.Edit("A9", isInACell ? "=NOW()-DATE(2026,1,1)" : 0);
        book.EditDynamic("C4", $"=SEQUENCE({(isInACell ? size : "1,NOW()-DATE(2026,1,1)")})");

        for (var run = 0; run < 3; run++)
        {
            book.Edit("A8", run);
            RunToTheEnd(book);
            if (run == 1 && last is 1 or 20_000)
            {
                // It was calculated twice only and does not need the cells of the other one the second time.
                Assert.Equal(last == 1 ? "C4=1 Current, G1=2 Current" : "C4=#Spill Current, G1=1 Current", book.Show("C4", "G1"));
                continue;
            }

            Assert.Equal("C4=#Spill Stale", book.Show("C4"));
            Assert.Equal((CellState.Stale, CellState.Stale, CellState.Stale), (book.State("G1"), book.State("H1"), book.State("H2")));
            Assert.Equal(last >= 3 ? CellState.Stale : book.State("H3"), book.State("H3"));
            Assert.False(book.Calculator.CachedValuesAreCurrent);
            if (isInACell && size == "1,A9")
            {
                // Whatever it wants at last is stale, though it wanted other cells most of the time.
                Assert.Equal(CellValue.Num(last), book["A9"]);
                Assert.All(Enumerable.Range(3, last - 1), col => Assert.Equal(CellState.Stale, book.Calculator.StateOf(Nth(0), new CellRef(3, col))));
            }
        }

        // As soon as the size of the one in the way is known, it is known whether there is room.
        book.Clock = () => new DateTime(2026, 1, 1).AddDays(3);
        book.EditAndRun("B1", 1);
        Assert.Equal("D3=2 Current, C4=1 Current, D4=2 Current, E4=3 Current, G1=2 Current, H1=6 Current, H2=5 Current", book.Show("D3", "C4", "D4", "E4", "G1", "H1", "H2"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // It has its cells only as long as the one that would get them before it has no room, which changes with the clock.
    [Fact]
    public void SpillsThatPutEachOtherInDoubtEachTimeComeToAnEnd()
    {
        var reads = 0;
        var book = new CalculatedBook().Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("D2:D4", "=SEQUENCE(B1+1)", 1, 2, 3).Fill("H1", "=SUM(F3:F6)").Open();
        book.EditAndRun("A1", 1);
        book.Clock = () => new DateTime(2026, 1, 1).AddDays(++reads);
        book.EditDynamic("C4", "=SEQUENCE(1,2+MOD(NOW()-DATE(2026,1,1),5))");
        book.EditDynamic("E3", "=SEQUENCE(1+MOD(NOW()-DATE(2026,1,1),3))");
        book.EditDynamic("F3", "=SEQUENCE(1+MOD(NOW()-DATE(2026,1,1),4))");
        RunToTheEnd(book);

        Assert.Equal("C4=#Spill Stale", book.Show("C4"));
        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("E4"), book.State("H1")));
    }

    // It wants a row or a column each time and is in doubt for all between them then, but for what is there already.
    [Fact]
    public void WhatIsInACellAlreadyStaysCurrentWhereSuchASpillIsInDoubt()
    {
        var reads = 0;
        var book = new CalculatedBook().Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("D2:D4", "=SEQUENCE(B1+1)", 1, 2, 3)
            .FillDynamic("B6:D6", "=SEQUENCE(1,B1+1)", 1, 2, 3).Fill("E5", 4).Fill("F5", "=E5+1", 5).FillArray("E7:F7", "=A8:B8+1", 1, 1)
            .Fill("H1", "=F7+E5", 5).Fill("H2", "=E6", 0).Open();
        book.EditAndRun("A1", 1);
        book.Clock = () => new DateTime(2026, 1, 1).AddDays(++reads);
        book.Edit("A9", "=MOD(NOW()-DATE(2026,1,1),2)");
        book.EditDynamic("C4", "=SEQUENCE(IF(A9=0,1,4),IF(A9=0,4,1))");
        book.Changed("E5:F7");
        RunToTheEnd(book);

        Assert.Equal("C4=#Spill Stale, E5=4 Current, F5=5 Current, E7=1 Current, F7=1 Current, H1=5 Current", book.Show("C4", "E5", "F5", "E7", "F7", "H1"));
        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("E6"), book.State("H2")));
    }

    // Two in each other's way give up. One of them has a single cell at last, so it wants none that could come free later.
    [Theory]
    [InlineData("IF(ISNUMBER(D3),2,1)", "D2", 7)]
    [InlineData("IF(AND(A1=1,ISNUMBER(D3)),2,1)", "A1", 0)]
    [InlineData("IF(A1=1,IF(ISNUMBER(D3),2,1),20000)", "A1", 0)]
    public void ASpillThatGaveUpIsKnownAgainWhenItNeedsNoOtherCell(string size, string cell, int value)
    {
        var book = new CalculatedBook().Fill("A1", 0).FillDynamic("B4", $"=SEQUENCE(1,{size}+A1*0)", 1).FillDynamic("D2", "=SEQUENCE(IF(ISNUMBER(C4),1,4)+A1*0)", 1)
            .Fill("G2", "=IFERROR(B4*2,2)", 2).Open();
        book.EditAndRun("A1", 1);
        Assert.Equal((CellState.Stale, CellState.Stale), (book.State("B4"), book.State("G2")));

        book.EditAndRun(cell, value);

        var expected = size.Contains("20000", StringComparison.Ordinal) ? "#Spill" : "1";
        Assert.Equal($"B4={expected} Current, G2=2 Current", book.Show("B4", "G2"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // B1 has no known size for F6 to begin with, so E7 is in doubt and F6 with it. It gets one while a calculation is not at its end, wherever that has stopped.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpillsInDoubtAreKnownAgainWhenTheSizeIsAlsoAfterAPause(bool marksAll)
    {
        for (var asks = 1; asks < 40; asks++)
        {
            var book = new CalculatedBook().Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("F6:F7", "=SEQUENCE(B1)", 1, 2).Open();
            book.EditAndRun("A1", 1);
            book.EditDynamic("E7", "=SEQUENCE(1,2)");
            var left = asks;
            book.Calculator.Run(() => --left < 0);

            book.EditAndRun("B1", 2);
            if (marksAll)
            {
                book.Calculator.MarkAll();
                book.Run();
            }

            Assert.Equal($"{asks}: F6=1 Current, F7=2 Current, E7=#Spill Current", $"{asks}: {book.Show("F6", "F7", "E7")}");
        }
    }

    // Fails instead of going on for ever.
    private static void RunToTheEnd(CalculatedBook book)
    {
        var most = book.Calculator.Evaluations + 2_000;
        Assert.True(book.Calculator.Run(() => book.Calculator.Evaluations > most), "The calculation has no end.");
    }

    // C4 wants C4:E4, and D2:D4 is in the way with a size that B1 gives, which is stale.
    private static CalculatedBook Blocked(Action<CalculatedBook>? edit = null)
    {
        var book = new CalculatedBook().Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("D2:D4", "=SEQUENCE(B1+1)", 1, 2, 3)
            .Fill("G1", "=IF(ISERROR(C4),1,2)", 2).Fill("H4", "=IF(E4=\"\",1,E4)", 1).Fill("H5", "=IF(INDIRECT(\"E4\")=\"\",1,2)", 1).Fill("H6", "=IF(F4=\"\",1,2)", 1).Open();
        book.EditAndRun("A1", 1);
        edit?.Invoke(book);
        if (edit is not null)
        {
            book.Changed("C1:F9");
        }

        book.EditDynamic("C4", "=SEQUENCE(1,3)");
        book.Run();
        return book;
    }
}
