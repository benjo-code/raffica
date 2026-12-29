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
