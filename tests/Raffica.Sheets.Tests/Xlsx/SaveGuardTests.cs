using System.IO.Compression;
using System.Text;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>A save never replaces a file by a damaged one, and never a file another program changed.</summary>
public sealed class SaveGuardTests : IDisposable
{
    private const string SheetOne = FullWorkbook.Sheet;
    private const string SheetTwo = "xl/worksheets/sheet2.xml";
    private const string SheetRelationships = "xl/worksheets/_rels/sheet1.xml.rels";
    private const string WorkbookRelationships = "xl/_rels/workbook.xml.rels";
    private const string ContentTypes = "[Content_Types].xml";
    private const string Secret = "geheim";

    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string BookPath => Path.Combine(_folder.Path, "book.xlsx");

    public void Dispose() => _folder.Dispose();

    private XlsxFile OpenBook(byte[]? bytes = null)
    {
        File.WriteAllBytes(BookPath, bytes ?? FullWorkbook.Builder().Build());
        var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        return file;
    }

    private static CellRange Range(string a1) => CellRange.TryParse(a1, out var range) ? range : throw new ArgumentException(a1);

    /// <summary>Makes the next saves write something else into an entry.</summary>
    private static void Damage(XlsxFile file, string entry, Func<string, string> change)
    {
        var isDone = false;
        file.WrapPartWrite = (name, stream) => name != entry ? stream : new Rewriting(stream, bytes =>
        {
            var before = Encoding.Latin1.GetString(bytes);
            var after = change(before);
            Assert.NotEqual(before, after);
            isDone = true;
            return Encoding.Latin1.GetBytes(after);
        });
        file.AfterPackageWritten = _ => Assert.True(isDone, "The entry was not written.");
    }

    /// <summary>Saves over the opened file and checks that the guard stops it and nothing is left of it.</summary>
    private async Task AssertStopped(XlsxFile file, XlsxSaveProblem problem, string part, XlsxSaveOptions? options = null)
    {
        var before = await File.ReadAllBytesAsync(BookPath, Token);

        var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(BookPath, options, Token));

        Assert.Equal((problem, part), (failure.Problem, failure.PartName));
        Assert.Null(failure.InnerException);
        Assert.DoesNotContain(Secret, failure.ToString(), StringComparison.Ordinal);
        await AssertUntouched(before);

