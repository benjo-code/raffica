using System.Globalization;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Documents;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

public sealed class SessionEditTests : SessionFixture
{
    [Fact]
    public async Task AnEditIsPublishedWithItsState()
    {
        var session = await ReadAsync(Workbook(Rows(3, i => Formula($"B{i}", $"A{i}*2", 2 * i)), Numbers(1)));
        var (before, other) = (session.Scene(Nth(0))!, session.Scene(Nth(1))!);
        Assert.Equal(new EditStatus(0, false, false, true, CalcStatus.Idle), session.Status);

        var reply = await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));

        // The formula that reads the cell is calculated in the same scene, because it takes no time.
        var scene = session.Scene(Nth(0))!;
        Assert.Equal((EditRefusal.None, Nth(0), NotSupported.None), (reply.Outcome.Refusal, reply.Sheet, reply.Reason));
        Assert.NotEqual(0, reply.State);
        Assert.Equal((reply.State, reply.State), (scene.State, session.Status.State));
        Assert.Equal((CellValue.Num(10), CellValue.Num(20)), (ValueOf(session, 0, "A2"), ValueOf(session, 0, "B2")));
        Assert.Equal(CellValue.Num(2), before.Sheet.Cells.Get(1, 0));
        Assert.Equal("A2*2", FormulaOf(session, 0, "B2"));
        Assert.Equal(new EditStatus(reply.State, true, false, true, CalcStatus.Idle), session.Status);
        Assert.Same(other, session.Scene(Nth(1)));

        // And back again.
        var undone = await DoneAsync(session.EditAsync(Nth(1), editor => editor.Undo()));
        Assert.Equal((Nth(0), 0L), (undone.Sheet, undone.State));
        Assert.Equal((CellValue.Num(2), CellValue.Num(4)), (ValueOf(session, 0, "A2"), ValueOf(session, 0, "B2")));
        Assert.Equal(new EditStatus(0, false, true, true, CalcStatus.Idle), session.Status);
        var redone = await DoneAsync(session.EditAsync(Nth(1), editor => editor.Redo()));
        Assert.Equal((reply.State, CellValue.Num(20)), (redone.State, ValueOf(session, 0, "B2")));
    }

    [Fact]
    public async Task ATypedFormulaIsInTheSceneAndSaysWhyItHasNoResult()
    {
        var session = await ReadAsync(Workbook(Numbers(3)));
        var known = await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C1", "SUM(A1:A3)")));
        Assert.Equal((NotSupported.None, CellValue.Num(6), "SUM(A1:A3)"), (known.Reason, ValueOf(session, 0, "C1"), FormulaOf(session, 0, "C1")));

        var unknown = await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C2", "WEBSERVICE(A1)")));
        Assert.True(unknown.Outcome.IsDone);
        Assert.NotEqual(NotSupported.None, unknown.Reason);
    }

    [Fact]
    public async Task ARefusedEditPublishesNothing()
    {
        var session = await ReadAsync(Workbook(Numbers(3)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 5)));
        await UntilIdleAsync(session);
        var (scene, status, raised) = (session.Scene(Nth(0)), session.Status, 0);
        session.Changed += () => Interlocked.Increment(ref raised);

        var reply = await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "A1", "SUM(")));
        await UntilIdleAsync(session);

        Assert.Equal((EditRefusal.BadFormula, status.State), (reply.Outcome.Refusal, reply.State));
        Assert.Same(scene, session.Scene(Nth(0)));
        Assert.Same(status, session.Status);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task AnEditBeforeTheSheetIsReadIsMadeWhenItIs()
    {
        Rest.Reset();
        var session = await OpenAsync(Workbook(Numbers(5_000), Numbers(300)));
        var log = new List<int>();
        var second = session.EditAsync(Nth(1), editor => Logged(2, Type(1, "A300", -2)(editor)));

        // Its sheet is shown to its end already, but it was given later.
        var first = session.EditAsync(Nth(0), editor => Logged(1, Type(0, "A5000", -1)(editor)));
        await Task.Delay(100, Token);
        Assert.False(second.IsCompleted || first.IsCompleted);
        Assert.Equal((0L, false), (session.Status.State, session.Status.HasReadAll));

        Rest.Set();
        await DoneAsync(second);
        await DoneAsync(first);
        Assert.Equal([2, 1], log);
        Assert.Equal((CellValue.Num(-1), CellValue.Num(-2)), (ValueOf(session, 0, "A5000"), ValueOf(session, 1, "A300")));
        Assert.Equal(CellValue.Num(4_999), ValueOf(session, 0, "A4999"));

        EditOutcome Logged(int number, EditOutcome outcome)
        {
            log.Add(number);
            return outcome;
        }
    }

    [Fact]
    public async Task AnEditThatNeedsAllSheetsWaitsForThem()
    {
        Rest.Reset();
        var session = await OpenAsync(Workbook(Numbers(3), "<row r=\"1\">" + Formula("A1", "Sheet1!A3", 3) + "</row>"));
        var insert = session.EditAsync(Nth(0), editor => editor.Insert(Nth(0), new CellRange(At("A1"), new CellRef(0, CellRef.MaxColumns - 1)), ShiftKind.InsertRows), EditNeeds.AllSheets);
        await Task.Delay(100, Token);
        Assert.False(insert.IsCompleted);

        Rest.Set();
        Assert.True((await DoneAsync(insert)).Outcome.IsDone);
        Assert.Equal(("Sheet1!A4", CellValue.Num(3)), (FormulaOf(session, 1, "A1"), ValueOf(session, 1, "A1")));
        Assert.Equal((CellValue.Num(1), CellKind.Empty), (ValueOf(session, 0, "A2"), ValueOf(session, 0, "A1").Kind));
    }

    [Fact]
    public async Task AnEditOfADamagedSheetFailsAndTheNextJobRuns()
    {
        Rest.Reset();
        var session = await OpenAsync(Write(SampleFiles.BrokenBehind(-3, 5)));
        var broken = session.EditAsync(Nth(1), Type(1, "A1", 5));
        var next = session.EditAsync(Nth(0), Type(0, "A1", 6));
        var all = session.EditAsync(Nth(0), Type(0, "A2", 7), EditNeeds.AllSheets);
        Rest.Set();

        await Assert.ThrowsAsync<XlsxFormatException>(() => DoneAsync(broken));
        Assert.True((await DoneAsync(next)).Outcome.IsDone);
        Assert.True((await DoneAsync(all)).Outcome.IsDone);
        Assert.Equal((CellValue.Num(6), CellValue.Num(7)), (ValueOf(session, 0, "A1"), ValueOf(session, 0, "A2")));
        await UntilIdleAsync(session);
        Assert.False(session.Status.HasReadAll);
    }

    [Fact]
    public async Task AnEditThatThrowsEndsItsTaskOnly()
    {
        var session = await ReadAsync(Workbook(Numbers(3)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DoneAsync(session.EditAsync(Nth(0), _ => throw new InvalidOperationException())));
        Assert.True((await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 5)))).Outcome.IsDone);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = session.EditAsync(Nth(1), Type(0, "A1", 5)); });
    }

    [Fact]
    public async Task ATruncatedWorkbookRefusesEdits()
    {
        var session = await ReadAsync(Text("id;name\n1;a\n2;b\n3;c\n"), new CsvOptions(MaxRows: 3));
        Assert.True(session.Csv!.RowsNotLoaded > 0);
        var scene = session.Scene(Nth(0));
        session.ShowView(Nth(0), Range("A1:C10"));

        var reply = await DoneAsync(session.EditAsync(Nth(0), _ => throw new InvalidOperationException("nobody gets the editor")));
        Assert.Equal(EditRefusal.Truncated, reply.Outcome.Refusal);
        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Same(scene, session.Scene(Nth(0)));
        Assert.Equal(new EditStatus(0, false, false, true, CalcStatus.Idle), session.Status);
        Assert.False(session.HasEditor);
    }

    [Fact]
    public async Task ASheetWithoutCellsIsNotEdited()
    {
        var session = await ReadAsync(Write(SampleFiles.WithChartSheet("visible")));
        var reply = await DoneAsync(session.EditAsync(Nth(1), _ => throw new InvalidOperationException("nobody gets the editor")));
        Assert.Equal(EditRefusal.SheetNotLoaded, reply.Outcome.Refusal);
    }

    [Fact]
    public async Task TheOutlineFollowsANameThatWasMoved()
    {
        var session = await ReadAsync(Write(new XlsxBuilder().Sheet(Numbers(3)).Workbook(after: "<definedNames><definedName name=\"here\">Sheet1!$A$2</definedName></definedNames>").Build()));
        var before = session.Outline;
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 5)));
        Assert.Same(before, session.Outline);

        await DoneAsync(session.EditAsync(Nth(0), editor => editor.Insert(Nth(0), new CellRange(At("A1"), new CellRef(0, CellRef.MaxColumns - 1)), ShiftKind.InsertRows), EditNeeds.AllSheets));
        Assert.Equal(("Sheet1!$A$2", "Sheet1!$A$3"), (Assert.Single(before.Names).Formula, Assert.Single(session.Outline.Names).Formula));
        Assert.True(session.Outline.IsComplete);
    }

    [Fact]
    public async Task ANewWorkbookIsEdited()
    {
        var session = Keep(await WorkbookSession.NewAsync("Tabelle1", letter: false, CultureInfo.InvariantCulture, new DateOnly(2026, 6, 15), TimeSpan.Zero, Seams()));
        Assert.Equal((Nth(0), "Tabelle1"), (session.FirstSheet, Assert.Single(session.Outline.Sheets).Name));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "B2", 5)));
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "B3", "B2+1")));
        Assert.Equal(CellValue.Num(6), ValueOf(session, 0, "B3"));
        Assert.Null(session.Csv);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => WorkbookSession.NewAsync("a/b", false, CultureInfo.InvariantCulture, default));
    }

    [Fact]
    public async Task NothingOfEditingIsMadeBeforeTheFirstFrame()
    {
        // The hold that the app has, long enough that the test never sits it out.
        var session = await OpenAsync(Workbook(Rows(3, i => Formula($"B{i}", $"A{i}*2", 2 * i))), restHold: TimeSpan.FromHours(1));
        Assert.Equal("A1*2", FormulaOf(session, 0, "B1"));
        session.ShowView(Nth(0), Range("A1:C10"));
        Assert.False(session.HasEditor);

        // Closed before that, it never has one.
        var closed = await OpenAsync(Workbook(Numbers(3)), restHold: TimeSpan.FromHours(1));
        closed.Dispose();
        await closed.Stopped.WaitAsync(Patience, Token);
        Assert.False(closed.HasEditor);

        // Then the formulas are read, so that the first edit finds that done.
        session.ReleaseRead();
        await UntilIdleAsync(session);
        Assert.True(session.HasEditor);
    }

    [Fact]
    public async Task AnEditEndsTheHold()
    {
        var session = await OpenAsync(Workbook(Numbers(1_000)), restHold: TimeSpan.FromHours(1));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1000", 5)));
        Assert.Equal(CellValue.Num(5), ValueOf(session, 0, "A1000"));
        await UntilIdleAsync(session);
    }

    [Fact]
    public async Task ATextFileIsEditedAndItsColumnTypesStayThen()
    {
        var session = await ReadAsync(Text("id;name\n1;a\n2;b\n"));
        await session.SetColumnTypeAsync(0, ColumnType.Text).WaitAsync(Patience, Token);
        Assert.Equal(CellValue.Str("1"), ValueOf(session, 0, "A2"));

        // The editor that was made after the read did not know of that.
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C2", "LEN(A2)")));
        Assert.Equal(CellValue.Num(1), ValueOf(session, 0, "C2"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SetColumnTypeAsync(0, ColumnType.Number).WaitAsync(Patience, Token));
        await DoneAsync(session.EditAsync(Nth(0), editor => editor.Undo()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SetColumnTypeAsync(0, ColumnType.Number).WaitAsync(Patience, Token));
        Assert.Equal((CellValue.Str("1"), true), (ValueOf(session, 0, "A2"), session.Status.CanRedo));
    }

    [Fact]
    public async Task AViewerPaysForNoIndexOfTheTexts()
    {
        // Of a workbook too: its shared strings are read with its cells.
        var workbook = Write(new XlsxBuilder().SharedStrings("<t>one</t>", "<t>two</t>").Sheet(Rows(2, i => $"<c r=\"B{i}\" t=\"s\"><v>{i - 1}</v></c>")).Build());
        foreach (var path in new[] { Names(5_000), workbook })
        {
            var session = await ReadAsync(path);
            Assert.False(session.HasIndexedTexts);

            // An idle worker has nothing left to do, so the index does not wait for its turn either. Neither a look nor a calculation nor an edit that is refused asks for it.
            session.ShowView(Nth(0), Range("A1:C20"));
            await session.CalculateNowAsync().WaitAsync(Patience, Token);
            Assert.False((await DoneAsync(session.EditAsync(Nth(0), editor => editor.Undo()))).Outcome.IsDone);
            await UntilIdleAsync(session);
            Assert.False(session.HasIndexedTexts);

            await DoneAsync(session.EditAsync(Nth(0), Type(0, "C2", 1)));
            await UntilIdleAsync(session);
            Assert.True(session.HasIndexedTexts);
        }
    }

    [Fact]
    public async Task TheTextsAreIndexedWhileTheFirstEditIsStillTyped()
    {
        var session = await ReadAsync(Names(5_000));
        session.ExpectEdit();
        await UntilIdleAsync(session);
        Assert.True(session.HasIndexedTexts);
        Assert.Equal((0L, 0.0), (session.Status.State, session.RestMs));
    }

    [Fact]
    public async Task ATextTypedBeforeTheIndexIsThereIsAsGoodAsOneTypedLater()
    {
        // "name 2" is the text of A3.
        var session = await ReadAsync(Names(5_000));
        var isIndexed = true;
        HoldPublished();
        var first = session.EditAsync(Nth(0), editor =>
        {
            var outcome = editor.SetValues(Nth(0), At("C1"), new[,] { { CellValue.Str("name 2"), CellValue.Str("new") } });
            isIndexed = session.HasIndexedTexts;
            return outcome;
        });
        await UntilPublishedAsync();
        Assert.False(isIndexed, "the edit waited for the index");
        Assert.False(session.HasIndexedTexts);
        Release();
        await DoneAsync(first);
        await UntilIdleAsync(session);
        Assert.True(session.HasIndexedTexts);

        await DoneAsync(session.EditAsync(Nth(0), editor => editor.SetValues(Nth(0), At("C2"), new[,] { { CellValue.Str("name 2"), CellValue.Str("new") } })));
        Assert.True(session.HasIndexedTexts);
        Assert.Equal(ValueOf(session, 0, "A3"), ValueOf(session, 0, "C1"));
        Assert.Equal(ValueOf(session, 0, "C1"), ValueOf(session, 0, "C2"));
        Assert.Equal(ValueOf(session, 0, "D1"), ValueOf(session, 0, "D2"));

        // The three of them are one text for every function, whatever entry of the pool each of them has.
        foreach (var (formula, value) in new[] { ("COUNTIF(A1:C5001,\"name 2\")", 3.0), ("MATCH(C1,A1:A5001,0)", 3), ("ROWS(UNIQUE(C1:C2))", 1), ("SUM(IF(C1=C2,1,0),IF(C1=A3,1,0))", 2), ("COUNTIF(D1:D2,D1)", 2) })
        {
            await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "F1", formula)));
            await UntilIdleAsync(session);
            Assert.Equal((formula, CellValue.Num(value)), (formula, ValueOf(session, 0, "F1")));
        }

        for (var i = 0; i < 7; i++)
        {
            Assert.True((await DoneAsync(session.EditAsync(Nth(0), editor => editor.Undo()))).Outcome.IsDone);
        }

        Assert.Equal((default, default), (ValueOf(session, 0, "C1"), ValueOf(session, 0, "D2")));
        for (var i = 0; i < 2; i++)
        {
            Assert.True((await DoneAsync(session.EditAsync(Nth(0), editor => editor.Redo()))).Outcome.IsDone);
        }

        Assert.Equal((CellValue.Str("name 2"), CellValue.Str("new")), (ValueOf(session, 0, "C1"), ValueOf(session, 0, "D2")));
    }

    private string Names(int count) => Text(string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"name {i - 1};street {i}\n"))));

    [Fact]
    public async Task DisposeCancelsAnEdit()
    {
        Rest.Reset();
        var session = await OpenAsync(Workbook(Numbers(1_000)));
        var edit = session.EditAsync(Nth(0), Type(0, "A1", 5));
        session.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DoneAsync(edit));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 5))));
    }

    private async Task<WorkbookSession> ReadAsync(string path, CsvOptions options)
    {
        var session = await OpenAsync(path, options);
        await UntilIdleAsync(session);
        return session;
    }
}
