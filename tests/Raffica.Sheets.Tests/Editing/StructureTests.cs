using System.Collections.Concurrent;
using System.Diagnostics;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

[Collection(WallClockGroup.Name)]
public sealed class StructureTests
{
    private const string TablePart = "xl/tables/table1.xml";
    private const string Sheet1 = "xl/worksheets/sheet1.xml";
    private const string Types = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    private static readonly Dictionary<string, (Reason Reason, Func<EditBook> Make, Func<EditBook, EditOutcome> Edit)> s_refused = new(StringComparer.Ordinal)
    {
        ["part of an array"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows)),
        ["part of an array in a deletion"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.Delete(Nth(0), Range("D3"), ShiftKind.DeleteCellsUp)),
        ["sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Sheet.IsLoaded = false), book => book.Editor.Insert(Nth(0), Range("A9"), ShiftKind.InsertRows)),
        ["other sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Workbook.Sheets[1].IsLoaded = false), book => book.Editor.Insert(Nth(0), Range("A9"), ShiftKind.InsertRows)),
        ["hidden rows of a sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Sheet.IsLoaded = false), book => book.Editor.SetHidden(Nth(0), 1, 1, rows: true, hidden: true)),
        ["lost formulas"] = (EditRefusal.LostFormulas, () => With(book => book.Workbook.Sheets[1].HasLostFormulas = true), book => book.Editor.Delete(Nth(0), Range("A9"), ShiftKind.DeleteRows)),
        ["history"] = (EditRefusal.DoesNotFitHistory, () => Sample(new EditOptions(MaxBytes: 1_000)), book => book.Editor.Delete(Nth(0), Range("A5"), ShiftKind.DeleteRows)),
        ["cells pushed off"] = (EditRefusal.WouldPushCellsOff, () => With(book => Done(book.Set("A1048575", 1))), book => book.Editor.Insert(Nth(0), Range("A9:A10"), ShiftKind.InsertRows)),
        ["cells pushed off to the right"] = (EditRefusal.WouldPushCellsOff, () => With(book => Done(book.Set("XFD5", 1))), book => book.Editor.Insert(Nth(0), Range("C5"), ShiftKind.InsertCellsRight)),
        ["merge pushed off"] = (EditRefusal.WouldPushCellsOff, () => With(book => book.Sheet.Merges.Add(Range("A1048575:B1048576"))), book => book.Editor.Insert(Nth(0), Range("A9"), ShiftKind.InsertRows)),
        ["split merge"] = (EditRefusal.SplitsMerge, () => Sample(), book => book.Editor.Insert(Nth(0), Range("H1"), ShiftKind.InsertCellsDown)),
        ["split table"] = (EditRefusal.SplitsTable, WithTable, book => book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertCellsDown)),
        ["header row of a table"] = (EditRefusal.TableHeader, WithTable, book => book.Editor.Delete(Nth(0), Range("A1"), ShiftKind.DeleteRows)),
        ["fixed parts"] = (MoveObstacle.PivotTable, () => With(book => book.Sheet.FixedParts = MoveObstacle.PivotTable), book => book.Editor.Insert(Nth(0), Range("A9"), ShiftKind.InsertRows)),
        ["a file that cannot be read"] = (EditRefusal.FileNotReadable, () => With(book => book.Workbook.ObstacleTo = _ => throw new IOException()), book => book.Editor.Insert(Nth(0), Range("A9"), ShiftKind.InsertRows)),
        ["rules of an extension"] = (MoveObstacle.NewerRules, () => With(book => book.Sheet.Unknown.Elements.Add(new UnknownElement("extLst", $"<extLst xmlns=\"{XlsxBuilder.Main}\"><ext uri=\"{{A}}\"/></extLst>"))),
            book => book.Editor.Insert(Nth(0), Range("A9"), ShiftKind.InsertRows)),
        ["a table that a formula names"] = (MoveObstacle.Formula, () => WithTableNamedBy("SUM(Table1)"), book => book.Editor.Delete(Nth(0), Range("A1:B1"), ShiftKind.DeleteColumns)),
        ["a table that a name stands for"] = (MoveObstacle.Name, () => WithTableNamedBy(null, "Table1"), book => book.Editor.Delete(Nth(0), Range("A1:B1"), ShiftKind.DeleteColumns)),
        ["too many cells"] = (EditRefusal.TooLarge, () => Sample(), book => book.Editor.Insert(Nth(0), Range("C8:CV1000000"), ShiftKind.InsertCellsDown)),
        ["nothing hidden"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.SetHidden(Nth(0), 1, 3, rows: false, hidden: false)),
    };

    public static TheoryData<string> Refusals() => [.. s_refused.Keys];

    [Fact]
    public void DeletingWhatAFormulaReadsGivesRefAndUndoRestoresIt()
    {
        var (original, book) = (Sample(), Sample());
        foreach (var each in (EditBook[])[original, book])
        {
            Done(each.Formula("J9", "A5*2"));
            Done(each.Editor.SetFormula(Nth(1), At("A2"), "Sheet1!A5+1"));
            each.Workbook.Names.Add(new DefinedName("Five", null, "Sheet1!$A$5", false, []));
            each.Calculator.Reset();
            Done(each.Formula("J10", "Five"));
            each.Run();
        }

        Done(book.Editor.Delete(Nth(0), Range("A5"), ShiftKind.DeleteRows));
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

    // The editor never says that a file is cut short. Only a formula that is typed can be a bad one, only a copy of values asks whether they are calculated, and no other cell gets into the totals of a table.
    [Fact]
    public void EveryRefusalThatAppliesIsTested() => Assert.Equal(
        Enum.GetValues<EditRefusal>().Except([EditRefusal.None, EditRefusal.Truncated, EditRefusal.BadFormula, EditRefusal.NotCalculated, EditRefusal.HiddenByFilter, EditRefusal.TableTotals, .. OfSheets]).Order(),
        s_refused.Values.Select(each => each.Reason.Refusal).Distinct().Order());

    /// <summary>
    /// A user is told what stands in the way, so it is never just something: neither in a case of this class nor in a file of the corpus, wherever its cells are to go. Which
    /// one it is of the files that have only one is said here.
    /// </summary>
    [Fact]
    public void EveryRefusedShiftNamesItsObstacle()
    {
        Assert.DoesNotContain(s_refused.Values, each => each.Reason.Obstacle == MoveObstacle.Other);

        var found = new ConcurrentDictionary<(string Id, MoveObstacle Obstacle), int>();
        var root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");
        Parallel.ForEach(CorpusManifest.Load(root).Files.Where(entry => !CorpusEntry.IsCsv(entry.Path)), entry =>
        {
            using var file = XlsxFile.Open(CorpusCheck.Resolve(root, entry.Path)!);
            file.ReadAll();
            var book = new EditBook(file.Workbook);
            foreach (var edit in EveryWay(file.Workbook))
            {
                var outcome = edit(book.Editor);
                Assert.True(outcome.Refusal == EditRefusal.CannotMove == (outcome.Obstacle != MoveObstacle.None), $"{entry.Id}: {outcome.Refusal} with {outcome.Obstacle}");
                if (outcome.IsDone)
                {
                    Assert.Equal(EditRefusal.None, book.Editor.Undo().Refusal);
                }
                else if (outcome.Refusal == EditRefusal.CannotMove)
                {
                    found.AddOrUpdate((entry.Id, outcome.Obstacle), 1, (_, count) => count + 1);
                }
            }

            Assert.Equal(0, book.Editor.Failures);
        });

        foreach (var ((id, obstacle), count) in found.OrderBy(each => each.Key.Id, StringComparer.Ordinal).ThenBy(each => each.Key.Obstacle))
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{id} {obstacle}: {count}");
        }

        Assert.DoesNotContain(found.Keys, each => each.Obstacle == MoveObstacle.Other);
        foreach (var (id, only) in ((string, MoveObstacle)[])[
            ("generated-pivot", MoveObstacle.PivotTable), ("generated-extensions", MoveObstacle.NewerRules), ("generated-sheets", MoveObstacle.Chart),
            ("oxml-sdk-ofcat-00d63cdd", MoveObstacle.Picture), ("poi-45431", MoveObstacle.Controls), ("poi-57838", MoveObstacle.Notes)])
        {
            Assert.Equal([only], found.Keys.Where(each => each.Id == id).Select(each => each.Obstacle));
        }
    }

    /// <summary>Shifts of every kind near the start of each sheet, large deletions, and cells that go elsewhere on their sheet and to the next one.</summary>
    private static IEnumerable<Func<WorkbookEditor, EditOutcome>> EveryWay(Workbook workbook)
    {
        var sheets = workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).Select(sheet => sheet.Id).Take(6).ToList();
        foreach (var sheet in sheets)
        {
            foreach (var area in (CellRange[])[Range("A1"), Range("B2:C4"), Range("A1:H40")])
            {
                foreach (var kind in (ShiftKind[])[ShiftKind.InsertRows, ShiftKind.InsertColumns, ShiftKind.InsertCellsDown, ShiftKind.InsertCellsRight])
                {
                    yield return editor => editor.Insert(sheet, area, kind);
                }

                foreach (var kind in (ShiftKind[])[ShiftKind.DeleteRows, ShiftKind.DeleteColumns, ShiftKind.DeleteCellsUp, ShiftKind.DeleteCellsLeft])
                {
                    yield return editor => editor.Delete(sheet, area, kind);
                }

                yield return editor => editor.Move(sheet, area, sheet, At("D50"));
                yield return editor => editor.Move(sheet, area, sheets[(sheets.IndexOf(sheet) + 1) % sheets.Count], At("C3"));
            }
        }
    }

