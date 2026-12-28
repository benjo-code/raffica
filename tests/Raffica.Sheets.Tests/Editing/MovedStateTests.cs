using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>What the calculator knows of a cell when the cell goes to another place: none is shown as current there that is not.</summary>
public sealed class MovedStateTests
{
    private const string Unsupported = "=NOSUCHFUNCTION(A1)";

    [Theory]
    [InlineData(ShiftKind.InsertRows, "A3", "C7", "D7")]
    [InlineData(ShiftKind.InsertColumns, "B1", "D6", "E6")]
    [InlineData(ShiftKind.InsertCellsDown, "C2:D2", "C7", "D7")]
    [InlineData(ShiftKind.InsertCellsRight, "C6", "D6", "E6")]
    [InlineData(ShiftKind.DeleteRows, "A3", "C5", "D5")]
    [InlineData(ShiftKind.DeleteColumns, "B1", "B6", "C6")]
    [InlineData(ShiftKind.DeleteCellsUp, "C2:D2", "C5", "D5")]
    [InlineData(ShiftKind.DeleteCellsLeft, "B6", "B6", "C6")]
    public void AStaleCellStaysStaleWhereItMovedTo(ShiftKind kind, string area, string stale, string reader)
    {
        // C6 cannot be calculated and A1 has changed since; D6 reads it.
        var calculated = new CalculatedBook().Fill("A1", 1).Fill("C6", Unsupported, 7).Fill("D6", "=C6+1", 8).Fill("E1", "=A1", 1).Open();
        calculated.Run();
        calculated.EditAndRun("A1", 2);
        var book = new EditBook(calculated);
        AssertStates("C6", "D6");

        Done(kind is ShiftKind.InsertRows or ShiftKind.InsertColumns or ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight
            ? book.Editor.Insert(0, Range(area), kind)
            : book.Editor.Delete(0, Range(area), kind));
        book.Run();
        AssertStates(stale, reader);

        // Also through an undo, and when nothing is calculated between.
        Done(book.Editor.Undo());
        AssertStates("C6", "D6");
        Done(book.Editor.Redo());
        Done(book.Editor.Undo());
        book.Run();
        AssertStates("C6", "D6");
        Done(book.Editor.Redo());
        book.Run();
        AssertStates(stale, reader);
        Assert.Equal(CellValue.Num(7), book[stale]);

        void AssertStates(string first, string second)
        {
            Assert.False(book.Calculator.CachedValuesAreCurrent);
            foreach (var at in book.Sheet.Cells.CellsInRowOrder())
            {
                var state = book.Calculator.StateOf(0, at);
                if (at == At(first) || at == At(second))
                {
                    Assert.True(state is CellState.Stale or CellState.Waiting, $"{at} is {state}");
                }
                else
                {
                    Assert.True(state is CellState.Current or CellState.Waiting, $"{at} is {state}");
                }
            }
        }
    }

    // An unsupported formula whose cells only went elsewhere keeps the value of the file, but one can tell where it is, so it cannot be vouched for any more.
    [Fact]
    public void WhatCannotBeCalculatedIsNotCurrentAfterItMoved()
    {
        var book = new EditBook(new CalculatedBook("Sheet1", "Sheet2").Fill("A5", Unsupported, 7).Fill("B1", "=NOSUCHFUNCTION(5)", 3).Fill("C1", "=NOSUCHFUNCTION(A5)", 4).Open());
        Assert.Equal(CellState.NotSupported, book.Calculator.StateOf(0, At("A5")));

        Done(book.Editor.Insert(0, Range("A3"), ShiftKind.InsertRows));
        book.Run();

        Assert.Equal(
            (CellState.Stale, CellState.NotSupported, CellState.Stale),
            (book.Calculator.StateOf(0, At("A6")), book.Calculator.StateOf(0, At("B1")), book.Calculator.StateOf(0, At("C1"))));
        Assert.Equal("NOSUCHFUNCTION(A6)", book.FormulaOf("C1"));
    }

