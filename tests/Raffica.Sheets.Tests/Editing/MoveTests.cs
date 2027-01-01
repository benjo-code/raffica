using System.Diagnostics;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Editing.StructureTests;

namespace Raffica.Sheets.Tests.Editing;

[Collection(WallClockGroup.Name)]
public sealed class MoveTests
{
    private const string Extension = $"<extLst xmlns=\"{XlsxBuilder.Main}\"><ext uri=\"{{A}}\"/></extLst>";

    private static readonly Dictionary<string, (Reason Reason, Func<EditBook> Make, Func<EditBook, EditOutcome> Edit)> s_refused = new(StringComparer.Ordinal)
    {
        ["the same place"] = (EditRefusal.Nothing, () => Sample(), book => Move(book, "A2:B3", "A2")),
        ["past the last row"] = (EditRefusal.TooLarge, () => Sample(), book => Move(book, "A2:B3", "A1048576")),
        ["past the last column"] = (EditRefusal.TooLarge, () => Sample(), book => Move(book, "A2:B3", "XFD1")),
        ["sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Sheet.IsLoaded = false), book => Move(book, "A2", "K2")),
        ["target sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Workbook.Sheets[1].IsLoaded = false), book => Move(book, "A2", "K2", 1)),
        ["another sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Workbook.Sheets[1].IsLoaded = false), book => Move(book, "A2", "K2")),
        ["lost formulas"] = (EditRefusal.LostFormulas, () => With(book => book.Workbook.Sheets[1].HasLostFormulas = true), book => Move(book, "A2", "K2")),
        ["history"] = (EditRefusal.DoesNotFitHistory, () => Sample(new EditOptions(MaxBytes: 1_000)), book => Move(book, "A2:A8", "K2")),
        ["a part of an array formula"] = (EditRefusal.PartOfArray, () => Sample(), book => Move(book, "D2", "K2")),
        ["a part of a spill"] = (EditRefusal.PartOfArray, () => Sample(), book => Move(book, "C2:C4", "K2")),
        ["onto a part of an array formula"] = (EditRefusal.PartOfArray, () => Sample(), book => Move(book, "A2", "D3")),
        ["onto a part of a spill"] = (EditRefusal.PartOfArray, () => Sample(), book => Move(book, "A2", "C3")),
        ["a part of merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Move(book, "H1:H2", "K2")),
        ["onto a part of merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Move(book, "A2", "H2")),
        ["onto a part of merged cells of another sheet"] = (EditRefusal.SplitsMerge, () => With(book => book.Workbook.Sheets[1].Merges.Add(Range("A1:B2"))), book => Move(book, "A2", "B2", 1)),
        ["the header of a table"] = (EditRefusal.TableHeader, WithTable, book => Move(book, "A1", "K2")),
        ["a number onto the totals of a table"] = (EditRefusal.TableTotals, () => new EditBook(TotalsRowTests.Open().Workbook), book => Move(book, "B6", "A5")),
        ["onto the header of a table"] = (EditRefusal.TableHeader, WithTable, book => Move(book, "B6", "B1")),
        ["a table onto a part of another"] = (EditRefusal.SplitsTable, WithTwoTables, book => Move(book, "A1:B4", "G2")),
        ["a table to another sheet"] = (MoveObstacle.Table, () => WithTableNamedBy(null), book => Move(book, "A1:B4", "A1", 1)),
        ["merged cells into a table"] = (MoveObstacle.Table, () => WithTableAnd(book => book.Sheet.Merges.Add(Range("G2:G3"))), book => Move(book, "G2:G3", "A2")),
        ["a spill into a table"] = (MoveObstacle.Table, () => WithTableAnd(book =>
        {
            Done(book.Set("G1", 1));
            var array = book.Sheet.Formulas.Add(new CellFormula(FormulaKind.Array, "G1:G2*2", At("G2"), Range("G2:G3"), []));
            book.Sheet.Cells.SetFormula(1, 6, array);
        }), book => Move(book, "G2:G3", "A2")),
        ["pictures"] = (MoveObstacle.PivotTable, () => With(book => book.Sheet.FixedParts = MoveObstacle.PivotTable), book => Move(book, "A2", "K2")),
        ["pictures on the other sheet"] = (MoveObstacle.PivotTable, () => With(book => book.Workbook.Sheets[1].FixedParts = MoveObstacle.PivotTable), book => Move(book, "A2", "K2", 1)),
        ["a file that cannot be read"] = (EditRefusal.FileNotReadable, () => With(book => book.Workbook.ObstacleTo = _ => throw new IOException()), book => Move(book, "A2", "K2")),
        ["an extension"] = (MoveObstacle.NewerRules, () => With(book => book.Sheet.Unknown.Elements.Add(new UnknownElement("extLst", Extension))), book => Move(book, "A2", "K2")),
        ["an extension on the other sheet"] = (MoveObstacle.NewerRules, () => With(book => book.Workbook.Sheets[1].Unknown.Elements.Add(new UnknownElement("extLst", Extension))), book => Move(book, "A2", "K2", 1)),
        ["a print area to another sheet"] = (MoveObstacle.Name, () => With(book => book.Workbook.Names.Add(new DefinedName("_xlnm.Print_Area", Nth(0), "Sheet1!$A$1:$B$8", false, []))), book => Move(book, "A1:B8", "K1", 1)),
        ["a rule that reads another sheet"] = (MoveObstacle.Rule, () => With(book => book.Sheet.Validations.Add(new DataValidation([Range("K5")], "custom", null, "Sheet2!$A$1>1", null, []))), book => Move(book, "K5", "K5", 1)),
        ["a rule of a pivot table to another sheet"] = (MoveObstacle.PivotTable, () => With(book => book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("K1")], []) { OtherAttributes = [new RawAttr(string.Empty, "pivot", string.Empty, "1")] })),
            book => Move(book, "K1", "K2", 1)),

        // Shapes of formulas for which Excel has no rule, or one that depends on more than the text. One of them holds back the whole move.
        ["a range that loses a corner"] = (MoveObstacle.Formula, () => WithFormula("1+SUM(K5:L7)"), book => Move(book, "K1:L6", "L7")),
        ["a function that is called where it stands"] = (MoveObstacle.Formula, () => WithFormula("_xlfn.LAMBDA(_xlpm.x,_xlpm.x+K5)(1)"), book => Move(book, "K5", "M5")),
        ["a function of an add-in"] = (MoveObstacle.Formula, () => WithFormula("Sheet2!MyFn(K5)"), book => Move(book, "K5", "M5")),
        ["a range that stands for one cell"] = (MoveObstacle.Formula, () => WithFormula("K5:K9*2"), book => Move(book, "K5:K9", "M5")),
        ["one on another sheet"] = (MoveObstacle.Formula, () => With(book => book.Workbook.Sheets[1].SetFormula(At("A3"), "Sheet1!K5:K9*2")), book => Move(book, "K5:K9", "M5")),
        ["a name that the other sheet has too"] = (MoveObstacle.Formula, () => With(book => { WithOwn(book); Done(book.Formula("K5", "Own*2")); }), book => Move(book, "K5", "A1", 1)),
        ["a rule with a name that the other sheet has too"] = (MoveObstacle.Rule, () => With(book => { WithOwn(book); book.Sheet.Validations.Add(new DataValidation([Range("K5")], "custom", null, "Own>1", null, [])); }), book => Move(book, "K5", "K5", 1)),
        ["a rule with a name of its sheet"] = (MoveObstacle.Rule, () => With(book => { book.Workbook.Names.Add(new DefinedName("Rate", Nth(0), "10", false, [])); book.Sheet.Validations.Add(new DataValidation([Range("K5")], "custom", null, "Rate>1", null, [])); }), book => Move(book, "K5", "K5", 1)),
        ["a name with half of its dollar signs"] = (MoveObstacle.Name, () => With(book => book.Workbook.Names.Add(new DefinedName("Half", null, "Sheet1!$K$5:K6", false, []))), book => Move(book, "K5:K6", "M5", 1)),
    };

    public static TheoryData<string> Refusals() => [.. s_refused.Keys];

    [Fact]
    public void MovingCellsFollowsTheirReferences()
    {
        var book = Sample();
        book.Workbook.Names.Add(new DefinedName("Five", null, "Sheet1!$A$5", false, []));
        book.Calculator.Reset();
        Done(book.Formula("K1", "A5+$A$6+SUM(A5:A6)+Five+A7"));
        Done(book.Editor.SetFormula(Nth(1), At("A2"), "Sheet1!A5*2"));
        Done(book.Formula("L5", "A5+L6+$A$1"));
        book.Run();
        var before = book["K1"];

        // Cells that leave their neighbours: references to all of them follow, one to more than them does not.
        Done(Move(book, "A5:A6", "N9"));
        Assert.Equal(("N9+$N$10+SUM(N9:N10)+Five+A7", "Sheet1!N9*2", "Sheet1!$N$9"), (book.FormulaOf("K1"), book.Workbook.Sheets[1].FormulaText(At("A2")), book.Workbook.Names[0].Formula));
        Assert.Equal(("SUBTOTAL(109,A1:A8)", "N9*2", "N9+L6+$A$1"), (book.FormulaOf("E2"), book.FormulaOf("B5"), book.FormulaOf("L5")));
        book.Run();
        Assert.Equal((before, CellValue.Num(25), default, CellValue.Num(5)), (book["K1"], book["E2"], book["A5"], book["N9"]));
        HistoryTests.AssertCalculated(book);

        // A formula that moves reads the same cells, those that it takes along too.
        Done(Move(book, "L5:L6", "P2"));
        Assert.Equal("N9+P3+$A$1", book.FormulaOf("P2"));

        // To another sheet it names those that it left behind.
        Done(Move(book, "P2:P3", "B2", 1));
        Assert.Equal("Sheet1!N9+B3+Sheet1!$A$1", book.Workbook.Sheets[1].FormulaText(At("B2")));
        Done(Move(book, "N9", "C9", 1));
        Assert.Equal(("Sheet2!C9+$N$10+SUM(N10:N10)+Five+A7", "Sheet2!C9*2", "Sheet2!$C$9"), (book.FormulaOf("K1"), book.Workbook.Sheets[1].FormulaText(At("A2")), book.Workbook.Names[0].Formula));
        book.Run();
        HistoryTests.AssertCalculated(book);
    }

    // One of the sheet that the cells leave is named with it, so the other sheet may have the same.
    [Fact]
    public void ANameOfTheSheetIsFollowedToAnotherOne()
    {
        var book = Sample();
        WithOwn(book);
        book.Workbook.Names.Add(new DefinedName("Own", Nth(0), "10", false, []));
        book.Calculator.Reset();
        Done(book.Formula("K5", "Own*2"));
        Done(Move(book, "K5", "A1", 1));
        book.Run();

        Assert.Equal(("Sheet1!Own*2", CellValue.Num(20)), (book.Workbook.Sheets[1].FormulaText(At("A1")), book.Workbook.Sheets[1].Cells.Get(0, 0)));
        HistoryTests.AssertCalculated(book);
    }

    [Fact]
    public void WhatReadsCellsThatAreMovedOntoGetsRef()
    {
        var book = Sample();
        Done(book.Formula("K1", "A6+SUM(A5:A8)"));

        Done(Move(book, "A2", "A6"));
        Assert.Equal(("#REF!+SUM(A5:A8)", "#REF!*2", "A6*2"), (book.FormulaOf("K1"), book.FormulaOf("B6"), book.FormulaOf("B2")));
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Ref), CellValue.Num(2), default), (book["K1"], book["A6"], book["A2"]));
        HistoryTests.AssertCalculated(book);
    }

    [Theory]
    [InlineData("A5:B6", "K5", 0)]
    [InlineData("A5:B6", "A6", 0)]
    [InlineData("A6:B6", "A5", 0)]
    [InlineData("C1:C4", "K5", 0)]
    [InlineData("D1:D3", "D4", 0)]
    [InlineData("G1:H2", "G2", 0)]
    [InlineData("G1:H2", "B2", 1)]
    [InlineData("B1:F8", "A1", 1)]
    [InlineData("5:6", "A9", 0)]
    [InlineData("7:8", "A7", 1)]
    [InlineData("E:F", "K1", 0)]
    [InlineData("I:I", "A1", 1)]
    [InlineData("A20", "A1", 1)]
    public void UndoGivesTheWorkbookBack(string cells, string to, int toSheet)
    {
        var (original, moved, book) = (Sample(), Sample(), Sample());
        Done(Move(moved, cells, to, toSheet));
        moved.Run();
        HistoryTests.AssertCalculated(moved);
        Assert.NotEmpty(WorkbookComparer.Differences(original.Workbook, moved.Workbook));

        Done(Move(book, cells, to, toSheet));
        Assert.Equal((ShiftKind.Move, 1), (Assert.IsType<RecordedShift>(Assert.Single(book.Workbook.Changes)).Shift.Kind, book.Editor.HistorySteps));
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Undo());
            Assert.Empty(book.Workbook.Changes);
            book.Run();
            AssertSame(original.Workbook, book.Workbook);
            HistoryTests.AssertCalculated(book);

            Done(book.Editor.Redo());
            book.Run();
            Assert.Single(book.Workbook.Changes);
            AssertSame(moved.Workbook, book.Workbook);
            HistoryTests.AssertCalculated(book);
        }

        Assert.Equal(0, book.Editor.Failures);
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void EveryRefusalLeavesTheWorkbookAsItWas(string name)
    {
        var (refusal, make, edit) = s_refused[name];
        AssertRefused(refusal, make, edit);
    }

    // The editor never says that a file is cut short. Nothing is pushed off by a move, no formula is typed and no value is taken for right.
    [Fact]
    public void EveryRefusalThatAppliesIsTested() => Assert.Equal(
        Enum.GetValues<EditRefusal>().Except([EditRefusal.None, EditRefusal.Truncated, EditRefusal.BadFormula, EditRefusal.NotCalculated, EditRefusal.HiddenByFilter, EditRefusal.WouldPushCellsOff, .. OfSheets]).Order(),
        s_refused.Values.Select(each => each.Reason.Refusal).Distinct().Order());

    // The rules and validations that stay, when C5:E9 moves to J12 (probed; what is no cell there reads as Excel writes it).
    [Theory]
    [InlineData("A1:A30", "C1>1", "A1:A4 A10:A30: C1>1; A5:A9: J12>1")]
    [InlineData("A1:A30", "J1>1", "A1:A11 A17:A30: J1>1; A12:A16: #REF!>1")]
    [InlineData("A1:A30", "$J$12>1", "A1:A30: #REF!>1")]
    [InlineData("A1:A30", "SUM($J$12:$L$16)>1", "A1:A30: SUM(#REF!)>1")]
    [InlineData("J1:K30", "A1>1", "J1:K30: A1>1")]
    [InlineData("J1:K30", "$J$12>1", "J1:K11 J17:K30: #REF!>1")]
    [InlineData("C5:E9", "A10>1", "J12:L16: A10>1")]
    [InlineData("C5:E9", "$C$7>1", "J12:L16: $J$14>1")]
    [InlineData("C5:E9", "J12>1", "J12:L16: #REF!>1")]
    public void RulesFollowWhatTheyRead(string ranges, string formula, string expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        List<CellRange> cells = [Range(ranges)];
        sheet.ConditionalFormats.Add(new ConditionalFormat(cells, [new ConditionalRule("expression", 1, null, false, null, [formula], [], null)]));
        sheet.Validations.Add(new DataValidation(cells, "custom", null, formula, null, []));
        workbook.MarkClean();
        var book = new EditBook(workbook);

        Done(Move(book, "C5:E9", "J12"));

        Assert.Equal(expected, Text(sheet.ConditionalFormats.Select(each => (each.Ranges, each.Rules[0].Formulas[0]))));
        Assert.Equal(expected, Text(sheet.Validations.Select(each => (each.Ranges, each.Formula1!))));

        static string Text(IEnumerable<(IReadOnlyList<CellRange> Ranges, string Formula)> rules) => string.Join("; ", rules
            .GroupBy(rule => rule.Formula)
            .Select(group => (group.Key, Ranges: group.SelectMany(rule => rule.Ranges).OrderBy(range => range.First.Row).ToList()))
            .OrderBy(group => group.Ranges[0].First.Row)
            .Select(group => $"{string.Join(' ', group.Ranges)}: {group.Key}"));
    }

    // C6 cannot be calculated and A1 has changed since; D6 reads it.
    [Theory]
    [InlineData("C6", "K9", 0, "K9", "D6")]
    [InlineData("D6", "K9", 0, "C6", "K9")]
    [InlineData("C6:D6", "C7", 0, "C7", "D7")]
    [InlineData("6:6", "A9", 0, "C9", "D9")]
    [InlineData("A1", "K9", 0, "C6", "D6")]
    [InlineData("C6", "K9", 1, "2!K9", "D6")]
    [InlineData("C6:D6", "A1", 1, "2!A1", "2!B1")]
    public void AStaleCellStaysStaleWhereItMovedTo(string cells, string to, int toSheet, string stale, string reader)
    {
        var calculated = new CalculatedBook("Sheet1", "Sheet2").Fill("A1", 1).Fill("C6", "=NOSUCHFUNCTION(A1)", 7).Fill("D6", "=C6+1", 8).Fill("E1", "=A1", 1).Open();
        calculated.Run();
        calculated.EditAndRun("A1", 2);
        var book = new EditBook(calculated);
        AssertStates("C6", "D6");

        Done(Move(book, cells, to, toSheet));
        AssertStates(stale, reader);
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

        void AssertStates(params string[] old)
        {
            Assert.False(book.Calculator.CachedValuesAreCurrent);
            foreach (var sheet in book.Workbook.Sheets)
            {
                foreach (var at in sheet.Cells.CellsInRowOrder())
                {
                    var state = book.Calculator.StateOf(sheet.Id, at);
                    var isOld = old.Contains(sheet.Index == 0 ? at.ToString() : $"2!{at}");
                    Assert.True(state == CellState.Waiting || state == (isOld ? CellState.Stale : CellState.Current), $"{sheet.Index + 1}!{at} is {state}");
                }
            }
        }
    }

    [Fact]
    public void ACircleGoesWithItsCells()
    {
        var calculated = new CalculatedBook("Sheet1", "Sheet2").Fill("A5", "=B5+1").Fill("B5", "=A5+1").Open();
        calculated.Calculator.MarkAll();
        calculated.Run();
        var book = new EditBook(calculated);

        Done(Move(book, "B5", "C3", 1));
        book.Run();
        Assert.Equal((CellState.Cycle, CellState.Cycle), (book.Calculator.StateOf(Nth(0), At("A5")), book.Calculator.StateOf(Nth(1), At("C3"))));

        // Without one of the two there is no circle: something else is moved onto it.
        Done(Move(book, "K1", "A5"));
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Ref), CellState.Current), (book.Workbook.Sheets[1].Cells.Get(2, 2), book.Calculator.StateOf(Nth(1), At("C3"))));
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
        Done(Move(book, "B8", "K2", 1));
        Assert.Equal(CellState.Waiting, book.Calculator.StateOf(Nth(1), At("K2")));

        book.Run();
        Assert.Equal((CellValue.Num(160), "Sheet1!A8*2"), (book.Workbook.Sheets[1].Cells.Get(1, 10), book.Workbook.Sheets[1].FormulaText(At("K2"))));
        HistoryTests.AssertCalculated(book);
    }

    [Fact]
    public void ASpillFillsWhenWhatStoodInItsWayMovesAwayAndNotWhenItComes()
    {
        var calculated = new CalculatedBook("Sheet1", "Sheet2").FillDynamic("A1", "=SEQUENCE(4)").Fill("A3", 9).Fill("K1", 5).Open();
        calculated.Calculator.MarkAll();
        calculated.Run();
        var book = new EditBook(calculated);
        Assert.Equal(CellValue.Err(CellError.Spill), book["A1"]);

        Done(Move(book, "A3", "A5"));
        book.Run();
        Assert.Equal((CellValue.Num(1), CellValue.Num(4), CellValue.Num(9)), (book["A1"], book["A4"], book["A5"]));
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Spill), CellValue.Num(9), default), (book["A1"], book["A3"], book["A4"]));

        // The formula alone goes to a place where it has room, and to one where it has none.
        Done(Move(book, "A1", "C1"));
        book.Run();
        Assert.Equal((CellValue.Num(1), CellValue.Num(4), CellValue.Num(9)), (book["C1"], book["C4"], book["A3"]));
        Done(Move(book, "C1:C4", "K1"));
        book.Run();
        Assert.Equal((CellValue.Num(1), CellValue.Num(4), default), (book["K1"], book["K4"], book["C1"]));
        Done(Move(book, "K1:K4", "A1", 1));
        book.Run();
        Assert.Equal((CellValue.Num(4), "A1:A4"), (book.Workbook.Sheets[1].Cells.Get(3, 0), book.Calculator.SpillOf(Nth(1), At("A1"))?.ToString()));
        HistoryTests.AssertCalculated(book);
        while (book.Editor.CanUndo)
        {
            Done(book.Editor.Undo());
        }

        book.Run();
        Assert.Equal((CellValue.Err(CellError.Spill), CellValue.Num(5)), (book["A1"], book["K1"]));
        HistoryTests.AssertCalculated(book);
    }

    // A calculator that fails knows nothing any more, so it begins anew; the move is made all the same.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACalculatorThatFailsBeginsAnew(bool isUndo)
    {
        var book = Sample();
        if (isUndo)
        {
            Done(Move(book, "A5:B6", "C3", 1));
        }

        var tell = book.Editor.Tell;
        book.Editor.Tell = (_, _) => throw new InvalidOperationException("Made up.");
        Done(isUndo ? book.Editor.Undo() : Move(book, "A5:B6", "C3", 1));
        book.Editor.Tell = tell;

        Assert.Equal(1, book.Editor.Failures);
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Run();
        Assert.Equal((CellValue.Num(isUndo ? 36 : 25), true), (book["E2"], book.Calculator.CachedValuesAreCurrent));
    }

    [Fact]
    public async Task AMoveIsSavedAndUndoneAfterTheSave()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, TableFile().Sheet("<row r=\"1\"><c r=\"A1\"><f>Sheet1!B6</f><v>1</v></c></row>").Build(), TestContext.Current.CancellationToken);
        using var original = Open(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        book.Calculator.MarkAll();
        book.Run();
        AssertRestored(original.Workbook, file.Workbook);

        // The table on its sheet, and a cell with its link to the other one.
        Done(Move(book, "A1:B4", "F2"));
        Done(Move(book, "D1", "D9"));
        book.Run();
        Assert.Equal((Range("F2:G5"), "SUM(Table1[two])", CellValue.Num(60)), (file.Workbook.Sheets[0].Tables[0].Range, book.FormulaOf("D9"), book["D9"]));
        Assert.Equal([ShiftKind.Move, ShiftKind.Move], file.Workbook.Changes.OfType<RecordedShift>().Select(each => each.Shift.Kind));
        await SaveAndCompare(file);
        Assert.Empty(file.Workbook.Changes);
        Done(Move(book, "D9", "D9", 1));
        book.Run();
        await SaveAndCompare(file);

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        AssertRestored(original.Workbook, file.Workbook);

        // Now it is the way back that a next save has to follow.
        Assert.Equal([(Nth(1), Nth(0)), (Nth(0), Nth(0)), (Nth(0), Nth(0))], file.Workbook.Changes.OfType<RecordedShift>().Select(each => (each.Shift.Sheet, each.Shift.ToSheet)));
        await SaveAndCompare(file);
        Done(book.Editor.Redo());
        Done(book.Editor.Undo());
        Assert.Empty(file.Workbook.Changes);
    }

    // Notes of the sheet that cells leave, and of the one they come to. Those of a third one do not matter.
    [Theory]
    [InlineData(0, 0, 0, true)]
    [InlineData(0, 0, 1, true)]
    [InlineData(1, 0, 1, true)]
    [InlineData(1, 0, 0, false)]
    [InlineData(2, 0, 1, false)]
    public async Task CellsDoNotMoveWhereNotesCannotBeRead(int notes, int sheet, int toSheet, bool isRefused)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "copy.xlsx");
        var builder = new XlsxBuilder();
        for (var i = 0; i < 3; i++)
        {
            builder.Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>");
        }

        using var file = Open(builder.Part(
            "xl/comments1.xml",
            $"<x xmlns=\"{XlsxBuilder.Main}\"/>",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml",
            $"xl/worksheets/sheet{notes + 1}.xml",
            XlsxBuilder.Rel + "/comments").Build());
        var book = new EditBook(file.Workbook);

        var marks = book.Marks();
        Assert.Equal(isRefused ? EditRefusal.CannotMove : EditRefusal.None, book.Editor.Move(Nth(sheet), Range("A1"), Nth(toSheet), At("C3")).Refusal);
        Assert.Equal((isRefused, isRefused ? 0 : 1), (marks == book.Marks(), file.Workbook.Changes.Count));
        Done(book.Set("A1", 2));

        await file.SaveAsync(path, new XlsxSaveOptions(), TestContext.Current.CancellationToken);
        Assert.True(File.Exists(path));
    }

    // A column of half a million formulas and what they read: more than the history holds, and bounded without it.
    [Fact]
    public void ALargeRangeIsMovedInTime()
    {
        const int Rows = 500_000;
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        workbook.AddSheet("Sheet2");
        var shared = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, "A1+1", At("B1"), null, []));
        for (var row = 0; row < Rows; row++)
        {
            sheet.Cells.Set(row, 0, CellValue.Num(row));
            sheet.Cells.SetFormula(row, 1, shared);
        }

        sheet.SetFormula(At("D1"), "SUM(B:B)");
        workbook.MarkClean();
        var book = new EditBook(workbook, new EditOptions(AllowUnrecorded: true));
        book.Calculator.MarkAll();
        book.Run();
        var sum = book["D1"];

        AssertInTime("both columns", () => Done(Move(book, "A:B", "F1")));
        book.Run();
        Assert.Equal((sum, "SUM(G:G)", $"F{Rows}+1"), (book["D1"], book.FormulaOf("D1"), book.FormulaOf("G" + Rows)));
        AssertInTime("to another sheet", () => Done(Move(book, $"F1:G{Rows}", "A2", 1)));
        book.Run();
        Assert.Equal((CellValue.Num(0), CellValue.Num(Rows), $"A{Rows + 1}+1"), (book["D1"], workbook.Sheets[1].Cells.Get(Rows, 1), workbook.Sheets[1].FormulaText(new CellRef(Rows, 1))));

        static void AssertInTime(string what, Action action)
        {
            var watch = Stopwatch.StartNew();
            action();
            TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {watch.Elapsed.TotalMilliseconds:F0} ms");
            Assert.InRange(watch.Elapsed.TotalMilliseconds, 0, 15_000);
        }
    }

    private static EditOutcome Move(EditBook book, string cells, string to, int toSheet = 0) => book.Editor.Move(
        Nth(0),
        cells.Contains(':', StringComparison.Ordinal) && !cells.Any(char.IsAsciiDigit) ? Columns(cells.Replace(":", "1:", StringComparison.Ordinal) + "1")
            : cells.Any(char.IsAsciiLetter) ? Range(cells) : Rows("A" + cells.Replace(":", ":A", StringComparison.Ordinal)),
        Nth(toSheet),
        At(to));

    // The formula is in J5.
    private static EditBook WithFormula(string formula) => With(book => book.Sheet.SetFormula(At("J5"), formula));

    // Own is 1, and 2 on the second sheet.
    private static void WithOwn(EditBook book)
    {
        book.Workbook.Names.Add(new DefinedName("Own", null, "1", false, []));
        book.Workbook.Names.Add(new DefinedName("Own", Nth(1), "2", false, []));
        book.Calculator.Reset();
    }

    private static EditBook WithTableAnd(Action<EditBook> change)
    {
        var book = WithTable();
        change(book);
        return book;
    }

    private static EditBook WithTwoTables() => WithTableAnd(book => book.Sheet.Tables.Add(
        new SheetTable(2, "Table2", Range("F1:G4"), HasHeader: true, HasTotals: false, ["three", "four"], null, book.Sheet.Tables[0].Xml.Replace("A1:B4", "F1:G4", StringComparison.Ordinal))));
}