        // Elsewhere it is no better.
        await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(Path.Combine(_folder.Path, "other.xlsx"), options, Token));
        await AssertUntouched(before);

        // And without the damage the same workbook can be saved.
        (file.WrapPartWrite, file.AfterPackageWritten) = (null, null);
        await file.SaveAsync(BookPath, options, Token);
        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);
    }

    private async Task AssertUntouched(byte[] before)
    {
        Assert.Equal(before, await File.ReadAllBytesAsync(BookPath, Token));
        Assert.Equal(["book.xlsx"], Directory.GetFileSystemEntries(_folder.Path).Select(p => Path.GetFileName(p)!));
    }

    [Theory]
    [InlineData("docProps/thumbnail.bin")]
    [InlineData("xl/sharedStrings.xml")]
    [InlineData(SheetTwo)]
    public async Task ACorruptedUntouchedPartStopsTheSave(string part)
    {
        using var file = OpenBook();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Str(Secret));
        Damage(file, part, text => text[..^1] + (char)(text[^1] ^ 1));

        await AssertStopped(file, XlsxSaveProblem.PartsChanged, part);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task AnUntouchedPartOfAnotherLengthStopsTheSave(int difference)
    {
        using var file = OpenBook();
        Damage(file, SheetTwo, text => difference < 0 ? text[..^1] : text + " ");

        await AssertStopped(file, XlsxSaveProblem.PartsChanged, SheetTwo);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADroppedRelationshipStopsTheSave(bool isRewritten)
    {
        using var file = OpenBook();
        if (isRewritten)
        {
            // A new address, so the part is written anew.
            file.Workbook.Sheets[0].Hyperlinks.Add(new Hyperlink(Range("B1"), "https://new.example/" + Secret, null, null, null));
        }

        Damage(file, SheetRelationships, text => Without(text, "/comments\""));

        await AssertStopped(file, XlsxSaveProblem.PartsChanged, SheetRelationships);
    }

    [Theory]
    [InlineData("Target=\"/xl/comments1.xml\"", "Target=\"/xl/comments2.xml\"")]
    [InlineData("</Relationships>", "<Relationship Id=\"rId99\" Type=\"urn:x\" Target=\"https://x.example/\" TargetMode=\"External\"/></Relationships>")]
    [InlineData("</Relationships>", "<Relationship Id=\"rId99\" Type=\"" + FullWorkbook.Rel + "/hyperlink\" Target=\"/xl/workbook.xml\"/></Relationships>")]
    [InlineData("</Relationships>", "<Relationship Id=\"rId1\" Type=\"" + FullWorkbook.Rel + "/hyperlink\" Target=\"https://x.example/\" TargetMode=\"External\"/></Relationships>")]
    public async Task ARewrittenRelationshipPartMayOnlyGainHyperlinks(string old, string replacement)
    {
        using var file = OpenBook();
        file.Workbook.Sheets[0].Hyperlinks.Add(new Hyperlink(Range("B1"), "https://new.example/", null, null, null));
        Damage(file, SheetRelationships, text => text.Replace(old, replacement, StringComparison.Ordinal));

        await AssertStopped(file, XlsxSaveProblem.PartsChanged, SheetRelationships);
    }

    [Theory]
    [InlineData(ContentTypes, "tables/table1.xml", true)]
    [InlineData(ContentTypes, "Extension=\"xml\"", true)]
    [InlineData(ContentTypes, "tables/table1.xml", false)]
    [InlineData(WorkbookRelationships, "/sheetMetadata\"", true)]
    [InlineData(WorkbookRelationships, "/sheetMetadata\"", false)]
    public async Task WithoutTheCalculationChainNothingElseIsGone(string part, string which, bool isDropped)
    {
        using var file = OpenBook();
        file.Workbook.Sheets[0].SetFormula(new CellRef(30, 0), "1+1");
        Damage(file, part, text => isDropped ? Without(text, which) : text.Replace("sheetMetadata", "sheetMetadatb", StringComparison.Ordinal).Replace("table+xml", "tablf+xml", StringComparison.Ordinal));

        await AssertStopped(file, XlsxSaveProblem.PartsChanged, part);
    }

    [Fact]
    public async Task AnotherRelationshipToTheRemovedChainStopsTheSave()
    {
        var bytes = FullWorkbook.Builder().Relationship(SheetTwo, "urn:x", "../calcChain.xml").Build();
        using var file = OpenBook(bytes);
        file.Workbook.Sheets[0].SetFormula(new CellRef(30, 0), "1+1");

        var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(BookPath, token: Token));

        Assert.Equal((XlsxSaveProblem.PartsChanged, "xl/worksheets/_rels/sheet2.xml.rels"), (failure.Problem, failure.PartName));
        await AssertUntouched(bytes);
    }

    [Fact]
    public async Task WhatWasWrongInTheOpenedFileDoesNotStopTheSave()
    {
        // A relationship into nothing, one that is no address, a broken relationship part and an entry without a content type: Excel files have the like.
        var bytes = FullWorkbook.Builder()
            .Relationship(SheetTwo, "urn:x", "../printerSettings/gone.bin")
            .Relationship(SheetTwo, "urn:x", "#Second!A1")
            .Relationship(SheetTwo, "urn:x", "http://[")
            .Entry("xl/drawings/_rels/drawing1.xml.rels", "<broken"u8.ToArray())
            .Entry("xl/untyped.dat", [1])
            .Entry("xl/empty/", [])
            .Build();
        using var file = OpenBook(bytes);
        file.Workbook.Sheets[0].SetFormula(new CellRef(30, 0), "1+1");
        file.Workbook.Sheets[1].Hyperlinks.Add(new Hyperlink(Range("B1"), "https://new.example/", null, null, null));

        await file.SaveAsync(BookPath, token: Token);

        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);
    }

    public static TheoryData<string, string, string> ModelDamages => new()
    {
        { SheetOne, "<v>-0.1</v>", "<v>-0.2</v>" },
        { SheetOne, "<v>1.2345678901234568E+20</v>", "<v>1.2345678901234567E+20</v>" },
        { SheetOne, "ref=\"G4:G9\"", "ref=\"G4:G8\"" },
        { SheetOne, "<row r=\"2000\" ht=\"5\"", "<row r=\"2000\" ht=\"6\"" },
        { SheetOne, "manualBreakCount=\"1\"", "manualBreakCount=\"2\"" },

        // A row that comes again behind its place replaces cells that were compared already.
        { SheetOne, "</sheetData>", "<row r=\"5000\"/><row r=\"1\"><c r=\"A1\"><v>7</v></c></row></sheetData>" },
        { SheetOne, "</worksheet>", string.Empty },
        { "xl/tables/table1.xml", "ref=\"K1:L4\"", "ref=\"K1:L5\"" },
        { "xl/workbook.xml", "!$C$1", "!$C$2" },
        { "xl/workbook.xml", "activeTab=\"1\"", "activeTab=\"2\"" },
        { "xl/styles.xml", "val=\"11\"", "val=\"12\"" },
        { "xl/styles.xml", "wrapText=\"1\"", "wrapText=\"0\"" },
    };

    [Theory]
    [MemberData(nameof(ModelDamages))]
    public async Task ASheetThatReadsBackDifferentlyStopsTheSave(string part, string old, string replacement)
    {
        using var file = OpenBook();
        var sheet = file.Workbook.Sheets[0];
        sheet.Tables[0] = sheet.Tables[0] with { HasTotals = true };
        sheet.SetValue(new CellRef(4999, 0), CellValue.Str(Secret));
        Damage(file, part, text => text.Replace(old, replacement, StringComparison.Ordinal));

        // A table part is read with its sheet.
        await AssertStopped(file, XlsxSaveProblem.ModelNotReadable, part.Contains("table1", StringComparison.Ordinal) ? SheetOne : part, new XlsxSaveOptions(RewriteAll: true));
    }

    [Theory]
    [InlineData("<v>3</v>", "<v>4</v>")]
    [InlineData("tabSelected=\"1\"", "tabSelected=\"0\"")]
    [InlineData("tabSelected=\"1\"", "tabSelected=\"true\"")]
    [InlineData("tabSelected=\"1\"", "tabSelected=\"1\" showZeros=\"0\"")]
    [InlineData("</worksheet>", "</worksheet> ")]
    public async Task ASheetThatIsOnlySelectedMayNotDifferInAnythingElse(string old, string replacement)
    {
        const string Third = "xl/worksheets/sheet3.xml";
        const string View = "<sheetViews><sheetView workbookViewId=\"0\"/></sheetViews>";
        var bytes = new XlsxBuilder().Sheet(before: View.Replace("<sheetView ", "<sheetView tabSelected=\"1\" ", StringComparison.Ordinal)).Sheet(before: View).Sheet("<row r=\"1\"><c r=\"A1\"><v>3</v></c></row>", before: View).Build();
        using var file = OpenBook(bytes);
        file.Workbook.ActiveSheet = 2;
        Damage(file, Third, text => text.Replace(old, replacement, StringComparison.Ordinal));

        await AssertStopped(file, XlsxSaveProblem.PartsChanged, Third);
    }

    [Fact]
    public async Task AMovedOrMissingEntryStopsTheSave()
    {
        using var file = OpenBook();
        file.AfterPackageWritten = path =>
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            zip.GetEntry("docProps/thumbnail.bin")!.Delete();
        };
        await AssertStopped(file, XlsxSaveProblem.PartsChanged, "docProps/thumbnail.bin");

        file.AfterPackageWritten = path =>
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            using var content = zip.CreateEntry("xl/more.xml").Open();
        };
        await AssertStopped(file, XlsxSaveProblem.PartsChanged, "xl/more.xml");

        file.AfterPackageWritten = path => File.WriteAllBytes(path, [1, 2, 3]);
        await AssertStopped(file, XlsxSaveProblem.PartsChanged, string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangedOriginalIsRefusedAndOverwrittenOnlyWhenAsked(bool isGone)
    {
        using var file = OpenBook();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        var other = "other"u8.ToArray();
        if (isGone)
        {
            File.Delete(BookPath);
        }
        else
        {
            await File.WriteAllBytesAsync(BookPath, other, Token);
        }

        var isWritten = false;
        file.AfterPackageWritten = _ => isWritten = true;
        var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token));

        Assert.Equal(SaveFailureReason.OriginalChanged, failure.Reason);
        Assert.False(isWritten);
        Assert.Equal(isGone ? [] : [BookPath], Directory.GetFileSystemEntries(_folder.Path));
        Assert.True(isGone || (await File.ReadAllBytesAsync(BookPath, Token)).AsSpan().SequenceEqual(other));

        await file.SaveAsync(BookPath, new XlsxSaveOptions(OverwriteChangedOriginal: true), Token);

        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);

        // It is the opened file again, so the next save needs no question.
        await file.SaveAsync(BookPath, token: Token);
    }

    [Fact]
    public async Task AnotherSpellingOfThePathIsTheOpenedFileToo()
    {
        using var elsewhere = new TempFolder();
        var link = Path.Combine(elsewhere.Path, "link");
        using var folder = FileLinks.LinkFolder(link, _folder.Path);
        List<string> spellings = [Path.Combine(link, "book.xlsx")];
        if (OperatingSystem.IsWindows())
        {
            spellings.Add(@"\\?\" + BookPath);
        }

        foreach (var spelling in spellings)
        {
            using var file = OpenBook();
            file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
            var other = "other"u8.ToArray();
            await File.WriteAllBytesAsync(BookPath, other, Token);

            var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(spelling, token: Token));

            Assert.Equal(SaveFailureReason.OriginalChanged, failure.Reason);
            await AssertUntouched(other);
            Assert.True(file.Workbook.Sheets[0].IsDirty);

            await file.SaveAsync(spelling, new XlsxSaveOptions(OverwriteChangedOriginal: true), Token);

            Assert.False(file.Workbook.Sheets[0].IsDirty);
            Assert.Equal(FileStamp.Of(BookPath), file.Stamp);
            Assert.Equal(BookPath, file.Path);
            new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);

            // Either name needs no question now, and both see a change.
            await file.SaveAsync(BookPath, token: Token);
            await file.SaveAsync(spelling, token: Token);
            await File.WriteAllBytesAsync(BookPath, other, Token);
            Assert.Equal(SaveFailureReason.OriginalChanged, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token))).Reason);
        }
    }

    [Fact]
    public async Task ASaveOverAnotherHardLinkOfTheOpenedFileMakesThatOneTheOpenedFile()
    {
        using var elsewhere = new TempFolder();
        using var file = OpenBook();
        var second = Path.Combine(elsewhere.Path, "second.xlsx");
        FileLinks.LinkFile(second, BookPath);
        var before = await File.ReadAllBytesAsync(BookPath, Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        await file.SaveAsync(second, token: Token);

        // Only the name that was saved to has the new file.
        await AssertUntouched(before);
        Assert.False(file.Workbook.Sheets[0].IsDirty);
        Assert.Equal((second, FileStamp.Of(second)), (file.Path, file.Stamp));
        await file.SaveAsync(second, token: Token);
        new SavedPackage(await File.ReadAllBytesAsync(second, Token)).AssertHolds(file.Workbook);

        await File.WriteAllBytesAsync(second, "other"u8.ToArray(), Token);
        Assert.Equal(SaveFailureReason.OriginalChanged, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(second, token: Token))).Reason);

        // The first name is another file now, as any other place is.
        await file.SaveAsync(BookPath, token: Token);
        Assert.Equal(second, file.Path);
        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task AnOriginalThatChangesDuringTheSaveIsRefusedToo()
    {
        using var file = OpenBook();
        var other = "other"u8.ToArray();
        file.BeforeReplace = _ => File.WriteAllBytes(BookPath, other);

        var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token));

        Assert.Equal(SaveFailureReason.OriginalChanged, failure.Reason);
        await AssertUntouched(other);
        await file.SaveAsync(BookPath, new XlsxSaveOptions(OverwriteChangedOriginal: true), Token);
        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ASaveToAnotherPathKeepsTheStampOfTheOriginal()
    {
        using var file = OpenBook();
        var stamp = file.Stamp;
        var copy = Path.Combine(_folder.Path, "copy.xlsx");
        await File.WriteAllBytesAsync(BookPath, "other"u8.ToArray(), Token);

        // Neither the changed original nor a file that is already there is a reason against another place.
        await file.SaveAsync(copy, token: Token);
        await file.SaveAsync(copy, token: Token);

        Assert.Equal(stamp, file.Stamp);
        Assert.Equal(SaveFailureReason.OriginalChanged, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token))).Reason);
    }

    [Fact]
    public async Task AFailedSaveLeavesTargetAndFolderUntouched()
    {
        using var file = OpenBook();
        var before = await File.ReadAllBytesAsync(BookPath, Token);
        var stamp = file.Stamp;
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        Action<string> fail = _ => throw new IOException("disk");

        file.AfterPackageWritten = fail;
        Assert.Equal(SaveFailureReason.WriteFailed, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token))).Reason);
        await AssertUntouched(before);

        (file.AfterPackageWritten, file.BeforeReplace) = (null, fail);
        await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token));
        await AssertUntouched(before);

        file.WrapPartWrite = (_, _) => throw new UnauthorizedAccessException();
        Assert.Equal(SaveFailureReason.NotWritable, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token))).Reason);
        await AssertUntouched(before);

        Assert.Equal(stamp, file.Stamp);
        Assert.True(file.Workbook.Sheets[0].IsDirty);
        Assert.False(file.Workbook.Calc.FullCalcOnLoad);
        (file.WrapPartWrite, file.BeforeReplace) = (null, null);
        await file.SaveAsync(BookPath, token: Token);
        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);
    }

    [Theory]
    [InlineData("part")]
    [InlineData("written")]
    [InlineData("checked")]
    public async Task ACancelledSaveLeavesNoTemporaryFile(string when)
    {
        using var file = OpenBook();
        var before = await File.ReadAllBytesAsync(BookPath, Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        using var source = new CancellationTokenSource();
        Stream Cancel(string name, Stream stream)
        {
            source.Cancel();
            return stream;
        }

        var isChecked = false;
        file.WrapPartWrite = when == "part" ? Cancel : null;
        file.AfterPackageWritten = when == "written" ? _ => source.Cancel() : null;
        file.BeforeReplace = _ =>
        {
            isChecked = true;
            source.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => file.SaveAsync(BookPath, token: source.Token));

        // The check itself is given up too.
        Assert.Equal(when == "checked", isChecked);
        await AssertUntouched(before);
        Assert.True(file.Workbook.Sheets[0].IsDirty);
    }

    [Fact]
    public async Task AReadOnlyTargetIsRefused()
    {
        using var file = OpenBook();
        var before = await File.ReadAllBytesAsync(BookPath, Token);
        File.SetAttributes(BookPath, FileAttributes.ReadOnly);
        var isWritten = false;
        file.AfterPackageWritten = _ => isWritten = true;
        try
        {
            var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(BookPath, token: Token));

            Assert.Equal(SaveFailureReason.NotWritable, failure.Reason);
            Assert.False(isWritten);
            await AssertUntouched(before);
        }
        finally
        {
            File.SetAttributes(BookPath, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task ASaveThroughALinkWritesTheTarget()
    {
        var link = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder.Path, "links")).FullName, "link.xlsx");
        await File.WriteAllBytesAsync(BookPath, FullWorkbook.Builder().Build(), Token);
        try
        {
            File.CreateSymbolicLink(link, BookPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"This account cannot create symbolic links here ({ex.GetType().Name}); on Windows that needs developer mode or administrator rights.");
        }

        using var file = XlsxFile.Open(link);
        file.ReadAll(Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        await file.SaveAsync(link, token: Token);

        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal(FileStamp.Of(BookPath), file.Stamp);
        Assert.False(file.Workbook.Sheets[0].IsDirty);
        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(file.Workbook);
        Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(link)!));

        // The name of the file itself means the same file, and a change behind the link is one of the opened file.
        await file.SaveAsync(BookPath, token: Token);
        await File.WriteAllBytesAsync(BookPath, [1], Token);
        Assert.Equal(SaveFailureReason.OriginalChanged, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(link, token: Token))).Reason);
    }

    [Fact]
    public async Task ASecondSaveStartsFromTheFirst()
    {
        using var file = OpenBook();
        file.Workbook.Sheets[0].SetValue(new CellRef(30, 0), CellValue.Num(5));
        await file.SaveAsync(BookPath, token: Token);
        var first = await File.ReadAllBytesAsync(BookPath, Token);

        file.Workbook.Sheets[1].SetValue(new CellRef(30, 0), CellValue.Num(6));
        var report = await file.SaveAsync(BookPath, token: Token);

        var saved = new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token));
        Assert.Equal([SheetTwo], report.Rewritten);
        Assert.Equal([SheetTwo], saved.ChangedSince(first));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public void TheCheckKeepsNoSecondSheetInMemory()
    {
        // 40 blocks of rows: what was compared is let go, so the size of the sheet does not matter.
        var expected = new Workbook();
        var sheet = expected.AddSheet("copy");
        for (var row = 0; row < 40 * 1024; row++)
        {
            sheet.SetFormula(new CellRef(row, 0), "B" + (row + 1) + "&\"" + new string('x', 200) + "\"");
            sheet.Cells.Fill(row, 1, CellKind.Number, row / 7d, 0, 0, -1);
        }

        var written = new Workbook();
        var copy = written.AddSheet("copy");
        copy.IsLoaded = false;
        var (next, most) = (0, 0);
        var differs = WorkbookComparer.SheetDiffers(expected, written, 0, stop =>
        {
            most = Math.Max(most, copy.Cells.CellsInRowOrder().Count());
            for (; next < Math.Min(stop, 40 * 1024); next++)
            {
                copy.Cells.Fill(next, 0, CellKind.Empty, 0, 0, 0, copy.Formulas.Add(new CellFormula(FormulaKind.Normal, sheet.FormulaText(new CellRef(next, 0))!, new CellRef(next, 0), null, [])));
                copy.Cells.Fill(next, 1, CellKind.Number, next / 7d, 0, 0, -1);
            }

            copy.IsLoaded = next == 40 * 1024;
        });

        Assert.False(differs);
        Assert.Equal((40 * 1024, 0), (next, most));
        Assert.Null(copy.Cells.UsedRange());
        Assert.All([0, 20_000, copy.Formulas.Count - 1], id => Assert.Null(copy.Formulas.At(id).Text));
    }

    // The first element that holds a text, taken out.
    private static string Without(string xml, string text)
    {
        var at = xml.IndexOf(text, StringComparison.Ordinal);
        var start = xml.LastIndexOf('<', at);
        return xml.Remove(start, xml.IndexOf('>', at) + 1 - start);
    }

    /// <summary>Collects what is written and passes something else on when it is closed.</summary>
    private sealed class Rewriting(Stream target, Func<byte[], byte[]> change) : MemoryStream
    {
        private bool _isClosed;

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_isClosed)
            {
                _isClosed = true;
                target.Write(change(ToArray()));
                target.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
