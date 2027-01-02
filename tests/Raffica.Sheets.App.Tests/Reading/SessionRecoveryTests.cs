using System.Globalization;
using Raffica.Hosting.Recovery;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

/// <summary>Recovery copies of a workbook that is edited and saved meanwhile. The test holds the thread that writes them.</summary>
public sealed class SessionRecoveryTests : SessionFixture
{
    private readonly ManualResetEventSlim _begun = new();
    private readonly ManualResetEventSlim _goOn = new();

    private static Task<SnapshotWrite> CopiedAsync(Task<SnapshotWrite> copy) => copy.WaitAsync(Patience, Token);

    private static async Task<Exception> FailureOfAsync(Task copy) => await Assert.ThrowsAnyAsync<Exception>(() => copy.WaitAsync(Patience, Token));

    private static async Task SetAsync(ManualResetEventSlim signal) => Assert.True(await Task.Run(() => signal.Wait(Patience, Token), Token), "the copy did not get there");

    private static CellValue CellOf(string path, string cell)
    {
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        return file.Workbook.Sheets[0].Cells.Get(At(cell).Row, At(cell).Col);
    }

    private string NewPath() => Path.Combine(Path.GetDirectoryName(Write([]))!, Guid.NewGuid().ToString("N") + ".xlsx");

    // Until the test lets it go on, or the copy is given up.
    private void Hold() => BeforeCopy = token =>
    {
        _begun.Set();
        Assert.True(_goOn.Wait(Patience, token));
    };

