using System.Globalization;
using System.Text;
using System.Xml;
using Raffica.Core.Saving;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Csv;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>Workbooks that have no XLSX file yet: a new one and one read from a text file. And the first styles of a file that has none.</summary>
public sealed class NewWorkbookTests : IDisposable
{
    private const string ContentTypes = "[Content_Types].xml";
    private const string WorkbookPart = "xl/workbook.xml";
    private const string WorkbookRelationships = "xl/_rels/workbook.xml.rels";
    private const string SheetPart = "xl/worksheets/sheet1.xml";
    private const string StylesPart = "xl/styles.xml";
    private const string Secret = "geheim";

    private const string Records = "id,name,ok,iso,german,mixed\n"
        + "1,Zoë,TRUE,2026-03-14,14.03.2026,x\n"
        + "-2.5,\"a, \"\"b\"\"\nc\",FALSE,1999-12-31,31.12.1999,7\n"
        + "1234567.25, spaced ,TRUE,2026-01-02,02.01.2026,\n"
        + "0,=1+1,FALSE,2000-02-29,29.02.2000,01\n"
        + "42,_x0041_ 😀,TRUE,2026-12-29,29.12.2026,1.50\n";

    private readonly CsvFixture _files = new();
    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _files.Dispose();
        _folder.Dispose();
    }

    private string PathOf(string name) => Path.Combine(_folder.Path, name);

    [Theory]
    [InlineData(false, "9")]
    [InlineData(true, "1")]
    public async Task ANewWorkbookSavesAndReadsBackTheSame(bool letter, string paper)
    {
        using var file = XlsxFile.New("Übersicht & <1>", letter);
        var book = new EditBook(file.Workbook);

        Assert.Equal((null, true, "Übersicht & <1>", 2), (file.Path, file.IsComplete, book.Sheet.Name, file.Workbook.CompatibilityVersion));
        Assert.False(file.Workbook.IsDirty || file.Workbook.Styles.IsDirty || book.Sheet.IsDirty);
        var untouched = await SavedPackage.SaveAsync(file);
        untouched.AssertHolds(file.Workbook);
        KeepForExcel(letter ? "new-letter-empty" : "new-a4-empty", untouched.Bytes);

        Done(book.Editor.Enter(Nth(0), default, "12,5%", CultureInfo.GetCultureInfo("de-DE")));
        Done(book.Editor.Enter(Nth(0), new CellRef(1, 0), "text", CultureInfo.InvariantCulture));
        Done(book.Editor.Enter(Nth(0), new CellRef(2, 0), "=A1*2", CultureInfo.InvariantCulture));
        Done(book.Editor.Enter(Nth(0), new CellRef(3, 0), "=LEN(\"ab\")", CultureInfo.InvariantCulture));
        book.Run();
        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));

        saved.AssertHolds(file.Workbook);
        KeepForExcel(letter ? "new-letter" : "new-a4", saved.Bytes);
        Assert.Equal(paper, ((XmlElement)saved.Load(SheetPart).GetElementsByTagName("pageSetup")[0]!).GetAttribute("paperSize"));
        using var again = saved.Open();
        var cells = again.Workbook.Sheets[0].Cells;
        Assert.Equal((0.125, "text", 0.25, 2d), (cells.Get(0, 0).Number, cells.Get(1, 0).Text, cells.Get(2, 0).Number, cells.Get(3, 0).Number));
        Assert.Equal(("0.0%", 2), (CodeOf(again.Workbook, 0, 0), again.Workbook.CompatibilityVersion));
        Assert.False(again.Workbook.Calc.FullCalcOnLoad);
        Assert.Equal(("Calibri", "Calibri Light", 12), (again.Workbook.Theme!.MinorFont, again.Workbook.Theme.MajorFont, again.Workbook.Theme.Colors.Count));
    }

    // The version is that of a workbook Excel made: testdata/sheets-corpus/excel-formulas.
    [Fact]
    public void ANewWorkbookHasTheCompatibilityVersionOfExcel()
    {
        using var excel = XlsxFile.Open(Path.Combine(TestData.Root, "testdata", "sheets-corpus", "excel-formulas", "excel-formulas.xlsx"));
        using var made = XlsxFile.New("Sheet1");

        Assert.Equal(excel.Workbook.CompatibilityVersion, made.Workbook.CompatibilityVersion);
        Assert.Equal(ExtensionOf(excel.Workbook), ExtensionOf(made.Workbook));

        static string ExtensionOf(Workbook workbook)
        {
            var list = new XmlDocument();
            list.LoadXml(workbook.Unknown.Elements.Single(e => e.LocalName == "extLst").Xml);
            return list.GetElementsByTagName("ext").OfType<XmlElement>().Single(e => e.GetAttribute("uri") == "{D14903EA-33C4-47F7-8F05-3474C54BE107}").InnerXml;
        }
    }

    // Excel counts the emoji as one character in such a workbook and as two in one without the version. The engine calculates neither and says so.
    [Fact]
    public async Task WhatTheVersionChangesIsLeftToExcel()
    {
        using var file = XlsxFile.New("Sheet1");
        var book = new EditBook(file.Workbook);
        Done(book.Editor.Enter(Nth(0), default, "=LEN(\"😀\")", CultureInfo.InvariantCulture));
        book.Run();

        Assert.False(book.Calculator.CachedValuesAreCurrent);
        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent));
        KeepForExcel("new-version", saved.Bytes);
        using var again = saved.Open();
        Assert.True(again.Workbook.Calc.FullCalcOnLoad);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a:b")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a?")]
    [InlineData("*")]
    [InlineData("[a]")]
    [InlineData("'geheim")]
    [InlineData("geheim'")]
    [InlineData("a\nb")]
    [InlineData("12345678901234567890123456789012")]
    public void ANameThatExcelDoesNotTakeIsRefused(string name)
    {
        var failure = Assert.Throws<ArgumentException>(() => XlsxFile.New(name));
        Assert.DoesNotContain(Secret, failure.Message, StringComparison.Ordinal);

        var workbook = new Workbook();
        workbook.AddSheet(name);
        Assert.Throws<ArgumentException>(() => XlsxFile.From(workbook));
        Assert.Empty(workbook.Unknown.Elements);
    }

    [Fact]
    public void WhatCannotBecomeAFileIsRefusedAndLeftAsItWas()
    {
        var twice = new Workbook();
        twice.AddSheet("One");
        twice.AddSheet("ONE");
        var hidden = new Workbook();
        hidden.AddSheet("One").Visibility = SheetVisibility.Hidden;
        var chart = new Workbook();
        chart.AddSheet("One");
        chart.AddSheet("Chart").Kind = SheetKind.Chart;
        foreach (var workbook in new[] { new Workbook(), twice, hidden, chart })
        {
            Assert.Throws<ArgumentException>(() => XlsxFile.From(workbook));
            Assert.Empty(workbook.Unknown.Elements);
            Assert.True(workbook.Sheets.All(s => s.Unknown.Elements.Count == 0));
        }

        using var opened = XlsxFile.New("One");
        Assert.Throws<ArgumentException>(() => XlsxFile.From(opened.Workbook));
        var workbookOfAFile = _files.ReadText(Records).Workbook;
        using var file = XlsxFile.From(workbookOfAFile);
        Assert.Throws<ArgumentException>(() => XlsxFile.From(workbookOfAFile));
    }

    [Fact]
    public async Task ACsvSavedAsXlsxKeepsEveryValueAndType()
    {
        var import = _files.ReadText(Records);
        Assert.Equal(
            [ColumnType.Number, ColumnType.Text, ColumnType.Bool, ColumnType.Date, ColumnType.Date, ColumnType.Text],
            import.Columns.Select(c => c.Type));
        using var file = XlsxFile.From(import.Workbook);
        Assert.Same(import.Workbook, file.Workbook);
        Assert.False(file.Workbook.IsDirty || file.Workbook.Styles.IsDirty || file.Workbook.Sheets[0].IsDirty);

        var saved = await SavedPackage.SaveAsync(file);

        KeepForExcel("csv", saved.Bytes);
        saved.AssertHolds(file.Workbook);
        using var again = saved.Open();
        var (before, after) = (import.Workbook.Sheets[0].Cells, again.Workbook.Sheets[0].Cells);
        Assert.Equal((6, 6), (after.RowCount, import.Columns.Count));
        for (var row = 0; row < 6; row++)
        {
            for (var col = 0; col < 6; col++)
            {
                Assert.Equal(before.Get(row, col), after.Get(row, col));
                Assert.Equal(-1, after.Formula(row, col));
            }

            if (row > 0)
            {
                // Shown as they are written in the file, whatever the language.
                Assert.Equal(CsvFixture.Shown(import, row, 3), Shown(again.Workbook, row, 3));
                Assert.Equal(CsvFixture.Shown(import, row, 4), Shown(again.Workbook, row, 4));
            }
        }

        Assert.Equal(("2026-03-14", "14.03.2026"), (Shown(again.Workbook, 1, 3), Shown(again.Workbook, 1, 4)));
        Assert.Equal(2, again.Workbook.CompatibilityVersion);

        // Every entry says its width: what Excel does without one is not known.
        Assert.Equal([(3, 9.140625), (4, 9.140625)], again.Workbook.Sheets[0].Columns.Select(c => (c.Min, c.Width!.Value)));
        Assert.Equal(["cellStyleXfs", "cellXfs", "cellStyles"], saved.Children(StylesPart).Where(n => n.StartsWith("cell", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AConvertedWorkbookIsEditedAndSavedAgainAndAgain()
    {
        using var file = XlsxFile.From(_files.ReadText(Records).Workbook);
        var book = new EditBook(file.Workbook);
        var path = PathOf("book.xlsx");
        await file.SaveAsync(path, token: Token);

        Done(book.Editor.Enter(Nth(0), new CellRef(6, 0), "=SUM(A2:A6)", CultureInfo.InvariantCulture));
        Done(book.Editor.Enter(Nth(0), new CellRef(7, 0), "50%", CultureInfo.InvariantCulture));
        Done(book.Editor.Insert(Nth(0), Range("A1"), ShiftKind.InsertRows));
        book.Run();
        var report = await file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.Current), Token);

        var saved = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
        saved.AssertHolds(file.Workbook);
        KeepForExcel("csv-edited", saved.Bytes);
        Assert.False(report.FullCalcOnLoad);
        using var again = saved.Open();
        Assert.Equal(1_234_607.75, again.Workbook.Sheets[0].Cells.Get(7, 0).Number);
        Assert.Equal(("0%", "2026-03-14"), (CodeOf(again.Workbook, 8, 0), Shown(again.Workbook, 2, 3)));

        // The sheet is written from the model every time: the package behind it has none.
        saved = await SavedPackage.SaveAsync(file);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task SeveralSheetsKeepWhatTheListSaysOfThem()
    {
        var workbook = new Workbook { Date1904 = true };
        workbook.AddSheet("a & b").SetValue(default, CellValue.Num(1));
        var hidden = workbook.AddSheet("_x0041_");
        hidden.Visibility = SheetVisibility.VeryHidden;
        hidden.Hyperlinks.Add(new Hyperlink(Range("A1"), "https://example.com/", null, null, null));
        workbook.AddSheet("c").SetValue(default, CellValue.Str("x"));
        workbook.ActiveSheet = Nth(2);
        workbook.Names.Add(new DefinedName("n", Nth(0), "c!$A$1", false, []));

        using var file = XlsxFile.From(workbook);
        var saved = await SavedPackage.SaveAsync(file);

        saved.AssertHolds(workbook);
        KeepForExcel("three-sheets", saved.Bytes);
        using var again = saved.Open();
        Assert.Equal(["a & b", "_x0041_", "c"], again.Workbook.Sheets.Select(s => s.Name));
        Assert.Equal((Nth(2), true, 0), (again.Workbook.ActiveSheet, again.Workbook.Date1904, again.Workbook.CompatibilityVersion));
    }

    [Fact]
    public async Task ATruncatedWorkbookIsStillRefused()
    {
        var import = _files.ReadText("h\n1\n2\n3\n", new CsvOptions(MaxRows: 3));
        Assert.True(import.Workbook.IsTruncated);
        using var file = XlsxFile.From(import.Workbook);

        await Assert.ThrowsAsync<InvalidOperationException>(() => file.SaveAsync(PathOf("book.xlsx"), token: Token));
        Assert.Empty(Directory.GetFileSystemEntries(_folder.Path));
    }

    // The package behind it has an empty sheet, which would be saved without a word.
    [Fact]
    public async Task ACsvOfWhichOnlyTheFirstRowsAreReadIsRefused()
    {
        var text = "h\n" + string.Concat(Enumerable.Range(1, 5_000).Select(i => $"{i}\n"));
        using var csv = CsvFile.Open(_files.Write(text), new CsvOptions(FirstRows: 10, ChunkBytes: 64));
        var first = csv.ReadFirstScreen();
        Assert.False(first.Complete);
        using var file = XlsxFile.From(first.Workbook);

        await Assert.ThrowsAsync<InvalidOperationException>(() => file.SaveAsync(PathOf("book.xlsx"), token: Token));
        Assert.Empty(Directory.GetFileSystemEntries(_folder.Path));
    }

    [Theory]
    [InlineData("data.csv", Records)]
    [InlineData("data.xlsx", Records)]
    [InlineData("header.csv", "PK,name\n1,x\n")]
    [InlineData("one.txt", "1")]
    public async Task ASaveOverTheTextFileLeavesIt(string name, string text)
    {
        var path = PathOf(name);
        await File.WriteAllTextAsync(path, text, Token);
        var before = await File.ReadAllBytesAsync(path, Token);
        using var file = XlsxFile.From(CsvFixture.Read(path).Workbook);
        using var made = XlsxFile.New("Sheet1");

        foreach (var each in new[] { file, made })
        {
            var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => each.SaveAsync(path, new XlsxSaveOptions(OverwriteChangedOriginal: true), Token));
            Assert.Equal((XlsxSaveProblem.TargetIsNoWorkbook, string.Empty), (failure.Problem, failure.PartName));
            Assert.Equal(before, await File.ReadAllBytesAsync(path, Token));
            Assert.Equal([path], Directory.GetFileSystemEntries(_folder.Path));
        }

        // Under another name the same workbook is saved.
        await file.SaveAsync(PathOf("other.xlsx"), token: Token);
        new SavedPackage(await File.ReadAllBytesAsync(PathOf("other.xlsx"), Token)).AssertHolds(file.Workbook);
    }

    private XlsxFile Made(bool isConverted) => isConverted ? XlsxFile.From(_files.ReadText(Records).Workbook) : XlsxFile.New("Sheet1");

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheFirstSaveMakesTheTargetTheOpenedFile(bool isConverted, bool isGone)
    {
        using var file = Made(isConverted);
        var (workbook, path) = (file.Workbook, PathOf("book.xlsx"));
        workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        await file.SaveAsync(path, token: Token);

        Assert.Same(workbook, file.Workbook);
        Assert.Equal((path, FileStamp.Of(path)), (file.Path, file.Stamp));
        Assert.False(workbook.IsDirty || workbook.Styles.IsDirty || workbook.Sheets[0].IsDirty || workbook.ChangedCells);

        // Another program changes or removes it.
        var other = new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>77</v></c></row>").Build();
        File.Delete(path);
        if (!isGone)
        {
            await File.WriteAllBytesAsync(path, other, Token);
        }

        workbook.Sheets[0].SetValue(default, CellValue.Num(6));
        var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(path, token: Token));

        Assert.Equal(SaveFailureReason.OriginalChanged, failure.Reason);
        Assert.Equal(isGone ? [] : [path], Directory.GetFileSystemEntries(_folder.Path));
        Assert.True(isGone || (await File.ReadAllBytesAsync(path, Token)).AsSpan().SequenceEqual(other));
        Assert.True(workbook.Sheets[0].IsDirty);

        await file.SaveAsync(path, new XlsxSaveOptions(OverwriteChangedOriginal: true), Token);
        new SavedPackage(await File.ReadAllBytesAsync(path, Token)).AssertHolds(workbook);
        Assert.Equal((false, FileStamp.Of(path)), (workbook.Sheets[0].IsDirty, file.Stamp));
    }

    [Fact]
    public async Task TheSavesAfterTheFirstWriteOnlyWhatChanged()
    {
        var workbook = new Workbook();
        workbook.AddSheet("One").SetValue(default, CellValue.Num(1));
        workbook.AddSheet("Two").SetValue(default, CellValue.Str("two"));
        workbook.Sheets[1].Hyperlinks.Add(new Hyperlink(Range("A1"), "https://example.com/", null, null, null));
        using var file = XlsxFile.From(workbook);
        var book = new EditBook(workbook);
        var path = PathOf("book.xlsx");
        await file.SaveAsync(path, token: Token);
        var first = await File.ReadAllBytesAsync(path, Token);

        Done(book.Editor.Enter(Nth(0), new CellRef(1, 0), "2", CultureInfo.InvariantCulture));
        var report = await file.SaveAsync(path, token: Token);

        var saved = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
        Assert.Equal([SheetPart], report.Rewritten);
        Assert.Equal([SheetPart], saved.ChangedSince(first));
        saved.AssertHolds(workbook);
        Assert.Empty((await file.SaveAsync(path, token: Token)).Rewritten);

        // Undone behind the save, it is a change again. The first style and a second link come in the same way.
        Done(book.Editor.Undo());
        Done(book.Editor.Enter(Nth(1), new CellRef(1, 0), "50%", CultureInfo.InvariantCulture));
        workbook.Sheets[1].Hyperlinks.Add(new Hyperlink(Range("A2"), "https://example.com/2", null, null, null));
        await file.SaveAsync(path, token: Token);
        saved = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
        saved.AssertHolds(workbook);
        using var again = saved.Open();
        Assert.Equal(["https://example.com/", "https://example.com/2"], again.Workbook.Sheets[1].Hyperlinks.Select(h => h.Target));

        // And what is written then is checked as every save is.
        var before = await File.ReadAllBytesAsync(path, Token);
        workbook.Sheets[0].SetValue(default, CellValue.Num(1234));
        file.WrapPartWrite = (name, stream) => name != SheetPart ? stream : new Rewriting(stream, bytes =>
            Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("1234", "1235", StringComparison.Ordinal)));
        Assert.Equal(XlsxSaveProblem.ModelNotReadable, (await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(path, token: Token))).Problem);
        Assert.Equal(before, await File.ReadAllBytesAsync(path, Token));
        Assert.True(workbook.Sheets[0].IsDirty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFirstSaveThatFailsLeavesTheWorkbookWithoutAFile(bool isConverted)
    {
        using var file = Made(isConverted);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        file.BeforeReplace = _ => throw new IOException("disk");

        await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(PathOf("one.xlsx"), token: Token));

        Assert.Equal((null, null, true), (file.Path, file.Stamp, file.Workbook.Sheets[0].IsDirty));
        file.BeforeReplace = null;
        await file.SaveAsync(PathOf("two.xlsx"), token: Token);
        Assert.Equal(PathOf("two.xlsx"), file.Path);
        new SavedPackage(await File.ReadAllBytesAsync(PathOf("two.xlsx"), Token)).AssertHolds(file.Workbook);

        // Any other place is one to save a copy to, as for an opened file.
        await file.SaveAsync(PathOf("one.xlsx"), token: Token);
        Assert.Equal(PathOf("two.xlsx"), file.Path);
    }

    // Neither the saved workbook nor the same one opened again knows that it came from the text file.
    [Fact]
    public async Task TheTextFileIsLeftAfterTheWorkbookWasSavedElsewhereToo()
    {
        var (csv, book, alias) = (PathOf("data.csv"), PathOf("book.xlsx"), PathOf("alias.xlsx"));
        await File.WriteAllTextAsync(csv, Records, Token);
        FileLinks.LinkFile(alias, csv);
        var before = await File.ReadAllBytesAsync(csv, Token);
        using var file = XlsxFile.From(CsvFixture.Read(csv).Workbook);
        await file.SaveAsync(book, token: Token);
        using var opened = XlsxFile.Open(book);
        using var inMemory = XlsxFile.Open(await File.ReadAllBytesAsync(book, Token));

        foreach (var each in new[] { file, opened, inMemory })
        {
            foreach (var path in new[] { csv, alias })
            {
                var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => each.SaveAsync(path, new XlsxSaveOptions(OverwriteChangedOriginal: true), Token));
                Assert.Equal(XlsxSaveProblem.TargetIsNoWorkbook, failure.Problem);
                Assert.Equal(before, await File.ReadAllBytesAsync(path, Token));
            }
        }

        Assert.Equal((book, book), (file.Path, opened.Path));
        await file.SaveAsync(book, token: Token);
    }

    // An import changes the types of its columns without a mark, which nobody would miss as long as every save writes everything.
    [Fact]
    public async Task ATypeOfAColumnThatIsChangedAfterTheSaveIsSaved()
    {
        var import = _files.ReadText("n,d,\n1.5,2026-03-14,\n2,2026-03-15,\n");
        using var file = XlsxFile.From(import.Workbook);
        var path = PathOf("book.xlsx");
        await file.SaveAsync(path, token: Token);

        import = ColumnTypes.Set(import, 0, ColumnType.Text, Token).Import;
        Assert.True(file.Workbook.Sheets[0].IsDirty);
        await file.SaveAsync(path, token: Token);
        using (var again = new SavedPackage(await File.ReadAllBytesAsync(path, Token)).Open())
        {
            Assert.Equal(CellValue.Str("1.5"), again.Workbook.Sheets[0].Cells.Get(1, 0));
        }

        // A column without a cell has only its style.
        ColumnTypes.Set(import, 2, ColumnType.Date, Token);
        await file.SaveAsync(path, token: Token);
        new SavedPackage(await File.ReadAllBytesAsync(path, Token)).AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ATextFileThatAppearsDuringTheSaveIsLeftToo()
    {
        var path = PathOf("book.xlsx");
        using var file = XlsxFile.New("Sheet1");
        file.BeforeReplace = _ => File.WriteAllText(path, "a,b");

        await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(path, token: Token));

        Assert.Equal("a,b", await File.ReadAllTextAsync(path, Token));
        Assert.Equal([path], Directory.GetFileSystemEntries(_folder.Path));
    }

    [Fact]
    public async Task ANewWorkbookTakesThePlaceOfAWorkbookAndOfAnEmptyFile()
    {
        using var file = XlsxFile.New("Sheet1");
        await File.WriteAllBytesAsync(PathOf("empty.xlsx"), [], Token);
        await File.WriteAllBytesAsync(PathOf("old.xlsx"), new XlsxBuilder().Sheet().Build(), Token);

        foreach (var name in new[] { "empty.xlsx", "old.xlsx" })
        {
            await file.SaveAsync(PathOf(name), token: Token);
            new SavedPackage(await File.ReadAllBytesAsync(PathOf(name), Token)).AssertHolds(file.Workbook);
        }
    }

    [Fact]
    public async Task AStyleAddedToAFileWithoutStylesIsSaved()
    {
        var bytes = new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Sheet().Build();
        var path = PathOf("book.xlsx");
        await File.WriteAllBytesAsync(path, bytes, Token);
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Enter(Nth(0), new CellRef(0, 1), "50%", CultureInfo.InvariantCulture));
        var report = await file.SaveAsync(path, token: Token);

        var saved = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
        KeepForExcel("first-style", saved.Bytes);
        Assert.Equal([ContentTypes, WorkbookRelationships, WorkbookPart, SheetPart, StylesPart], saved.ChangedSince(bytes).Order(StringComparer.Ordinal).OrderBy(n => n == StylesPart));
        Assert.Contains(StylesPart, report.Rewritten);
        saved.AssertHolds(file.Workbook);
        using (var again = saved.Open())
        {
            Assert.Equal(("0%", "General"), (CodeOf(again.Workbook, 0, 1), CodeOf(again.Workbook, 0, 0)));
            Assert.Equal((1, 2, 1, 2), (again.Workbook.Styles.Fonts.Count, again.Workbook.Styles.Fills.Count, again.Workbook.Styles.Borders.Count, again.Workbook.Styles.CellFormats.Count));
        }

        // The file is the opened one now and has its styles, so the next save finds them.
        Done(book.Editor.Enter(Nth(0), new CellRef(0, 2), "1,5", CultureInfo.GetCultureInfo("de-DE")));
        Done(book.Editor.Enter(Nth(0), new CellRef(0, 3), "2:30", CultureInfo.InvariantCulture));
        await file.SaveAsync(path, token: Token);
        saved = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
        saved.AssertHolds(file.Workbook);
        Assert.Single(saved.Names, StylesPart);
        Assert.Single(saved.Load(WorkbookRelationships).DocumentElement!.ChildNodes.OfType<XmlElement>(), e => e.GetAttribute("Type").EndsWith("/styles", StringComparison.Ordinal));
    }

    // The entry of the usual name, and a type for the next one, are there and mean nothing; and the calculation chain goes in the same save.
    [Fact]
    public async Task TheFirstStylesFindANameOfTheirOwn()
    {
        const string ChainType = "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml";
        var bytes = new XlsxBuilder()
            .Sheet("<row r=\"1\"><c r=\"A1\"><f>1+1</f><v>2</v></c></row>")
            .Part("xl/calcChain.xml", $"<calcChain xmlns=\"{XlsxBuilder.Main}\"><c r=\"A1\" i=\"1\"/></calcChain>", ChainType, WorkbookPart, XlsxBuilder.Rel + "/calcChain")
            .Part("xl/Styles.xml", "<x/>", "application/xml")
            .Build();
        using var file = XlsxFile.Open(bytes);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Enter(Nth(0), default, "50%", CultureInfo.InvariantCulture));
        var saved = await SavedPackage.SaveAsync(file);

        Assert.Contains("xl/styles1.xml", saved.Names);
        Assert.DoesNotContain("xl/calcChain.xml", saved.Names);
        Assert.Equal("<x/>", saved.Text("xl/Styles.xml"));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task AFileWithoutStylesGetsNoneFromASaveOfEverything()
    {
        var bytes = new XlsxBuilder().Sheet().Build();
        using var file = XlsxFile.Open(bytes);

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        Assert.DoesNotContain(StylesPart, saved.Names);
    }

    // Whatever goes wrong in a part of the new package, no file comes of it.
    [Theory]
    [InlineData(StylesPart, "yyyy-mm-dd", "yyyy-dd-mm", XlsxSaveProblem.ModelNotReadable)]
    [InlineData(StylesPart, "</styleSheet>", "", XlsxSaveProblem.ModelNotReadable)]
    [InlineData(WorkbookPart, "Sheet1", "Sheet2", XlsxSaveProblem.ModelNotReadable)]
    [InlineData(WorkbookPart, "setVersion=\"2\"", "setVersion=\"1\"", XlsxSaveProblem.ModelNotReadable)]
    [InlineData(SheetPart, "geheim", "Geheim", XlsxSaveProblem.ModelNotReadable)]
    [InlineData(WorkbookRelationships, "Target=\"styles.xml\"", "Target=\"worksheets/sheet1.xml\"", XlsxSaveProblem.PartsChanged)]
    [InlineData(WorkbookRelationships, "/styles\"", "/theme\"", XlsxSaveProblem.PartsChanged)]
    [InlineData(WorkbookRelationships, "</Relationships>", "<Relationship Id=\"rId9\" Type=\"urn:x\" Target=\"styles.xml\"/></Relationships>", XlsxSaveProblem.PartsChanged)]
    [InlineData(ContentTypes, "spreadsheetml.styles+xml", "spreadsheetml.theme+xml", XlsxSaveProblem.PartsChanged)]
    [InlineData(ContentTypes, "</Types>", "<Default Extension=\"x\" ContentType=\"y\"/></Types>", XlsxSaveProblem.PartsChanged)]
    public async Task ADamagedPartOfANewPackageIsFound(string part, string from, string to, XlsxSaveProblem problem)
    {
        using var file = XlsxFile.From(_files.ReadText("a,b\ngeheim,2026-03-14\n").Workbook);
        file.WrapPartWrite = (name, stream) => name != part ? stream : new Rewriting(stream, bytes =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            Assert.Contains(from, text, StringComparison.Ordinal);
            return Encoding.UTF8.GetBytes(text.Replace(from, to, StringComparison.Ordinal));
        });

        var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(PathOf("book.xlsx"), token: Token));

        Assert.Equal(problem, failure.Problem);
        Assert.DoesNotContain(Secret, failure.ToString(), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(_folder.Path));

        // And without the damage it is saved.
        file.WrapPartWrite = null;
        (await SavedPackage.SaveAsync(file)).AssertHolds(file.Workbook);
    }

    private static string CodeOf(Workbook workbook, int row, int col)
    {
        var id = workbook.Styles.CellFormats[workbook.Sheets[0].Cells.Style(row, col)].NumberFormatId;
        return workbook.Styles.NumberFormats.GetValueOrDefault(id) ?? BuiltInFormats.CodeOf(id, CultureInfo.InvariantCulture)!;
    }

    private static string Shown(Workbook workbook, int row, int col) =>
        NumberFormat.Parse(CodeOf(workbook, row, col)).Format(workbook.Sheets[0].Cells.Get(row, col), new FormatContext(false, CultureInfo.GetCultureInfo("fr-FR"))).Text;
}
