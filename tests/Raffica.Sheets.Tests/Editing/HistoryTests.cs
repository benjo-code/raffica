using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

[Collection(WallClockGroup.Name)]
public sealed class HistoryTests
{
    private static readonly Dictionary<string, Func<EditBook, EditOutcome>> s_edits = new(StringComparer.Ordinal)
    {
        ["values"] = book => book.Editor.SetValues(Nth(0), At("A2"), new[,] { { CellValue.Num(20), CellValue.Str("new") }, { default, CellValue.Bool(true) } }),
        ["first cell of a shared formula"] = book => book.Set("B1", 1),
        ["first cell of a spill"] = book => book.Set("C1", 1),
        ["cell of a styled column"] = book => book.Set("F3", 1),
        ["cell that was not there"] = book => book.Set("AZ90000", "far"),
        ["merged cell"] = book => book.Set("G1", 5),
        ["formula"] = book => book.Formula("E5", "A1+1"),
        ["formula over a formula"] = book => book.Formula("B1", "A1+1"),
        ["contents"] = book => book.Clear("A1:I9"),
        ["contents of an array"] = book => book.Clear("D1:D3"),
        ["contents of columns"] = book => book.Editor.Clear(Nth(0), Columns("A1:C1"), ClearWhat.Contents),
        ["formats"] = book => book.Clear("A3:H8", ClearWhat.Formats),
        ["formats of rows"] = book => book.Editor.Clear(Nth(0), Rows("A7"), ClearWhat.Formats),
        ["all"] = book => book.Clear("A1:I9", ClearWhat.All),
        ["style"] = book => book.Style("A1:K9", Red),
        ["style of columns"] = book => book.Editor.SetStyle(Nth(0), Columns("E1:K1"), Bold),
        ["style of rows"] = book => book.Editor.SetStyle(Nth(0), Rows("A2:A9"), Red),
        ["style of the sheet"] = book => book.Editor.SetStyle(Nth(0), new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)), Red),
        ["inserted rows"] = book => book.Editor.Insert(Nth(0), Range("A5:B6"), ShiftKind.InsertRows),
        ["inserted rows below a styled one"] = book => book.Editor.Insert(Nth(0), Range("A8"), ShiftKind.InsertRows),
        ["inserted columns"] = book => book.Editor.Insert(Nth(0), Range("A1:B1"), ShiftKind.InsertColumns),
        ["inserted columns beside a styled one"] = book => book.Editor.Insert(Nth(0), Range("G1"), ShiftKind.InsertColumns),
        ["inserted cells down"] = book => book.Editor.Insert(Nth(0), Range("A3:B4"), ShiftKind.InsertCellsDown),
        ["inserted cells to the right"] = book => book.Editor.Insert(Nth(0), Range("A5:B6"), ShiftKind.InsertCellsRight),
        ["deleted rows"] = book => book.Editor.Delete(Nth(0), Range("A5:B7"), ShiftKind.DeleteRows),
        ["deleted rows of an array"] = book => book.Editor.Delete(Nth(0), Range("A1:A4"), ShiftKind.DeleteRows),
        ["deleted column that formulas read"] = book => book.Editor.Delete(Nth(0), Range("A1"), ShiftKind.DeleteColumns),
        ["deleted columns with arrays"] = book => book.Editor.Delete(Nth(0), Range("B1:D1"), ShiftKind.DeleteColumns),
        ["deleted cells up"] = book => book.Editor.Delete(Nth(0), Range("A2:B3"), ShiftKind.DeleteCellsUp),
        ["deleted cells to the left"] = book => book.Editor.Delete(Nth(0), Range("A5:A6"), ShiftKind.DeleteCellsLeft),
        ["shift of a sheet that others read"] = book => book.Editor.Insert(Nth(1), Range("A1"), ShiftKind.InsertColumns),
        ["hidden rows"] = book => book.Editor.SetHidden(Nth(0), 2, 3, rows: true, hidden: true),
        ["hidden columns"] = book => book.Editor.SetHidden(Nth(0), 4, 3, rows: false, hidden: true),
    };

    private static readonly Dictionary<EditRefusal, Func<EditBook, EditOutcome>> s_refused = new()
    {
        [EditRefusal.PartOfArray] = book => book.Clear("C2:C3"),
        [EditRefusal.SheetNotLoaded] = book => book.Editor.SetValues(Nth(1), default, Row(1)),
        [EditRefusal.DoesNotFitHistory] = book => book.Clear("A1:I9", ClearWhat.All),
        [EditRefusal.SplitsMerge] = book => book.Clear("G1", ClearWhat.Formats),
        [EditRefusal.TooLarge] = book => book.Set("A1", new string('x', 40_000)),
        [EditRefusal.BadFormula] = book => book.Formula("A1", "1+"),
        [EditRefusal.Nothing] = book => book.Set("A1", 1),
    };

    public static TheoryData<string> Edits() => [.. s_edits.Keys];

    public static TheoryData<EditRefusal> Refusals() => [.. s_refused.Keys];

    [Theory]
    [MemberData(nameof(Edits))]
    public void UndoGivesTheWorkbookBack(string edit)
    {
        var (original, edited, book) = (Sample(), Sample(), Sample());
        Done(s_edits[edit](edited));

        var outcome = s_edits[edit](book);
        Assert.NotEmpty(WorkbookComparer.Differences(original.Workbook, book.Workbook));
        AssertSame(edited.Workbook, book.Workbook);
        Assert.True(book.Editor.CanUndo && !book.Editor.CanRedo);

        // Also with the results of the formulas that read what was changed.
        for (var i = 0; i < 2; i++)
        {
            var undone = book.Editor.Undo();
            Assert.Equal((EditRefusal.None, outcome.Changed), (undone.Refusal, undone.Changed));
            Assert.True(!book.Editor.CanUndo && book.Editor.CanRedo);
            book.Run();
            AssertSame(original.Workbook, book.Workbook);
            Assert.Equal(original.Calculator.NotCurrentCells, book.Calculator.NotCurrentCells);

            Done(book.Editor.Redo());
            book.Run();
            edited.Run();
            AssertSame(edited.Workbook, book.Workbook);
        }
    }

    [Fact]
    public void AllStepsUndoInTurn()
    {
        var (original, book) = (Sample(), Sample());
        foreach (var edit in s_edits.Values)
        {
            edit(book);
            book.Run();
        }

        var steps = book.Editor.HistorySteps;
        Assert.InRange(steps, 10, s_edits.Count);
        for (var i = 0; i < steps; i++)
        {
            Done(book.Editor.Undo());
            book.Run();
        }

        Assert.False(book.Editor.CanUndo);
        AssertSame(original.Workbook, book.Workbook);
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void ARefusedEditChangesNothing(EditRefusal refusal)
    {
        var (expected, book) = (Sample(), Sample());
        foreach (var each in (EditBook[])[expected, book])
        {
            each.Workbook.Sheets[1].IsLoaded = refusal != EditRefusal.SheetNotLoaded;

            // Something to undo and to redo, and something that waits.
            Done(each.Set("A3", 30));
            Done(each.Set("A4", 2));
            Done(each.Editor.Undo());
        }

        book.Editor.Options = refusal == EditRefusal.DoesNotFitHistory ? new EditOptions(MaxBytes: 1_000) : book.Editor.Options;
        var marks = book.Marks();

        var outcome = s_refused[refusal](book);

        Assert.Equal((refusal, 0), (outcome.Refusal, outcome.Changed.Count));
        Assert.Equal(marks, book.Marks());
        AssertUntouched(expected.Workbook, book.Workbook);
        book.Editor.Options = new EditOptions();
        Done(book.Editor.Redo());
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal(CellValue.Num(36), book["E2"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearingAWholeColumnOfAMillionRowsIsOneStep(bool texts)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 0; row < CellRef.MaxRows; row++)
        {
            sheet.Cells.Set(row, 0, texts ? CellValue.Str("t" + (row % 1_000)) : CellValue.Num(row));
        }

        sheet.SetFormula(At("B1"), "COUNTA(A:A)");
        workbook.MarkClean();
        var book = new EditBook(workbook);
        book.Run();
        Assert.Equal(CellValue.Num(CellRef.MaxRows), book["B1"]);

        var watch = Stopwatch.StartNew();
        Done(book.Editor.Clear(Nth(0), Columns("A1"), ClearWhat.Contents));
        var clearing = watch.Elapsed;

        // The blocks go too, but for that of the formula.
        Assert.Equal((1, 1), (book.Editor.HistorySteps, sheet.Cells.BlockCount));
        book.Run();
        Assert.Equal(CellValue.Num(0), book["B1"]);
        watch.Restart();
        Done(book.Editor.Undo());
        var undoing = watch.Elapsed;
        book.Run();
        Assert.Equal((CellValue.Num(CellRef.MaxRows), texts ? CellValue.Str("t575") : CellValue.Num(CellRef.MaxRows - 1)), (book["B1"], book["A1048576"]));
        TestContext.Current.TestOutputHelper?.WriteLine($"clear {clearing.TotalMilliseconds:F0} ms, undo {undoing.TotalMilliseconds:F0} ms");
        Assert.InRange(Math.Max(clearing.TotalMilliseconds, undoing.TotalMilliseconds), 0, 2_000);
    }

    [Fact]
    public void AnEditThatDoesNotFitIsRefusedThenRunsUnrecordedAndEmptiesTheHistory()
    {
        var book = Sample(new EditOptions(MaxBytes: 3_000));
        Done(book.Set("A1", 100));
        Done(book.Set("A2", 100));
        Done(book.Editor.Undo());

        Assert.Equal(EditRefusal.DoesNotFitHistory, book.Clear("A1:I9", ClearWhat.All).Refusal);
        Assert.True(book.Editor.CanUndo && book.Editor.CanRedo);
        Assert.Equal(CellValue.Num(100), book["A1"]);

        book.Editor.Options = book.Editor.Options with { AllowUnrecorded = true };
        Done(book.Clear("A1:I9", ClearWhat.All));

        Assert.Equal((false, false, 0, 0L), (book.Editor.CanUndo, book.Editor.CanRedo, book.Editor.HistorySteps, book.Editor.HistoryBytes));
        book.Run();
        Assert.Equal(default, book["A1"]);
        Done(book.Set("A1", 5));
        Assert.True(book.Editor.CanUndo);
    }

    [Fact]
    public void TheStateNumberReturnsWithUndo()
    {
        var book = Sample();
        var seen = new List<long> { book.Editor.State };
        for (var i = 1; i <= 4; i++)
        {
            Done(i == 3 ? book.Editor.Insert(Nth(0), Range("A1:A1"), ShiftKind.InsertRows) : book.Set("K1", i));
            seen.Add(book.Editor.State);
        }

        Assert.Equal(seen.Count, seen.Distinct().Count());
        for (var round = 0; round < 2; round++)
        {
            for (var i = 3; i >= 0; i--)
            {
                Done(book.Editor.Undo());
                Assert.Equal(seen[i], book.Editor.State);
            }

            Assert.Equal((EditRefusal.Nothing, seen[0]), (book.Editor.Undo().Refusal, book.Editor.State));
            for (var i = 1; i <= 4; i++)
            {
                Done(book.Editor.Redo());
                Assert.Equal(seen[i], book.Editor.State);
            }

            Assert.Equal((EditRefusal.Nothing, seen[4]), (book.Editor.Redo().Refusal, book.Editor.State));
        }

        // Another edit from an earlier state is another state, also when the cells say the same.
        Done(book.Editor.Undo());
        Done(book.Set("K1", 4));
        Assert.DoesNotContain(book.Editor.State, seen);
        Done(book.Editor.Undo());
        Assert.Equal(seen[3], book.Editor.State);
    }

    [Fact]
    public void ARefusedEditLeavesTheStateNumber()
    {
        var book = Sample();
        Done(book.Set("K1", 1));
        var state = book.Editor.State;

        Assert.Equal(EditRefusal.Nothing, book.Set("K1", 1).Refusal);
        book.Editor.Options = new EditOptions(MaxBytes: 1);
        Assert.Equal(EditRefusal.DoesNotFitHistory, book.Set("K1", 2).Refusal);

        Assert.Equal(state, book.Editor.State);
    }

    [Fact]
    public void AnUnrecordedEditHasAStateNumberOfItsOwn()
    {
        var book = Sample();
        var seen = new List<long> { book.Editor.State };
        Done(book.Set("K1", 1));
        seen.Add(book.Editor.State);
        book.Editor.Options = new EditOptions(MaxBytes: 1, AllowUnrecorded: true);

        Done(book.Set("K1", 2));

        Assert.False(book.Editor.CanUndo);
        Assert.DoesNotContain(book.Editor.State, seen);
        seen.Add(book.Editor.State);
        book.Editor.Options = new EditOptions();
        Done(book.Set("K1", 3));
        Assert.DoesNotContain(book.Editor.State, seen);
        Done(book.Editor.Undo());
        Assert.Equal(seen[^1], book.Editor.State);
    }

    [Fact]
    public void ARedoThatIsNotRecordedReturnsToItsStateNumber()
    {
        var book = Sample();
        Done(book.Clear("A1:I9", ClearWhat.All));
        var cleared = book.Editor.State;
        Done(book.Editor.Undo());
        book.Editor.Options = new EditOptions(MaxBytes: 1, AllowUnrecorded: true);

        Done(book.Editor.Redo());

        Assert.Equal((false, cleared), (book.Editor.CanUndo, book.Editor.State));
    }

    [Fact]
    public void OldStepsFallOutAt1000()
    {
        var book = Sample();
        for (var i = 1; i <= 1_005; i++)
        {
            Done(book.Set("K1", i));
        }

        Assert.Equal(1_000, book.Editor.HistorySteps);
        Assert.InRange(book.Editor.HistoryBytes, 1_000 * 50, 1_000 * 1_000);
        for (var i = 0; i < 1_000; i++)
        {
            Done(book.Editor.Undo());
        }

        Assert.Equal((EditRefusal.Nothing, CellValue.Num(5)), (book.Editor.Undo().Refusal, book["K1"]));
        for (var i = 0; i < 1_000; i++)
        {
            Done(book.Editor.Redo());
        }

        Assert.Equal((EditRefusal.Nothing, CellValue.Num(1_005)), (book.Editor.Redo().Refusal, book["K1"]));
    }

    [Fact]
    public void OldStepsFallOutWhenTheyTakeTooMuch()
    {
        var book = Sample(new EditOptions(MaxBytes: 20_000));
        for (var i = 0; i < 20; i++)
        {
            Done(book.Editor.SetValues(Nth(0), At("K1"), Column(i * 1_000, 500)));
        }

        Assert.InRange(book.Editor.HistorySteps, 2, 5);
        Assert.InRange(book.Editor.HistoryBytes, 8_000, 20_000);
        while (book.Editor.CanUndo)
        {
            Done(book.Editor.Undo());
        }

        Assert.NotEqual(default, book["K1"]);
    }

    [Fact]
    public void ANewEditEndsWhatCouldBeRedone()
    {
        var book = Sample();
        Done(book.Set("K1", 1));
        Done(book.Set("K2", 2));
        Done(book.Editor.Undo());

        Done(book.Set("K3", 3));

        Assert.Equal((false, 2), (book.Editor.CanRedo, book.Editor.HistorySteps));
    }

    [Theory]
    [MemberData(nameof(Edits))]
    public void TheCalculatorSeesUndoAndRedo(string edit)
    {
        var book = Sample();
        Done(s_edits[edit](book));
        for (var i = 0; i < 3; i++)
        {
            book.Run();
            AssertCalculated(book);
            Done(i == 1 ? book.Editor.Redo() : book.Editor.Undo());
        }

        book.Run();
        AssertCalculated(book);
    }

    // What stands in the way of a spill comes back: its results are no values of their own.
    [Fact]
    public void AnUndoneValueInsideASpillThatGrewMeanwhileBlocksIt()
    {
        var book = Sample();
        Done(book.Set("C6", 60));
        book.Run();
        Done(book.Clear("C6"));
        Done(book.Set("A4", 8));
        book.Run();
        Assert.Equal((CellValue.Num(6), CellValue.Num(8)), (book["C6"], book["C8"]));
        Done(book.Editor.Undo());
        Done(book.Editor.Redo());

        // Without the calculation between that would take the spill back.
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Assert.Equal(CellValue.Num(60), book["C6"]);
        book.Run();
        AssertCalculated(book);
        Assert.Equal((CellValue.Num(1), CellValue.Num(4), default, CellValue.Num(60), default), (book["C1"], book["C4"], book["C5"], book["C6"], book["C8"]));

        Done(book.Editor.Redo());
        Done(book.Editor.Redo());
        book.Run();
        AssertCalculated(book);
        Assert.Equal((CellValue.Num(6), CellValue.Num(8)), (book["C6"], book["C8"]));
    }

    // The clock makes the spill longer: no edit says so, and none of the history knows it.
    [Fact]
    public void ASpillThatGrewByItselfGivesWayToAnUndoneValue()
    {
        var calculated = new CalculatedBook().FillDynamic("A1", "=SEQUENCE(DAY(NOW()))").Fill("A5", 50);
        calculated.Now = new DateTime(2026, 6, 3);
        calculated.Open();
        calculated.Run();
        var book = new EditBook(calculated);
        Done(book.Clear("A5"));
        calculated.Now = new DateTime(2026, 6, 8);
        calculated.Calculator.MarkAll();
        book.Run();
        Assert.Equal(CellValue.Num(8), book["A8"]);

        Done(book.Editor.Undo());

        Assert.Equal((CellValue.Num(50), default, default), (book["A5"], book["A2"], book["A8"]));
        Assert.False(calculated.Calculator.CachedValuesAreCurrent);
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Spill), CellValue.Num(50)), (book["A1"], book["A5"]));

        Done(book.Editor.Redo());
        book.Run();
        Assert.Equal((CellValue.Num(1), CellValue.Num(5), CellValue.Num(8)), (book["A1"], book["A5"], book["A8"]));

        // And a shorter one leaves nothing behind when its formula goes and comes back.
        Done(book.Clear("A1"));
        Assert.Equal(default, book["A8"]);
        Done(book.Editor.Undo());
        calculated.Now = new DateTime(2026, 6, 2);
        calculated.Calculator.MarkAll();
        book.Run();
        Assert.Equal((CellValue.Num(2), default), (book["A2"], book["A3"]));
        Done(book.Editor.Redo());
        Assert.Equal((default, default, default), (book["A1"], book["A2"], book["A8"]));
    }

    // The result of a formula beside the edited cell may be a newer one than that of the time of the edit.
    [Fact]
    public void AnUndoTouchesNoOtherCellOfTheBlock()
    {
        var book = Sample();
        Done(book.Style("E1:E8", Bold));
        Done(book.Set("K1", 1));
        Done(book.Editor.Undo());
        Done(book.Editor.Redo());
        book.Sheet.SetValue(At("A8"), CellValue.Num(0));
        book.Calculator.CellsChanged(Nth(0), Range("A8"));
        book.Run();
        var sum = book["E2"];
        Assert.Equal(CellValue.Num(28), sum);

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());

        Assert.Equal((sum, 0), (book["E2"], book.StyleOf("E2")));
        Assert.Equal(CellState.Current, book.Calculator.StateOf(Nth(0), At("E2")));
    }

    // The cells below the first one of a shared formula get formulas of their own with the edit: their results are newer than the edit.
    [Fact]
    public void AnUndoLeavesTheResultsOfCellsThatWereNotEdited()
    {
        var book = Sample();
        Done(book.Set("A2", 20));
        Done(book.Set("B1", 1));
        book.Run();
        Assert.Equal(CellValue.Num(40), book["B2"]);

        Done(book.Editor.Undo());

        Assert.Equal((CellValue.Num(40), CellState.Current), (book["B2"], book.Calculator.StateOf(Nth(0), At("B2"))));
        book.Run();
        AssertCalculated(book);
    }

    // Before the first calculation the value of a cell is empty with the formula and without it.
    [Fact]
    public void NoResultStaysWithoutItsFormula()
    {
        var book = Sample();
        Done(book.Formula("E5", "A1+1"));
        book.Run();
        Done(book.Editor.Undo());
        Assert.Equal(default, book["E5"]);

        Done(book.Formula("E5", "A1+1"));
        Done(book.Formula("E5", "A1+2"));
        book.Run();
        Assert.Equal(CellValue.Num(3), book["E5"]);
        Done(book.Editor.Undo());
        Assert.Equal((default, CellState.Waiting), (book["E5"], book.Calculator.StateOf(Nth(0), At("E5"))));
    }

    // Edits, undo, redo and calculations in any order, over cells that spill, share a formula, are merged or styled. Every calculated state that comes back is the same.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void AnyOrderOfEditsAndUndoIsAsAFullCalculation(int seed)
    {
        var (original, book, random) = (Sample(), Sample(), new Random(seed));

        // What each step leads to: the values after a calculation, once they were calculated.
        List<List<(int, CellRef, CellValue)>?> states = [ValuesOf(book.Workbook)];
        var (at, compared, edits) = (0, 0, 0);
        for (var i = 0; i < 600; i++)
        {
            switch (random.Next(10))
            {
                case < 5:
                    if (RandomEdit(book, random).IsDone)
                    {
                        states.RemoveRange(at + 1, states.Count - at - 1);
                        states.Add(null);
                        (at, edits) = (at + 1, edits + 1);
                    }

                    break;
                case < 8:
                    at -= book.Editor.Undo().IsDone ? 1 : 0;
                    break;
                default:
                    at += book.Editor.Redo().IsDone ? 1 : 0;
                    break;
            }

            if (random.Next(3) == 0)
            {
                book.Run();
                AssertCalculated(book);
                compared += states[at] is null ? 0 : 1;
                Assert.Equal(states[at] ??= ValuesOf(book.Workbook), ValuesOf(book.Workbook));
            }
        }

        while (book.Editor.Undo().IsDone)
        {
        }

        book.Run();
        AssertSame(original.Workbook, book.Workbook);
        Assert.Equal((0, true, true), (book.Calculator.Failures + book.Editor.Failures, compared > 30, edits > 100));
    }

    // Without its first cell a shared formula of many cells is one formula for each.
    [Fact]
    public void ARefusedEditLeavesNoFormulasBehind()
    {
        var book = Sample();
        var formulas = book.Sheet.Formulas;
        const int rows = 5_000;
        var shared = formulas.Add(new CellFormula(FormulaKind.Shared, "A1*3", At("M1"), Range("M1:M" + rows), []));
        for (var row = 0; row < rows; row++)
        {
            book.Sheet.Cells.SetFormula(row, 12, shared);
        }

        book.Calculator.CellsChanged(Nth(0), Range("M1:M" + rows));
        book.Run();
        var (count, ranged) = (formulas.Count, formulas.Ranged.ToList());
        book.Editor.Options = new EditOptions(MaxBytes: 1_000);

        Assert.Equal(EditRefusal.DoesNotFitHistory, book.Clear("M1").Refusal);

        Assert.Equal(count, formulas.Count);
        Assert.Equal(ranged, formulas.Ranged);
        Assert.Equal("A5000*3", book.FormulaOf("M5000"));

        // The ids are given again.
        book.Editor.Options = new EditOptions();
        Done(book.Clear("M1"));
        Assert.Equal(count + rows - 1, formulas.Count);
        Assert.Equal(("A2*3", "A5000*3"), (book.FormulaOf("M2"), book.FormulaOf("M5000")));
        Done(book.Editor.Undo());
        book.Run();
        AssertCalculated(book);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACalculatorThatFailsToTakeAChangeInCalculatesEverything(bool isUndo)
    {
        var (book, told) = (Sample(), 0);
        book.Sheet.SetFormula(At("K1"), "NOSUCHFUNCTION(A2)");
        book.Calculator.CellsChanged(Nth(0), Range("K1"));
        book.Run();
        if (isUndo)
        {
            Done(book.Set("A2", 20));
            book.Run();
        }

        var tell = book.Editor.Tell;
        book.Editor.Tell = (_, _) =>
        {
            told++;
            throw new InvalidOperationException("A fault of the calculator.");
        };
        Done(isUndo ? book.Editor.Undo() : book.Set("A2", 20));
        book.Editor.Tell = tell;

        Assert.Equal((1, 1, isUndo), (told, book.Editor.Failures, !book.Editor.CanUndo));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Run();
        Assert.Equal((CellValue.Num(isUndo ? 36 : 54), CellValue.Num(isUndo ? 4 : 40)), (book["E2"], book["B2"]));

        // What cannot be calculated reads a value that has changed.
        Assert.Equal(CellState.Stale, book.Calculator.StateOf(Nth(0), At("K1")));
    }

    // Seeded edits of every kind over every workbook of the corpus. The whole oracle with Excel's answers comes with the other operations.
    [Fact]
    public void SeededEditsOfTheCorpusUndoToTheOriginal()
    {
        var root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");
        var made = new Dictionary<int, int>();
        foreach (var entry in CorpusManifest.Load(root).Files.Where(f => !CorpusEntry.IsCsv(f.Path)))
        {
            var content = File.ReadAllBytes(CorpusCheck.Resolve(root, entry.Path)!);
            using var original = XlsxFile.Open(content);
            using var file = XlsxFile.Open(content);
            original.ReadAll(TestContext.Current.CancellationToken);
            file.ReadAll(TestContext.Current.CancellationToken);
            var book = new EditBook(file.Workbook, new EditOptions(MaxBytes: 1L << 30));
            var sheets = file.Workbook.Sheets.Where(s => s.IsLoaded).ToList();
            if (sheets.Count == 0 || sheets.Sum(s => (long)s.Cells.BlockCount) > 2_000)
            {
                continue;
            }

            var random = new Random(entry.Id.Aggregate(17, (hash, c) => unchecked((hash * 31) + c)));
            for (var i = 0; i < 40; i++)
            {
                var kind = random.Next(8);
                var outcome = Edit(book.Editor, sheets[random.Next(sheets.Count)], kind, random, file.Workbook.Styles.CellFormats.Count);
                Assert.True(outcome.Refusal is not (EditRefusal.DoesNotFitHistory or EditRefusal.BadFormula), entry.Id + ": " + outcome.Refusal);
                made[kind] = made.GetValueOrDefault(kind) + (outcome.IsDone ? 1 : 0);
            }

            var steps = book.Editor.HistorySteps;
            for (var round = 0; round < 2; round++)
            {
                for (var i = 0; i < steps; i++)
                {
                    Done(book.Editor.Undo());
                }

                var differences = WorkbookComparer.Differences(original.Workbook, file.Workbook);
                Assert.True(differences.Count == 0, entry.Id + ": " + string.Join(", ", differences));
                for (var i = 0; round == 0 && i < steps; i++)
                {
                    Done(book.Editor.Redo());
                }
            }

            Assert.Equal(0, book.Calculator.Failures + book.Editor.Failures);
        }

        Assert.All(Enumerable.Range(0, 8), kind => Assert.InRange(made.GetValueOrDefault(kind), 40, int.MaxValue));
    }

    private static EditOutcome RandomEdit(EditBook book, Random random)
    {
        var at = new CellRef(random.Next(9), random.Next(11));
        var range = new CellRange(at, new CellRef(at.Row + random.Next(4), at.Col + random.Next(3)));

        // The spill of C1 ends above the styled row: a cell that a result has made there keeps its style when the result goes, which is no difference that is seen.
        return random.Next(12) switch
        {
            < 4 => book.Editor.SetValues(Nth(0), at, Row(random.Next(7), random.Next(4) == 0 ? null : random.Next(7))),
            4 => book.Editor.SetValues(Nth(0), new CellRef(3, 0), Row(random.Next(1, 7))),
            5 => book.Editor.SetValues(Nth(1), default, Row(random.Next(100))),

            // Nothing that reads itself.
            6 or 7 => book.Editor.SetFormula(Nth(0), at.Col is 0 or 1 or 3 ? at with { Col = 4 + random.Next(6) } : at, at.Col == 2 ? "A1+A2" : "SUM(A1:D" + random.Next(1, 9) + ")"),
            8 => book.Editor.Clear(Nth(0), range, ClearWhat.Contents),
            9 => book.Editor.Clear(Nth(0), random.Next(3) == 0 ? new CellRange(range.First with { Row = 0 }, range.Last with { Row = CellRef.MaxRows - 1 }) : range, ClearWhat.All),
            10 => book.Editor.Clear(Nth(0), range, ClearWhat.Formats),
            _ => book.Editor.SetStyle(Nth(0), range, random.Next(3)),
        };
    }

    private static EditOutcome Edit(WorkbookEditor editor, Worksheet sheet, int kind, Random random, int styles)
    {
        var at = new CellRef(random.Next(Math.Max(sheet.Cells.RowCount, 5) + 2), random.Next(Math.Max(sheet.Cells.ColumnCount, 3) + 2));
        var range = new CellRange(at, new CellRef(at.Row + random.Next(6), at.Col + random.Next(4)));
        var columns = new CellRange(new CellRef(0, range.First.Col), new CellRef(CellRef.MaxRows - 1, range.Last.Col));
        var rows = new CellRange(new CellRef(range.First.Row, 0), new CellRef(range.Last.Row, CellRef.MaxColumns - 1));
        return kind switch
        {
            0 => editor.SetValues(sheet.Id, at, Row(random.Next(100), "text " + random.Next(100))),
            1 => editor.SetFormula(sheet.Id, at, "SUM(A1:B" + random.Next(1, 9) + ")*" + random.Next(9)),
            2 => editor.Clear(sheet.Id, range, ClearWhat.Contents),
            3 => editor.Clear(sheet.Id, range, ClearWhat.Formats),
            4 => editor.Clear(sheet.Id, random.Next(4) == 0 ? columns : range, ClearWhat.All),
            5 => editor.SetStyle(sheet.Id, range, random.Next(styles)),
            6 => editor.SetStyle(sheet.Id, columns, random.Next(styles)),
            _ => editor.SetStyle(sheet.Id, rows, random.Next(styles)),
        };
    }

    private static CellValue[,] Column(int first, int count)
    {
        var values = new CellValue[count, 1];
        for (var i = 0; i < count; i++)
        {
            values[i, 0] = CellValue.Num(first + i + 1);
        }

        return values;
    }

    // Against a calculator that knows nothing of the edits and calculates everything.
    internal static void AssertCalculated(EditBook book)
    {
        Assert.Equal(0, book.Editor.Failures);
        var values = ValuesOf(book.Workbook);
        var states = StatesOf(book.Workbook, book.Calculator);
        var calculator = CalculationOracle.NewCalculator(book.Workbook);
        calculator.MarkAll();
        CalculationOracle.Run(calculator);
        Assert.Equal(ValuesOf(book.Workbook), values);
        Assert.Equal(StatesOf(book.Workbook, calculator), states);
        Assert.All(states, state => Assert.Equal(CellState.Current, state));
    }

    private static List<(int, CellRef, CellValue)> ValuesOf(Workbook workbook) =>
        [.. workbook.Sheets.SelectMany(s => s.Cells.CellsInRowOrder().Select(at => (s.Index, at, s.Cells.Get(at.Row, at.Col))))];

    private static List<CellState> StatesOf(Workbook workbook, Calculator calculator) =>
        [.. workbook.Sheets.SelectMany(s => s.Cells.CellsInRowOrder().Select(at => calculator.StateOf(s.Id, at)))];

    // A row of a million has eight cells, and a column behind them none. A walk over all cells takes 40 ms and more, the edit alone less than 3 ms on the same machine.
    [Theory]
    [InlineData(1_000_000, 8, "A5:A5", false)]
    [InlineData(200_000, 20, "A5:A5", false)]
    [InlineData(1_000_000, 8, "L1:L1", true)]
    public void AFormatOfALineLooksOnlyAtItsOwnCells(int rows, int columns, string line, bool isColumn)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        for (var i = 0; i < 3; i++)
        {
            workbook.Styles.AddCellFormat(new CellFormat(0, i, 0, 0, 0, "<xf/>"));
        }

        for (var col = 0; col < columns; col++)
        {
            for (var row = 0; row < rows; row++)
            {
                sheet.Cells.Fill(row, col, CellKind.Number, row, 0, 0, -1);
            }
        }

        sheet.IsLoaded = true;
        var book = new EditBook(workbook);
        var range = isColumn ? Columns(line) : Rows(line);
        var best = (Edit: double.MaxValue, Undo: double.MaxValue, Redo: double.MaxValue);
        for (var i = 0; i < 8; i++)
        {
            best.Edit = Math.Min(best.Edit, Milliseconds(() => book.Editor.SetStyle(Nth(0), range, Red)));
            best.Undo = Math.Min(best.Undo, Milliseconds(() => book.Editor.Undo()));
            best.Redo = Math.Min(best.Redo, Milliseconds(() => book.Editor.Redo()));
            Done(book.Editor.Undo());
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"edit {best.Edit:0.00} ms, undo {best.Undo:0.00} ms, redo {best.Redo:0.00} ms"));
        Assert.True(Math.Max(best.Edit, Math.Max(best.Undo, best.Redo)) < 25, $"{best}");

        static double Milliseconds(Func<EditOutcome> work)
        {
            var watch = Stopwatch.StartNew();
            Done(work());
            return watch.Elapsed.TotalMilliseconds;
        }
    }
}