    [Fact]
    public void ACircleGoesWithItsCells()
    {
        var calculated = new CalculatedBook().Fill("A5", "=B5+1").Fill("B5", "=A5+1").Fill("C1", "=A5").Open();
        calculated.Calculator.MarkAll();
        calculated.Run();
        var book = new EditBook(calculated);

        Done(book.Editor.Insert(0, Range("A2"), ShiftKind.InsertRows));
        book.Run();
        Assert.Equal((CellState.Cycle, CellState.Cycle), (book.Calculator.StateOf(0, At("A6")), book.Calculator.StateOf(0, At("B6"))));
        Assert.False(book.Calculator.CachedValuesAreCurrent && book.Calculator.StateOf(0, At("C1")) == CellState.Stale);

        // Without one of the two there is no circle.
        Done(book.Editor.Delete(0, Range("B6"), ShiftKind.DeleteCellsUp));
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Ref), CellState.Current), (book["A6"], book.Calculator.StateOf(0, At("A6"))));
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal((CellState.Cycle, CellState.Cycle), (book.Calculator.StateOf(0, At("A5")), book.Calculator.StateOf(0, At("B5"))));
    }

    [Fact]
    public void WhatWaitsIsCalculatedAtItsNewPlace()
    {
        var book = Sample();
        Done(book.Set("A8", 80));
        Assert.Equal(CellState.Waiting, book.Calculator.StateOf(0, At("B8")));

        Done(book.Editor.Insert(0, Range("A5"), ShiftKind.InsertRows));
        Assert.Equal((CellState.Waiting, CellState.Waiting), (book.Calculator.StateOf(0, At("B9")), book.Calculator.StateOf(0, At("E2"))));
        book.Run();

        Assert.Equal((CellValue.Num(160), CellValue.Num(108)), (book["B9"], book["E2"]));
        HistoryTests.AssertCalculated(book);
    }

    [Fact]
    public void ASpillThatWasBlockedFillsWhenWhatStoodInItsWayMovesAway()
    {
        var calculated = new CalculatedBook().FillDynamic("A1", "=SEQUENCE(4)").Fill("A3", 9).Open();
        calculated.Calculator.MarkAll();
        calculated.Run();
        var book = new EditBook(calculated);
        Assert.Equal(CellValue.Err(CellError.Spill), book["A1"]);

        Done(book.Editor.Insert(0, Range("A2:A4"), ShiftKind.InsertCellsDown));
        book.Run();
        Assert.Equal((CellValue.Num(1), CellValue.Num(4), default, CellValue.Num(9)), (book["A1"], book["A4"], book["A5"], book["A6"]));

        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Spill), default, CellValue.Num(9), default), (book["A1"], book["A2"], book["A3"], book["A4"]));

        // Deleted it is not in the way either.
        Done(book.Editor.Delete(0, Range("A3"), ShiftKind.DeleteRows));
        book.Run();
        Assert.Equal((CellValue.Num(1), CellValue.Num(4)), (book["A1"], book["A4"]));
        HistoryTests.AssertCalculated(book);
    }

    // The new values are those that the spill showed, so the cells look the same before and after.
    [Fact]
    public void ValuesTypedOverTheirOwnSpillAreThereAfterARedo()
    {
        var calculated = new CalculatedBook().FillDynamic("A1", "=SEQUENCE(1,3)").Fill("E1", "=SUM(A1:C1)").Open();
        calculated.Calculator.MarkAll();
        calculated.Run();
        var book = new EditBook(calculated);
        Assert.Equal(CellValue.Num(3), book["C1"]);

        Done(book.Set("A1", 1, 2, 3));
        for (var i = 0; i < 2; i++)
        {
            book.Run();
            Assert.Null(book.FormulaOf("A1"));
            Assert.Equal((CellValue.Num(1), CellValue.Num(2), CellValue.Num(3), CellValue.Num(6)), (book["A1"], book["B1"], book["C1"], book["E1"]));
            HistoryTests.AssertCalculated(book);

            Done(book.Editor.Undo());
            book.Run();
            Assert.Equal(("SEQUENCE(1,3)", CellValue.Num(3), "A1:C1"), (book.FormulaOf("A1"), book["C1"], book.Calculator.SpillOf(0, At("A1"))?.ToString()));
            Done(book.Editor.Redo());
        }

        // Moved afterwards they are values like any other.
        Done(book.Editor.Insert(0, Range("A1"), ShiftKind.InsertColumns));
        book.Run();
        Assert.Equal((default, CellValue.Num(1), CellValue.Num(3), CellValue.Num(6)), (book["A1"], book["B1"], book["D1"], book["F1"]));
    }
}
