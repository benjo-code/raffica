using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

/// <summary>Sheets that come and go in a session: whoever asks for one by its id gets an answer, whether it is there or not.</summary>
public sealed class SessionSheetTests : SessionFixture
{
    private static string Names(WorkbookSession session) => string.Join(' ', session.Outline.Sheets.Select(sheet => sheet.Name));

    private static async Task<EditReply> ChangeAsync(WorkbookSession session, SheetId shown, Func<WorkbookEditor, EditOutcome> edit)
    {
        var reply = await DoneAsync(session.EditSheetsAsync(shown, edit));
        Assert.Equal(EditRefusal.None, reply.Outcome.Refusal);
        return reply;
    }

    [Fact]
    public async Task ANewSheetIsThereWithItsSceneAndTheOutlineIsWhole()
    {
        var session = await ReadAsync(Workbook(Numbers(3), Numbers(1)));
        var (first, outline) = (session.Scene(Nth(0)), session.Outline);

        var reply = await ChangeAsync(session, Nth(0), editor => editor.AddSheet(1, "New"));

        Assert.Equal((Nth(2), Nth(2)), (reply.Sheet, reply.Outcome.Sheet));
        Assert.Equal(("Sheet1 New Sheet2", true), (Names(session), session.Outline.IsComplete));
        Assert.Equal([0, 1, 2], session.Outline.Sheets.Select(sheet => sheet.Index));
        Assert.Equal((true, reply.State), (session.Scene(Nth(2))!.Sheet.IsComplete, session.Status.State));
        Assert.Equal((true, true), (session.Status.HasReadAll, session.Status.IsDirty));
        Assert.Same(first, session.Scene(Nth(0)));
        Assert.Equal("Sheet1 Sheet2", string.Join(' ', outline.Sheets.Select(sheet => sheet.Name)));

        // It is a sheet as any other.
        await DoneAsync(session.EditAsync(Nth(2), Type(2, "B2", 5)));
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "B1", "New!B2*2")));
        Assert.Equal((CellValue.Num(5), CellValue.Num(10)), (ValueOf(session, 2, "B2"), ValueOf(session, 0, "B1")));
    }

    [Fact]
    public async Task AFormulaFollowsARenameAndADeletionAndComesBack()
    {
        var session = await ReadAsync(Workbook("<row r=\"1\">" + Formula("A1", "Sheet2!A3*2", 6) + "</row>", Numbers(3)));
        session.ShowView(Nth(0), Range("A1:C10"));

        var renamed = await ChangeAsync(session, Nth(0), editor => editor.RenameSheet(Nth(1), "Data"));
        Assert.Equal((Nth(0), "Data!A3*2"), (renamed.Sheet, FormulaOf(session, 0, "A1")));
        var deleted = await ChangeAsync(session, Nth(0), editor => editor.DeleteSheet(Nth(1)));
        Assert.Equal((Nth(0), CellKind.Error), (deleted.Sheet, ValueOf(session, 0, "A1").Kind));

        var undone = await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.Equal((Nth(1), "Sheet1 Data"), (undone.Sheet, Names(session)));
        Assert.Equal(("Data!A3*2", CellValue.Num(6)), (FormulaOf(session, 0, "A1"), ValueOf(session, 0, "A1")));
        Assert.Equal(CellValue.Num(3), ValueOf(session, 1, "A3"));
    }

    [Fact]
    public async Task ASheetThatIsGoneHasNothingAndComesBackWhole()
    {
        var session = await ReadAsync(Workbook(Numbers(3), Numbers(5), Numbers(1)));
        session.ShowView(Nth(1), Range("A1:C10"));
        session.Activate(Nth(1));
        var reply = await ChangeAsync(session, Nth(1), editor => editor.DeleteSheet(Nth(1)));

        // The next one to the right, as the deleted one was on screen.
        Assert.Equal((Nth(2), Nth(2), "Sheet1 Sheet3"), (reply.Sheet, session.Outline.SheetToShow, Names(session)));
        Assert.Equal((false, null, null, null), (session.HasSheet(Nth(1)), session.Scene(Nth(1)), session.FailureOf(Nth(1)), session.Failure));
        Assert.Equal((false, -1), (session.Outline.TrySheet(Nth(1), out _), session.Outline.PlaceOf(Nth(1))));

        // None of these waits for a sheet that never comes, and none throws at once.
        session.ShowView(Nth(1), Range("A1:C11"));
        session.Activate(Nth(1));
        var copy = await session.CopyOutAsync(Nth(1), Range("A1:A2"), Token).WaitAsync(Patience, Token);
        Assert.Equal((null, null, null), (copy.Text, copy.Cells, copy.Id));
        Assert.Null(await session.NextNotCurrentAsync(Nth(1), At("A1")).WaitAsync(Patience, Token));
        var state = session.Status.State;
        await Assert.ThrowsAsync<InvalidOperationException>(() => DoneAsync(session.EditAsync(Nth(1), _ => throw new NotSupportedException("the editor is not asked"))));
        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal(state, session.Status.State);

        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.Equal((true, "Sheet1 Sheet2 Sheet3", true), (session.HasSheet(Nth(1)), Names(session), session.Outline.IsComplete));
        Assert.Equal((CellValue.Num(5), true), (ValueOf(session, 1, "A5"), session.Scene(Nth(1))!.Sheet.IsComplete));
        Assert.True((await DoneAsync(session.EditAsync(Nth(1), Type(1, "A5", 50)))).Outcome.IsDone);
        Assert.Equal(CellValue.Num(50), ValueOf(session, 1, "A5"));
    }

    [Fact]
    public async Task ASheetThatNeverWasIsAFault()
    {
        var session = await ReadAsync(Workbook(Numbers(3), Numbers(1)));
        await ChangeAsync(session, Nth(1), editor => editor.DeleteSheet(Nth(1)));
        foreach (var sheet in new[] { Nth(7), SheetId.None })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => session.HasSheet(sheet));
            Assert.Throws<ArgumentOutOfRangeException>(() => session.Scene(sheet));
            Assert.Throws<ArgumentOutOfRangeException>(() => session.FailureOf(sheet));
            Assert.Throws<ArgumentOutOfRangeException>(() => session.Activate(sheet));
            Assert.Throws<ArgumentOutOfRangeException>(() => session.ShowView(sheet, Range("A1:B2")));
            Assert.Throws<ArgumentOutOfRangeException>(() => session.Outline.Sheet(sheet));
            Assert.Throws<ArgumentOutOfRangeException>(() => { _ = session.EditAsync(sheet, Type(1, "A1", 1)); });
            Assert.Throws<ArgumentOutOfRangeException>(() => { _ = session.CopyOutAsync(sheet, Range("A1"), Token); });
        }
    }

    // The sheet on screen is the active one of the workbook for the edit, and stays nothing of the kind when it is refused.
    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 1)]
    public async Task TheNeighborOfTheSheetOnScreenIsShown(int shown, int expected)
    {
        var session = await ReadAsync(Workbook(Numbers(1), Numbers(1), Numbers(1), Numbers(1)));
        await ChangeAsync(session, Nth(0), editor => editor.DeleteSheet(Nth(1)));
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        var refused = await DoneAsync(session.EditSheetsAsync(Nth(3), editor => editor.RenameSheet(Nth(0), "a/b")));
        Assert.Equal((EditRefusal.SheetName, SheetNameProblem.Character, SheetId.None), (refused.Outcome.Refusal, refused.Outcome.NameProblem, refused.Sheet));
        await Assert.ThrowsAsync<NotSupportedException>(() => DoneAsync(session.EditSheetsAsync(Nth(3), _ => throw new NotSupportedException())));

        if (shown == 2)
        {
            // Sheet 3 is on screen, and another one goes.
            Assert.Equal(Nth(expected), (await ChangeAsync(session, Nth(shown), editor => editor.DeleteSheet(Nth(1)))).Sheet);
            return;
        }

        if (shown == 0)
        {
            await ChangeAsync(session, Nth(0), editor => editor.DeleteSheet(Nth(1)));
            Assert.Equal(Nth(expected), (await ChangeAsync(session, Nth(0), editor => editor.DeleteSheet(Nth(0)))).Sheet);
            return;
        }

        await ChangeAsync(session, Nth(3), editor => editor.DeleteSheet(Nth(2)));
        Assert.Equal(Nth(expected), (await ChangeAsync(session, Nth(3), editor => editor.DeleteSheet(Nth(3)))).Sheet);
    }

    // The sheet on screen need not be the active one of the workbook, and that alone is nothing to save.
    [Fact]
    public async Task ARefusedChangeLeavesTheWorkbookAsItWas()
    {
        XlsxFile? file = null;
        var session = await OpenAsync(Workbook(Numbers(1), Numbers(1), Numbers(1)), openWorkbook: path => file = XlsxFile.Open(path));
        await UntilIdleAsync(session);
        var workbook = file!.Workbook;
        var before = (workbook.Revision, workbook.ActiveSheet, workbook.IsDirty);
        Assert.False(workbook.IsDirty);

        var refused = await DoneAsync(session.EditSheetsAsync(Nth(2), editor => editor.RenameSheet(Nth(0), "a/b")));
        Assert.Equal(EditRefusal.SheetName, refused.Outcome.Refusal);
        Assert.Equal(before, (workbook.Revision, workbook.ActiveSheet, workbook.IsDirty));
        await Assert.ThrowsAsync<NotSupportedException>(() => DoneAsync(session.EditSheetsAsync(Nth(2), _ => throw new NotSupportedException())));
        Assert.Equal(before, (workbook.Revision, workbook.ActiveSheet, workbook.IsDirty));

        // One that is made begins from the sheet on screen, and its undo leads back there.
        await ChangeAsync(session, Nth(2), editor => editor.AddSheet(0, "New"));
        Assert.Equal((Nth(3), true), (workbook.ActiveSheet, workbook.IsDirty));
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        Assert.Equal(Nth(2), workbook.ActiveSheet);
    }

    [Fact]
    public async Task ASheetChangeWaitsUntilEverySheetIsRead()
    {
        Rest.Reset();
        var session = await OpenAsync(Workbook(Numbers(3), Numbers(1)));
        var deleting = session.EditSheetsAsync(Nth(0), editor => editor.DeleteSheet(Nth(0)));

        // This one is for the sheet that will be gone by then, and it does not wait for ever.
        var typing = session.EditAsync(Nth(0), Type(0, "A1", 1));
        var after = session.EditAsync(Nth(1), Type(1, "A1", 9));
        await Task.Delay(100, Token);
        Assert.False(deleting.IsCompleted || typing.IsCompleted);

        Rest.Set();
        Assert.Equal(Nth(1), (await DoneAsync(deleting)).Sheet);
        await Assert.ThrowsAsync<InvalidOperationException>(() => DoneAsync(typing));
        Assert.True((await DoneAsync(after)).Outcome.IsDone);
        Assert.Equal(("Sheet2", CellValue.Num(9)), (Names(session), ValueOf(session, 1, "A1")));
    }

    // The sheet is there for everybody, with its scene a moment later.
    [Fact]
    public async Task ASheetWhoseSceneFailsIsTriedAgain()
    {
        var session = await ReadAsync(Workbook(Numbers(3), Numbers(1)));
        var tries = 0;
        ExpectedFaults = 1;
        BeforeScene = sheet =>
        {
            if (sheet == 2 && ++tries == 1)
            {
                throw new NotSupportedException();
            }
        };

        await ChangeAsync(session, Nth(0), editor => editor.AddSheet(1, "New"));
        await UntilIdleAsync(session);

        // Once more as it was missing, and once more with what the calculation says of its cells.
        Assert.Equal(("Sheet1 New Sheet2", true), (Names(session), session.Outline.IsComplete));
        Assert.InRange(tries, 2, 3);
        Assert.Equal((true, true), (session.Scene(Nth(2))!.Sheet.IsComplete, session.Status.HasReadAll));
        Assert.True((await DoneAsync(session.EditAsync(Nth(2), Type(2, "A1", 4)))).Outcome.IsDone);
        Assert.Equal(CellValue.Num(4), ValueOf(session, 2, "A1"));
    }

    // Whoever sees an outline finds every sheet of it, whenever he looks.
    [Fact]
    public async Task EachOutlineHasItsScenes()
    {
        var session = await ReadAsync(Workbook(Numbers(3), Numbers(1)));
        using var stop = new CancellationTokenSource();
        var looking = Task.Run(
            () =>
            {
                var looks = 0;
                while (!stop.IsCancellationRequested)
                {
                    var outline = session.Outline;
                    var missing = outline.Sheets.Where(sheet => session.Scene(sheet.Id) is null).ToList();

                    // One that went in between is in no later outline.
                    Assert.True(missing.TrueForAll(sheet => !ReferenceEquals(outline, session.Outline)));
                    looks++;
                }

                return looks;
            },
            Token);
        for (var i = 0; i < 100; i++)
        {
            await ChangeAsync(session, Nth(0), editor => editor.AddSheet(1, "New"));
            await DoneAsync(session.EditAsync(editor => editor.Undo()));
            await ChangeAsync(session, Nth(0), editor => editor.DeleteSheet(Nth(1)));
            await DoneAsync(session.EditAsync(editor => editor.Undo()));
        }

        await stop.CancelAsync();
        Assert.True(await looking.WaitAsync(Patience, Token) > 0);
        Assert.Equal(("Sheet1 Sheet2", 0), (Names(session), session.Faults));
    }

    [Fact]
    public async Task ASheetWithColourRulesGoesAndComesBack()
    {
        const string Rule = "<conditionalFormatting sqref=\"A1:A3\"><cfRule type=\"expression\" priority=\"1\"><formula>A1&gt;2</formula></cfRule></conditionalFormatting>";
        var session = await ReadAsync(Write(new XlsxBuilder().Sheet(Numbers(3), after: Rule).Sheet(Numbers(1)).Build()));
        session.ShowView(Nth(0), Range("A1:C10"));
        await UntilIdleAsync(session);
        var asked = session.AskedRules;
        Assert.True(asked > 0);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 7)));
        await ChangeAsync(session, Nth(0), editor => editor.DeleteSheet(Nth(0)));
        await UntilIdleAsync(session);
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        session.ShowView(Nth(0), Range("A1:C9"));
        await UntilIdleAsync(session);
        Assert.NotNull(session.Scene(Nth(0))!.Facts.Answers);
    }
}
