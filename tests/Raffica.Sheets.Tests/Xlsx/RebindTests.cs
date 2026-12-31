using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>A save under another name makes the file with that name the opened one (<see cref="SaveBinding.Target"/>).</summary>
public sealed class RebindTests : IDisposable
{
    private static readonly XlsxSaveOptions s_saveAs = new(Binding: SaveBinding.Target);

    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string First => Path.Combine(_folder.Path, "first.xlsx");

    private string Second => Path.Combine(_folder.Path, "second.xlsx");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task SaveAsMakesTheNewFileTheOpenedOne()
    {
        using var file = OpenFirst();
        var before = await File.ReadAllBytesAsync(First, Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        await file.SaveAsync(Second, s_saveAs, Token);

        Assert.Equal((Second, FileStamp.Of(Second)), (file.Path, file.Stamp));
        Assert.False(file.Workbook.IsDirty || file.Workbook.Sheets[0].IsDirty || file.Workbook.ChangedCells);
        Assert.Equal(before, await File.ReadAllBytesAsync(First, Token));

        // A plain save goes there from now on and writes only what changed since.
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(6));
        var report = await file.SaveAsync(Second, token: Token);
        Assert.Contains(FullWorkbook.Sheet, report.Rewritten);
        Assert.Empty((await file.SaveAsync(Second, token: Token)).Rewritten);
        new SavedPackage(await File.ReadAllBytesAsync(Second, Token)).AssertHolds(file.Workbook);

        // The first file is one that the user has left. It is replaced after a question only.
        await AssertAsks(file, First);
        Assert.Equal(before, await File.ReadAllBytesAsync(First, Token));
        await file.SaveAsync(First, new XlsxSaveOptions(OverwriteChangedOriginal: true), Token);
        Assert.Equal(Second, file.Path);
        new SavedPackage(await File.ReadAllBytesAsync(First, Token)).AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task SaveAsOverTheFirstFileAgainGoesBackToIt()
    {
        using var file = OpenFirst();
        await file.SaveAsync(Second, s_saveAs, Token);
        await AssertAsks(file, First, s_saveAs);
        Assert.Equal(Second, file.Path);

        await file.SaveAsync(First, s_saveAs with { OverwriteChangedOriginal = true }, Token);

        Assert.Equal((First, FileStamp.Of(First)), (file.Path, file.Stamp));
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(7));
        await file.SaveAsync(First, token: Token);
        await AssertAsks(file, Second);

        // Without the file there is nothing to ask about.
        File.Delete(Second);
        await file.SaveAsync(Second, token: Token);
        new SavedPackage(await File.ReadAllBytesAsync(Second, Token)).AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task AChangeOfTheNewFileByAnotherProgramIsAsked()
    {
        using var file = OpenFirst();
        await file.SaveAsync(Second, s_saveAs, Token);
        await File.WriteAllBytesAsync(First, "other"u8.ToArray(), Token);
        await file.SaveAsync(Second, token: Token);

        await File.WriteAllBytesAsync(Second, "other"u8.ToArray(), Token);

        await AssertAsks(file, Second);
    }

    [Fact]
    public async Task SaveAsUnderTheSameNameStaysThere()
    {
        using var file = OpenFirst();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        await file.SaveAsync(First, s_saveAs, Token);
        await file.SaveAsync(First, s_saveAs, Token);

        Assert.Equal((First, FileStamp.Of(First)), (file.Path, file.Stamp));
        Assert.False(file.Workbook.Sheets[0].IsDirty);
    }

    [Fact]
    public async Task SaveAsKeepsPartsOfSheetsThatWereNotRead()
    {
        var bytes = FullWorkbook.Builder().Build();
        await File.WriteAllBytesAsync(First, bytes, Token);
        using var file = XlsxFile.Open(First);
        file.ReadSheet(file.Workbook.Sheets[0], Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        Assert.False(file.Workbook.Sheets[1].IsLoaded);

        await file.SaveAsync(Second, s_saveAs, Token);

        const string sheetTwo = "xl/worksheets/sheet2.xml";
        var original = new SavedPackage(bytes);
        Assert.Equal(original[sheetTwo], new SavedPackage(await File.ReadAllBytesAsync(Second, Token))[sheetTwo]);

        // It is read from what was opened first, whatever has become of that file.
        File.Delete(First);
        file.ReadAll(Token);
        Assert.True(file.IsComplete);
        file.Workbook.Sheets[1].SetValue(new CellRef(9, 9), CellValue.Num(8));
        await file.SaveAsync(Second, token: Token);
        var saved = new SavedPackage(await File.ReadAllBytesAsync(Second, Token));
        saved.AssertHolds(file.Workbook);
        using var expected = XlsxFile.Open(bytes);
        expected.ReadAll(Token);
        expected.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        expected.Workbook.Sheets[1].SetValue(new CellRef(9, 9), CellValue.Num(8));
        Editing.SavedBook.AssertSame(expected.Workbook, file.Workbook, "both saves");
    }

    [Fact]
    public async Task ASaveAsThatFailsLeavesTheFirstFileOpen()
    {
        using var file = OpenFirst();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        file.WrapPartWrite = (_, _) => throw new IOException("full");

        await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(Second, s_saveAs, Token));

        Assert.Equal((First, FileStamp.Of(First)), (file.Path, file.Stamp));
        Assert.True(file.Workbook.Sheets[0].IsDirty);
        Assert.False(File.Exists(Second));
        file.WrapPartWrite = null;
        await file.SaveAsync(First, token: Token);
        await file.SaveAsync(Second, token: Token);
    }

    [Fact]
    public async Task ASaveAsToAnotherHardLinkAsksForTheNameThatWasLeft()
    {
        using var file = OpenFirst();
        FileLinks.LinkFile(Second, First);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        await file.SaveAsync(Second, s_saveAs, Token);

        Assert.Equal((Second, FileStamp.Of(Second)), (file.Path, file.Stamp));
        await AssertAsks(file, First);
    }

    [Theory]
    [InlineData(SaveBinding.Target)]
    [InlineData(SaveBinding.WhenOpened)]
    public async Task ATargetThatMustNotExistIsNeverReplaced(SaveBinding binding)
    {
        var options = new XlsxSaveOptions(Binding: binding, TargetMustNotExist: true);
        using var file = OpenFirst();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        var other = FullWorkbook.Builder().Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>").Build();

        // It is there before the save, or comes when the new file is written already.
        await File.WriteAllBytesAsync(Second, other, Token);
        await AssertRefuses();
        File.Delete(Second);
        file.BeforeReplace = _ => File.WriteAllBytes(Second, other);
        await AssertRefuses();

        Assert.Equal([First, Second], Directory.GetFiles(_folder.Path).Order(StringComparer.Ordinal));
        Assert.Equal((First, FileStamp.Of(First)), (file.Path, file.Stamp));
        Assert.True(file.Workbook.Sheets[0].IsDirty);
        File.Delete(Second);
        file.BeforeReplace = null;
        await file.SaveAsync(Second, options, Token);
        Assert.Equal(binding == SaveBinding.Target ? Second : First, file.Path);
        new SavedPackage(await File.ReadAllBytesAsync(Second, Token)).AssertHolds(file.Workbook);

        async Task AssertRefuses()
        {
            Assert.Equal(SaveFailureReason.TargetExists, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(Second, options, Token))).Reason);
            Assert.Equal(other, await File.ReadAllBytesAsync(Second, Token));
        }
    }

    [Fact]
    public async Task TheOpenedFileIsWrittenAgainWhenItIsGoneAndMustNotExist()
    {
        var options = s_saveAs with { TargetMustNotExist = true };
        using var file = OpenFirst();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        Assert.Equal(SaveFailureReason.TargetExists, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(First, options, Token))).Reason);
        File.Delete(First);

        await file.SaveAsync(First, options, Token);

        Assert.Equal((First, FileStamp.Of(First)), (file.Path, file.Stamp));
        new SavedPackage(await File.ReadAllBytesAsync(First, Token)).AssertHolds(file.Workbook);
        await file.SaveAsync(First, token: Token);
    }

    [Theory]
    [InlineData("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml", PackageKind.Workbook)]
    [InlineData("application/vnd.ms-excel.sheet.macroEnabled.main+xml", PackageKind.MacroWorkbook)]
    [InlineData("application/vnd.ms-excel.sheet.macroenabled.main+xml", PackageKind.MacroWorkbook)]
    [InlineData("application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml", PackageKind.Template)]
    [InlineData("application/vnd.ms-excel.template.macroEnabled.main+xml", PackageKind.MacroTemplate)]
    [InlineData("application/vnd.ms-excel.addin.macroEnabled.main+xml", PackageKind.AddIn)]
    [InlineData("application/x-unknown", PackageKind.Other)]
    public async Task TheKindOfAFileIsWhatItSaysAndNoSaveChangesIt(string type, PackageKind kind)
    {
        await File.WriteAllBytesAsync(First, FullWorkbook.Builder().Type(type).Build(), Token);
        using var file = XlsxFile.Open(First);
        Assert.Equal(kind, file.Kind);
        file.ReadAll(Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        await file.SaveAsync(Second, s_saveAs, Token);
        Assert.Equal(kind, file.Kind);
        using var saved = XlsxFile.Open(Second);
        Assert.Equal(kind, saved.Kind);
    }

    [Fact]
    public void ANewWorkbookIsAnOrdinaryOne()
    {
        using var file = XlsxFile.From(NewBook());
        Assert.Equal(PackageKind.Workbook, file.Kind);

        static Workbook NewBook()
        {
            var workbook = new Workbook();
            workbook.AddSheet("Sheet1");
            return workbook;
        }
    }

    private static async Task AssertAsks(XlsxFile file, string path, XlsxSaveOptions? options = null)
    {
        var before = await File.ReadAllBytesAsync(path, Token);
        Assert.Equal(SaveFailureReason.OriginalChanged, (await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(path, options, Token))).Reason);
        Assert.Equal(before, await File.ReadAllBytesAsync(path, Token));
    }

    private XlsxFile OpenFirst()
    {
        File.WriteAllBytes(First, FullWorkbook.Builder().Build());
        var file = XlsxFile.Open(First);
        file.ReadAll(Token);
        return file;
    }
}
