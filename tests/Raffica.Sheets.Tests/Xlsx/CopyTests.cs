using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>Copies of a workbook that is edited on while another thread writes them.</summary>
[Collection(WallClockGroup.Name)]
public sealed class CopyTests : IDisposable
{
    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string CopyPath => Path.Combine(_folder.Path, "copy.xlsx");

    private string BookPath => Path.Combine(_folder.Path, "book.xlsx");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void ACopyWrittenWhileCellsChangeHoldsTheFrozenState()
    {
        var problems = new ConcurrentBag<string>();
        var (copies, during, inserts) = (0, 0, 0);
        CorpusBooks.ForEach("copies", problems, (label, open, random) =>
        {
            using var folder = new TempFolder();
            using var file = open();
            using var twinFile = open();
            using var laterFile = open();
            var (book, twin, later) = (new EditBook(file.Workbook), new EditBook(twinFile.Workbook), new EditBook(laterFile.Workbook));
            CorpusBooks.Play(book, random, count: 6, twin, later);

            // An insert, whose notes, pictures and charts the copy has to follow from the parts of the file.
            Insert(book, twin, later);
            var frozen = file.Freeze();
            using var started = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            frozen.WrapPartWrite = (_, stream) =>
            {
                started.Set();
                Assert.True(goOn.Wait(TimeSpan.FromMinutes(2)));
                return stream;
            };

            // Before the copy begins, while it stands at its first entry, and while it runs.
            var made = CorpusBooks.Play(book, random, count: 8, later).Count;
            var path = Path.Combine(folder.Path, "copy.xlsx");
            var copy = XlsxFile.WriteCopyAsync(frozen, path, CancellationToken.None);
            var isStarted = WaitHandle.WaitAny([started.WaitHandle, ((IAsyncResult)copy).AsyncWaitHandle], TimeSpan.FromMinutes(2)) == 0;
            Assert.True(isStarted, copy.Exception?.ToString() ?? "The copy did not begin.");
            Interlocked.Add(ref inserts, Insert(book, later) ? 1 : 0);
            made += CorpusBooks.Play(book, random, count: 10, later).Count;
            goOn.Set();
            made += CorpusBooks.Play(book, random, count: int.MaxValue, later).Count;
            while (book.Editor.CanUndo)
            {
                EditBook.Done(book.Editor.Undo());
                EditBook.Done(later.Editor.Undo());
            }

            var length = copy.GetAwaiter().GetResult();
            book.Run();
            later.Run();

            Assert.Equal(new FileInfo(path).Length, length);
            Assert.Equal([path], Directory.GetFileSystemEntries(folder.Path));
            using var written = XlsxFile.Open(File.ReadAllBytes(path).AsMemory());
            written.ReadAll(CancellationToken.None);
            SavedBook.AssertSame(SavedBook.Of(twinFile), written.Workbook, label);

            // The copy has brought its own workbook into the form of the file, not the one that is edited.
            SavedBook.AssertSame(later.Workbook, book.Workbook, label + ", the edited one");
            CorpusBooks.AssertNoFailures(book, twin, later);
            Interlocked.Increment(ref copies);
            Interlocked.Add(ref during, made);
        });

        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems.Take(5)));
        TestContext.Current.TestOutputHelper?.WriteLine($"{copies} copies, {during} edits meanwhile, {inserts} inserts while a copy was written");
        Assert.True(copies > 30 && during > 1_000 && inserts > 15, $"{copies} copies, {during} edits, {inserts} inserts: too little was done.");

        static bool Insert(params EditBook[] books) =>
            Array.ConvertAll(books, each => each.Editor.Insert(0, new CellRange(new CellRef(1, 0), new CellRef(1, 0)), ShiftKind.InsertRows).IsDone).All(isDone => isDone);
    }

    [Fact]
    public async Task ACopyOfANewWorkbookIsNotItsFile()
    {
        using var file = XlsxFile.New("Sheet1");
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        await XlsxFile.WriteCopyAsync(file.Freeze(), CopyPath, Token);

        Assert.Equal((null, null), (file.Path, file.Stamp));
        Assert.True(file.Workbook.Sheets[0].IsDirty && file.Workbook.ChangedCells);
        new SavedPackage(await File.ReadAllBytesAsync(CopyPath, Token)).AssertHolds(WithFullCalc(file.Workbook));

        // Its first save is the one that gives it a file.
        await file.SaveAsync(BookPath, token: Token);
        Assert.Equal(BookPath, file.Path);
        Assert.False(file.Workbook.Sheets[0].IsDirty);
    }

    [Fact]
    public async Task ACopyOfAnOpenedFileMarksNothing()
    {
        await File.WriteAllBytesAsync(BookPath, ObjectBook.Build(), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);
        EditBook.Done(book.Editor.Insert(0, EditBook.Range("A1:A1"), ShiftKind.InsertRows));
        var (stamp, marks, reads) = (file.Stamp, book.Marks(), file.MovingPartsRead);

        for (var i = 0; i < 2; i++)
        {
            await XlsxFile.WriteCopyAsync(file.Freeze(), CopyPath, Token);
        }

        Assert.Equal((BookPath, stamp, marks, 1, reads), (file.Path, file.Stamp, book.Marks(), file.Workbook.Shifts.Count, file.MovingPartsRead));

        // The save has everything to do still, the notes and pictures that go with the cells included.
        var expected = await SavedPackage.SaveAsync(file);
        var copy = new SavedPackage(await File.ReadAllBytesAsync(CopyPath, Token));
        Assert.Equal(expected.Names, copy.Names);
        Assert.Equal(expected[ObjectBook.Comments], copy[ObjectBook.Comments]);
        Assert.Equal(expected[ObjectBook.Drawing], copy[ObjectBook.Drawing]);
        Assert.Equal(expected[ObjectBook.Chart], copy[ObjectBook.Chart]);
        await file.SaveAsync(BookPath, token: Token);
        Assert.Empty(file.Workbook.Shifts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACancelledCopyLeavesTheOldOne(bool isAtTheFirstEntry)
    {
        using var file = OpenBook();
        await XlsxFile.WriteCopyAsync(file.Freeze(), CopyPath, Token);
        var before = await File.ReadAllBytesAsync(CopyPath, Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        using var source = new CancellationTokenSource();
        var frozen = file.Freeze();
        var last = new SavedPackage(before).Names[^1];
        var isCancelled = false;
        frozen.WrapPartWrite = (name, stream) =>
        {
            if (isAtTheFirstEntry || name == last)
            {
                isCancelled = true;
                source.Cancel();
            }

            return stream;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => XlsxFile.WriteCopyAsync(frozen, CopyPath, source.Token));

        Assert.True(isCancelled);
        await AssertOnlyTheOldCopy(before);
        await XlsxFile.WriteCopyAsync(file.Freeze(), CopyPath, Token);
        Assert.NotEqual(before, await File.ReadAllBytesAsync(CopyPath, Token));
    }

    [Theory]
    [InlineData("disk")]
    [InlineData("sheet")]
    [InlineData("other")]
    public async Task ADamagedCopyLeavesTheOldOne(string what)
    {
        using var file = OpenBook();
        await XlsxFile.WriteCopyAsync(file.Freeze(), CopyPath, Token);
        var before = await File.ReadAllBytesAsync(CopyPath, Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        var frozen = file.Freeze();
        var entry = what == "other" ? "xl/worksheets/sheet2.xml" : FullWorkbook.Sheet;
        frozen.WrapPartWrite = (name, stream) => name != entry ? stream
            : what == "disk" ? throw new IOException("full")
            : new Rewriting(stream, bytes => what == "other" ? [.. bytes, (byte)' '] : bytes[..^12]);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => XlsxFile.WriteCopyAsync(frozen, CopyPath, Token));

        Assert.True(what == "disk" ? failure is SaveFailureException { Reason: SaveFailureReason.WriteFailed } : failure is XlsxSaveException { Problem: XlsxSaveProblem.PartsChanged or XlsxSaveProblem.ModelNotReadable }, failure.ToString());
        await AssertOnlyTheOldCopy(before);
    }

    // A workbook that was opened from its copy: the next copy takes the place of that file.
    [Fact]
    public async Task ACopyCanReplaceTheFileThatIsOpen()
    {
        using var file = OpenBook();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));

        var length = await XlsxFile.WriteCopyAsync(file.Freeze(), BookPath, Token);

        Assert.Equal(new FileInfo(BookPath).Length, length);
        new SavedPackage(await File.ReadAllBytesAsync(BookPath, Token)).AssertHolds(WithFullCalc(file.Workbook));
        Assert.True(file.Workbook.Sheets[0].IsDirty);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ANewCopyIsForTheUserAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no modes of files.");
        using var file = OpenBook();
        await XlsxFile.WriteCopyAsync(file.Freeze(), CopyPath, Token);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CopyPath));

        // One that is there keeps its own.
        const UnixFileMode Shared = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(CopyPath, Shared);
        await XlsxFile.WriteCopyAsync(file.Freeze(), CopyPath, Token);
        Assert.Equal(Shared, File.GetUnixFileMode(CopyPath));
    }

    [Fact]
    public async Task ACopyIsWrittenAfterTheFileWasSavedAndClosed()
    {
        var file = OpenBook();
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        var expected = WithFullCalc(file.Workbook.Freeze());
        var frozen = file.Freeze();
        await file.SaveAsync(BookPath, token: Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(6));
        await file.SaveAsync(BookPath, token: Token);
        file.Dispose();

        await XlsxFile.WriteCopyAsync(frozen, CopyPath, Token);

        new SavedPackage(await File.ReadAllBytesAsync(CopyPath, Token)).AssertHolds(expected);
    }

    // The file remembers which sheets were selected in it, and a save with another active sheet changes that.
    [Fact]
    public async Task ACopyHasTheSelectedSheetOfItsOwnMoment()
    {
        static string Views(string attributes) => $"<sheetViews><sheetView {attributes}workbookViewId=\"0\"/></sheetViews>";
        const string Row = "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>";
        await File.WriteAllBytesAsync(BookPath, new XlsxBuilder().Sheet(Row, before: Views("tabSelected=\"1\" ")).Sheet(Row, before: Views("")).Build(), Token);
        using var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        var expected = WithFullCalc(file.Workbook);
        var frozen = file.Freeze();
        file.Workbook.ActiveSheet = 1;
        await file.SaveAsync(BookPath, token: Token);

        await XlsxFile.WriteCopyAsync(frozen, CopyPath, Token);

        var copy = new SavedPackage(await File.ReadAllBytesAsync(CopyPath, Token));
        Assert.Contains("tabSelected=\"1\"", copy.Text("xl/worksheets/sheet1.xml"), StringComparison.Ordinal);
        copy.AssertHolds(expected);
    }

    [Fact]
    public async Task ASheetThatIsNotReadIsCopiedAsItIs()
    {
        var bytes = FullWorkbook.Builder().Build();
        using var file = XlsxFile.Open(bytes);
        file.ReadSheet(file.Workbook.Sheets[0], Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(5));
        var frozen = file.Freeze();
        file.ReadAll(Token);

        await XlsxFile.WriteCopyAsync(frozen, CopyPath, Token);

        var copy = new SavedPackage(await File.ReadAllBytesAsync(CopyPath, Token));
        Assert.DoesNotContain("xl/worksheets/sheet2.xml", copy.ChangedSince(bytes));
        copy.AssertHolds(WithFullCalc(file.Workbook));
    }

    [Fact]
    public async Task WhatCannotBeSavedIsNotFrozen()
    {
        var file = OpenBook();
        file.Workbook.IsTruncated = true;
        Assert.Throws<InvalidOperationException>(file.Freeze);
        file.Workbook.IsTruncated = false;
        var frozen = file.Freeze();
        file.Dispose();
        Assert.Throws<ObjectDisposedException>(file.Freeze);

        // Writing it brings it into the form of the file, so it is written once.
        await XlsxFile.WriteCopyAsync(frozen, CopyPath, Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => XlsxFile.WriteCopyAsync(frozen, CopyPath, Token));
    }

    private static Workbook WithFullCalc(Workbook workbook)
    {
        var expected = workbook.Freeze();
        expected.Calc = expected.Calc with { FullCalcOnLoad = true };
        return expected;
    }

    private async Task AssertOnlyTheOldCopy(byte[] before)
    {
        Assert.Equal(before, await File.ReadAllBytesAsync(CopyPath, Token));
        Assert.Equal(["book.xlsx", "copy.xlsx"], Directory.GetFileSystemEntries(_folder.Path).Select(path => Path.GetFileName(path)!).Order());
    }

    private XlsxFile OpenBook()
    {
        File.WriteAllBytes(BookPath, FullWorkbook.Builder().Build());
        var file = XlsxFile.Open(BookPath);
        file.ReadAll(Token);
        return file;
    }
}
