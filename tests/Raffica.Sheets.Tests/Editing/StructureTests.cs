using System.Diagnostics;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

[Collection(WallClockGroup.Name)]
public sealed class StructureTests
{
    private const string TablePart = "xl/tables/table1.xml";
    private const string Sheet1 = "xl/worksheets/sheet1.xml";
    private const string Types = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    private static readonly Dictionary<string, (EditRefusal Refusal, Func<EditBook> Make, Func<EditBook, EditOutcome> Edit)> s_refused = new(StringComparer.Ordinal)
    {
        ["part of an array"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.Insert(0, Range("A2"), ShiftKind.InsertRows)),
        ["part of an array in a deletion"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.Delete(0, Range("D3"), ShiftKind.DeleteCellsUp)),
        ["sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Sheet.IsLoaded = false), book => book.Editor.Insert(0, Range("A9"), ShiftKind.InsertRows)),
        ["other sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Workbook.Sheets[1].IsLoaded = false), book => book.Editor.Insert(0, Range("A9"), ShiftKind.InsertRows)),
        ["hidden rows of a sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Sheet.IsLoaded = false), book => book.Editor.SetHidden(0, 1, 1, rows: true, hidden: true)),
        ["lost formulas"] = (EditRefusal.LostFormulas, () => With(book => book.Workbook.Sheets[1].HasLostFormulas = true), book => book.Editor.Delete(0, Range("A9"), ShiftKind.DeleteRows)),
        ["history"] = (EditRefusal.DoesNotFitHistory, () => Sample(new EditOptions(MaxBytes: 1_000)), book => book.Editor.Delete(0, Range("A5"), ShiftKind.DeleteRows)),
        ["cells pushed off"] = (EditRefusal.WouldPushCellsOff, () => With(book => Done(book.Set("A1048575", 1))), book => book.Editor.Insert(0, Range("A9:A10"), ShiftKind.InsertRows)),
        ["cells pushed off to the right"] = (EditRefusal.WouldPushCellsOff, () => With(book => Done(book.Set("XFD5", 1))), book => book.Editor.Insert(0, Range("C5"), ShiftKind.InsertCellsRight)),
        ["merge pushed off"] = (EditRefusal.WouldPushCellsOff, () => With(book => book.Sheet.Merges.Add(Range("A1048575:B1048576"))), book => book.Editor.Insert(0, Range("A9"), ShiftKind.InsertRows)),
        ["split merge"] = (EditRefusal.SplitsMerge, () => Sample(), book => book.Editor.Insert(0, Range("H1"), ShiftKind.InsertCellsDown)),
        ["split table"] = (EditRefusal.SplitsTable, WithTable, book => book.Editor.Insert(0, Range("A2"), ShiftKind.InsertCellsDown)),
        ["header row of a table"] = (EditRefusal.TableHeader, WithTable, book => book.Editor.Delete(0, Range("A1"), ShiftKind.DeleteRows)),
        ["fixed parts"] = (EditRefusal.CannotMove, () => With(book => book.Sheet.HasFixedParts = true), book => book.Editor.Insert(0, Range("A9"), ShiftKind.InsertRows)),
        ["rules of an extension"] = (EditRefusal.CannotMove, () => With(book => book.Sheet.Unknown.Elements.Add(new UnknownElement("extLst", $"<extLst xmlns=\"{XlsxBuilder.Main}\"><ext uri=\"{{A}}\"/></extLst>"))),
            book => book.Editor.Insert(0, Range("A9"), ShiftKind.InsertRows)),
        ["a table that a formula names"] = (EditRefusal.CannotMove, () => WithTableNamedBy("SUM(Table1)"), book => book.Editor.Delete(0, Range("A1:B1"), ShiftKind.DeleteColumns)),
        ["a table that a name stands for"] = (EditRefusal.CannotMove, () => WithTableNamedBy(null, "Table1"), book => book.Editor.Delete(0, Range("A1:B1"), ShiftKind.DeleteColumns)),
        ["too many cells"] = (EditRefusal.TooLarge, () => Sample(), book => book.Editor.Insert(0, Range("C8:CV1000000"), ShiftKind.InsertCellsDown)),
        ["nothing hidden"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.SetHidden(0, 1, 3, rows: false, hidden: false)),
    };

    public static TheoryData<string> Refusals() => [.. s_refused.Keys];

    [Fact]
    public void DeletingWhatAFormulaReadsGivesRefAndUndoRestoresIt()
    {
        var (original, book) = (Sample(), Sample());
        foreach (var each in (EditBook[])[original, book])
        {
            Done(each.Formula("J9", "A5*2"));
            Done(each.Editor.SetFormula(1, At("A2"), "Sheet1!A5+1"));
            each.Workbook.Names.Add(new DefinedName("Five", null, "Sheet1!$A$5", false, []));
            each.Calculator.Reset();
            Done(each.Formula("J10", "Five"));
            each.Run();
        }

        Done(book.Editor.Delete(0, Range("A5"), ShiftKind.DeleteRows));
        book.Run();

        Assert.Equal(("#REF!*2", "Five", "Sheet1!#REF!+1", "Sheet1!#REF!"), (book.FormulaOf("J8"), book.FormulaOf("J9"), book.Workbook.Sheets[1].FormulaText(At("A2")), book.Workbook.Names[0].Formula));
        Assert.All((CellValue[])[book["J8"], book["J9"], book.Workbook.Sheets[1].Cells.Get(1, 0)], value => Assert.Equal(CellValue.Err(CellError.Ref), value));
        HistoryTests.AssertCalculated(book);

        Done(book.Editor.Undo());

        // The values come back with the texts, not only with the next calculation.
        Assert.Equal(("A5*2", CellValue.Num(10), CellValue.Num(5)), (book.FormulaOf("J9"), book["J9"], book["J10"]));
        book.Run();
        AssertSame(original.Workbook, book.Workbook);
        HistoryTests.AssertCalculated(book);
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void EveryRefusalLeavesTheWorkbookAsItWas(string name)
    {
        var (refusal, make, edit) = s_refused[name];
        AssertRefused(refusal, make, edit);
    }

    // Only a formula that is typed can be a bad one, and only a copy of values asks whether they are calculated.
    [Fact]
    public void EveryRefusalThatAppliesIsTested() => Assert.Equal(
        Enum.GetValues<EditRefusal>().Except([EditRefusal.None, EditRefusal.BadFormula, EditRefusal.NotCalculated, EditRefusal.HiddenByFilter]).Order(),
        s_refused.Values.Select(each => each.Refusal).Distinct().Order());

    [Fact]
    public void AnInsertionOnlyInsertsAndADeletionOnlyDeletes()
    {
        var book = Sample();

        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Insert(0, Range("A1"), ShiftKind.DeleteRows));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Delete(0, Range("A1"), ShiftKind.InsertRows));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Insert(0, Range("A1"), ShiftKind.Move));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.SetHidden(0, 0, 0, rows: true, hidden: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.SetHidden(0, CellRef.MaxColumns - 1, 2, rows: false, hidden: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.SetHidden(0, -1, 2, rows: true, hidden: true));
    }

    [Fact]
    public void NewRowsAndColumnsLookLikeTheOnesBefore()
    {
        var book = Sample();
        Done(book.Style("B7", Red));

        // Row 7 is bold with one red cell, column F is red.
        Done(book.Editor.Insert(0, Range("A8:A9"), ShiftKind.InsertRows));
        Assert.Equal((Bold, Red, Bold, 0), (book.StyleOf("C9"), book.StyleOf("B8"), book.StyleOf("Z8"), book.StyleOf("Z10")));
        Done(book.Editor.Insert(0, Range("G1"), ShiftKind.InsertColumns));
        Assert.Equal((Red, Red, 0), (book.StyleOf("F4"), book.StyleOf("G4"), book.StyleOf("H4")));
        Assert.Equal((12d, true), (book.Sheet.Columns[0].Width!.Value, book.Sheet.Columns[0].Max == 6));

        // The first row has none above it.
        Done(book.Editor.Insert(0, Range("A1"), ShiftKind.InsertRows));
        Assert.Equal((0, Red), (book.StyleOf("A1"), book.StyleOf("F1")));
    }

    // A cell that is not there looks as its row or its column does. Moved to another one it keeps that look, as in Excel.
    [Fact]
    public void MovedEmptyCellsKeepTheirLook()
    {
        var book = Sample();

        Done(book.Editor.Delete(0, Range("E4:E5"), ShiftKind.DeleteCellsLeft));
        Assert.Equal((Red, 0, Red), (book.StyleOf("E4"), book.StyleOf("F4"), book.StyleOf("F3")));
        Done(book.Editor.Insert(0, Range("K7"), ShiftKind.InsertCellsDown));
        Assert.Equal((0, Bold, Bold), (book.StyleOf("K7"), book.StyleOf("K8"), book.StyleOf("L7")));

        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        AssertSame(Sample().Workbook, book.Workbook);
    }

    // Row 7 is bold and the results are not, so they stand there with a style of their own. Without them nothing does.
    [Fact]
    public void AnUndoLeavesNoCellWhereResultsWere()
    {
        var book = Sample();

        Done(book.Editor.Insert(0, Range("C1:C4"), ShiftKind.InsertCellsDown));
        Assert.Equal((CellValue.Num(3), 0), (book["C7"], book.StyleOf("C7")));
        Done(book.Editor.Undo());

        Assert.False(book.Sheet.Cells.Contains(6, 2));
        AssertSame(Sample().Workbook, book.Workbook);
        Done(book.Editor.Redo());
        Assert.Equal((CellValue.Num(3), 0), (book["C7"], book.StyleOf("C7")));
        Done(book.Editor.Undo());
        AssertSame(Sample().Workbook, book.Workbook);
    }

    [Fact]
    public void HiddenRowsAreLeftOutBySubtotal()
    {
        var (original, book) = (Sample(), Sample());

        Done(book.Editor.SetHidden(0, 1, 2, rows: true, hidden: true));
        book.Run();
        Assert.Equal(CellValue.Num(31), book["E2"]);
        Assert.True(book.Sheet.RowInfos[1].Hidden && book.Sheet.RowInfos[2].Hidden && !book.Sheet.RowInfos.ContainsKey(3));
        Assert.Equal(EditRefusal.Nothing, book.Editor.SetHidden(0, 2, 1, rows: true, hidden: true).Refusal);

        Done(book.Editor.SetHidden(0, 0, 3, rows: true, hidden: false));
        book.Run();
        AssertSame(original.Workbook, book.Workbook);
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal(CellValue.Num(31), book["E2"]);
        Assert.Empty(book.Workbook.Shifts);
    }

    [Fact]
    public void HiddenColumnsKeepWhatElseTheyHave()
    {
        var (original, book) = (Sample(), Sample());

        Done(book.Editor.SetHidden(0, 4, 3, rows: false, hidden: true));

        Assert.All(Enumerable.Range(4, 3), column => Assert.True(book.Sheet.Columns.Single(each => each.Min <= column && column <= each.Max).Hidden));
        Assert.Equal((0, Red, 0, 12d), (book.StyleOf("E1"), book.StyleOf("F1"), book.StyleOf("G9"), book.Sheet.Columns.Single(each => each.Min <= 5 && 5 <= each.Max).Width));
        Done(book.Editor.Undo());
        AssertSame(original.Workbook, book.Workbook);
        Done(book.Editor.Redo());
        Done(book.Editor.SetHidden(0, 0, 20, rows: false, hidden: false));
        Assert.DoesNotContain(book.Sheet.Columns, column => column.Hidden);
    }

    // The same text in two cells, before and after, is not the same formula: relative to the cell it is another one.
    [Fact]
    public void FormulasWithTheSameTextGoWithTheirOwnCells()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetFormula(At("A1"), "$C$1+1");
        sheet.SetFormula(At("A2"), "$C$1+1");
        sheet.SetFormula(At("B2"), "$C$1+2");
        sheet.SetFormula(At("B3"), "$C$1+1");
        sheet.SetValue(At("C1"), CellValue.Num(5));
        workbook.MarkClean();
        var book = new EditBook(workbook);
        book.Calculator.MarkAll();
        book.Run();

        Done(book.Editor.Insert(0, Range("A2"), ShiftKind.InsertCellsDown));
        Done(book.Editor.Delete(0, Range("B2"), ShiftKind.DeleteCellsUp));
        AssertAnchors("A1 $C$1+1, B2 $C$1+1, A3 $C$1+1");
        Done(book.Editor.Undo());
        AssertAnchors("A1 $C$1+1, B3 $C$1+1, B2 $C$1+2, A3 $C$1+1");
        Done(book.Editor.Undo());
        AssertAnchors("A1 $C$1+1, A2 $C$1+1, B2 $C$1+2, B3 $C$1+1");
        Done(book.Editor.Redo());
        Done(book.Editor.Redo());
        AssertAnchors("A1 $C$1+1, B2 $C$1+1, A3 $C$1+1");
        book.Run();
        HistoryTests.AssertCalculated(book);

        void AssertAnchors(string cells)
        {
            var found = sheet.Cells.CellsInRowOrder().Where(at => sheet.Cells.Formula(at.Row, at.Col) >= 0).ToList();
            Assert.Equal(cells.Split(", ").Order(StringComparer.Ordinal), found.Select(at => $"{at} {sheet.FormulaText(at)}").Order(StringComparer.Ordinal));
            Assert.All(found, at => Assert.Equal(at, sheet.Formulas.At(sheet.Cells.Formula(at.Row, at.Col)).Anchor));
        }
    }

    [Fact]
    public async Task AShiftIsSavedAndUndoneAfterTheSave()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, TableFile().Build(), TestContext.Current.CancellationToken);
        using var original = Open(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        book.Calculator.MarkAll();
        book.Run();
        AssertRestored(original.Workbook, file.Workbook);

        Done(book.Editor.Insert(0, Range("A3:A4"), ShiftKind.InsertRows));
        Done(book.Editor.Insert(0, Range("A1"), ShiftKind.InsertColumns));
        book.Run();
        Assert.Equal([ShiftKind.InsertRows, ShiftKind.InsertColumns], file.Workbook.Shifts.Select(each => each.Shift.Kind));
        Assert.Equal((Range("B1:C6"), "SUM(Table1[two])", CellValue.Num(60)), (file.Workbook.Sheets[0].Tables[0].Range, book.FormulaOf("E1"), book["E1"]));
        await SaveAndCompare(file);
        Assert.Empty(file.Workbook.Shifts);

        // Now it is the way back that a next save has to follow.
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        AssertRestored(original.Workbook, file.Workbook);
        Assert.Equal([ShiftKind.DeleteColumns, ShiftKind.DeleteRows], file.Workbook.Shifts.Select(each => each.Shift.Kind));
        await SaveAndCompare(file);

        Done(book.Editor.Redo());
        Done(book.Editor.Undo());
        Assert.Empty(file.Workbook.Shifts);

        // A formula that names the table would lose it.
        Assert.Equal(EditRefusal.CannotMove, book.Editor.Delete(0, Range("A1:B1"), ShiftKind.DeleteColumns).Refusal);
        Done(book.Clear("D1"));
        Done(book.Editor.Delete(0, Range("A1:B1"), ShiftKind.DeleteColumns));
        Assert.Empty(file.Workbook.Sheets[0].Tables);
        await SaveAndCompare(file);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        AssertRestored(original.Workbook, file.Workbook);
        await SaveAndCompare(file);
    }