    [Fact]
    public void AnInsertionOnlyInsertsAndADeletionOnlyDeletes()
    {
        var book = Sample();

        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.DeleteRows));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Delete(Nth(0), Range("A1"), ShiftKind.InsertRows));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.Move));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.SetHidden(Nth(0), 0, 0, rows: true, hidden: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.SetHidden(Nth(0), CellRef.MaxColumns - 1, 2, rows: false, hidden: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.SetHidden(Nth(0), -1, 2, rows: true, hidden: true));
    }

    [Fact]
    public void NewRowsAndColumnsLookLikeTheOnesBefore()
    {
        var book = Sample();
        Done(book.Style("B7", Red));

        // Row 7 is bold with one red cell, column F is red.
        Done(book.Editor.Insert(Nth(0), Range("A8:A9"), ShiftKind.InsertRows));
        Assert.Equal((Bold, Red, Bold, 0), (book.StyleOf("C9"), book.StyleOf("B8"), book.StyleOf("Z8"), book.StyleOf("Z10")));
        Done(book.Editor.Insert(Nth(0), Range("G1"), ShiftKind.InsertColumns));
        Assert.Equal((Red, Red, 0), (book.StyleOf("F4"), book.StyleOf("G4"), book.StyleOf("H4")));
        Assert.Equal((12d, true), (book.Sheet.Columns[0].Width!.Value, book.Sheet.Columns[0].Max == 6));

        // The first row has none above it.
        Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows));
        Assert.Equal((0, Red), (book.StyleOf("A1"), book.StyleOf("F1")));
    }

    // A cell that is not there looks as its row or its column does. Moved to another one it keeps that look, as in Excel.
    [Fact]
    public void MovedEmptyCellsKeepTheirLook()
    {
        var book = Sample();

        Done(book.Editor.Delete(Nth(0), Range("E4:E5"), ShiftKind.DeleteCellsLeft));
        Assert.Equal((Red, 0, Red), (book.StyleOf("E4"), book.StyleOf("F4"), book.StyleOf("F3")));
        Done(book.Editor.Insert(Nth(0), Range("K7"), ShiftKind.InsertCellsDown));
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

        Done(book.Editor.Insert(Nth(0), Range("C1:C4"), ShiftKind.InsertCellsDown));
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

        Done(book.Editor.SetHidden(Nth(0), 1, 2, rows: true, hidden: true));
        book.Run();
        Assert.Equal(CellValue.Num(31), book["E2"]);
        Assert.True(book.Sheet.RowInfos[1].Hidden && book.Sheet.RowInfos[2].Hidden && !book.Sheet.RowInfos.ContainsKey(3));
        Assert.Equal(EditRefusal.Nothing, book.Editor.SetHidden(Nth(0), 2, 1, rows: true, hidden: true).Refusal);

        Done(book.Editor.SetHidden(Nth(0), 0, 3, rows: true, hidden: false));
        book.Run();
        AssertSame(original.Workbook, book.Workbook);
        Done(book.Editor.Undo());
        book.Run();
        Assert.Equal(CellValue.Num(31), book["E2"]);
        Assert.Empty(book.Workbook.Changes);
    }

    [Fact]
    public void HiddenColumnsKeepWhatElseTheyHave()
    {
        var (original, book) = (Sample(), Sample());

        Done(book.Editor.SetHidden(Nth(0), 4, 3, rows: false, hidden: true));

        Assert.All(Enumerable.Range(4, 3), column => Assert.True(book.Sheet.Columns.Single(each => each.Min <= column && column <= each.Max).Hidden));
        Assert.Equal((0, Red, 0, 12d), (book.StyleOf("E1"), book.StyleOf("F1"), book.StyleOf("G9"), book.Sheet.Columns.Single(each => each.Min <= 5 && 5 <= each.Max).Width));
        Done(book.Editor.Undo());
        AssertSame(original.Workbook, book.Workbook);
        Done(book.Editor.Redo());
        Done(book.Editor.SetHidden(Nth(0), 0, 20, rows: false, hidden: false));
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

        Done(book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertCellsDown));
        Done(book.Editor.Delete(Nth(0), Range("B2"), ShiftKind.DeleteCellsUp));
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

        Done(book.Editor.Insert(Nth(0), Range("A3:A4"), ShiftKind.InsertRows));
        Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertColumns));
        book.Run();
        Assert.Equal([ShiftKind.InsertRows, ShiftKind.InsertColumns], file.Workbook.Changes.OfType<RecordedShift>().Select(each => each.Shift.Kind));
        Assert.Equal((Range("B1:C6"), "SUM(Table1[two])", CellValue.Num(60)), (file.Workbook.Sheets[0].Tables[0].Range, book.FormulaOf("E1"), book["E1"]));
        await SaveAndCompare(file);
        Assert.Empty(file.Workbook.Changes);

        // Now it is the way back that a next save has to follow.
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        AssertRestored(original.Workbook, file.Workbook);
        Assert.Equal([ShiftKind.DeleteColumns, ShiftKind.DeleteRows], file.Workbook.Changes.OfType<RecordedShift>().Select(each => each.Shift.Kind));
        await SaveAndCompare(file);

        Done(book.Editor.Redo());
        Done(book.Editor.Undo());
        Assert.Empty(file.Workbook.Changes);

        // A formula that names the table would lose it.
        Assert.Equal(EditRefusal.CannotMove, book.Editor.Delete(Nth(0), Range("A1:B1"), ShiftKind.DeleteColumns).Refusal);
        Done(book.Clear("D1"));
        Done(book.Editor.Delete(Nth(0), Range("A1:B1"), ShiftKind.DeleteColumns));
        Assert.Empty(file.Workbook.Sheets[0].Tables);
        await SaveAndCompare(file);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        book.Run();
        AssertRestored(original.Workbook, file.Workbook);
        await SaveAndCompare(file);
    }

    [Theory]
    [InlineData("xl/drawings/drawing1.xml", "application/vnd.openxmlformats-officedocument.drawing+xml", "/drawing", "<drawing r:id=\"rId1\"/>", MoveObstacle.Picture)]
    [InlineData("xl/comments1.xml", Types + "comments+xml", "/comments", "", MoveObstacle.Notes)]
    public async Task CellsDoNotMoveInAFileWithNotesOrPicturesThatCannotBeRead(string part, string type, string relationship, string element, MoveObstacle obstacle)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "copy.xlsx");
        using var file = Open(new XlsxBuilder()
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", after: element)
            .Part(part, $"<x xmlns=\"{XlsxBuilder.Main}\"/>", type, Sheet1, XlsxBuilder.Rel + relationship)
            .Build());
        var book = new EditBook(file.Workbook);

        var marks = book.Marks();
        var outcome = book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows);
        Assert.Equal((EditRefusal.CannotMove, obstacle), (outcome.Refusal, outcome.Obstacle));
        Assert.Equal((marks, 0), (book.Marks(), file.Workbook.Changes.Count));

        // With any other edit it can be saved.
        Done(book.Set("A1", 2));
        await file.SaveAsync(path, new XlsxSaveOptions(), TestContext.Current.CancellationToken);
        Assert.True(File.Exists(path));
    }

    // How Excel for Mac says that a sheet is shown as pages, which has no places.
    private const string PageLayout =
        "<ext uri=\"{64002731-A6B0-56B0-2670-7721B7C09600}\" xmlns:mx=\"http://schemas.microsoft.com/office/mac/excel/2008/main\"><mx:PLV Mode=\"0\" OnePage=\"0\" WScale=\"0\"/></ext>";

    [Fact]
    public async Task AFileOfExcelForMacTakesRows()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "copy.xlsx");
        await System.IO.File.WriteAllBytesAsync(path, WithExtensions(PageLayout), TestContext.Current.CancellationToken);
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(Nth(0), Range("A1:A2"), ShiftKind.InsertRows));
        Done(book.Editor.Delete(Nth(0), Range("A1"), ShiftKind.DeleteCellsUp));
        Done(book.Editor.Move(Nth(0), Range("A2"), Nth(0), At("C5")));
        Done(book.Editor.Insert(Nth(1), Range("A1"), ShiftKind.InsertColumns));

        Assert.Equal(CellValue.Num(1), book["C5"]);
        Assert.Contains("PLV", Assert.Single(file.Workbook.Sheets[0].Unknown.Elements, element => element.LocalName == "extLst").Xml, StringComparison.Ordinal);
        await SaveAndCompare(file);
    }

    // Only exactly this is known to have no places. Whatever else may be in an extension, also beside it, holds the cells.
    [Theory]
    [InlineData("", "<ext uri=\"{A}\"/>")]
    [InlineData("7721B7C09600", "7721B7C09601")]
    [InlineData("mac/excel/2008", "mac/excel/2009")]
    [InlineData("mx:PLV", "mx:PLW")]
    [InlineData("WScale=\"0\"", "WScale=\"0\" sqref=\"1\"")]
    [InlineData("WScale=\"0\"", "WScale=\"A1\"")]
    [InlineData("WScale=\"0\"", "WScale=\"\"")]
    [InlineData("WScale=\"0\"", "mx:WScale=\"0\"")]
    [InlineData("WScale=\"0\"/>", "WScale=\"0\">A1</mx:PLV>")]
    [InlineData("WScale=\"0\"/>", "WScale=\"0\"><mx:x/></mx:PLV>")]
    [InlineData("WScale=\"0\"/>", "WScale=\"0\"/><mx:PLV/>")]
    [InlineData("WScale=\"0\"/>", "WScale=\"0\"/>A1")]
    [InlineData("uri=", "ref=\"A1\" uri=")]
    [InlineData("uri=\"{64002731-A6B0-56B0-2670-7721B7C09600}\"", "")]
    [InlineData("<mx:PLV Mode=\"0\" OnePage=\"0\" WScale=\"0\"/>", "")]
    public void EveryOtherExtensionHoldsTheCells(string old, string now)
    {
        var extension = old.Length == 0 ? PageLayout + now : PageLayout.Replace(old, now, StringComparison.Ordinal);
        Assert.NotEqual(PageLayout, extension);
        using var file = Open(WithExtensions(extension));
        var book = new EditBook(file.Workbook);

        foreach (var outcome in (EditOutcome[])[book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows), book.Editor.Move(Nth(0), Range("A1"), Nth(0), At("C5"))])
        {
            Assert.Equal((EditRefusal.CannotMove, MoveObstacle.NewerRules), (outcome.Refusal, outcome.Obstacle));
        }
    }

    // The file of the corpus with it, in which nothing else stands in the way.
    [Fact]
    public void TheFileOfTheCorpusWithThePageLayoutOfExcelForMacTakesRowsOnEverySheet()
    {
        using var file = XlsxFile.Open(Path.Combine(TestData.Root, "testdata", "sheets-corpus", "generated-excel-mac-view", "generated-excel-mac-view.xlsx"));
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);

        Assert.All(file.Workbook.Sheets, sheet => Assert.Contains(sheet.Unknown.Elements, element => element.LocalName == "extLst" && element.Xml.Contains("PLV", StringComparison.Ordinal)));
        Assert.All(EveryWay(file.Workbook), edit =>
        {
            Done(edit(book.Editor));
            Done(book.Editor.Undo());
        });
    }

    private static byte[] WithExtensions(string extensions) => new XlsxBuilder()
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", after: $"<extLst>{extensions}</extLst>")
        .Sheet("<row r=\"1\"><c r=\"A1\"><f>Sheet1!A1*2</f><v>2</v></c></row>")
        .Build();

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
                Done(book.Editor.Delete(Nth(0), Range("A1"), ShiftKind.DeleteColumns));
                Done(book.Editor.Undo());
            }

            var outcome = book.Editor.Delete(Nth(0), Range("A1:B1"), ShiftKind.DeleteColumns);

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
        AssertInTime("insert a column", () => Done(book.Editor.Insert(Nth(0), Range("C1"), ShiftKind.InsertColumns)));
        book.Run();
        Assert.Equal((sum, CellValue.Num(1), "A1+1"), (book["E1"], book["D1"], book.FormulaOf("D1")));
        AssertInTime("undo", () => Done(book.Editor.Undo()));
        book.Run();

        var marks = book.Marks();
        AssertInTime("refuse a row", () => Assert.Equal(EditRefusal.DoesNotFitHistory, book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows).Refusal));
        Assert.Equal(marks, book.Marks());
        book.Editor.Options = new EditOptions(AllowUnrecorded: true);
        AssertInTime("insert a row", () => Done(book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows)));
        Assert.False(book.Editor.CanUndo);
        AssertInTime("delete a row", () => Done(book.Editor.Delete(Nth(0), Range("A2"), ShiftKind.DeleteRows)));
        book.Run();
        Assert.Equal((sum, CellValue.Num(Rows), CellValue.Str("t1"), $"A{Rows}+1"), (book["D1"], book["C" + Rows], book["B2"], book.FormulaOf("C" + Rows)));

        AssertInTime("hide all rows", () => Done(book.Editor.SetHidden(Nth(0), 0, CellRef.MaxRows, rows: true, hidden: true)));
        AssertInTime("show them again", () => Done(book.Editor.SetHidden(Nth(0), 0, CellRef.MaxRows, rows: true, hidden: false)));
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
    internal static void AssertRefused(Reason refusal, Func<EditBook> make, Func<EditBook, EditOutcome> edit)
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

        Assert.Equal((refusal.Refusal, refusal.Obstacle, 0), (outcome.Refusal, outcome.Obstacle, outcome.Changed.Count));
        Assert.Equal(marks, book.Marks());
        Assert.Empty(book.Workbook.Changes);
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
