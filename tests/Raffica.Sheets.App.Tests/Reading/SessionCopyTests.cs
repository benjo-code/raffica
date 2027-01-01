using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

/// <summary>What a session gives for the clipboard.</summary>
public sealed class SessionCopyTests : SessionFixture
{
    [Fact]
    public async Task ACopyHasTheTextTheCellsAndTheStateOfThatMoment()
    {
        var session = await ReadAsync(Workbook(Rows(3, i => i == 1 ? Formula("B1", "SUM(A1:A3)", 6) : string.Empty)));

        var first = await session.CopyOutAsync(Nth(0), Range("A1:B1"), Token).WaitAsync(Patience, Token);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var second = await session.CopyOutAsync(Nth(0), Range("A1:B1"), Token).WaitAsync(Patience, Token);

        Assert.Equal(("1\t6\r\n", 0L, false), (first.Text, first.State, first.HasOldResults));
        Assert.Equal(("10\t15\r\n", session.Status.State), (second.Text, second.State));
        Assert.NotEqual(first.Id, second.Id);
        Assert.True(CellFragment.TryRead(first.Cells, out var fragment));
        Assert.Equal(Range("A1:B1"), fragment.Range);
    }

    // The worker calculates for longer than an edit may: the copy goes on, and what it has is shown meanwhile.
    [Fact]
    public async Task ACopyCalculatesItsRangeFirst()
    {
        var session = await ReadAsync(Workbook(Rows(200, i => Formula($"B{i}", i == 1 ? "A1" : $"B{i - 1}+A{i}", i * (i + 1) / 2))));
        session.ShowView(Nth(0), Range("A190:C200"));
        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 101)));
        Assert.Equal(CellMark.Waiting, MarkOf(session, 0, "B200"));

        Tick = 5;
        var content = await session.CopyOutAsync(Nth(0), Range("B200"), Token).WaitAsync(Patience, Token);

        Assert.Equal(("20200\r\n", false), (content.Text, content.HasOldResults));
        Assert.Equal(20_200, ValueOf(session, 0, "B200").Number);
        Assert.Null(MarkOf(session, 0, "B200"));
    }

    // Sheets does not calculate this one, so its value is of any age once what it reads has changed.
    [Fact]
    public async Task AnOldResultIsNeverWrittenAsAText()
    {
        var session = await ReadAsync(Workbook(Rows(1, _ => Formula("B1", "NOSUCHFUNCTION(A1)", 5) + Formula("C1", "B1+A1", 6))));
        var before = await session.CopyOutAsync(Nth(0), Range("A1:C1"), Token).WaitAsync(Patience, Token);
        Assert.Equal(("1\t5\t6\r\n", false), (before.Text, before.HasOldResults));

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 2)));
        var content = await session.CopyOutAsync(Nth(0), Range("A1:C1"), Token).WaitAsync(Patience, Token);
        Assert.Equal((null, true, true), (content.Text, content.HasOldResults, content.Cells is not null));

        // Beside it everything is as it should be.
        Assert.Equal("2\r\n", (await session.CopyOutAsync(Nth(0), Range("A1"), Token).WaitAsync(Patience, Token)).Text);
    }

    // A result whose formula cannot be read looks like a number that somebody typed. After a change it can be of any age, and so can every number of its sheet.
    [Fact]
    public async Task AResultWithoutItsFormulaIsNotCopiedAsATextAfterAChange()
    {
        var session = await ReadAsync(Workbook(Rows(1, _ => "<c r=\"B1\"><f></f><v>5</v></c>"), Numbers(1)));
        var before = await session.CopyOutAsync(Nth(0), Range("B1"), Token).WaitAsync(Patience, Token);
        Assert.Equal(("5\r\n", false), (before.Text, before.HasOldResults));

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 2)));
        var content = await session.CopyOutAsync(Nth(0), Range("B1"), Token).WaitAsync(Patience, Token);
        Assert.Equal((null, true), (content.Text, content.HasOldResults));

        // The other sheet has all its formulas.
        Assert.Equal("1\r\n", (await session.CopyOutAsync(Nth(1), Range("A1"), Token).WaitAsync(Patience, Token)).Text);
    }

    // With iterations a circle keeps the value it had, which Excel would calculate anew. Without them it is 0, as in Excel.
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "0\r\n")]
    public async Task ACircleIsCopiedAsATextOnlyWithoutIterations(bool iterates, string? expected)
    {
        var workbook = new XlsxBuilder().Sheet(Rows(1, _ => Formula("B1", "C1/2+A1", 2) + Formula("C1", "B1", 2) + Formula("D1", "A1+1", 2)))
            .Workbook(after: iterates ? "<calcPr iterate=\"1\"/>" : string.Empty);
        var session = await ReadAsync(Write(workbook.Build()));
        Assert.Equal("2\r\n", (await session.CopyOutAsync(Nth(0), Range("B1"), Token).WaitAsync(Patience, Token)).Text);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 10)));
        var content = await session.CopyOutAsync(Nth(0), Range("B1"), Token).WaitAsync(Patience, Token);

        Assert.Equal((expected, iterates), (content.Text, content.HasOldResults));
        Assert.Equal("11\r\n", (await session.CopyOutAsync(Nth(0), Range("D1"), Token).WaitAsync(Patience, Token)).Text);
    }

    // What the range reads can be on a sheet that is still to come.
    [Fact]
    public async Task AChangedWorkbookIsReadToItsEndFirst()
    {
        Rest.Reset();
        var session = await OpenAsync(Workbook(Rows(1, _ => Formula("B1", "Sheet2!A1+A1", 2)), Numbers(3)));
        var plain = await session.CopyOutAsync(Nth(0), Range("B1"), Token).WaitAsync(Patience, Token);
        Assert.Equal("2\r\n", plain.Text);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 5)));
        var copying = session.CopyOutAsync(Nth(0), Range("B1"), Token);
        Assert.False(copying.IsCompleted);
        Rest.Set();
        Assert.Equal("6\r\n", (await copying.WaitAsync(Patience, Token)).Text);
    }

    [Fact]
    public async Task ACopyEndsWithItsTokenAndWithTheSession()
    {
        var session = await ReadAsync(Workbook(Rows(5, i => Formula($"B{i}", $"A{i}*2", i * 2))));
        using var gate = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        var held = session.EditAsync(Nth(0), _ =>
        {
            gate.Wait(Patience);
            return new Sheets.Editing.EditOutcome(Sheets.Editing.EditRefusal.Nothing, []);
        });
        var stopped = session.CopyOutAsync(Nth(0), Range("B1"), stop.Token);
        await stop.CancelAsync();
        gate.Set();
        await DoneAsync(held);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped.WaitAsync(Patience, Token));

        session.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.CopyOutAsync(Nth(0), Range("B1"), Token).WaitAsync(Patience, Token));
    }
}
