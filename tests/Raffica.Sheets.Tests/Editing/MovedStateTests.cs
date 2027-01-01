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
            ? book.Editor.Insert(Nth(0), Range(area), kind)
            : book.Editor.Delete(Nth(0), Range(area), kind));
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
                var state = book.Calculator.StateOf(Nth(0), at);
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

    // What a shift leaves with an old value says so at once: no one has to prepare or calculate first.
    [Fact]
    public void AnOldValueIsNotCurrentRightAfterAShiftOrItsUndo()
    {
        // The text of K1 stays, so an undo and a redo do not bring its value back. That of E2 comes with the text.
        var book = Sample();
        Done(book.Formula("K1", "SUM(A:A)"));
        Done(book.Set("A20", null as object));
        Done(book.Set("A6", 100));
        book.Run();
        Assert.Equal((CellValue.Num(130), CellValue.Num(130), CellState.Current), (book["E2"], book["K1"], book.Calculator.StateOf(Nth(0), At("E2"))));

        AssertWaits(book.Editor.Delete(Nth(0), Range("A6"), ShiftKind.DeleteRows), (130, 130), 30);
        AssertWaits(book.Editor.Undo(), (130, 30), 130);
        AssertWaits(book.Editor.Redo(), (30, 130), 30);

        void AssertWaits(EditOutcome outcome, (int E2, int K1) old, int now)
        {
            Done(outcome);
            Assert.Equal((CellValue.Num(old.E2), CellValue.Num(old.K1)), (book["E2"], book["K1"]));
            AssertStates(CellState.Waiting);
            Assert.False(book.Calculator.CachedValuesAreCurrent);
            Assert.True(book.Calculator.Prepare(() => false));
            AssertStates(CellState.Waiting);
            book.Run();
            Assert.Equal((CellValue.Num(now), CellValue.Num(now)), (book["E2"], book["K1"]));
            AssertStates(CellState.Current);
        }

        void AssertStates(CellState state) =>
            Assert.Equal((state, state, CellState.Current), (book.Calculator.StateOf(Nth(0), At("E2")), book.Calculator.StateOf(Nth(0), At("K1")), book.Calculator.StateOf(Nth(0), At("A1"))));
    }

    [Theory]
    [InlineData(ShiftKind.InsertRows, "A6")]
    [InlineData(ShiftKind.InsertColumns, "B1")]
    [InlineData(ShiftKind.InsertCellsDown, "A6")]
    [InlineData(ShiftKind.InsertCellsRight, "A6")]
    [InlineData(ShiftKind.DeleteRows, "A6")]
    [InlineData(ShiftKind.DeleteColumns, "A1")]
    [InlineData(ShiftKind.DeleteCellsUp, "A6")]
    [InlineData(ShiftKind.DeleteCellsLeft, "A6")]
    public void WhatIsCurrentRightAfterAShiftHasItsValue(ShiftKind kind, string area)
    {
        // K1 fills cells below it, M1:M2 is an older array formula, and L1 cannot be calculated and is stale already.
        var calculated = new CalculatedBook("Sheet1", "Sheet2").Fill("A1", 1).Fill("A5", 2).Fill("A6", 3).Fill("A7", 4).Fill("H1", 1).Fill("H8", 1)
            .FillDynamic("K1", "=SEQUENCE(3)*SUM(A5:A8)").FillArray("M1:M2", "=H1:H2+SUM(A5:A8)").Fill("L1", "=NOSUCHFUNCTION(H8)", 7).Fill("N1", "=SUM(K1:K3)").Open();
        calculated.Calculator.MarkAll();
        calculated.Run();
        calculated.EditAndRun("H8", 2);
        var book = new EditBook(calculated);

        AssertHonest(kind is ShiftKind.InsertRows or ShiftKind.InsertColumns or ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight
            ? book.Editor.Insert(Nth(0), Range(area), kind)
            : book.Editor.Delete(Nth(0), Range(area), kind));
        AssertHonest(book.Editor.Undo());
        AssertHonest(book.Editor.Redo());

        void AssertHonest(EditOutcome outcome)
        {
            Done(outcome);
            var before = book.Sheet.Cells.CellsInRowOrder().Select(at => (At: at, Value: book.Sheet.Cells.Get(at.Row, at.Col), State: book.Calculator.StateOf(Nth(0), at))).ToList();
            Assert.Single(before, each => each.State == CellState.Stale);
            book.Run();
            Assert.All(before, each => Assert.True(each.State != CellState.Current || each.Value == book.Sheet.Cells.Get(each.At.Row, each.At.Col), $"{each.At} is {each.State}"));
            Assert.All(before, each => Assert.True(each.State is CellState.Waiting or CellState.Stale || book.Sheet.FormulaText(each.At) is null, $"{each.At} is {each.State}"));
        }
    }

    // An unsupported formula whose cells only went elsewhere keeps the value of the file, but one can tell where it is, so it cannot be vouched for any more.
    [Fact]
    public void WhatCannotBeCalculatedIsNotCurrentAfterItMoved()
    {
        var book = new EditBook(new CalculatedBook("Sheet1", "Sheet2").Fill("A5", Unsupported, 7).Fill("B1", "=NOSUCHFUNCTION(5)", 3).Fill("C1", "=NOSUCHFUNCTION(A5)", 4).Open());
        Assert.Equal(CellState.NotSupported, book.Calculator.StateOf(Nth(0), At("A5")));

        Done(book.Editor.Insert(Nth(0), Range("A3"), ShiftKind.InsertRows));
        book.Run();

        Assert.Equal(
            (CellState.Stale, CellState.NotSupported, CellState.Stale),
            (book.Calculator.StateOf(Nth(0), At("A6")), book.Calculator.StateOf(Nth(0), At("B1")), book.Calculator.StateOf(Nth(0), At("C1"))));
        Assert.Equal("NOSUCHFUNCTION(A6)", book.FormulaOf("C1"));
    }

    // F13 has the same shared formula as B13:D13, which go down and leave the group. Its value belongs to the edit before by then: nothing was calculated since that was undone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueThatWaitedIsNotCurrentWhenAShiftBesideItComesBack(bool isUndo)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetValue(At("F1"), CellValue.Num(3));
        var shared = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, "SUM(B1:B3)", At("B13"), Range("B13:G13"), []));
        for (var col = At("B13").Col; col <= At("G13").Col; col++)
        {
            sheet.Cells.SetFormula(At("B13").Row, col, shared);
        }

        var book = new EditBook(workbook);
        book.Calculator.MarkAll();
        book.Run();
        if (isUndo)
        {
            // The value of F13 is not calculated when the shift is made.
            Done(book.Set("F3", 3));
            Shift();
            book.Run();
            Assert.Equal(CellValue.Num(6), book["F13"]);
            Done(book.Editor.Undo());
            book.Run();
            Assert.Equal((CellValue.Num(6), CellState.Current), (book["F13"], book.Calculator.StateOf(Nth(0), At("F13"))));
            return;
        }

        Shift();
        Done(book.Set("F3", 3));
        book.Run();
        Assert.Equal(CellValue.Num(6), book["F13"]);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal(CellValue.Num(3), book["F13"]);

        Done(book.Editor.Redo());
        Assert.NotEqual(CellState.Current, book.Calculator.StateOf(Nth(0), At("F13")));
        book.Run();
        Assert.Equal((CellValue.Num(3), CellState.Current), (book["F13"], book.Calculator.StateOf(Nth(0), At("F13"))));

        void Shift() => Done(book.Editor.Insert(Nth(0), Range("B6:D6"), ShiftKind.InsertCellsDown));
    }

    [Fact]
    public void ACircleGoesWithItsCells()
    {
        var calculated = new CalculatedBook().Fill("A5", "=B5+1").Fill("B5", "=A5+1").Fill("C1", "=A5").Open();
        calculated.Calculator.MarkAll();
        calculated.Run();
        var book = new EditBook(calculated);

        Done(book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
        book.Run();
        Assert.Equal((CellState.Cycle, CellState.Cycle), (book.Calculator.StateOf(Nth(0), At("A6")), book.Calculator.StateOf(Nth(0), At("B6"))));
        Assert.False(book.Calculator.CachedValuesAreCurrent && book.Calculator.StateOf(Nth(0), At("C1")) == CellState.Stale);

        // Without one of the two there is no circle.
        Done(book.Editor.Delete(Nth(0), Range("B6"), ShiftKind.DeleteCellsUp));
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Ref), CellState.Current), (book["A6"], book.Calculator.StateOf(Nth(0), At("A6"))));
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal((CellState.Cycle, CellState.Cycle), (book.Calculator.StateOf(Nth(0), At("A5")), book.Calculator.StateOf(Nth(0), At("B5"))));
    }

    [Fact]
    public void WhatWaitsIsCalculatedAtItsNewPlace()
    {
        var book = Sample();
        Done(book.Set("A8", 80));
        Assert.Equal(CellState.Waiting, book.Calculator.StateOf(Nth(0), At("B8")));

        Done(book.Editor.Insert(Nth(0), Range("A5"), ShiftKind.InsertRows));
        Assert.Equal((CellState.Waiting, CellState.Waiting), (book.Calculator.StateOf(Nth(0), At("B9")), book.Calculator.StateOf(Nth(0), At("E2"))));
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

        Done(book.Editor.Insert(Nth(0), Range("A2:A4"), ShiftKind.InsertCellsDown));
        book.Run();
        Assert.Equal((CellValue.Num(1), CellValue.Num(4), default, CellValue.Num(9)), (book["A1"], book["A4"], book["A5"], book["A6"]));

        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Spill), default, CellValue.Num(9), default), (book["A1"], book["A2"], book["A3"], book["A4"]));

        // Deleted it is not in the way either.
        Done(book.Editor.Delete(Nth(0), Range("A3"), ShiftKind.DeleteRows));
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
            Assert.Equal(("SEQUENCE(1,3)", CellValue.Num(3), "A1:C1"), (book.FormulaOf("A1"), book["C1"], book.Calculator.SpillOf(Nth(0), At("A1"))?.ToString()));
            Done(book.Editor.Redo());
        }

        // Moved afterwards they are values like any other.
        Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertColumns));
        book.Run();
        Assert.Equal((default, CellValue.Num(1), CellValue.Num(3), CellValue.Num(6)), (book["A1"], book["B1"], book["D1"], book["F1"]));
    }
}