    [Fact]
    public async Task ACopyHoldsUpNoEdit()
    {
        Hold();
        var path = Workbook(Numbers(3));
        var content = await File.ReadAllBytesAsync(path, Token);
        var session = await ReadAsync(path);
        var first = await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var target = NewPath();
        var copy = session.WriteCopyAsync(target, Token);
        await SetAsync(_begun);

        // Entries are made and shown, rows are inserted, and nobody waits for the copy.
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 20)));
        Assert.Equal(CellValue.Num(20), ValueOf(session, 0, "A1"));
        await DoneAsync(session.EditAsync(Nth(0), editor => editor.Insert(Nth(0), Range("A1:A1"), ShiftKind.InsertRows)));
        await UntilIdleAsync(session);
        Assert.False(copy.IsCompleted);
        Assert.False(File.Exists(target));

        _goOn.Set();
        var written = await CopiedAsync(copy);
        Assert.Equal((first.State, null), (written.Revision, written.Skipped));
        Assert.Equal(CellValue.Num(10), CellOf(target, "A1"));

        // Nothing was saved with it.
        Assert.True(session.Status.IsDirty);
        Assert.Equal(0, session.Status.SavedState);
        Assert.Equal(content, await File.ReadAllBytesAsync(path, Token));
    }

    [Fact]
    public async Task ASaveGivesUpTheCopyAndWaitsForItsEnd()
    {
        using var cancelled = new ManualResetEventSlim();
        BeforeCopy = token =>
        {
            _begun.Set();
            token.WaitHandle.WaitOne(Patience);
            cancelled.Set();

            // It still has the file it reads from in its hands.
            Assert.True(_goOn.Wait(Patience, CancellationToken.None));
        };
        var path = Workbook(Numbers(3));
        var session = await ReadAsync(path);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var target = NewPath();
        var copy = session.WriteCopyAsync(target, Token);
        await SetAsync(_begun);
        var save = session.SaveAsync(path, isSaveAs: false, overwriteChanged: false);
        await SetAsync(cancelled);
        await Task.Delay(50, Token);
        Assert.False(save.IsCompleted);

        _goOn.Set();
        Assert.Null((await save.WaitAsync(Patience, Token)).Failure);
        Assert.IsAssignableFrom<OperationCanceledException>(await FailureOfAsync(copy));
        Assert.Equal((CellValue.Num(10), false), (CellOf(path, "A1"), File.Exists(target)));

        // The next one is made as if nothing had been.
        BeforeCopy = null;
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 20)));
        await CopiedAsync(session.WriteCopyAsync(target, Token));
        Assert.Equal(CellValue.Num(20), CellOf(target, "A1"));
    }

    [Fact]
    public async Task ACopyOfATextFileLeavesItATextFile()
    {
        var path = Text("id;name\n1;a\n2;b\n");
        var content = await File.ReadAllBytesAsync(path, Token);
        var session = await ReadAsync(path);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 5)));
        var target = NewPath();
        Assert.Null((await CopiedAsync(session.WriteCopyAsync(target, Token))).Skipped);
        Assert.Equal((CellValue.Num(5), CellValue.Num(2)), (CellOf(target, "A2"), CellOf(target, "A3")));
        Assert.NotNull(session.Csv);

        // It is edited on, copied again and saved as a workbook, with the rows where they are now.
        await DoneAsync(session.EditAsync(Nth(0), editor => editor.Insert(Nth(0), Range("A2:A2"), ShiftKind.InsertRows)));
        await CopiedAsync(session.WriteCopyAsync(target, Token));
        Assert.Equal(CellValue.Num(5), CellOf(target, "A3"));
        var saved = NewPath();
        Assert.Null((await session.SaveAsync(saved, isSaveAs: true, overwriteChanged: false).WaitAsync(Patience, Token)).Failure);
        Assert.Equal((CellValue.Num(5), CellValue.Num(2)), (CellOf(saved, "A3"), CellOf(saved, "A4")));
        Assert.Equal(content, await File.ReadAllBytesAsync(path, Token));
    }

    [Fact]
    public async Task APartOfAFileAndAWorkbookWithoutChangesAreNotCopied()
    {
        var target = NewPath();
        var part = await OpenAsync(Text("id;name\n1;a\n2;b\n3;c\n"), new CsvOptions(MaxRows: 3));
        Assert.Equal(SnapshotSkip.Prefix, (await CopiedAsync(part.WriteCopyAsync(target, Token))).Skipped);

        // Saved, or taken back, since the copy was asked for.
        var session = await ReadAsync(Workbook(Numbers(3)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.Equal(SnapshotSkip.Saving, (await CopiedAsync(session.WriteCopyAsync(target, Token))).Skipped);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task ThereIsOneCopyAtATime()
    {
        Hold();
        var session = await ReadAsync(Workbook(Numbers(3)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var target = NewPath();
        var copy = session.WriteCopyAsync(target, Token);
        await SetAsync(_begun);
        Assert.Equal(SnapshotSkip.Busy, (await CopiedAsync(session.WriteCopyAsync(target, Token))).Skipped);
        _goOn.Set();
        Assert.Null((await CopiedAsync(copy)).Skipped);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ACopyEndsWithItsSessionAndWhenItsCallerGivesItUp(int way)
    {
        Hold();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var session = await ReadAsync(Workbook(Numbers(3)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var target = NewPath();
        await File.WriteAllTextAsync(target, "the copy before", Token);
        var copy = session.WriteCopyAsync(target, caller.Token);
        await SetAsync(_begun);
        (way == 0 ? session.Dispose : (Action)caller.Cancel)();
        Assert.IsAssignableFrom<OperationCanceledException>(await FailureOfAsync(copy));
        Assert.Equal("the copy before", await File.ReadAllTextAsync(target, Token));
        if (way == 0)
        {
            Assert.Equal(SnapshotSkip.Disposed, (await CopiedAsync(session.WriteCopyAsync(target, Token))).Skipped);
        }
    }

    // It waits behind an edit that takes long, and whoever gives it up does not.
    [Fact]
    public async Task ACopyThatDidNotBeginIsGivenUpAtOnce()
    {
        var session = await ReadAsync(Workbook(Numbers(3)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var edit = session.EditAsync(Nth(0), editor =>
        {
            _begun.Set();
            Assert.True(_goOn.Wait(Patience, CancellationToken.None));
            return editor.SetValues(Nth(0), At("A1"), new[,] { { CellValue.Num(20) } });
        });
        await SetAsync(_begun);
        var target = NewPath();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var copy = session.WriteCopyAsync(target, caller.Token);
        await caller.CancelAsync();
        Assert.IsAssignableFrom<OperationCanceledException>(await FailureOfAsync(copy));
        Assert.False(edit.IsCompleted);
        _goOn.Set();
        await DoneAsync(edit);
        await UntilIdleAsync(session);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task ARestoredWorkbookHasChangesUntilItIsSaved()
    {
        var path = Workbook(Numbers(300));
        var content = await File.ReadAllBytesAsync(path, Token);
        var session = Keep(await WorkbookSession.RestoreAsync(path, CultureInfo.InvariantCulture, new DateOnly(2026, 6, 15), default, Seams(), Token).WaitAsync(Patience, Token));

        // Before anything is read behind the first screen, and with no undo that would take it back.
        Assert.True(session.Status.IsDirty);
        await UntilIdleAsync(session);
        Assert.Equal((true, false), (session.Status.IsDirty, session.Status.CanUndo));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.True(session.Status.IsDirty);

        // The copy is not a file that is open: the next one takes its place.
        await CopiedAsync(session.WriteCopyAsync(path, Token));
        Assert.NotEqual(content, await File.ReadAllBytesAsync(path, Token));
        File.Delete(path);
        var target = NewPath();
        Assert.Null((await session.SaveAsync(target, isSaveAs: true, overwriteChanged: false).WaitAsync(Patience, Token)).Failure);
        Assert.False(session.Status.IsDirty);
        Assert.Equal(CellValue.Num(300), CellOf(target, "A300"));
    }
}
