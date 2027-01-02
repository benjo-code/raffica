using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

/// <summary>What the worker cannot show must not cost the user what was entered: the session goes on, the edit counts, and it is said that something is missing.</summary>
public sealed class SessionSurvivalTests : SessionFixture
{
    private const string TopRule = "<conditionalFormatting sqref=\"A1:A300\"><cfRule type=\"top10\" priority=\"1\" dxfId=\"0\" rank=\"1\"/></conditionalFormatting>";

    [Fact]
    public async Task AnEditWhoseSceneCannotBeMadeCountsAndTheNextOneIsShown()
    {
        var session = await ReadAsync(Workbook(Numbers(3), Numbers(3)));
        var before = session.Scene(Nth(0))!;
        BeforeScene = BreakFirst;
        var reply = await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));
        await UntilIdleAsync(session);

        Assert.True(reply.Outcome.IsDone);
        Assert.Equal((reply.State, true, true), (session.Status.State, session.Status.CanUndo, session.Status.HasUnshown));
        Assert.Same(before, session.Scene(Nth(0)));
        Assert.False(session.Stopped.IsCompleted);

        // It is tried again with the next change, and everything is there.
        BeforeScene = null;
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A3", 20)));
        Assert.Equal((CellValue.Num(10), CellValue.Num(20)), (ValueOf(session, 0, "A2"), ValueOf(session, 0, "A3")));
        Assert.False(session.Status.HasUnshown);
        ExpectedFaults = 1;
    }

    [Fact]
    public async Task AViewOfWhoseCellsNothingCanBeSaidIsNotAskedForEver()
    {
        var session = await ReadAsync(Workbook(Rows(3, i => Formula($"B{i}", $"B{i}", 0))));
        session.ShowView(Nth(0), Range("A1:C3"));
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C1", "C1+1")));
        await UntilIdleAsync(session);
        Assert.Equal(CellMark.Circular, MarkOf(session, 0, "C1"));

        BeforeScene = BreakFirst;
        session.ShowView(Nth(0), Range("A500:C600"));
        await UntilIdleAsync(session);
        Assert.False(session.Stopped.IsCompleted);
        BeforeScene = null;
        session.ShowView(Nth(0), Range("A1000:C1100"));
        await UntilIdleAsync(session);
        Assert.True(session.Scene(Nth(0))!.Facts.Area.Contains(At("A1050")));
        ExpectedFaults = 1;
    }

    private static void BreakFirst(int sheet)
    {
        if (sheet == 0)
        {
            throw new InvalidOperationException("a broken scene");
        }
    }

    [Fact]
    public async Task AnUndoWhoseSceneCannotBeMadeCounts()
    {
        var session = await ReadAsync(Workbook(Numbers(3)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));
        BeforeScene = BreakFirst;
        Assert.True((await DoneAsync(session.EditAsync(editor => editor.Undo()))).Outcome.IsDone);
        await UntilIdleAsync(session);
        Assert.Equal((0L, true, true), (session.Status.State, session.Status.CanRedo, session.Status.HasUnshown));
        ExpectedFaults = 1;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ColourRulesThatCannotBePreparedAreNotAppliedAndTheSessionGoesOn(bool isWhileReading)
    {
        void Break() => BeforeRules = _ => throw new InvalidOperationException("broken rules");
        if (isWhileReading)
        {
            Break();
        }

        var session = await ReadAsync(Write(new XlsxBuilder().Sheet(Numbers(300), after: TopRule).Build()));
        Assert.Null(session.Failure);
        Break();
        var reply = await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 1000)));
        await UntilIdleAsync(session);

        // Better no colour than a former one, and it is said that there is one less.
        var scene = session.Scene(Nth(0))!;
        Assert.Equal((reply.State, CellValue.Num(1000), 1), (scene.State, ValueOf(session, 0, "A2"), scene.SkippedRules));
        Assert.Equal((CalcPhase.Idle, false), (session.Status.Calculation.Phase, session.Status.HasUnshown));

        BeforeRules = null;
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A3", 2000)));
        await UntilIdleAsync(session);
        Assert.Equal(0, session.Scene(Nth(0))!.SkippedRules);
        ExpectedFaults = isWhileReading ? 2 : 1;
    }
}