    [Theory]
    [InlineData("xl/drawings/drawing1.xml", "application/vnd.openxmlformats-officedocument.drawing+xml", "/drawing", "<drawing r:id=\"rId1\"/>")]
    [InlineData("xl/comments1.xml", Types + "comments+xml", "/comments", "")]
    public async Task AFileWithNotesOrPicturesThatCannotBeReadIsNotSavedAfterAShift(string part, string type, string relationship, string element)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "copy.xlsx");
        using var file = Open(new XlsxBuilder()
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", after: element)
            .Part(part, $"<x xmlns=\"{XlsxBuilder.Main}\"/>", type, Sheet1, XlsxBuilder.Rel + relationship)
            .Build());
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(0, Range("A1"), ShiftKind.InsertRows));
        var refused = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(path, new XlsxSaveOptions(), TestContext.Current.CancellationToken));
        Assert.Equal((XlsxSaveProblem.CellsMoved, false), (refused.Problem, File.Exists(path)));

        // Without the shift, and with any other edit, it can be saved.
        Done(book.Editor.Undo());
        Done(book.Set("A1", 2));
        await file.SaveAsync(path, new XlsxSaveOptions(), TestContext.Current.CancellationToken);
        Assert.True(File.Exists(path));
    }

    // A table goes only when nothing names it, with a column behind the name or without.
    [Theory]
    [InlineData("SUM(Table1)", true)]
    [InlineData("SUM(Table1[])", true)]
    [InlineData("ROWS(table1)+1", true)]
    [InlineData("SUM(Table1:Table1,2)", true)]
    [InlineData("SUM(Table1,\"x", true)]
    [InlineData("LEN(\"Table1\")", false)]
    [InlineData("Table10+MyTable1+Table1.a", false)]
    public void ATableThatAFormulaNamesDoesNotGo(string formula, bool isNamed)
    {
        foreach (var book in (EditBook[])[WithTableNamedBy(formula), WithTableNamedBy(null, formula)])
        {
            // One of its columns can go: the name stands for the others then.
            if (!formula.EndsWith('x'))
            {
                Done(book.Editor.Delete(0, Range("A1"), ShiftKind.DeleteColumns));
                Done(book.Editor.Undo());
            }

            var outcome = book.Editor.Delete(0, Range("A1:B1"), ShiftKind.DeleteColumns);

            Assert.Equal((isNamed ? EditRefusal.CannotMove : EditRefusal.None, isNamed ? 1 : 0), (outcome.Refusal, book.Sheet.Tables.Count));
        }
    }

    // Three columns of a million rows, one of them of formulas: too much for the history, and still bounded without it.
    [Fact]
    public void AWholeLineOfALargeSheetIsMovedInTime()
    {
        const int Rows = CellRef.MaxRows - 5;
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 0; row < Rows; row++)
        {
            sheet.Cells.Set(row, 0, CellValue.Num(row));
            sheet.Cells.Set(row, 1, CellValue.Str("t" + (row % 1_000)));
        }

        var shared = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, "A1+1", At("C1"), null, []));
        for (var row = 0; row < Rows; row++)
        {
            sheet.Cells.SetFormula(row, 2, shared);
        }

        sheet.SetFormula(At("D1"), "SUM(A:A)");
        workbook.MarkClean();
        var book = new EditBook(workbook);
        book.Calculator.MarkAll();
        book.Run();
        var sum = book["D1"];

        // One column of them fits the history.
        AssertInTime("insert a column", () => Done(book.Editor.Insert(0, Range("C1"), ShiftKind.InsertColumns)));
        book.Run();
        Assert.Equal((sum, CellValue.Num(1), "A1+1"), (book["E1"], book["D1"], book.FormulaOf("D1")));
        AssertInTime("undo", () => Done(book.Editor.Undo()));
        book.Run();

        var marks = book.Marks();
        AssertInTime("refuse a row", () => Assert.Equal(EditRefusal.DoesNotFitHistory, book.Editor.Insert(0, Range("A2"), ShiftKind.InsertRows).Refusal));
        Assert.Equal(marks, book.Marks());
        book.Editor.Options = new EditOptions(AllowUnrecorded: true);
        AssertInTime("insert a row", () => Done(book.Editor.Insert(0, Range("A2"), ShiftKind.InsertRows)));
        Assert.False(book.Editor.CanUndo);
        AssertInTime("delete a row", () => Done(book.Editor.Delete(0, Range("A2"), ShiftKind.DeleteRows)));
        book.Run();
        Assert.Equal((sum, CellValue.Num(Rows), CellValue.Str("t1"), $"A{Rows}+1"), (book["D1"], book["C" + Rows], book["B2"], book.FormulaOf("C" + Rows)));

        AssertInTime("hide all rows", () => Done(book.Editor.SetHidden(0, 0, CellRef.MaxRows, rows: true, hidden: true)));
        AssertInTime("show them again", () => Done(book.Editor.SetHidden(0, 0, CellRef.MaxRows, rows: true, hidden: false)));
        Assert.Empty(sheet.RowInfos);

        static void AssertInTime(string what, Action action)
        {
            var watch = Stopwatch.StartNew();
            action();
            TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {watch.Elapsed.TotalMilliseconds:F0} ms");
            Assert.InRange(watch.Elapsed.TotalMilliseconds, 0, 15_000);
        }
    }

    /// <summary>An edit is refused and changes nothing: no cell, no revision, no step of the history and nothing that the calculator knows.</summary>
    internal static void AssertRefused(EditRefusal refusal, Func<EditBook> make, Func<EditBook, EditOutcome> edit)
    {
        var (expected, book) = (make(), make());
        foreach (var each in (EditBook[])[expected, book])
        {
            // Something to undo, something to redo and something that waits.
            if (each.Sheet.IsLoaded && each.Editor.Options.MaxBytes > 1_000)
            {
                Done(each.Set("A3", 30));
                Done(each.Set("A4", 2));
                Done(each.Editor.Undo());
            }
        }

        var marks = book.Marks();
        var outcome = edit(book);

        Assert.Equal((refusal, 0), (outcome.Refusal, outcome.Changed.Count));
        Assert.Equal(marks, book.Marks());
        Assert.Empty(book.Workbook.Shifts);
        AssertUntouched(expected.Workbook, book.Workbook);
        Assert.Equal(0, book.Editor.Failures);
        while (book.Editor.CanUndo)
        {
            Done(book.Editor.Undo());
            Done(expected.Editor.Undo());
        }

        AssertUntouched(expected.Workbook, book.Workbook);
    }

    internal static EditBook With(Action<EditBook> change)
    {
        var book = Sample();
        change(book);
        return book;
    }

    internal static EditBook WithTable() => new(Open(TableFile().Build()).Workbook);

    /// <summary>The table with nothing that reads it but a formula on another sheet, or a defined name.</summary>
    internal static EditBook WithTableNamedBy(string? formula, string? name = null)
    {
        var workbook = Open(TableFile().Build()).Workbook;
        workbook.Sheets[0].SetFormula(At("D1"), "1+1");
        workbook.AddSheet("Other");
        if (formula is not null)
        {
            workbook.Sheets[1].SetFormula(At("A1"), formula);
        }

        if (name is not null)
        {
            workbook.Names.Add(new DefinedName("Whole", null, name, false, []));
        }

        return new EditBook(workbook);
    }

    // A1:B4 is a table, D1 reads it, and B6 has a colour rule and a link.
    internal static XlsxBuilder TableFile() => new XlsxBuilder()
        .Sheet(
            "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>one</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>two</t></is></c><c r=\"D1\"><f>SUM(Table1[two])</f><v>60</v></c></row>"
            + string.Concat(Enumerable.Range(2, 3).Select(row => $"<row r=\"{row}\"><c r=\"A{row}\"><v>{row}</v></c><c r=\"B{row}\"><v>{(row - 1) * 10}</v></c></row>"))
            + "<row r=\"6\"><c r=\"B6\"><v>1</v></c></row>",
            before: "<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"4\" topLeftCell=\"A5\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"B6\" sqref=\"B6\"/></sheetView></sheetViews>",
            after: "<conditionalFormatting sqref=\"B6\"><cfRule type=\"expression\" priority=\"1\"><formula>$B$4&gt;1</formula></cfRule></conditionalFormatting>"
                + "<hyperlinks><hyperlink ref=\"B6\" location=\"Sheet1!A1\"/></hyperlinks><tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>")
        .Part(
            TablePart,
            $"<table xmlns=\"{XlsxBuilder.Main}\" id=\"1\" name=\"Table1\" displayName=\"Table1\" ref=\"A1:B4\" totalsRowShown=\"0\"><autoFilter ref=\"A1:B4\"/>"
            + "<tableColumns count=\"2\"><tableColumn id=\"1\" name=\"one\"/><tableColumn id=\"2\" name=\"two\"/></tableColumns></table>",
            Types + "table+xml",
            Sheet1,
            XlsxBuilder.Rel + "/table");

    internal static XlsxFile Open(byte[] content)
    {
        var file = XlsxFile.Open(content.AsMemory());
        file.ReadAll();
        return file;
    }

    internal static void AssertRestored(Workbook original, Workbook workbook)
    {
        workbook.Calc = original.Calc;
        AssertSame(original, workbook);
    }

    internal static async Task SaveAndCompare(XlsxFile file)
    {
        await file.SaveAsync(file.Path!, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), TestContext.Current.CancellationToken);
        using var saved = XlsxFile.Open(file.Path!);
        saved.ReadAll(TestContext.Current.CancellationToken);
        AssertSame(file.Workbook, saved.Workbook);
    }
}
