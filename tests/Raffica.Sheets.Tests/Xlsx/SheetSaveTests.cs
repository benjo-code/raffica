using System.IO.Compression;
using System.Text;
using System.Xml;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What a save makes of a workbook whose sheets were added, renamed, deleted or moved. Each saved file is read again and compared with the workbook.</summary>
public sealed class SheetSaveTests : IDisposable
{
    private const string WorkbookPart = SheetBook.WorkbookPart;
    private const string WorkbookRelationships = "xl/_rels/workbook.xml.rels";
    private const string ContentTypes = "[Content_Types].xml";
    private const string AppProperties = "docProps/app.xml";
    private const string Table = "xl/tables/table1.xml";
    private const string PrinterSettings = "xl/printerSettings/printerSettings1.bin";
    private const string HeaderPicture = "xl/drawings/vmlDrawing2.vml";
    private const string Variants = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

    private static readonly SheetId s_first = Nth(0);
    private static readonly SheetId s_second = Nth(1);
    private static readonly SheetId s_third = Nth(2);

    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string BookPath => Path.Combine(_folder.Path, "book.xlsx");

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("add")]
    [InlineData("add in front")]
    [InlineData("rename")]
    [InlineData("delete")]
    [InlineData("move")]
    [InlineData("delete and add")]
    [InlineData("everything")]
    public async Task SavesAnAddedARenamedADeletedAndAMovedSheet(string what)
    {
        using var file = Open(SheetBook.Builder().Build());
        var book = new EditBook(file.Workbook);
        string[] expected = what switch
        {
            "add" => Made(["Data", "Home", "Last", "New"], book.Editor.AddSheet(3, "New")),
            "add in front" => Made(["New", "Data", "Home", "Last"], book.Editor.AddSheet(0, "New")),
            "rename" => Made(["It's", "Home", "Last"], book.Editor.RenameSheet(s_first, "It's")),
            "delete" => Made(["Home", "Last"], book.Editor.DeleteSheet(s_first)),
            "move" => Made(["Home", "Last", "Data"], book.Editor.MoveSheet(s_first, 2)),

            // As many sheets as there were.
            "delete and add" => Made(["Home", "Last", "New"], book.Editor.DeleteSheet(s_first), book.Editor.AddSheet(2, "New")),
            _ => Made(
                ["Last", "New", "Renamed"],
                book.Editor.AddSheet(3, "New"),
                book.Editor.DeleteSheet(s_first),
                book.Editor.RenameSheet(s_second, "Renamed"),
                book.Editor.MoveSheet(s_second, 2)),
        };
        if (file.Workbook.Sheets.FirstOrDefault(sheet => sheet.Name == "New") is { } added)
        {
            Done(book.Editor.SetValues(added.Id, At("B2"), Row("text", 5)));
            Done(book.Editor.SetFormula(added.Id, At("B3"), "SUM(Last!A1:A3)"));
        }

        book.Run();
        var saved = await SaveAsync(file);

        Assert.Equal(expected, Sheets(saved).Select(sheet => sheet.GetAttribute("name")));
        Assert.False(file.Workbook.IsDirty || file.Workbook.Sheets.Any(sheet => sheet.IsDirty));

        // And once more, from what was just written.
        Done(book.Editor.SetValues(file.Workbook.Sheets[^1].Id, At("D4"), Row(1)));
        Assert.Equal(expected, Sheets(await SaveAsync(file)).Select(sheet => sheet.GetAttribute("name")));
    }

    [Fact]
    public async Task KeptSheetsKeepTheirPartSheetIdAndRelationship()
    {
        var content = WithList(
            SheetBook.Builder(),
            "<sheet name=\"Data\" sheetId=\"3\" r:id=\"rId1\"/><sheet name=\"Home\" sheetId=\"5\" state=\"hidden\" r:id=\"rId2\" custom=\"kept\"/><sheet name=\"Last\" sheetId=\"12\" r:id=\"rId3\"/>");
        using var file = Open(content);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.AddSheet(0, "Gone"));
        Done(book.Editor.DeleteSheet(file.Workbook.Sheets[0].Id));
        Done(book.Editor.DeleteSheet(s_first));
        Done(book.Editor.AddSheet(0, "New"));
        Done(book.Editor.MoveSheet(s_third, 0));
        var saved = await SaveAsync(file);

        // As in Excel (excel.tsv, add//again) the number of a deleted sheet is not given again, and neither is its part.
        Assert.Equal(
            ["Last 12  rId3 ", "New 14  rId1 ", "Home 5 hidden rId2 kept"],
            Sheets(saved).Select(sheet => $"{sheet.GetAttribute("name")} {sheet.GetAttribute("sheetId")} {sheet.GetAttribute("state")} {IdOf(sheet).Replace("rId4", "rId1", StringComparison.Ordinal)} {sheet.GetAttribute("custom")}"));
        Assert.Equal(["/xl/worksheets/sheet3.xml", SheetPart(saved, "New"), "/" + SheetBook.Home], ((string[])["Last", "New", "Home"]).Select(name => SheetPart(saved, name)));
        Assert.DoesNotContain("xl/worksheets/sheet3.xml", saved.ChangedSince(content));
        Assert.Contains("PartName=\"" + SheetPart(saved, "New") + "\"", saved.Text(ContentTypes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("delete in front", 0, null, 1)]
    [InlineData("delete the first tab", 1, null, null)]
    [InlineData("move behind", 0, null, 1)]
    [InlineData("add in front", 2, 1, 3)]
    public async Task LocalNamesActiveTabAndFirstSheetFollow(string what, int active, int? secondActive, int? first)
    {
        // Two windows: the second one shows Data.
        const string Names = "<definedName name=\"here\" localSheetId=\"1\">Home!$A$1</definedName><definedName name=\"there\" localSheetId=\"2\">Last!$A$1</definedName>";
        var content = WithViews(SheetBook.Builder(names: Names), "<bookViews><workbookView xWindow=\"1\" firstSheet=\"2\" activeTab=\"1\"/><workbookView/></bookViews>");
        using var file = Open(content);
        var book = new EditBook(file.Workbook);

        switch (what)
        {
            case "delete in front":
                Done(book.Editor.DeleteSheet(s_first));
                break;
            case "delete the first tab":
                Done(book.Editor.DeleteSheet(s_third));
                break;
            case "move behind":
                Done(book.Editor.MoveSheet(s_first, 2));
                break;
            default:
                Done(book.Editor.AddSheet(0, "New"));
                break;
        }

        // A sheet that was added or moved is active.
        file.Workbook.ActiveSheet = s_second;

        var saved = await SaveAsync(file);

        var views = saved.Load(WorkbookPart).GetElementsByTagName("workbookView").OfType<XmlElement>().ToList();
        Assert.Equal((active == 0 ? "" : $"{active}", first is null ? "" : $"{first}", "1"), (views[0].GetAttribute("activeTab"), views[0].GetAttribute("firstSheet"), views[0].GetAttribute("xWindow")));
        Assert.Equal(what == "move behind" ? "2" : secondActive is null ? "" : $"{secondActive}", views[1].GetAttribute("activeTab"));
        Assert.Equal(
            file.Workbook.Names.Where(name => name.Sheet is not null).Select(name => $"{name.Name} {file.Workbook.Sheet(name.Sheet!.Value).Index}"),
            saved.Load(WorkbookPart).GetElementsByTagName("definedName").OfType<XmlElement>().Where(name => name.HasAttribute("localSheetId")).Select(name => $"{name.GetAttribute("name")} {name.GetAttribute("localSheetId")}"));
        using var again = saved.Open();
        Assert.Equal("Home", again.Workbook.Sheet(again.Workbook.ActiveSheet).Name);
    }

    [Fact]
    public async Task ARemovedSheetLeavesNoPartBehind()
    {
        var content = FullBook().Build();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.DeleteSheet(s_first));
        var saved = await SaveAsync(file);

        string[] gone =
        [
            ObjectBook.Sheet1, ObjectBook.Drawing, ObjectBook.Chart, ObjectBook.Shapes, ObjectBook.Comments, ObjectBook.Threads, Table, PrinterSettings, HeaderPicture,
            RelationshipsOf(ObjectBook.Sheet1), RelationshipsOf(ObjectBook.Drawing),
        ];
        Assert.Equal(gone.Order(StringComparer.Ordinal), new SavedPackage(content).Names.Except(saved.Names).Order(StringComparer.Ordinal));
        Assert.Equal(gone.Order(StringComparer.Ordinal), saved.Report!.Removed.Order(StringComparer.Ordinal));
        Assert.All(gone, name => Assert.DoesNotContain("/" + name, saved.Text(ContentTypes), StringComparison.Ordinal));
        Assert.DoesNotContain("sheet1.xml", saved.Text(WorkbookRelationships), StringComparison.Ordinal);

        // A part of another sheet too stays, and so does everything nothing ever led to.
        Assert.Equal([ContentTypes, WorkbookRelationships, WorkbookPart], saved.ChangedSince(content));
    }

    [Theory]
    [InlineData("/xl/media/shared.png", true)]
    [InlineData("/xl/media/own.png", false)]
    public async Task APartThatAnotherSheetUsesTooStays(string picture, bool isShared)
    {
        const string Drawings = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        var content = new XlsxBuilder()
            .Sheet(name: "Data", after: "<drawing r:id=\"rId1\"/>")
            .Sheet(name: "Home", after: "<drawing r:id=\"rId1\"/>")
            .Part("xl/drawings/drawing1.xml", $"<xdr:wsDr xmlns:xdr=\"{Drawings}\"/>", ObjectBook.DrawingType, SheetBook.Data, XlsxBuilder.Rel + "/drawing")
            .Part("xl/drawings/drawing2.xml", $"<xdr:wsDr xmlns:xdr=\"{Drawings}\"/>", ObjectBook.DrawingType, SheetBook.Home, XlsxBuilder.Rel + "/drawing")
            .Part("xl/media/shared.png", [1, 2, 3], "image/png")
            .Part("xl/media/own.png", [4, 5, 6], "image/png")
            .Relationship("xl/drawings/drawing1.xml", XlsxBuilder.Rel + "/image", "../media/shared.png")
            .Relationship("xl/drawings/drawing1.xml", XlsxBuilder.Rel + "/image", "../media/own.png")
            .Relationship("xl/drawings/drawing2.xml", XlsxBuilder.Rel + "/image", "../media/shared.png")
            .Build();
        using var file = Open(content);

        Done(new EditBook(file.Workbook).Editor.DeleteSheet(s_first));

        Assert.Equal(isShared, (await SaveAsync(file)).Names.Contains(picture[1..]));
    }

    [Theory]
    [InlineData("delete/Data//file")]
    [InlineData("delete/Home//file")]
    [InlineData("delete/Hidden//file")]
    [InlineData("delete/Last//file")]
    [InlineData("rename/Data/My data/file")]
    [InlineData("rename/Data/Jack's/file")]
    [InlineData("rename/Data/DATA/file")]
    [InlineData("move/Data/after Last/file")]
    [InlineData("move/Last/before Data/file")]
    [InlineData("move/Home/before Data/file")]
    [InlineData("add//before Home/file")]
    [InlineData("add//after Last/file")]
    [InlineData("add//again/file")]
    public async Task AppXmlNamesTheSheets(string operation)
    {
        // What Excel made of the same operation.
        var (before, after) = Recorded(operation + " app");
        var (listBefore, listAfter) = Recorded(operation + " sheets");
        using var file = Open(RecordedBook(before));
        var editor = new EditBook(file.Workbook).Editor;
        var step = operation.Split('/');
        switch (step[0])
        {
            case "delete":
                Done(editor.DeleteSheet(Named(step[1])));
                break;
            case "rename":
                Done(editor.RenameSheet(Named(step[1]), step[2]));
                break;
            case "move":
                var beside = file.Workbook.Sheet(Named(step[2].Split(' ')[1])).Index;
                Done(editor.MoveSheet(Named(step[1]), beside));
                break;
            default:
                if (step[2] == "again")
                {
                    Done(editor.DeleteSheet(editor.AddSheet(1, "Tabelle1").Sheet!.Value));
                }

                Done(editor.AddSheet(step[2] == "after Last" ? 4 : 1, step[2] == "again" ? "Tabelle2" : "Tabelle1"));
                break;
        }

        var saved = await SaveAsync(file, operation);

        Assert.Equal(before, AppSummary(new SavedPackage(RecordedBook(before)).Load(AppProperties)));
        Assert.Equal(after, AppSummary(saved.Load(AppProperties)));
        Assert.Equal(
            listAfter,
            "sheets{" + string.Join(' ', Sheets(saved).Select(sheet => $"sheet(name={sheet.GetAttribute("name")},sheetId={sheet.GetAttribute("sheetId")}{(sheet.HasAttribute("state") ? ",state=" + sheet.GetAttribute("state") : string.Empty)})")) + "}");
        Assert.NotEqual(listBefore, listAfter);
        Assert.Contains("<Application>Microsoft Excel</Application>", saved.Text(AppProperties), StringComparison.Ordinal);

        SheetId Named(string name) => file.Workbook.Sheets.Single(sheet => sheet.Name == name).Id;
    }

    [Theory]
    [InlineData("<HeadingPairs/>")]
    [InlineData("<HeadingPairs>nothing</HeadingPairs><TitlesOfParts/>")]
    [InlineData("<Application>Other</Application>")]
    public async Task AppXmlWithoutTheListsStaysAsItIs(string lists)
    {
        var content = SheetBook.Builder().Part(AppProperties, App(lists), AppType, string.Empty, AppRelationship).Build();
        using var file = Open(content);

        Done(new EditBook(file.Workbook).Editor.DeleteSheet(s_first));

        Assert.DoesNotContain(AppProperties, (await SaveAsync(file)).ChangedSince(content));
    }

    [Theory]
    [InlineData(0x1, "a_x0001_b")]
    [InlineData(0xFFFF, "a_xFFFF_b")]
    [InlineData(0xD800, "a_xD800_b")]
    [InlineData(0, "a_x005F_x0041_b")]
    public async Task ANameThatNeedsEscapesIsEscapedInAppXmlToo(int character, string escaped)
    {
        // The character as a number: a test case cannot hold half of a pair. The last name only looks like an escape.
        var name = character == 0 ? "a_x0041_b" : $"a{(char)character}b";
        // No formula names this sheet, and it has a name of its own.
        var before = Recorded("rename/Data/My data/file app").Before;
        using var file = Open(RecordedBook(before));
        Done(new EditBook(file.Workbook).Editor.RenameSheet(s_second, name));
        var frozen = file.Freeze();

        var saved = await SaveAsync(file, "escaped " + escaped);

        var expected = before.Replace("Home!", character == 0 ? escaped + "!" : $"'{escaped}'!", StringComparison.Ordinal).Replace("Home", escaped, StringComparison.Ordinal);
        Assert.Equal(expected, AppSummary(saved.Load(AppProperties)));
        Assert.Equal(escaped, Sheets(saved)[1].GetAttribute("name"));
        using (var again = saved.Open())
        {
            Assert.Equal(name, again.Workbook.Sheets[1].Name);
        }

        var path = Path.Combine(_folder.Path, "copy.xlsx");
        await XlsxFile.WriteCopyAsync(frozen, path, Token);
        Assert.Equal(expected, AppSummary(new SavedPackage(await File.ReadAllBytesAsync(path, Token)).Load(AppProperties)));
    }

    [Theory]
    [InlineData("a_x0001_b")]
    [InlineData("a_x005F_x0041_b")]
    public async Task AnEscapedNameInTheFileIsKnownInAppXml(string escaped)
    {
        // The heading is a word of no language that is known, so it stays only when the names under it are found to be those of the sheets. It is no name and stays as it is.
        var content = new XlsxBuilder().Sheet(name: escaped).Sheet(name: "Home").Part(AppProperties, App(Lists($"[Folhas_x0041_|2] [{escaped}|Home]")), AppType, string.Empty, AppRelationship).Build();
        using var file = Open(content);

        Done(new EditBook(file.Workbook).Editor.AddSheet(1, "New"));

        Assert.Equal($"[Folhas_x0041_|3] [{escaped}|New|Home]", AppSummary((await SaveAsync(file, "known " + escaped)).Load(AppProperties)));
    }

    [Fact]
    public async Task SaveUndoSaveGivesTheSheetBackWithItsNotesPicturesAndTables()
    {
        var content = FullBook().Build();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        var without = await SaveAsync(file);
        Assert.DoesNotContain(ObjectBook.Comments, without.Names);

        Done(book.Editor.Undo());

        // The file does not have it, so there is something to save.
        Assert.True(file.Workbook.Sheets[0].IsDirty);
        var saved = await SaveAsync(file);
        AssertSameParts(content, saved, ObjectBook.Sheet1);
        Assert.False(file.Workbook.Sheets[0].IsDirty);

        // There and back once more, and then without a step in the history that began in this file.
        Done(book.Editor.Redo());
        Assert.Equal(without.Names, (await SaveAsync(file)).Names);
        Done(book.Editor.Undo());
        Done(book.Editor.SetValues(s_first, At("B5"), Row(7)));
        AssertSameParts(content, await SaveAsync(file), ObjectBook.Sheet1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShiftsOnARemovedSheetFollowAfterASaveWithoutIt(bool isSavedBetween)
    {
        var content = FullBook().Build();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);

        // The save between takes the moved parts out of the file, where they can be had from no more.
        Done(book.Editor.Insert(s_first, Range("A2"), ShiftKind.InsertRows));
        if (isSavedBetween)
        {
            await SaveAsync(file);
        }

        Done(book.Editor.DeleteSheet(s_first));
        await SaveAsync(file);
        Done(book.Editor.Insert(s_second, Range("A1"), ShiftKind.InsertRows));
        await SaveAsync(file);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        var back = await SaveAsync(file);
        Assert.Equal(["B3", "H1"], Attributes(back, ObjectBook.Comments, "comment", "ref"));
        Assert.Equal(["2", "0"], Texts(back, ObjectBook.Shapes, "Row"));
        Assert.Equal(["Sheet1!$A$3:$A$6", "Sheet1!$B$3:$B$6"], Texts(back, ObjectBook.Chart, "f")[..2]);

        Done(book.Editor.Undo());
        var first = await SaveAsync(file);
        AssertSameParts(content, first, ObjectBook.Sheet1, "xl/worksheets/sheet2.xml", Table);
        Assert.Equal(new SavedPackage(content).Load(Table).DocumentElement!.OuterXml, first.Load(Table).DocumentElement!.OuterXml);
        Assert.Equal(0, book.Editor.Failures);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASaveBetweenAChangeAndItsUndoLeavesNoOldFormulas(bool isRename)
    {
        var content = SheetBook.Builder().Build();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);
        Done(book.Editor.SetFormula(s_third, At("B1"), "SUM(Data!A1:A3)"));
        book.Run();
        var shapes = new SavedPackage(content);

        Done(isRename ? book.Editor.RenameSheet(s_first, "My data") : book.Editor.DeleteSheet(s_first));
        book.Run();
        var changed = await SaveAsync(file);
        var name = isRename ? "'My data'!" : "#REF!";
        Assert.Equal(isRename ? "'My data'!$A$1:$A$3" : "#REF!", Texts(changed, SheetBook.Chart, "f")[1]);
        Assert.Contains(name, Texts(changed, SheetPart(changed, "Last")[1..], "f")[0], StringComparison.Ordinal);

        Done(book.Editor.Undo());
        book.Run();
        var back = await SaveAsync(file);
        Assert.Equal("SUM(Data!A1:A3)", Texts(back, SheetPart(back, "Last")[1..], "f")[0]);
        Assert.Equal(shapes[SheetBook.Chart], back[SheetBook.Chart]);
        Assert.Equal(shapes[SheetBook.Drawing], back[SheetBook.Drawing]);

        Done(book.Editor.Redo());
        book.Run();
        Assert.Equal(changed[SheetBook.Chart], (await SaveAsync(file))[SheetBook.Chart]);
    }

    [Fact]
    public async Task ATextFileCanGetASecondSheet()
    {
        var workbook = new Workbook();
        workbook.AddSheet("text").SetValue(default, CellValue.Str("a"));
        using var file = XlsxFile.From(workbook);
        var book = new EditBook(workbook);

        var added = book.Editor.AddSheet(1, "Second");
        Done(added);
        Done(book.Editor.SetFormula(added.Sheet!.Value, At("A1"), "text!A1&\"b\""));
        book.Run();
        var saved = await SaveAsync(file, "text-second-sheet");

        Assert.Equal(["text 1", "Second 2"], Sheets(saved).Select(sheet => $"{sheet.GetAttribute("name")} {sheet.GetAttribute("sheetId")}"));
        using var again = saved.Open();
        Assert.Equal("ab", again.Workbook.Sheets[1].Cells.Get(0, 0).Text);

        // A file that is saved now like any other.
        Done(book.Editor.DeleteSheet(s_first));
        Assert.Equal(["Second"], Sheets(await SaveAsync(file)).Select(sheet => sheet.GetAttribute("name")));
    }

    [Fact]
    public async Task ANewWorkbookCanLoseItsFirstSheet()
    {
        using var file = XlsxFile.New("Sheet1");
        var book = new EditBook(file.Workbook);

        Done(book.Editor.AddSheet(1, "Sheet2"));
        Done(book.Editor.DeleteSheet(s_first));
        var saved = await SaveAsync(file, "new-other-sheet");

        Assert.Equal(["Sheet2 2"], Sheets(saved).Select(sheet => $"{sheet.GetAttribute("name")} {sheet.GetAttribute("sheetId")}"));
        using var again = saved.Open();
        Assert.Equal(again.Workbook.Sheets[0].Id, again.Workbook.ActiveSheet);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecoveryCopyHasTheSameSheets(bool isSavedBefore)
    {
        // With a picture in the header of the sheet whose cells move and that goes then.
        using var file = Open(FullBook().Build());
        var book = new EditBook(file.Workbook);
        Done(book.Editor.Insert(s_first, Range("A2"), ShiftKind.InsertRows));
        Done(book.Editor.DeleteSheet(s_first));
        Done(book.Editor.AddSheet(1, "New"));
        Done(book.Editor.RenameSheet(s_second, "Renamed"));
        if (isSavedBefore)
        {
            await SaveAsync(file);
            Done(book.Editor.Insert(s_second, Range("A1"), ShiftKind.InsertRows));
        }

        await AssertCopy();

        // The sheet comes back, in the copy too.
        while (book.Editor.CanUndo && !file.Workbook.TrySheet(s_first, out _))
        {
            Done(book.Editor.Undo());
        }

        var copy = await AssertCopy();
        Assert.Equal(["B3", "H1"], Attributes(copy, ObjectBook.Comments, "comment", "ref"));

        async Task<SavedPackage> AssertCopy()
        {
            var path = Path.Combine(_folder.Path, "copy.xlsx");
            var frozen = file.Freeze();
            await XlsxFile.WriteCopyAsync(frozen, path, Token);
            var written = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
            AssertWhole(written);
            using var read = written.Open();
            SavedBook.AssertSame(frozen.Workbook, read.Workbook, "copy");

            // It is what a save writes.
            var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent));
            Assert.Equal(saved.Names, written.Names);
            Assert.All(saved.Names, name => Assert.Equal(saved.Text(name), written.Text(name)));
            return written;
        }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("extra")]
    [InlineData("other order")]
    [InlineData("other name")]
    [InlineData("other number")]
    [InlineData("other state")]
    [InlineData("other part")]
    public async Task SaveGuardRefusesAMissingOrExtraSheet(string what)
    {
        using var file = Open(SheetBook.Builder().Formats(1).Build());
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        Done(book.Editor.AddSheet(2, "New"));
        var before = await File.ReadAllBytesAsync(BookPath, Token);
        var isDone = false;
        file.AfterPackageWritten = path =>
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            string xml;
            using (var reader = new StreamReader(zip.GetEntry(WorkbookPart)!.Open()))
            {
                xml = reader.ReadToEnd();
            }

            var list = xml[xml.IndexOf("<sheets>", StringComparison.Ordinal)..xml.IndexOf("</sheets>", StringComparison.Ordinal)];
            var sheets = list["<sheets>".Length..].Split("/>", StringSplitOptions.RemoveEmptyEntries).Select(each => each + "/>").ToList();
            Assert.Equal(3, sheets.Count);
            string Changed(string old, string text) => sheets[2].Contains(old, StringComparison.Ordinal) ? sheets[2].Replace(old, text, StringComparison.Ordinal) : throw new ArgumentException(old);
            string[] now = what switch
            {
                "missing" => [sheets[0], sheets[1]],
                "extra" => [.. sheets, "<sheet name=\"Styles\" sheetId=\"40\" r:id=\"rId4\"/>"],
                "other order" => [sheets[1], sheets[0], sheets[2]],
                "other name" => [sheets[0], sheets[1], Changed("\"New\"", "\"Old\"")],
                "other number" => [sheets[0], sheets[1], Changed("sheetId=\"4\"", "sheetId=\"1\"")],
                "other state" => [sheets[0], sheets[1], Changed(" r:id", " state=\"hidden\" r:id")],
                _ => [sheets[0], sheets[1], Changed("r:id=\"rId5\"", "r:id=\"rId4\"")],
            };
            zip.GetEntry(WorkbookPart)!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry(WorkbookPart).Open());
            writer.Write(xml.Replace(list, "<sheets>" + string.Concat(now), StringComparison.Ordinal));
            isDone = true;
        };

        // Updated like that the entries stand in another order, which the guard would find first.
        var change = file.AfterPackageWritten;
        file.AfterPackageWritten = path =>
        {
            var order = Entries(path);
            change(path);
            Reorder(path, order);
        };
        var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(BookPath, null, Token));

        Assert.True(isDone);
        Assert.Equal((XlsxSaveProblem.ModelNotReadable, WorkbookPart), (failure.Problem, failure.PartName));
        Assert.Equal(before, await File.ReadAllBytesAsync(BookPath, Token));

        // The workbook can be saved all the same.
        file.AfterPackageWritten = null;
        Assert.Equal(["Home", "Last", "New"], Sheets(await SaveAsync(file)).Select(sheet => sheet.GetAttribute("name")));
    }

    [Theory]
    [InlineData(WorkbookRelationships, "worksheets/sheet2.xml", "worksheets/sheet3.xml")]
    [InlineData(ContentTypes, "drawing+xml", "drawinh+xml")]
    [InlineData("xl/worksheets/sheet2.xml", "<v>2</v>", "<v>3</v>")]
    public async Task SaveGuardRefusesWhatTheSheetsDoNotExplain(string part, string old, string text)
    {
        using var file = Open(SheetBook.Builder().Build());
        Done(new EditBook(file.Workbook).Editor.AddSheet(3, "New"));
        var before = await File.ReadAllBytesAsync(BookPath, Token);
        file.AfterPackageWritten = path =>
        {
            var order = Entries(path);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                string xml;
                using (var reader = new StreamReader(zip.GetEntry(part)!.Open()))
                {
                    xml = reader.ReadToEnd();
                }

                Assert.Contains(old, xml, StringComparison.Ordinal);
                zip.GetEntry(part)!.Delete();
                using var writer = new StreamWriter(zip.CreateEntry(part).Open());
                writer.Write(xml.Replace(old, text, StringComparison.Ordinal));
            }

            Reorder(path, order);
        };

        Assert.Equal(XlsxSaveProblem.PartsChanged, (await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(BookPath, null, Token))).Problem);
        Assert.Equal(before, await File.ReadAllBytesAsync(BookPath, Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedOrCancelledSaveLeavesAWorkbookThatCanBeSaved(bool isCancelled)
    {
        var content = FullBook().Build();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);
        Done(book.Editor.DeleteSheet(s_first));
        Done(book.Editor.AddSheet(0, "New"));
        using var stop = new CancellationTokenSource();
        file.BeforeReplace = _ =>
        {
            if (isCancelled)
            {
                stop.Cancel();
                return;
            }

            throw new IOException("no");
        };

        if (isCancelled)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => file.SaveAsync(BookPath, null, stop.Token));
        }
        else
        {
            await Assert.ThrowsAsync<Core.Saving.SaveFailureException>(() => file.SaveAsync(BookPath, null, Token));
        }

        Assert.Equal(content, await File.ReadAllBytesAsync(BookPath, Token));
        file.BeforeReplace = null;
        Assert.DoesNotContain(ObjectBook.Comments, (await SaveAsync(file)).Names);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        AssertSameParts(content, await SaveAsync(file), ObjectBook.Sheet1);
    }

    [Fact]
    public async Task ASaveToAnotherPlaceTakesNothingFromTheOpenedFile()
    {
        var content = FullBook().Build();
        using var file = Open(content);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.DeleteSheet(s_first));
        Assert.DoesNotContain(ObjectBook.Comments, (await SavedPackage.SaveAsync(file)).Names);
        Done(book.Editor.Undo());
        Assert.False(file.Workbook.Sheets[0].IsDirty);

        AssertSameParts(content, await SavedPackage.SaveAsync(file), ObjectBook.Sheet1);
    }

    [Fact]
    public async Task ASheetThatIsNotLoadedCanMoveAndStays()
    {
        var content = SheetBook.Builder().Build();
        await File.WriteAllBytesAsync(BookPath, content, Token);
        using var file = XlsxFile.Open(BookPath);
        file.Workbook.MoveSheet(s_third, 0);
        file.Workbook.InsertSheet(0, "New");

        await file.SaveAsync(BookPath, null, Token);
        var saved = new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token));

        Assert.Equal(["New", "Last", "Data", "Home"], Sheets(saved).Select(sheet => sheet.GetAttribute("name")));
        AssertWhole(saved);
        file.ReadAll(Token);
        saved.AssertHolds(file.Workbook);
    }

    [Theory]
    [InlineData("generated-sheets")]
    [InlineData("generated-unsupported")]
    [InlineData("oxml-sdk-xl12")]
    [InlineData("poi-45431")]
    [InlineData("poi-reordered-sheets")]
    [InlineData("poi-57196")]
    [InlineData("generated-objects")]
    [InlineData("generated-notes-chart-filter")]
    [InlineData("generated-rules")]
    [InlineData("poi-51710")]
    [InlineData("excel-formulas")]
    public async Task ARealFileKeepsWhatItHas(string id)
    {
        var folder = Path.Combine(TestData.Root, "testdata", "sheets-corpus", id);
        var content = await File.ReadAllBytesAsync(Directory.GetFiles(folder, id + ".xls*").Single(), Token);
        using var file = Open(content);
        var book = new EditBook(file.Workbook);
        var original = new SavedPackage(content);
        var count = file.Workbook.Sheets.Count;

        var added = book.Editor.AddSheet(0, "New sheet");
        Done(added);
        Done(book.Editor.MoveSheet(added.Sheet!.Value, count));
        var saved = await SaveAsync(file, id + " added");

        // Nothing but the lists is another one.
        var changed = saved.ChangedSince(content);
        Assert.DoesNotContain(
            changed.Where(original.Names.Contains).Except([ContentTypes, WorkbookRelationships, WorkbookPart, AppProperties]),
            name => !name.StartsWith("xl/worksheets/", StringComparison.Ordinal));
        Assert.Equal(original.Names.Where(name => name.Contains("vbaProject", StringComparison.Ordinal)), saved.Names.Where(name => name.Contains("vbaProject", StringComparison.Ordinal)));

        // Every name that can be another one is, and is taken back after the save.
        var renamed = file.Workbook.Sheets.Count(sheet => book.Editor.RenameSheet(sheet.Id, "It's " + sheet.Name[..Math.Min(sheet.Name.Length, 20)]).IsDone);
        Assert.True(renamed > 0);
        book.Run();
        await SaveAsync(file, id + " renamed");
        for (; renamed > 0; renamed--)
        {
            Done(book.Editor.Undo());
        }

        // A sheet that can go comes back as it was.
        var removed = file.Workbook.Sheets.FirstOrDefault(sheet => sheet.Id != added.Sheet && book.Editor.DeleteSheet(sheet.Id).Refusal == EditRefusal.None);
        if (removed is null)
        {
            Assert.Single(file.Workbook.Sheets, sheet => sheet.Kind == SheetKind.Cells && sheet.Id != added.Sheet);
            return;
        }

        await SaveAsync(file, id + " removed");
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        var back = await SaveAsync(file, id + " back");
        Assert.Equal(original.Names.Where(name => !name.EndsWith("calcChain.xml", StringComparison.Ordinal)).Order(StringComparer.Ordinal), back.Names.Order(StringComparer.Ordinal));
        Assert.All(original.Names.Where(name => name.StartsWith("xl/drawings/", StringComparison.Ordinal) || name.StartsWith("xl/charts/", StringComparison.Ordinal) || name.StartsWith("xl/media/", StringComparison.Ordinal)),
            name => Assert.Equal(original[name], back[name]));
    }

    private const string AppType = "application/vnd.openxmlformats-officedocument.extended-properties+xml";
    private const string AppRelationship = XlsxBuilder.Rel + "/extended-properties";

    private static string[] Made(string[] names, params EditOutcome[] outcomes)
    {
        Assert.All(outcomes, Done);
        return names;
    }

    private XlsxFile Open(byte[] content)
    {
        File.WriteAllBytes(BookPath, content);
        var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        return file;
    }

    /// <summary>Saves over the opened file, or as it for a new one, and compares what came out with the workbook.</summary>
    /// <param name="file">The file.</param>
    /// <param name="keptAs">Under which name the file is kept for Excel. Not for <see cref="SheetBook"/> and <see cref="FullBook"/>, which Excel does not open as they are.</param>
    private async Task<SavedPackage> SaveAsync(XlsxFile file, string? keptAs = null)
    {
        var report = await file.SaveAsync(BookPath, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), Token);
        var saved = new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)) { Report = report };
        if (keptAs is not null)
        {
            KeepForExcel("sheets " + keptAs.Replace('/', ' ').Replace('\'', ' '), saved.Bytes);
        }

        AssertWhole(saved);
        using var copy = saved.Open();
        SavedBook.AssertSame(file.Workbook, copy.Workbook, keptAs ?? "saved");
        return saved;
    }

    /// <summary>The package is whole, by a look that knows nothing of ours: every relationship leads to a part, every part has a type, and no two sheets share a number, name or relationship.</summary>
    private static void AssertWhole(SavedPackage saved)
    {
        Assert.Equal(saved.Names.Count, saved.Names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var types = saved.Load(ContentTypes).DocumentElement!.ChildNodes.OfType<XmlElement>().ToList();
        var overrides = types.Where(type => type.LocalName == "Override").Select(type => type.GetAttribute("PartName")).ToList();
        Assert.Equal(overrides.Count, overrides.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var defaults = types.Where(type => type.LocalName == "Default").Select(type => type.GetAttribute("Extension").ToUpperInvariant()).ToHashSet();
        Assert.All(saved.Names.Where(name => name != ContentTypes), name => Assert.True(overrides.Contains("/" + name, StringComparer.OrdinalIgnoreCase) || defaults.Contains(Path.GetExtension(name).TrimStart('.').ToUpperInvariant()), name + " has no type."));
        foreach (var name in saved.Names.Where(name => name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var relationship in saved.Load(name).DocumentElement!.ChildNodes.OfType<XmlElement>())
            {
                Assert.True(ids.Add(relationship.GetAttribute("Id")), name + " has an id twice.");
                if (relationship.GetAttribute("TargetMode") != "External")
                {
                    var target = TargetOf(name, relationship.GetAttribute("Target"));
                    Assert.True(saved.Names.Contains(target, StringComparer.OrdinalIgnoreCase), $"{name} leads to {target}, which is not there.");
                }
            }
        }

        var sheets = Sheets(saved);
        Assert.Equal(sheets.Count, sheets.Select(sheet => sheet.GetAttribute("sheetId")).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(sheets.Count, sheets.Select(sheet => sheet.GetAttribute("name")).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(sheets.Count, sheets.Select(IdOf).Distinct(StringComparer.Ordinal).Count());
    }

    // The sheet itself is written anew, so its text is another one.
    private static void AssertSameParts(byte[] content, SavedPackage saved, params string[] written)
    {
        var original = new SavedPackage(content);
        Assert.Equal(original.Names.Order(StringComparer.Ordinal), saved.Names.Order(StringComparer.Ordinal));
        foreach (var name in original.Names.Except(written).Where(name => name is not (ContentTypes or WorkbookPart) && !name.EndsWith("vmlDrawing1.vml.rels", StringComparison.Ordinal)))
        {
            if (name.EndsWith(".rels", StringComparison.Ordinal))
            {
                Assert.Equal(Relationships(original, name), Relationships(saved, name));
                continue;
            }

            Assert.True(original[name].AsSpan().SequenceEqual(saved[name]), name + " is another one.");
        }

        Assert.Equal(Types(original), Types(saved));
        Assert.Equal(Sheets(original).Select(sheet => sheet.OuterXml), Sheets(saved).Select(sheet => sheet.OuterXml));

        static IEnumerable<string> Relationships(SavedPackage package, string name) =>
            package.Load(name).DocumentElement!.ChildNodes.OfType<XmlElement>().Select(each => $"{each.GetAttribute("Id")} {each.GetAttribute("Type")} {(each.GetAttribute("TargetMode") == "External" ? each.GetAttribute("Target") : TargetOf(name, each.GetAttribute("Target")))}").Order(StringComparer.Ordinal);

        static IEnumerable<string> Types(SavedPackage package) =>
            package.Load(ContentTypes).DocumentElement!.ChildNodes.OfType<XmlElement>().Select(each => $"{each.GetAttribute("PartName")} {each.GetAttribute("Extension")} {each.GetAttribute("ContentType")}").Order(StringComparer.Ordinal);
    }

    private static List<XmlElement> Sheets(SavedPackage saved) => [.. saved.Load(WorkbookPart).GetElementsByTagName("*").OfType<XmlElement>().Where(each => each.LocalName == "sheet")];

    private static string IdOf(XmlElement sheet) => sheet.GetAttribute("id", XlsxBuilder.Rel);

    /// <summary>The part of a sheet, with a slash in front.</summary>
    private static string SheetPart(SavedPackage saved, string name)
    {
        var id = IdOf(Sheets(saved).Single(sheet => sheet.GetAttribute("name") == name));
        var relationship = saved.Load(WorkbookRelationships).DocumentElement!.ChildNodes.OfType<XmlElement>().Single(each => each.GetAttribute("Id") == id);
        Assert.Equal(XlsxBuilder.Rel + "/worksheet", relationship.GetAttribute("Type"));
        return "/" + TargetOf(WorkbookRelationships, relationship.GetAttribute("Target"));
    }

    private static string TargetOf(string relationships, string target) =>
        Uri.UnescapeDataString(new Uri(new Uri("http://x/" + relationships.Replace("_rels/", string.Empty, StringComparison.Ordinal)), target).AbsolutePath[1..]);

    private static string RelationshipsOf(string part) => $"{part[..(part.LastIndexOf('/') + 1)]}_rels/{part[(part.LastIndexOf('/') + 1)..]}.rels";

    private static string[] Texts(SavedPackage saved, string part, string name) =>
        [.. saved.Load(part).GetElementsByTagName("*").OfType<XmlElement>().Where(each => each.LocalName == name).Select(each => each.InnerText)];

    private static string[] Attributes(SavedPackage saved, string part, string name, string attribute) =>
        [.. saved.Load(part).GetElementsByTagName("*").OfType<XmlElement>().Where(each => each.LocalName == name).Select(each => each.GetAttribute(attribute))];

    private static string[] Entries(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return [.. zip.Entries.Select(entry => entry.FullName)];
    }

    private static void Reorder(string path, string[] order)
    {
        var saved = new SavedPackage(File.ReadAllBytes(path));
        using var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        foreach (var name in order)
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(saved[name]);
        }
    }

    /// <summary>The first sheet has everything a sheet can have as a part: a drawing with a chart, notes with a thread, a table, settings of a printer and a picture in its header.</summary>
    private static XlsxBuilder FullBook()
    {
        var table = $"<table xmlns=\"{XlsxBuilder.Main}\" id=\"1\" name=\"Table1\" displayName=\"Table1\" ref=\"A1:C5\" headerRowCount=\"0\" totalsRowShown=\"0\"><tableColumns count=\"3\"><tableColumn id=\"1\" name=\"a\"/><tableColumn id=\"2\" name=\"b\"/><tableColumn id=\"3\" name=\"c\"/></tableColumns></table>";
        return ObjectBook.Builder(
                (ObjectBook.Sheet1, "<autoFilter ref=\"A1:C5\"/>", "<pageSetup paperSize=\"9\" orientation=\"portrait\" r:id=\"rId7\"/>"),
                (ObjectBook.Sheet1, "<legacyDrawing r:id=\"rId2\"/>", "<legacyDrawing r:id=\"rId2\"/><legacyDrawingHF r:id=\"rId5\"/><tableParts count=\"1\"><tablePart r:id=\"rId6\"/></tableParts>"))
            .Part(HeaderPicture, "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\"><v:shape id=\"LH\"><v:imagedata/></v:shape></xml>", ObjectBook.ShapesType, ObjectBook.Sheet1, XlsxBuilder.Rel + "/vmlDrawing")
            .Part(Table, table, "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml", ObjectBook.Sheet1, XlsxBuilder.Rel + "/table")
            .Part(PrinterSettings, [1, 2, 3, 4], "application/vnd.openxmlformats-officedocument.spreadsheetml.printerSettings", ObjectBook.Sheet1, XlsxBuilder.Rel + "/printerSettings")
            .Part("xl/nobody.xml", "<x/>", "application/xml");
    }

    // The builder writes the list itself.
    private static byte[] WithList(XlsxBuilder builder, string list) => Changed(builder, xml => xml[..(xml.IndexOf("<sheets>", StringComparison.Ordinal) + 8)] + list + xml[xml.IndexOf("</sheets>", StringComparison.Ordinal)..]);

    private static byte[] WithViews(XlsxBuilder builder, string views) => Changed(builder, xml => xml.Replace("<sheets>", views + "<sheets>", StringComparison.Ordinal));

    private static byte[] Changed(XlsxBuilder builder, Func<string, string> change) =>
        builder.Part(WorkbookPart, change(new SavedPackage(builder.Build()).Text(WorkbookPart)), XlsxBuilder.WorkbookType).Build();

    private static string App(string lists) =>
        $"<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\" xmlns:vt=\"{Variants}\"><Application>Microsoft Excel</Application>{lists}<AppVersion>16.0300</AppVersion></Properties>";

    /// <summary>The lists from what <see cref="AppSummary"/> gives.</summary>
    private static string Lists(string summary)
    {
        var lists = summary.Split("] [");
        var (headings, titles) = (lists[0].TrimStart('[').Split('|'), lists[1].TrimEnd(']').Split('|'));
        return $"<HeadingPairs><vt:vector size=\"{headings.Length}\" baseType=\"variant\">{string.Concat(headings.Select((each, i) => $"<vt:variant>{(i % 2 == 0 ? $"<vt:lpstr>{each}</vt:lpstr>" : $"<vt:i4>{each}</vt:i4>")}</vt:variant>"))}</vt:vector></HeadingPairs>"
            + $"<TitlesOfParts><vt:vector size=\"{titles.Length}\" baseType=\"lpstr\">{string.Concat(titles.Select(each => $"<vt:lpstr>{each}</vt:lpstr>"))}</vt:vector></TitlesOfParts>";
    }

    private static (string Before, string After) Recorded(string place)
    {
        var line = File.ReadLines(Path.Combine(TestData.Root, "testdata", "sheets-manage", "excel.tsv")).Single(each => each.StartsWith(place + "\t", StringComparison.Ordinal)).Split('\t');
        return (line[2], line[3]);
    }

    /// <summary>The workbook in which Excel was asked, as far as its lists go.</summary>
    private static byte[] RecordedBook(string app)
    {
        var definedNames = string.Concat(((string[])[
            "0 both Data!$A$2", " both Last!$A$1", "3 _xlnm.Print_Area Last!$A$1:$B$2", "0 _xlnm.Print_Titles Data!$A:$B,Data!$1:$1", " g_areas Data!$A$1:$A$2,Last!$B$1",
            " g_data Data!$A$1:$A$3", " g_last Last!$A$1", "0 l_data Data!$A$1", "2 l_hidden Hidden!$A$1", "1 l_home Data!$B$1", "0 l_unused Data!$A$2"]).Select(each =>
        {
            var name = each.Split(' ');
            return $"<definedName name=\"{name[1]}\"{(name[0].Length > 0 ? $" localSheetId=\"{name[0]}\"" : string.Empty)}>{name[2]}</definedName>";
        }));
        var builder = new XlsxBuilder().Sheet(name: "Data").Sheet(name: "Home").Sheet(name: "Hidden").Sheet(name: "Last").Workbook(after: $"<definedNames>{definedNames}</definedNames>")
            .Part(AppProperties, App(Lists(app)), AppType, string.Empty, AppRelationship);
        return WithList(
            builder,
            "<sheet name=\"Data\" sheetId=\"3\" r:id=\"rId1\"/><sheet name=\"Home\" sheetId=\"5\" r:id=\"rId2\"/><sheet name=\"Hidden\" sheetId=\"9\" state=\"hidden\" r:id=\"rId3\"/><sheet name=\"Last\" sheetId=\"12\" r:id=\"rId4\"/>");
    }

    /// <summary>As the probe of Excel writes it down.</summary>
    private static string AppSummary(XmlDocument app)
    {
        var builder = new StringBuilder();
        foreach (var name in (string[])["HeadingPairs", "TitlesOfParts"])
        {
            var vector = (XmlElement)((XmlElement)app.GetElementsByTagName(name)[0]!).GetElementsByTagName("vector", Variants)[0]!;
            var items = vector.ChildNodes.OfType<XmlElement>().Select(each => each.InnerText).ToList();
            Assert.Equal($"{items.Count}", vector.GetAttribute("size"));
            builder.Append(builder.Length > 0 ? " [" : "[").AppendJoin('|', items).Append(']');
        }

        return builder.ToString();
    }
}
