using System.Text;
using System.Xml.Linq;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.Sheets.Xlsx.Writing;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>Which parts a save writes, and how.</summary>
public sealed class WriterTests
{
    private const string SheetOne = FullWorkbook.Sheet;
    private const string WorkbookPart = "xl/workbook.xml";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static XlsxFile OpenAll(byte[] bytes)
    {
        var file = XlsxFile.Open(bytes);
        file.ReadAll(Token);
        return file;
    }

    private static CellRange Range(string a1) => CellRange.TryParse(a1, out var range) ? range : throw new ArgumentException(a1);

    [Fact]
    public async Task ASaveWithoutAChangeRewritesNothingAndEveryEntryIsByteIdentical()
    {
        var before = FullWorkbook.Builder().Entry("xl/empty/", []).Build();
        using var file = OpenAll(before);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal(new SavedPackage(before).Names, saved.Names);
        Assert.Empty(saved.ChangedSince(before));
        Assert.Empty(saved.Report!.Rewritten);
        Assert.Empty(saved.Report.Removed);
    }

    [Fact]
    public async Task ChangingOneCellRewritesOnlyItsSheetAndTheWorkbook()
    {
        var before = FullWorkbook.Builder().Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 0), CellValue.Num(1));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([SheetOne, WorkbookPart], saved.ChangedSince(before).Order(StringComparer.Ordinal).Reverse());
        Assert.Equal(saved.ChangedSince(before), saved.Report!.Rewritten);
        Assert.Contains("fullCalcOnLoad=\"1\"", saved.Text(WorkbookPart), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASaveWritesASheetWhoseResultsChanged()
    {
        var before = new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Sheet("<row r=\"1\"><c r=\"A1\"><f>1+1</f><v>2</v></c></row>").Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 0), CellValue.Num(3));
        file.Workbook.Sheets[1].SetResult(new CellRef(0, 0), CellValue.Num(7));

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));

        Assert.Contains("xl/worksheets/sheet2.xml", saved.Report!.Rewritten);
        Assert.False(saved.Report.FullCalcOnLoad);
        using var read = saved.Open();
        Assert.False(read.Workbook.Calc.FullCalcOnLoad);
        Assert.Equal(CellValue.Num(7), read.Workbook.Sheets[1].Cells.Get(0, 0));
        Assert.Equal("1+1", read.Workbook.Sheets[1].FormulaText(new CellRef(0, 0)));
    }

    // Excel takes a text that an array formula fills in only as the text of a formula: any other form is #VALUE! there as long as it does not calculate.
    [Fact]
    public async Task ATextThatAnArrayFillsInIsWrittenAsAResult()
    {
        using var file = OpenAll(new XlsxBuilder().SharedStrings("<si><t>shared</t></si>").Sheet(
            "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"str\" cm=\"1\"><f t=\"array\" ref=\"B1:C2\">E1:F2</f><v>one</v></c><c r=\"C1\" t=\"str\"><v>two</v></c><c r=\"D1\"><v>1</v></c></row>"
            + "<row r=\"2\"><c r=\"A2\" t=\"str\"><v>left</v></c><c r=\"B2\" t=\"s\"><v>0</v></c><c r=\"C2\"><v>4</v></c><c r=\"D2\" t=\"str\"><v>right</v></c></row>"
            + "<row r=\"3\"><c r=\"B3\" t=\"str\"><v>below</v></c></row>").Build());
        var sheet = file.Workbook.Sheets[0];
        sheet.SetValue(new CellRef(0, 3), CellValue.Num(2));

        var saved = await SavedPackage.SaveAsync(file);

        saved.AssertHolds(file.Workbook);
        Assert.Equal("A1 s, B1 str, C1 str, D1 , A2 inlineStr, B2 str, C2 , D2 inlineStr, B3 inlineStr", Types());

        // Where an array was before it was taken out, a text is one as any other.
        Assert.Equal(CellChange.Changed, sheet.SetValue(new CellRef(0, 1), CellValue.Str("typed")));
        Assert.Equal(CellChange.Changed, sheet.SetValue(new CellRef(0, 2), CellValue.Str("too")));
        saved = await SavedPackage.SaveAsync(file);
        Assert.Equal("A1 s, B1 inlineStr, C1 inlineStr, D1 , A2 inlineStr, D2 inlineStr, B3 inlineStr", Types());

        string Types() => string.Join(", ", XDocument.Parse(saved.Text(SheetOne)).Descendants().Where(e => e.Name.LocalName == "c").Select(c => $"{c.Attribute("r")!.Value} {c.Attribute("t")?.Value}"));
    }

    // Excel does not open a file that names one of the newer errors. It writes #VALUE! for them itself, and calculates again when it is asked to.
    [Theory]
    [InlineData(CellError.Spill)]
    [InlineData(CellError.Calc)]
    public async Task AnErrorThatExcelDoesNotReadIsWrittenAsValue(CellError error)
    {
        using var file = OpenAll(new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><f>B1</f><v>1</v></c></row>").Build());
        var sheet = file.Workbook.Sheets[0];
        sheet.SetResult(new CellRef(0, 0), CellValue.Err(error));

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));

        Assert.Contains("<c r=\"A1\" t=\"e\"><f>B1</f><v>#VALUE!</v></c>", saved.Text(SheetOne), StringComparison.Ordinal);
        Assert.True(saved.Report!.FullCalcOnLoad);
        Assert.Contains("fullCalcOnLoad=\"1\"", saved.Text(WorkbookPart), StringComparison.Ordinal);
        Assert.Equal(CellValue.Err(error), sheet.Cells.Get(0, 0));
    }

    [Fact]
    public async Task ASheetWithoutNewResultsIsCopiedByteForByte()
    {
        var before = new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><f>1+1</f><v>2</v></c></row>").Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetResult(new CellRef(0, 0), CellValue.Num(2));

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));

        Assert.Empty(saved.ChangedSince(before));
    }

    [Fact]
    public async Task ASaveWritesAChangedArrayRangeAndItsResults()
    {
        var before = FullWorkbook.Builder().Build();
        using var file = OpenAll(before);
        var sheet = file.Workbook.Sheets[0];
        var anchor = new CellRef(3, 1);
        Assert.True(sheet.IsDynamicArray(anchor));
        sheet.SetArrayRange(anchor, Range("B4:B6"));
        sheet.SetResult(anchor, CellValue.Str("first"));
        sheet.SetResult(new CellRef(4, 1), CellValue.Err(CellError.NA));
        sheet.SetResult(new CellRef(5, 1), CellValue.Str("last"));

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));

        Assert.Equal([SheetOne], saved.ChangedSince(before));
        Assert.Contains("cm=\"1\"><f t=\"array\" ref=\"B4:B6\"", saved.Text(SheetOne), StringComparison.Ordinal);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task UnreadSheetsStayByteIdentical()
    {
        // The others are not even XML, so reading one would fail.
        var before = new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Sheet().Sheet()
            .Part("xl/worksheets/sheet2.xml", "<broken").Part("xl/worksheets/sheet3.xml", "<broken").Build();
        using var file = XlsxFile.Open(before);
        file.ReadSheet(file.Workbook.Sheets[0], Token);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 0), CellValue.Num(2));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([SheetOne, WorkbookPart], saved.ChangedSince(before));
        Assert.False(file.Workbook.Sheets[1].IsLoaded);
    }

    [Fact]
    public async Task KeptXmlWithRootPrefixesStaysWellFormed()
    {
        using var file = OpenAll(FullWorkbook.Builder().Build());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        var root = saved.Load(SheetOne).DocumentElement!;
        Assert.Equal("x14ac xr", root.GetAttribute("Ignorable", "http://schemas.openxmlformats.org/markup-compatibility/2006"));
        var row = root["sheetData"]!.ChildNodes[0]!;
        Assert.Equal("0.25", row.Attributes!["x14ac:dyDescent"]!.Value);
        Assert.Null(row.Attributes["xmlns:x14ac"]);
        Assert.NotNull(root["extLst"]);
        saved.Load("xl/styles.xml");
        saved.Load(WorkbookPart);
    }

    [Fact]
    public async Task UnknownPartsRelationshipsAndCmSurvive()
    {
        var before = FullWorkbook.Builder().Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(30, 0), CellValue.Num(1));

        var saved = await SavedPackage.SaveAsync(file);

        var old = new SavedPackage(before);
        string[] kept = ["xl/worksheets/_rels/sheet1.xml.rels", "xl/drawings/drawing1.xml", "xl/drawings/vml1.vml", "xl/comments1.xml", "xl/namedSheetViews/namedSheetView1.xml", "xl/metadata.xml", "xl/calcChain.xml", "docProps/thumbnail.bin", "[Content_Types].xml"];
        Assert.All(kept, name => Assert.Equal(old[name], saved[name]));
        var text = saved.Text(SheetOne);
        Assert.Contains("<c r=\"B4\" cm=\"1\"><f t=\"array\" ref=\"B4:B5\" aca=\"1\">C1:C2</f><v>1.2345678901234568E+20</v></c>", text, StringComparison.Ordinal);
        Assert.Contains("<c r=\"C5\" vm=\"1\" ph=\"1\" />", text, StringComparison.Ordinal);
        Assert.Contains("<drawing r:id=\"rId4\"", text, StringComparison.Ordinal);
        Assert.Contains("<legacyDrawing r:id=\"rId5\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChildrenAreWrittenInSchemaOrder()
    {
        using var file = OpenAll(new XlsxBuilder().Sheet(before: "<sheetFormatPr defaultRowHeight=\"15\"/>", after: "<autoFilter ref=\"A1:B2\"/><pageMargins left=\"1\"/><drawing r:id=\"rId9\"/>").Build());
        var sheet = file.Workbook.Sheets[0];
        sheet.Hyperlinks.Add(new Hyperlink(Range("A1"), null, "B2", null, null));
        sheet.ConditionalFormats.Add(new ConditionalFormat([Range("A1")], [new ConditionalRule("uniqueValues", 1, null, false, null, [], [], null)]));
        sheet.Merges.Add(Range("A1:B2"));
        sheet.Columns.Add(new ColumnInfo(0, 0, 5, true, false, 0, []));
        sheet.View = sheet.View with { FrozenRows = 1 };

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal(
            ["dimension", "sheetViews", "sheetFormatPr", "cols", "sheetData", "autoFilter", "mergeCells", "conditionalFormatting", "hyperlinks", "pageMargins", "drawing"],
            saved.Children(SheetOne));
        Assert.Equal(["dimension", "sheetViews", "sheetFormatPr", "cols", "sheetData"], SchemaOrder.Worksheet.Where(saved.Children(SheetOne).Contains).Take(5));
    }

    [Fact]
    public async Task ElementsInAnotherOrderAreSorted()
    {
        const string Alternative = "<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"><mc:Choice Requires=\"r\"><controls/></mc:Choice></mc:AlternateContent>";
        using var file = OpenAll(new XlsxBuilder().Sheet(before: Alternative + "<foo xmlns=\"urn:x\"/><drawing/>", after: "<extLst/><pageMargins/><printOptions/>").Build());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        Assert.Equal(["dimension", "sheetData", "printOptions", "pageMargins", "drawing", "AlternateContent", "foo", "extLst"], saved.Children(SheetOne));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ARewrittenWorkbookHasNoFileVersion()
    {
        using var file = OpenAll(FullWorkbook.Builder().Build());
        file.Workbook.ActiveSheet = 2;

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([SheetOne, WorkbookPart], saved.Report!.Rewritten.OrderByDescending(n => n, StringComparer.Ordinal));
        Assert.Equal(["workbookPr", "bookViews", "sheets", "definedNames", "calcPr", "extLst"], saved.Children(WorkbookPart));
        Assert.Contains("activeTab=\"2\"", saved.Text(WorkbookPart), StringComparison.Ordinal);
        Assert.DoesNotContain("appName", saved.Text(WorkbookPart), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheActiveSheetGetsAViewWhenThereIsNone()
    {
        using var file = OpenAll(new XlsxBuilder().Sheet().Sheet().Build());
        file.Workbook.ActiveSheet = 1;

        (await SavedPackage.SaveAsync(file)).AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task AListIsWrittenOnceWithWhatItHadBesides()
    {
        using var file = OpenAll(FullWorkbook.Builder().Build());
        file.Workbook.Sheets[0].Validations.RemoveAt(0);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Single(saved.Children(SheetOne), "dataValidations");
        Assert.Matches("<dataValidations [^>]*disablePrompts=\"1\"[^>]*count=\"2\"", saved.Text(SheetOne));
    }

    [Theory]
    [InlineData("cols")]
    [InlineData("mergeCells")]
    [InlineData("dataValidations")]
    [InlineData("hyperlinks")]
    public async Task AListExcelRefusesWhenEmptyIsLeftOut(string name)
    {
        var item = name switch
        {
            "cols" => "<col min=\"1\" max=\"1\"/>",
            "mergeCells" => "<mergeCell ref=\"A1:B1\"/>",
            "dataValidations" => "<dataValidation sqref=\"A1\"/>",
            _ => "<hyperlink ref=\"A1\" location=\"B1\"/>",
        };
        var list = $"<{name} xmlns:e=\"urn:e\" e:own=\"1\">{item}</{name}>";
        using var file = OpenAll((name == "cols" ? new XlsxBuilder().Sheet(before: list) : new XlsxBuilder().Sheet(after: list)).Build());
        var sheet = file.Workbook.Sheets[0];
        sheet.Columns.Clear();
        sheet.Merges.Clear();
        sheet.Validations.Clear();
        sheet.Hyperlinks.Clear();

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal(["dimension", "sheetData"], saved.Children(SheetOne));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task CellsAndRowsAreWrittenAsExcelNeedsThem()
    {
        using var file = OpenAll(FullWorkbook.Builder().Build());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        var text = saved.Text(SheetOne);
        Assert.Contains("<dimension ref=\"A1:L5\" />", text, StringComparison.Ordinal);
        Assert.Contains("<f t=\"shared\" ref=\"A3:A5\" si=\"0\" ca=\"1\">B3&amp;\"x\"</f>", text, StringComparison.Ordinal);
        Assert.Contains("<c r=\"A4\" t=\"str\"><f t=\"shared\" si=\"0\" ca=\"1\" /><v xml:space=\"preserve\"> x</v></c>", text, StringComparison.Ordinal);
        Assert.Contains("<c r=\"D1\" />", text, StringComparison.Ordinal);
        Assert.Contains("<c r=\"C2\" />", text, StringComparison.Ordinal);
        Assert.Contains("<c r=\"A1\" t=\"s\"><v>0</v></c>", text, StringComparison.Ordinal);
        Assert.Contains("<row r=\"2\" s=\"2\" customFormat=\"1\">", text, StringComparison.Ordinal);
        Assert.Contains("sqref=\"A1:A1048576\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARowWithTheDefaultStyleSaysSoAndLosesTheOneItOnlyNamed()
    {
        using var file = OpenAll(FullWorkbook.Builder().Build());
        var sheet = file.Workbook.Sheets[0];
        Assert.Contains(sheet.RowInfos[2].OtherAttributes, a => a.LocalName == "s");
        sheet.SetRow(2, sheet.RowInfos[2] with { Style = 0 });

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Contains("<row r=\"3\" s=\"0\" customFormat=\"1\" hidden=\"1\" outlineLevel=\"2\" collapsed=\"1\">", saved.Text(SheetOne), StringComparison.Ordinal);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ANewAddressAddsARelationshipAndTouchesNoOther()
    {
        const string Relationships = "xl/worksheets/_rels/sheet1.xml.rels";
        var before = FullWorkbook.Builder().Build();
        using var file = OpenAll(before);
        var links = file.Workbook.Sheets[0].Hyperlinks;
        links.Add(new Hyperlink(Range("B1"), "https://b.example/", null, null, null));
        links.Add(new Hyperlink(Range("B2"), "https://new.example/", null, null, null));
        links.Add(new Hyperlink(Range("B3"), "https://new.example/", null, null, null));
        links.RemoveAt(0);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Contains(Relationships, saved.Report!.Rewritten);
        var old = new SavedPackage(before).Load(Relationships).DocumentElement!.InnerXml;
        var now = saved.Load(Relationships).DocumentElement!;
        Assert.StartsWith(old, now.InnerXml, StringComparison.Ordinal);
        Assert.Equal("https://new.example/", now.LastChild!.Attributes!["Target"]!.Value);
        Assert.Equal(8, now.ChildNodes.Count);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ASheetWithoutRelationshipsGetsAPartForThem()
    {
        var before = new XlsxBuilder().Sheet().Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].Hyperlinks.Add(new Hyperlink(Range("A1"), "https://new.example/", null, null, null));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal("xl/worksheets/_rels/sheet1.xml.rels", saved.Names[^1]);
        Assert.Equal([SheetOne, "xl/worksheets/_rels/sheet1.xml.rels"], saved.Report!.Rewritten);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ATablePartIsWrittenOnlyWhenItsTableChanged()
    {
        const string Table = "xl/tables/table1.xml";
        var before = FullWorkbook.Builder().Build();
        using var file = OpenAll(before);
        var tables = file.Workbook.Sheets[0].Tables;
        tables[0] = tables[0] with { Range = Range("K1:L9"), HasTotals = true, Columns = ["one", "zwei"] };
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 11), CellValue.Str("zwei"));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Contains(Table, saved.Report!.Rewritten);
        var table = saved.Load(Table).DocumentElement!;
        Assert.Equal("K1:L9", table.GetAttribute("ref"));
        Assert.Equal("K1:L8", table["autoFilter"]!.GetAttribute("ref"));
        Assert.Equal("zwei", ((System.Xml.XmlElement)table["tableColumns"]!.LastChild!).GetAttribute("name"));

        // The renamed column keeps its number and formula.
        Assert.NotNull(table["tableColumns"]!.LastChild!["calculatedColumnFormula"]);
        Assert.Equal("2", ((System.Xml.XmlElement)table["tableColumns"]!.LastChild!).GetAttribute("id"));

        // Saved to another place, the change is still one against the opened file.
        Assert.Contains(Table, (await SavedPackage.SaveAsync(file)).Report!.Rewritten);
    }

    [Fact]
    public async Task UnfreezingDropsTheSelectionsOfThePanes()
    {
        using var file = OpenAll(FullWorkbook.Builder().Build());
        var sheet = file.Workbook.Sheets[0];
        sheet.View = sheet.View with { FrozenRows = 0, FrozenColumns = 0 };

        var saved = await SavedPackage.SaveAsync(file);

        var view = saved.Load(SheetOne).DocumentElement!["sheetViews"]!.FirstChild!;
        Assert.Empty(view.ChildNodes);
        Assert.Equal("120", view.Attributes!["zoomScale"]!.Value);
    }

    private const string ScrolledView = "<sheetViews><sheetView topLeftCell=\"A5\" workbookViewId=\"0\"><pane ySplit=\"3\" topLeftCell=\"A20\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"B22\" sqref=\"B22\"/></sheetView></sheetViews>";

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 2)]
    [InlineData(0, 0)]
    public async Task ChangingTheFrozenRowsResetsTheSavedStart(int rows, int columns)
    {
        using var file = OpenAll(new XlsxBuilder().Sheet(before: ScrolledView).Build());
        var sheet = file.Workbook.Sheets[0];
        Assert.Equal((new CellRef(4, 0), new CellRef(19, 0), new CellRef(21, 1)), (sheet.View.FrozenFrom, sheet.View.ScrollStart, sheet.View.ActiveCell));
        sheet.View = sheet.View with { FrozenRows = rows, FrozenColumns = columns };

        var saved = await SavedPackage.SaveAsync(file);

        saved.AssertHolds(file.Workbook);
        using var reopened = saved.Open();
        CellRef? start = rows + columns > 0 ? new CellRef(rows, columns) : null;
        Assert.All([sheet.View, reopened.Workbook.Sheets[0].View], view => Assert.Equal((rows, columns, default(CellRef), start, null), (view.FrozenRows, view.FrozenColumns, view.FrozenFrom, view.ScrollStart, view.ActiveCell)));
    }

    // As Excel writes a sheet with C5 active in which panes were frozen: the first selection names no pane and is the active one again without them.
    [Theory]
    [InlineData(0, "C5")]
    [InlineData(1, null)]
    public async Task UnfreezingKeepsTheSelectionWithoutAPane(int rows, string? active)
    {
        const string views = "<sheetViews><sheetView topLeftCell=\"C5\" workbookViewId=\"0\"><pane xSplit=\"2\" ySplit=\"2\" topLeftCell=\"E7\" activePane=\"bottomRight\" state=\"frozenSplit\"/>"
            + "<selection activeCell=\"C5\" sqref=\"C5\"/><selection pane=\"bottomLeft\" activeCell=\"C7\" sqref=\"C7\"/><selection pane=\"topRight\" activeCell=\"E5\" sqref=\"E5\"/><selection pane=\"bottomRight\"/></sheetView></sheetViews>";
        using var file = OpenAll(new XlsxBuilder().Sheet(before: views).Build());
        var sheet = file.Workbook.Sheets[0];
        Assert.Null(sheet.View.ActiveCell);
        sheet.View = sheet.View with { FrozenRows = rows, FrozenColumns = 0 };

        var saved = await SavedPackage.SaveAsync(file);

        saved.AssertHolds(file.Workbook);
        Assert.Equal(active, sheet.View.ActiveCell?.ToString());
    }

    [Fact]
    public async Task ASavedPositionSetAloneChangesNothing()
    {
        using var file = OpenAll(new XlsxBuilder().Sheet(before: ScrolledView).Sheet().Build());
        var before = file.Workbook.Sheets.Select(sheet => sheet.View).ToArray();
        foreach (var sheet in file.Workbook.Sheets)
        {
            sheet.View = sheet.View with { FrozenFrom = new CellRef(1, 1), ScrollStart = new CellRef(70, 7), ActiveCell = new CellRef(8, 8) };
        }

        var saved = await SavedPackage.SaveAsync(file);

        saved.AssertHolds(file.Workbook);
        Assert.Equal(before, file.Workbook.Sheets.Select(sheet => sheet.View));
        Assert.DoesNotContain("sheetViews", saved.Children("xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public async Task ASaveOverTheOpenedFileMakesItTheOpenedOne()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, FullWorkbook.Builder().Build(), Token);
        using var file = XlsxFile.Open(path);
        var book = file.Workbook;
        file.ReadSheet(book.Sheets[0], Token);
        book.Sheets[0].SetValue(new CellRef(40, 0), CellValue.Num(1));
        book.Sheets[0].Hyperlinks.Add(new Hyperlink(Range("B1"), "https://new.example/", null, null, null));

        await file.SaveAsync(path, token: Token);

        Assert.False(book.IsDirty || book.ChangedCells || book.Sheets[0].IsDirty);
        Assert.Equal(FileStamp.Of(path), file.Stamp);
        Assert.Empty((await file.SaveAsync(path, token: Token)).Rewritten);

        // A sheet that was not read yet can still be, and a second change starts from the file as it is now.
        file.ReadSheet(book.Sheets[1], Token);
        Assert.Equal("a\nb", book.Sheets[1].Cells.Get(0, 0).Text);
        book.Sheets[1].SetValue(new CellRef(0, 1), CellValue.Str("x"));
        Assert.Equal(["xl/worksheets/sheet2.xml"], (await file.SaveAsync(path, token: Token)).Rewritten);
        file.ReadAll(Token);
        book.Sheets[2].SetValue(new CellRef(0, 1), CellValue.Str("y"));
        await file.SaveAsync(path, token: Token);
        await file.SaveAsync(path, new XlsxSaveOptions(RewriteAll: true), Token);

        new SavedPackage(await File.ReadAllBytesAsync(path, Token)).AssertHolds(book);
        Assert.Single(Directory.GetFileSystemEntries(folder.Path));
    }

    [Fact]
    public async Task ASaveToAnotherPlaceLeavesTheWorkbookChanged()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, new XlsxBuilder().Sheet().Build(), Token);
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(1));
        var stamp = file.Stamp;

        await file.SaveAsync(Path.Combine(folder.Path, "copy.xlsx"), token: Token);

        Assert.True(file.Workbook.Sheets[0].IsDirty);
        Assert.Equal(stamp, file.Stamp);
        Assert.Equal([SheetOne, WorkbookPart], (await file.SaveAsync(path, token: Token)).Rewritten);
    }

    [Fact]
    public async Task ASaveThatFailsLeavesTheTargetAndTheWorkbookAsTheyWere()
    {
        const string Secret = "geheim\u0001";
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        var before = new XlsxBuilder().Sheet().Build();
        await File.WriteAllBytesAsync(path, before, Token);
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        var sheet = file.Workbook.Sheets[0];
        sheet.SetValue(default, CellValue.Num(1));
        sheet.SetRow(0, new RowInfo(null, false, false, null, 0, false, [new RawAttr(string.Empty, "odd", string.Empty, Secret)]));

        var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(path, token: Token));

        Assert.DoesNotContain("geheim", failure.ToString(), StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(path, Token));
        Assert.False(file.Workbook.Calc.FullCalcOnLoad);
        Assert.True(sheet.IsDirty);

        sheet.SetRow(0, null);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => file.SaveAsync(path, token: cancelled.Token));
        sheet.SetValue(default, CellValue.Str(new string('x', 32_768)));
        await Assert.ThrowsAsync<XlsxLimitException>(() => file.SaveAsync(path, token: Token));
        Assert.Equal(["book.xlsx"], Directory.GetFileSystemEntries(folder.Path).Select(p => Path.GetFileName(p)!));
    }

    [Fact]
    public async Task WhatCannotBeSavedYetIsRefusedBeforeAnythingChanges()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "new.xlsx");
        using var withSheet = OpenAll(new XlsxBuilder().Sheet().Build());
        withSheet.Workbook.AddSheet("More");
        using var withStyle = OpenAll(new XlsxBuilder().Sheet().Build());
        withStyle.Workbook.Styles.AddFont("<font/>");
        using var withTable = OpenAll(new XlsxBuilder().Sheet().Build());
        withTable.Workbook.Sheets[0].Tables.Add(new SheetTable(1, "T", Range("A1:B2"), true, false, ["a", "b"], null, "<table/>"));
        using var truncated = OpenAll(new XlsxBuilder().Sheet().Build());
        truncated.Workbook.IsTruncated = true;

        await Assert.ThrowsAsync<NotSupportedException>(() => withSheet.SaveAsync(path, token: Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => withStyle.SaveAsync(path, token: Token));
        await Assert.ThrowsAsync<NotSupportedException>(() => withTable.SaveAsync(path, token: Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => truncated.SaveAsync(path, token: Token));
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
    }

    [Fact]
    public void ACellCostsNoMemoryToWrite()
    {
        const int Rows = 20_000;
        using var file = OpenAll(new XlsxBuilder().Sheet().Build());
        var sheet = file.Workbook.Sheets[0];
        for (var row = 0; row < Rows; row++)
        {
            sheet.Cells.Fill(row, 0, CellKind.Number, row / 7d, 0, 0, -1);
            sheet.Cells.Fill(row, 1, CellKind.Text, 0, file.Workbook.Strings.Intern("abc"), 0, -1);
        }

        var writer = new SheetWriter(file.Workbook, sheet, [], [], SheetOne, XlsxLimits.Default);
        writer.Write(Stream.Null, Token);
        var before = GC.GetAllocatedBytesForCurrentThread();
        writer.Write(Stream.Null, Token);

        // The buffers of the writer, whatever the number of cells.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2 * Rows);
    }

    [Fact]
    public void ACellOfASharedStringIsWrittenWithoutReadingItsText()
    {
        const int Rows = 100_000;
        using var file = OpenAll(new XlsxBuilder().Sheet().Build());
        var sheet = file.Workbook.Sheets[0];
        for (var row = 0; row < Rows; row++)
        {
            sheet.Cells.Fill(row, 0, CellKind.Text, 0, file.Workbook.Strings.AddShared(row, "text " + row, null), 0, -1);
        }

        var writer = new SheetWriter(file.Workbook, sheet, [], [], SheetOne, XlsxLimits.Default);
        var before = GC.GetAllocatedBytesForCurrentThread();
        writer.Write(Stream.Null, Token);

        // The buffers of the writer; a string for each text would take megabytes.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1024 * 1024);
    }

    [Fact]
    public void PackageWriterKeepsReplacesRemovesAndAdds()
    {
        var before = new XlsxBuilder().Sheet().Part("xl/a.bin", new byte[100]).Build();
        using var target = new MemoryStream();

        PackageWriter.Write(
            before,
            target,
            new Dictionary<string, Action<Stream>> { ["xl/new.bin"] = s => s.WriteByte(1), [WorkbookPart] = s => s.Write("w"u8) },
            new HashSet<string> { "xl/a.bin" },
            token: Token);

        var saved = new SavedPackage(target.ToArray());
        Assert.Equal([.. new SavedPackage(before).Names.Where(n => n != "xl/a.bin"), "xl/new.bin"], saved.Names);
        Assert.Equal("w", Encoding.UTF8.GetString(saved[WorkbookPart]));
        Assert.Equal([WorkbookPart, "xl/new.bin"], saved.ChangedSince(before));
    }
}
