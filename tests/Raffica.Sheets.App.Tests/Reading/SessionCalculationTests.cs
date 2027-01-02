using System.Collections.Concurrent;
using System.Globalization;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

public sealed class SessionCalculationTests : SessionFixture
{
    private const string FirstRow = "<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>";

    [Fact]
    public async Task TheCellsInViewAreCalculatedFirst()
    {
        // Every formula reads A1, and the view is neither at the beginning nor at the end.
        var session = await ReadAsync(Workbook(Rows(5_000, i => Formula($"B{i}", $"$A$1*{i}", i))));
        session.ShowView(Nth(0), Range("A3001:C3020"));
        OnPublished = s => AssertNothingWrong(s, 0, (row, col) => col == 0 ? (row == 0 ? 10 : row + 1) : 10 * (row + 1));
        Tick = 5;
        HoldPublished();

        // The time of an edit is over after two looks at the clock, so it is published before its formulas are calculated: they wait, and it is said.
        var edit = session.EditAsync(Nth(0), Type(0, "A1", 10));
        await UntilPublishedAsync();
        await DoneAsync(edit);
        Assert.Equal((CellValue.Num(3_001), CellMark.Waiting), (ValueOf(session, 0, "B3001"), MarkOf(session, 0, "B3001")));
        Assert.Equal(CalcPhase.Calculating, session.Status.Calculation.Phase);

        for (var i = 0; MarkOf(session, 0, "B3001") is not null || MarkOf(session, 0, "B3020") is not null; i++)
        {
            Assert.True(i < 100, "the view is never calculated");
            GoOn();
            await UntilPublishedAsync();
        }

        // The view is there, and the cells far from it are not.
        Assert.Equal((CellValue.Num(30_010), CellValue.Num(30_200)), (ValueOf(session, 0, "B3001"), ValueOf(session, 0, "B3020")));
        Assert.Equal((CellValue.Num(1), CellValue.Num(5_000)), (ValueOf(session, 0, "B1"), ValueOf(session, 0, "B5000")));
        Assert.Equal(CalcPhase.Calculating, session.Status.Calculation.Phase);

        Release();
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(10), CellValue.Num(50_000)), (ValueOf(session, 0, "B1"), ValueOf(session, 0, "B5000")));
        Assert.Equal(CalcStatus.Idle, session.Status.Calculation);
        Assert.Empty(session.Scene(Nth(0))!.Facts.Marks);
    }

    [Fact]
    public async Task TheViewThatIsScrolledToComesNext()
    {
        var session = await ReadAsync(Workbook(Rows(5_000, i => Formula($"B{i}", $"$A$1*{i}", i))));
        session.ShowView(Nth(0), Range("A3001:C3020"));
        OnPublished = s => AssertNothingWrong(s, 0, (row, col) => col == 0 ? (row == 0 ? 10 : row + 1) : 10 * (row + 1));
        Tick = 1;
        HoldPublished();
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilPublishedAsync();

        // Of the cells in view now nothing is said by the scene that is there, so nobody can take their values for the ones of now.
        session.ShowView(Nth(0), Range("A4001:C4020"));
        Assert.False(session.Scene(Nth(0))!.Facts.Area.Contains(Range("A4001:C4020")));
        for (var i = 0; ValueOf(session, 0, "B4020") != CellValue.Num(40_200); i++)
        {
            Assert.True(i < 100, "the view is never calculated");
            GoOn();
            await UntilPublishedAsync();
        }

        Assert.Equal(CellValue.Num(5_000), ValueOf(session, 0, "B5000"));
        Release();
        await UntilIdleAsync(session);
    }

    [Fact]
    public async Task OpeningCalculatesNothing()
    {
        // Their values are not those of the formulas, so that nobody can have calculated them.
        var session = await ReadAsync(Workbook("<row r=\"1\">" + Formula("A1", "NOW()", 7) + Formula("B1", "1+1", 5) + Formula("C1", "A1+1", 3) + "</row>"));
        var scene = session.Scene(Nth(0));
        session.ShowView(Nth(0), Range("A1:J30"));
        await UntilIdleAsync(session);

        Assert.True(session.HasEditor);
        Assert.Same(scene, session.Scene(Nth(0)));
        Assert.Equal(new EditStatus(0, false, false, true, CalcStatus.Idle), session.Status);
        Assert.Equal((CellValue.Num(7), CellValue.Num(5)), (ValueOf(session, 0, "A1"), ValueOf(session, 0, "B1")));

        // An edit calculates the volatile ones, as in Excel, and no others.
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "D1", 1)));
        Assert.Equal(CellValue.Num(new DateTime(2026, 6, 15, 12, 0, 0).ToOADate()), ValueOf(session, 0, "A1"));
        Assert.Equal((ValueOf(session, 0, "A1").Number + 1, 5), (ValueOf(session, 0, "C1").Number, ValueOf(session, 0, "B1").Number));
    }

    [Fact]
    public async Task AFormulaWithoutAValueIsCalculatedWhenShown()
    {
        // The other sheet is held back, and the formula is calculated all the same.
        Rest.Reset();
        var session = await OpenAsync(Workbook(Rows(100, i => i == 80 ? Formula("B80", "A80*2", null) : Formula($"B{i}", $"A{i}*2", -1)), Numbers(1_000)));
        session.ShowView(Nth(0), Range("A1:C20"));
        Assert.Equal("A80*2", FormulaOf(session, 0, "B80"));
        Assert.Equal(CellKind.Empty, ValueOf(session, 0, "B80").Kind);

        session.ShowView(Nth(0), Range("A61:C80"));
        await UntilAsync(() => ValueOf(session, 0, "B80") == CellValue.Num(160));
        Assert.False(session.Status.HasReadAll);
        Assert.Equal((0L, false), (session.Status.State, session.Status.CanUndo));

        // What the file has a value for stays.
        Rest.Set();
        await UntilIdleAsync(session);
        Assert.Equal(CellValue.Num(-1), ValueOf(session, 0, "B79"));
        Assert.Equal(CalcStatus.Idle, session.Status.Calculation);
    }

    [Fact]
    public async Task ManualModeWaitsForF9()
    {
        var session = await ReadAsync(Workbook(Rows(3, i => Formula($"B{i}", $"A{i}*2", 2 * i))));
        session.ShowView(Nth(0), Range("A1:C10"));
        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        Assert.Equal(new EditStatus(0, false, false, true, new CalcStatus(CalcPhase.Idle, 0, true)), session.Status);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(4), CellMark.Waiting), (ValueOf(session, 0, "B2"), MarkOf(session, 0, "B2")));
        Assert.Null(MarkOf(session, 0, "B1"));
        Assert.Equal((CalcPhase.WaitsForUser, true), (session.Status.Calculation.Phase, session.Status.Calculation.IsManual));

        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        Assert.Equal((CellValue.Num(20), null), (ValueOf(session, 0, "B2"), MarkOf(session, 0, "B2")));
        await UntilIdleAsync(session);
        Assert.Equal(new CalcStatus(CalcPhase.Idle, 0, true), session.Status.Calculation);

        // It is asked for each time, and by itself again when the user wants that.
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 11)));
        await UntilIdleAsync(session);
        Assert.Equal(CellValue.Num(20), ValueOf(session, 0, "B2"));
        await session.SetManualAsync(false).WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(22), CalcStatus.Idle), (ValueOf(session, 0, "B2"), session.Status.Calculation));
    }

    [Theory]
    [InlineData("INDIRECT(&quot;A1&quot;)", 1, 10, 11)]
    [InlineData("OFFSET(A2,-1,0)", 1, 10, 11)]
    [InlineData("DAY(NOW())", 15, 16, 17)]
    [InlineData("CELL(&quot;row&quot;,A1)", 1, 1, 2)]
    public async Task ByHandWhatAnyChangeReachesWaitsToo(string formula, double stored, double calculated, double read)
    {
        var session = await ReadAsync(Workbook(Rows(2, i => i == 1 ? Formula("C1", formula, stored) + Formula("D1", "C1+1", stored + 1) + Formula("E1", "A2+1", 3) : string.Empty)));
        session.ShowView(Nth(0), Range("A1:F10"));
        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal((CalcPhase.Idle, null), (session.Status.Calculation.Phase, MarkOf(session, 0, "C1")));

        Now = Now.AddDays(1);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilIdleAsync(session);
        Assert.Equal(CalcPhase.WaitsForUser, session.Status.Calculation.Phase);
        Assert.Equal((CellMark.Waiting, CellMark.Waiting, null), (MarkOf(session, 0, "C1"), MarkOf(session, 0, "D1"), MarkOf(session, 0, "E1")));
        Assert.Equal(CellValue.Num(stored), ValueOf(session, 0, "C1"));

        // What is typed now takes the old value, and waits as well.
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "F1", "C1+1")));
        Assert.Equal((CellValue.Num(stored + 1), CellMark.Waiting), (ValueOf(session, 0, "F1"), MarkOf(session, 0, "F1")));

        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal(CalcPhase.Idle, session.Status.Calculation.Phase);
        Assert.Equal((CellValue.Num(calculated), CellValue.Num(read)), (ValueOf(session, 0, "C1"), ValueOf(session, 0, "D1")));

        // The last cannot be calculated: it is not up to date then, and no longer waits.
        CellMark? left = calculated == stored ? CellMark.Stale : null;
        Assert.Equal((left, left), (MarkOf(session, 0, "C1"), MarkOf(session, 0, "D1")));
    }

    [Fact]
    public async Task ByHandWhatAnyChangeReachesOnASheetThatIsReadLaterWaitsToo()
    {
        Rest.Reset();
        var session = await OpenAsync(Workbook(Numbers(2), Rows(1, _ => Formula("B1", "INDIRECT(&quot;Sheet1!A1&quot;)", 1))));
        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        Rest.Set();
        await UntilIdleAsync(session);

        Assert.Equal(CalcPhase.WaitsForUser, session.Status.Calculation.Phase);
        session.ShowView(Nth(1), Range("A1:C5"));
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(1), CellMark.Waiting), (ValueOf(session, 1, "B1"), MarkOf(session, 1, "B1")));
    }

    [Fact]
    public async Task WhatIsDueWhenTheUserTakesOverWaits()
    {
        // Nothing is in view and a sheet is missing, so the edit alone has calculated nothing.
        Rest.Reset();
        var session = await OpenAsync(Workbook(Rows(2, i => i == 1 ? Formula("B1", "INDIRECT(&quot;A1&quot;)", 1) : string.Empty), Numbers(2)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        Assert.Equal(CalcPhase.Calculating, session.Status.Calculation.Phase);

        await session.SetManualAsync(true).WaitAsync(Patience, Token);

        Assert.Equal(CalcPhase.WaitsForUser, session.Status.Calculation.Phase);
    }

    [Fact]
    public async Task F9CalculatesTheFormulasThatGoByTheTime()
    {
        var session = await ReadAsync(Workbook("<row r=\"1\">" + Formula("A1", "NOW()", 7) + "</row>"));
        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        Assert.Equal(Now.ToOADate(), ValueOf(session, 0, "A1").Number);
        Now = Now.AddDays(1);
        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        Assert.Equal(Now.ToOADate(), ValueOf(session, 0, "A1").Number);
        Assert.Equal((0L, false), (session.Status.State, session.Status.CanUndo));
    }

    [Theory]
    [InlineData("<calcPr fullCalcOnLoad=\"1\"/>")]
    [InlineData("<calcPr calcMode=\"manual\" fullCalcOnLoad=\"1\"/>")]
    public async Task AFileThatAsksForACalculationGetsIt(string calc)
    {
        // Every one of its values can be of any age, so none is shown as if it were right.
        Rest.Reset();
        OnPublished = s => AssertNothingWrong(s, 0, (row, col) => (row + 1) * (col + 1));
        var session = await OpenAsync(Write(new XlsxBuilder().Sheet(Rows(3, i => Formula($"B{i}", $"A{i}*2", -1))).Sheet(Numbers(1)).Workbook(after: calc).Build()));
        session.ShowView(Nth(0), Range("A1:C10"));
        await UntilAsync(() => ValueOf(session, 0, "B3") == CellValue.Num(6));
        Rest.Set();
        await UntilIdleAsync(session);
        Assert.Equal((CalcPhase.Idle, 0L), (session.Status.Calculation.Phase, session.Status.State));
        Assert.Equal(CellValue.Num(2), ValueOf(session, 0, "B1"));
    }

    [Fact]
    public async Task WhatCannotBeCalculatedIsMarked()
    {
        var session = await ReadAsync(Workbook(Rows(3, i => i == 2 ? Formula("B2", "WEBSERVICE(A2)", 5) + Formula("C2", "B2+1", 6) : string.Empty)));
        session.ShowView(Nth(0), Range("A1:D10"));

        // What the file says of a formula that Sheets does not know counts, until something it reads has changed.
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilIdleAsync(session);
        Assert.Empty(session.Scene(Nth(0))!.Facts.Marks);
        Assert.Equal(CalcStatus.Idle, session.Status.Calculation);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "D3", "D3+1")));
        await UntilIdleAsync(session);
        Assert.Equal(
            [(At("D3"), CellMark.Circular), (At("B2"), CellMark.Stale), (At("C2"), CellMark.Stale)],
            session.Scene(Nth(0))!.Facts.Marks.Select(mark => (mark.Key, mark.Value)).OrderByDescending(mark => mark.Value));
        Assert.Equal((CellValue.Num(5), CellValue.Num(6)), (ValueOf(session, 0, "B2"), ValueOf(session, 0, "C2")));
        Assert.Equal(new CalcStatus(CalcPhase.Idle, 3, false), session.Status.Calculation);

        // It is not said any more once it is not so any more.
        await DoneAsync(session.EditAsync(Nth(0), editor => editor.Clear(Nth(0), Range("B2:D3"), ClearWhat.Contents)));
        await UntilIdleAsync(session);
        Assert.Empty(session.Scene(Nth(0))!.Facts.Marks);
    }

    [Fact]
    public async Task FrozenRowsBelongToTheView()
    {
        // The formulas of the sheet before come first in the file, so the frozen row is not done by chance.
        var session = await ReadAsync(Write(new XlsxBuilder()
            .Sheet(Rows(5_000, i => Formula($"B{i}", $"Sheet2!$A$1*{i}", i)))
            .Sheet(Rows(5_000, i => Formula($"B{i}", $"$A$1*{i}", i)), before: FirstRow)
            .Build()));
        session.ShowView(Nth(1), Range("A3001:C3020"));
        Tick = 1;
        HoldPublished();
        await DoneAsync(session.EditAsync(Nth(1), Type(1, "A1", 10)));
        await UntilPublishedAsync();
        Assert.Equal(CellMark.Waiting, MarkOf(session, 1, "B1"));
        Assert.Null(MarkOf(session, 1, "B2"));
        for (var i = 0; session.Scene(Nth(1))!.Facts.Marks.Keys.Any(cell => cell.Row == 0 || cell.Row is >= 3_000 and < 3_020); i++)
        {
            Assert.True(i < 100, "the view is never calculated");
            GoOn();
            await UntilPublishedAsync();
        }

        Assert.Equal((CellValue.Num(10), CellValue.Num(5_000)), (ValueOf(session, 1, "B1"), ValueOf(session, 1, "B5000")));
        Assert.Equal(CellValue.Num(5_000), ValueOf(session, 0, "B5000"));
        Release();
        await UntilIdleAsync(session);
        Assert.Equal(CellValue.Num(50_000), ValueOf(session, 0, "B5000"));
    }

    [Fact]
    public async Task AnotherSheetIsToldAboutWhenItIsShown()
    {
        var session = await ReadAsync(Workbook(Numbers(3), Rows(5_000, i => Formula($"B{i}", $"Sheet1!$A$1*{i}", i))));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);
        Assert.True(session.Scene(Nth(1))!.Facts.Area.Contains(Range("A1:C5000")));

        // From the edit on nothing is said of the sheet that is not shown.
        OnPublished = s => AssertNothingWrong(s, 1, (row, col) => col == 0 ? row + 1 : 10 * (row + 1));
        Tick = 1;
        HoldPublished();
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilPublishedAsync();
        Assert.False(session.Scene(Nth(1))!.Facts.Area.Contains(At("B1")));

        session.ShowView(Nth(1), Range("A1:C20"));
        Release();
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(10), CellValue.Num(50_000)), (ValueOf(session, 1, "B1"), ValueOf(session, 1, "B5000")));
        Assert.True(session.Scene(Nth(1))!.Facts.Area.Contains(Range("A1:C20")));
        Assert.Empty(session.Scene(Nth(1))!.Facts.Marks);
    }

    [Fact]
    public async Task ASheetThatIsReadAfterAnEditShowsNoOldValueAsCurrent()
    {
        // The values of the file on the second sheet are those before the edit, and A2 of the first reads the second.
        Rest.Reset();
        var session = await OpenAsync(Workbook("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"2\">" + Formula("A2", "Sheet2!A1", 2) + "</row>", "<row r=\"1\">" + Formula("A1", "Sheet1!A1*2", 2) + "</row>"));
        session.ShowView(Nth(0), Range("A1:C20"));
        OnPublished = published =>
        {
            AssertNothingWrong(published, 0, (row, _) => row == 0 ? 10 : 20);
            AssertNothingWrong(published, 1, (_, _) => 20);
        };
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilAsync(() => session.Scene(Nth(0))!.Facts.Area.Contains(At("A2")));

        // The way from A1 to A2 goes through the sheet that is missing.
        Assert.Equal((CellValue.Num(2), CellMark.Waiting), (ValueOf(session, 0, "A2"), MarkOf(session, 0, "A2")));

        session.ShowView(Nth(1), Range("A1:C20"));
        Rest.Set();
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(20), CellValue.Num(20)), (ValueOf(session, 1, "A1"), ValueOf(session, 0, "A2")));
        Assert.Equal(CalcStatus.Idle, session.Status.Calculation);
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);
        Assert.True(session.Scene(Nth(0))!.Facts.Area.Contains(At("A2")));
        Assert.Empty(session.Scene(Nth(0))!.Facts.Marks);
    }

    [Fact]
    public async Task TheColourRulesFollowBehindAnEdit()
    {
        const string Rules = "<conditionalFormatting sqref=\"A1:A300\"><cfRule type=\"top10\" priority=\"1\" dxfId=\"0\" rank=\"1\"/></conditionalFormatting>";
        var session = await ReadAsync(Write(new XlsxBuilder()
            .Styles($"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><cellXfs><xf/></cellXfs><dxfs><dxf><font><b/></font></dxf></dxfs></styleSheet>")
            .Sheet(Numbers(300), after: Rules)
            .Build()));
        Assert.True(IsBold("A300"));

        HoldPublished();
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 1_000)));
        await UntilPublishedAsync();
        Assert.Equal((CellValue.Num(1_000), CalcPhase.Calculating), (ValueOf(session, 0, "A1"), session.Status.Calculation.Phase));
        Assert.False(session.Scene(Nth(0))!.Rules.IsPrepared);

        Release();
        await UntilIdleAsync(session);
        Assert.True(session.Scene(Nth(0))!.Rules.IsPrepared);
        Assert.Equal((true, false, CalcPhase.Idle), (IsBold("A1"), IsBold("A300"), session.Status.Calculation.Phase));

        // Beside its range nothing is to be done.
        var rules = session.Scene(Nth(0))!.Rules;
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "C1", 1_000)));
        Assert.True(session.Scene(Nth(0))!.Rules.IsPrepared);
        Assert.Same(rules, session.Scene(Nth(0))!.Rules);
        Assert.True(IsBold("A1"));

        bool IsBold(string cell)
        {
            var scene = session.Scene(Nth(0))!;
            return scene.Rules.Apply(scene.Styles.Default, At(cell), ValueOf(session, 0, cell), out _).Font.Bold;
        }
    }

    [Fact]
    public async Task WhatFollowsAnEditIsCountedUntilNothingIsLeft()
    {
        // With this clock the piece of the edit is over at once, and the formulas are left for those behind it.
        const int SlowMs = 100;
        var session = await ReadAsync(Workbook(Rows(3, i => Formula($"B{i}", $"A{i}*2", 2 * i))));
        Assert.Equal(0, session.RestMs);
        Tick = 10;
        var published = 0;
        OnPublished = _ =>
        {
            published++;
            Thread.Sleep(SlowMs);
        };
        var reply = await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));
        await UntilIdleAsync(session);
        Assert.Equal(CellValue.Num(20), ValueOf(session, 0, "B2"));
        Assert.InRange(published, 2, 100);

        // A sleep can end a little early.
        Assert.InRange(session.RestMs, 0.9 * SlowMs * published, double.MaxValue);
        Assert.InRange(reply.WorkerMs, 0.001, double.MaxValue);

        // The next edit begins anew.
        var before = session.RestMs;
        OnPublished = null;
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 11)));
        await UntilIdleAsync(session);
        Assert.InRange(session.RestMs, 0.0001, before - 1);
    }

    [Fact]
    public async Task AFaultOfTheEngineCostsNoWorkbook()
    {
        // The clock is what the engine asks in the middle of its work, so it stands for any fault there.
        var session = await ReadAsync(Workbook(Rows(3, i => Formula($"B{i}", $"A{i}*2", 2 * i))));
        session.ShowView(Nth(0), Range("A1:C10"));
        await UntilIdleAsync(session);
        var looks = 0;
        Clock = () => ++looks == 2 ? throw new InvalidOperationException() : 0;
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));
        await UntilIdleAsync(session);
        Assert.True(looks > 2);

        // Nothing is right for sure any more, and nobody tries again until something is asked for.
        Assert.Equal(1, session.Faults);
        Assert.Equal((CellValue.Num(4), CellMark.Waiting, CalcPhase.WaitsForUser), (ValueOf(session, 0, "B2"), MarkOf(session, 0, "B2"), session.Status.Calculation.Phase));
        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(20), CalcStatus.Idle), (ValueOf(session, 0, "B2"), session.Status.Calculation));
        ExpectedFaults = 1;
    }

    [Fact]
    public async Task AFormulaThatTakesLongerThanAPieceIsDone()
    {
        // A piece is over with the second look at the clock, and a formula that is interrupted begins anew.
        var session = await ReadAsync(Workbook(Numbers(60_000)));
        Tick = 60;
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C1", "SUMIF(A1:A60000,\"<=4\")")));
        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        Assert.Equal(CellValue.Num(10), ValueOf(session, 0, "C1"));
    }

    [Fact]
    public async Task AnEditThatFinishesTheCalculationEndsTheWaitForIt()
    {
        // Both wait behind the first edit, so the second one comes right after the request and calculates all there is before its scene is published.
        var session = await ReadAsync(Workbook(Rows(3, i => Formula($"B{i}", $"A{i}*2", 2 * i))));
        HoldPublished();
        var first = session.EditAsync(Nth(0), Type(0, "A1", 4));
        await UntilPublishedAsync();
        var calculated = session.CalculateNowAsync();
        var second = session.EditAsync(Nth(0), Type(0, "A2", 10));
        Release();
        await DoneAsync(first);
        await DoneAsync(second);
        await UntilIdleAsync(session);
        await calculated.WaitAsync(Patience, Token);
        Assert.Equal((CellValue.Num(8), CellValue.Num(20)), (ValueOf(session, 0, "B1"), ValueOf(session, 0, "B2")));
    }

    [Fact]
    public async Task ATextFileThatIsCalculatedBeforeItIsReadCanBeEdited()
    {
        // The rest of a text file comes in another workbook than its first screen.
        Rest.Reset();
        var session = await OpenAsync(Text("a;b\n" + string.Concat(Enumerable.Range(1, 5_000).Select(i => $"{i};{i}\n"))));
        var calculated = session.CalculateNowAsync();
        await UntilAsync(() => session.HasEditor);
        Assert.False(session.Status.HasReadAll);
        Rest.Set();
        await calculated.WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal(CalcStatus.Idle, session.Status.Calculation);

        var reply = await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C1", "SUM(A2:A5001)")));
        Assert.Equal((EditRefusal.None, CellValue.Num(12_502_500)), (reply.Outcome.Refusal, ValueOf(session, 0, "C1")));
    }

    [Fact]
    public async Task ACalculationOfAFileThatTurnsOutTruncatedEnds()
    {
        Rest.Reset();
        var session = await OpenAsync(Text(string.Concat(Enumerable.Range(1, 5_000).Select(i => $"{i};{i}\n"))), new CsvOptions(MaxRows: 3_000));
        var calculated = session.CalculateNowAsync();
        await UntilAsync(() => session.HasEditor);
        Rest.Set();
        await calculated.WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.True(session.Csv!.RowsNotLoaded > 0);
        Assert.Equal((CalcStatus.Idle, false), (session.Status.Calculation, session.HasEditor));
    }

    [Fact]
    public async Task WhatReadsASheetThatCannotBeReadIsNotCurrentAfterAnEdit()
    {
        // The way from A1 to A2 goes through the second sheet, which is damaged behind its formula.
        var session = await OpenAsync(Workbook(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"2\">" + Formula("A2", "Sheet2!A1", 2) + Formula("B2", "A2+1", 3) + Formula("C2", "A1+1", 2) + "</row>",
            "<row r=\"1\">" + Formula("A1", "Sheet1!A1*2", 2) + "</row><bad"));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);
        Assert.NotNull(session.FailureOf(Nth(1)));

        // Nothing has changed, so the values of the file are what they should be.
        Assert.Equal(CalcStatus.Idle, session.Status.Calculation);
        Assert.Empty(session.Scene(Nth(0))!.Facts.Marks);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilIdleAsync(session);
        Assert.True(session.Scene(Nth(0))!.Facts.Area.Contains(Range("A1:C2")));
        Assert.Equal((CellMark.Stale, CellMark.Stale, null), (MarkOf(session, 0, "A2"), MarkOf(session, 0, "B2"), MarkOf(session, 0, "C2")));
        Assert.Equal((CellValue.Num(2), CellValue.Num(11)), (ValueOf(session, 0, "A2"), ValueOf(session, 0, "C2")));
        Assert.Equal(new CalcStatus(CalcPhase.Idle, 2, false) { HasUnknown = true }, session.Status.Calculation);
    }

    [Fact]
    public async Task AnEditBeforeASheetIsFoundToBeDamagedReachesWhatReadsIt()
    {
        Rest.Reset();
        var session = await OpenAsync(Workbook(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"2\">" + Formula("A2", "Sheet2!A1", 2) + "</row>",
            "<row r=\"1\">" + Formula("A1", "Sheet1!A1*2", 2) + "</row><bad"));
        session.ShowView(Nth(0), Range("A1:C20"));
        OnPublished = published => AssertNothingWrong(published, 0, (row, _) => row == 0 ? 10 : 20);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        Rest.Set();
        await UntilIdleAsync(session);
        Assert.NotNull(session.FailureOf(Nth(1)));
        Assert.Equal(CellMark.Stale, MarkOf(session, 0, "A2"));
        Assert.Equal(new CalcStatus(CalcPhase.Idle, 1, false) { HasUnknown = true }, session.Status.Calculation);
    }

    [Fact]
    public async Task DisposeCancelsTheWaitForACalculation()
    {
        var session = await ReadAsync(Workbook(Rows(5_000, i => Formula($"B{i}", $"$A$1*{i}", i))));
        Tick = 1;
        HoldPublished();
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        await UntilPublishedAsync();
        var calculated = session.CalculateNowAsync();
        await UntilPublishedAsync();
        Assert.False(calculated.IsCompleted);
        session.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => calculated.WaitAsync(Patience, Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.CalculateNowAsync().WaitAsync(Patience, Token));
    }

    /// <summary>
    /// Every workbook of the corpus gets edits one after the other without a wait for the calculation in between, while its view moves and formulas are asked for. In the end
    /// each value that a full calculation of a twin calls current is the same, and as many cells are not.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnEditDuringACalculationEndsAsAFullCalculation(int seed)
    {
        // The clock ends each piece of the calculation after a few looks at it.
        Tick = 3;
        var unfinished = 0;
        OnPublished = session => unfinished += session.Status.Calculation.Phase == CalcPhase.Calculating ? 1 : 0;
        var files = Directory.EnumerateFiles(Path.Combine(TestData.Root, "testdata", "sheets-corpus"), "*.xls?", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        Assert.True(files.Count > 35, $"{files.Count} files");
        var (made, apart, compared, formulas) = (0, 0, 0L, 0L);
        foreach (var path in files)
        {
            var id = Path.GetFileNameWithoutExtension(path);
            var random = new Random(unchecked((int)$"{seed} {id}".Aggregate(2166136261u, (hash, c) => (hash ^ c) * 16777619)));
            using var file = OpenToCalculate(path);
            file.ReadAll(Token);
            var twin = file.Workbook;
            var calculator = new Calculator(twin, new CalcOptions(CultureInfo.InvariantCulture, () => Now));
            var editor = new WorkbookEditor(twin, calculator, new EditOptions());
            CalculateWhole(calculator);
            var session = await OpenAsync(path, openWorkbook: OpenToCalculate);
            var sheets = twin.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).ToList();
            var replies = new List<Task<EditReply>>();
            var expected = new List<EditRefusal>();
            for (var i = 0; i < 25; i++)
            {
                var sheet = sheets[random.Next(sheets.Count)];
                var edit = NextEdit(random, sheet);
                replies.Add(session.EditAsync(sheet.Id, edit, EditNeeds.AllSheets));
                expected.Add(edit(editor).Refusal);
                CalculateWhole(calculator);
                session.ShowView(sheet.Id, new CellRange(Place(random, sheet), new CellRef(CellRef.MaxRows - 1, 40)));
                _ = session.SetManualAsync(twin.Calc.Manual);
                if (random.Next(3) == 0)
                {
                    await DoneAsync(replies[^1]);
                }
            }

            var refusals = (await Task.WhenAll(replies).WaitAsync(Patience, Token)).Select(reply => reply.Outcome.Refusal).ToList();
            if (refusals.Zip(expected).FirstOrDefault(pair => pair.First != pair.Second) is { First: var got, Second: var wants } && got != wants)
            {
                // Which cells belong to an array goes by what was calculated before the edit, so from there on they are two workbooks.
                Assert.True(got == EditRefusal.PartOfArray || wants == EditRefusal.PartOfArray, $"{id}: {got} and not {wants}");
                apart++;
                continue;
            }

            made += expected.Count(refusal => refusal == EditRefusal.None);
            await session.CalculateNowAsync().WaitAsync(Patience, Token);
            await UntilIdleAsync(session);
            Assert.Equal((CalcPhase.Idle, editor.State), (session.Status.Calculation.Phase, session.Status.State));
            Assert.True(calculator.NotCurrentCells == session.Status.Calculation.NotCurrent, $"{id}: {session.Status.Calculation.NotCurrent} cells are not current, and {calculator.NotCurrentCells} after a full calculation");

            // The scenes are what is shown, and the model is what is saved.
            var scenes = sheets.ConvertAll(sheet => session.Scene(sheet.Id)!);
            session.Dispose();
            await session.Stopped.WaitAsync(Patience, Token);
            foreach (var (sheet, scene) in sheets.Zip(scenes))
            {
                var cells = session.StoppedWorkbook.Sheets[sheet.Index].Cells;
                foreach (var at in sheet.Cells.CellsInRowOrder().Union(cells.CellsInRowOrder()))
                {
                    var (value, wanted) = (cells.Get(at.Row, at.Col), sheet.Cells.Get(at.Row, at.Col));
                    Assert.True(value == scene.Sheet.Cells.Get(at.Row, at.Col), $"{id}: {sheet.Index}!{at} is not shown as it is");
                    if (calculator.StateOf(sheet.Id, at) is CellState.Current or CellState.NotSupported)
                    {
                        Assert.True(value == wanted, $"{id}: {sheet.Index}!{at} is {value.Kind} and not the {wanted.Kind} of a full calculation");
                        compared++;
                        formulas += sheet.Cells.Formula(at.Row, at.Col) >= 0 ? 1 : 0;
                    }
                }
            }

            Assert.Equal((0, 0), (editor.Failures, calculator.Failures));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{files.Count} files, {made} edits, {unfinished} times something still waited, {apart} files that went apart, {compared} cells, {formulas} formulas");
        Assert.True(apart <= 2, $"{apart} files went apart");
        Assert.True(made > files.Count * 12 && unfinished > files.Count * 3 && formulas > 1_000, $"{made} edits, {unfinished} times something waited, {formulas} formulas: too little was done");
    }

    // The results of some files are not those of their formulas, and Sheets keeps them until something they read is changed. A file that asks for it is calculated whole.
    private static XlsxFile OpenToCalculate(string path)
    {
        var file = XlsxFile.Open(path);
        file.Workbook.Calc = file.Workbook.Calc with { FullCalcOnLoad = true };
        return file;
    }

    private static void CalculateWhole(Calculator calculator)
    {
        calculator.MarkAll();
        Assert.True(calculator.Run(() => false));
    }

    // The editor is the one of the session or of its twin, so everything is found out here.
    private static Func<WorkbookEditor, EditOutcome> NextEdit(Random random, Worksheet sheet)
    {
        var (id, at, other, number) = (sheet.Id, Place(random, sheet), Place(random, sheet), random.Next(-50, 50));
        var rows = new CellRange(new CellRef(at.Row, 0), new CellRef(at.Row, CellRef.MaxColumns - 1));
        var column = new CellRef(0, other.Col).ToString().TrimEnd('1');
        return random.Next(10) switch
        {
            0 or 1 or 2 => editor => editor.SetValues(id, at, new[,] { { CellValue.Num(number) } }),
            3 => editor => editor.SetFormula(id, at, string.Create(CultureInfo.InvariantCulture, $"SUM({column}1:{column}{other.Row + 1})+{number}")),
            4 => editor => editor.SetFormula(id, at, string.Create(CultureInfo.InvariantCulture, $"IF({column}{other.Row + 1}>{number},{column}{other.Row + 1}*2,NOW())")),
            5 => editor => editor.Clear(id, new CellRange(at, at), ClearWhat.Contents),
            6 => editor => editor.Insert(id, rows, ShiftKind.InsertRows),
            7 => editor => editor.Delete(id, rows, ShiftKind.DeleteRows),
            8 => editor => editor.Undo(),
            _ => editor => editor.Redo(),
        };
    }

    private static CellRef Place(Random random, Worksheet sheet) =>
        new(random.Next(Math.Clamp(sheet.Cells.RowCount + 2, 1, 200)), random.Next(Math.Clamp(sheet.Cells.ColumnCount + 1, 1, 30)));

    /// <summary>Every number of the cells of whom something is said is the one it should be, or it is said that it is not.</summary>
    private static void AssertNothingWrong(WorkbookSession session, int sheet, Func<int, int, double> expected)
    {
        if (session.Scene(Nth(sheet)) is not { } scene || scene.Facts.Area.Last.Row < 0)
        {
            return;
        }

        var (cells, area) = (scene.Sheet.Cells, scene.Facts.Area);
        for (var row = area.First.Row; row <= Math.Min(area.Last.Row, scene.Sheet.UsedRows - 1); row++)
        {
            for (var col = area.First.Col; col <= Math.Min(area.Last.Col, cells.ColumnCount - 1); col++)
            {
                if (cells.KindOf(row, col) == CellKind.Number && !scene.Facts.Marks.ContainsKey(new CellRef(row, col)))
                {
                    Assert.True(cells.Get(row, col).Number == expected(row, col), $"an outdated value in row {row + 1}, column {col + 1} is not marked");
                }
            }
        }
    }
}
