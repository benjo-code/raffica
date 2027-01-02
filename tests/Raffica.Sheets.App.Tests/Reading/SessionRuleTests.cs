using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

/// <summary>Colour rules that only the engine can answer: when the worker asks it, and for what.</summary>
public sealed class SessionRuleTests : SessionFixture
{
    private static readonly string s_styles =
        $"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><cellXfs><xf/></cellXfs><dxfs><dxf><font><b/></font></dxf><dxf><font><i/></font></dxf></dxfs></styleSheet>";

    private static string Rule(string range, string formula, int priority = 1, bool stops = false, int look = 0) =>
        $"<conditionalFormatting sqref=\"{range}\"><cfRule type=\"expression\" priority=\"{priority}\" dxfId=\"{look}\"{(stops ? " stopIfTrue=\"1\"" : string.Empty)}><formula>{formula}</formula></cfRule></conditionalFormatting>";

    private string File(string rows, string rules, params string[] more) =>
        Write(more.Aggregate(new XlsxBuilder().Styles(s_styles).Sheet(rows, after: rules), (builder, sheet) => builder.Sheet(sheet)).Build());

    /// <summary>The cells of a column that a rule made bold, by the scene that is there: their row numbers.</summary>
    private static string Bold(WorkbookSession session, int first, int last, int sheet = 0, bool italic = false)
    {
        var scene = session.Scene(Nth(sheet))!;
        return string.Join(' ', Enumerable.Range(first, last - first + 1).Where(row =>
        {
            var font = scene.Rules.Apply(scene.Styles.Default, new CellRef(row - 1, 0), scene.Sheet.Cells.Get(row - 1, 0), out _, scene.Facts.Answers).Font;
            return italic ? font.Italic : font.Bold;
        }));
    }

    [Fact]
    public async Task ARuleFollowsAnEditOfTheCellItReads()
    {
        var session = await ReadAsync(File(Numbers(10), Rule("A1:A10", "$A1&gt;$C$1+Sheet2!$A$1"), Numbers(3)));
        Assert.Equal(string.Empty, Bold(session, 1, 10));

        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);
        Assert.Equal("2 3 4 5 6 7 8 9 10", Bold(session, 1, 10));
        Assert.Equal(CalcPhase.Idle, session.Status.Calculation.Phase);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "C1", 7)));
        await UntilIdleAsync(session);
        Assert.Equal("9 10", Bold(session, 1, 10));

        await DoneAsync(session.EditAsync(Nth(1), Type(1, "A1", 2)));
        await UntilIdleAsync(session);
        Assert.Equal("10", Bold(session, 1, 10));

        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        await UntilIdleAsync(session);
        Assert.Equal("2 3 4 5 6 7 8 9 10", Bold(session, 1, 10));
    }

    [Fact]
    public async Task ARuleThatReadsAWaitingCellColoursNothing()
    {
        // The second rule is less important, and nobody knows whether the first one stops it.
        var session = await ReadAsync(File(
            Rows(10, i => Formula($"B{i}", $"A{i}*2", 2 * i)), Rule("A1:A10", "$B1&gt;10", stops: true) + Rule("A1:A10", "$A1&gt;0", priority: 2, look: 1)));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);
        Assert.Equal(("6 7 8 9 10", "1 2 3 4 5"), (Bold(session, 1, 10), Bold(session, 1, 10, italic: true)));

        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A8", 1)));
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 100)));
        await UntilIdleAsync(session);
        Assert.Equal((CellMark.Waiting, CellMark.Waiting), (MarkOf(session, 0, "B2"), MarkOf(session, 0, "B8")));
        Assert.Equal(("6 7 9 10", "1 3 4 5"), (Bold(session, 1, 10), Bold(session, 1, 10, italic: true)));

        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal(("2 6 7 9 10", "1 3 4 5 8"), (Bold(session, 1, 10), Bold(session, 1, 10, italic: true)));
    }

    [Fact]
    public async Task ScrollingBringsTheAnswersOfTheNewRows()
    {
        var session = await ReadAsync(File(Numbers(5_000), Rule("A1:A5000", "MOD($A1,10)=0")));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);
        Assert.Equal("10 20 30 40", Bold(session, 1, 200));

        session.ShowView(Nth(0), Range("A3001:C3020"));
        await UntilIdleAsync(session);
        Assert.Equal("2990 3000 3010 3020 3030 3040", Bold(session, 2_900, 3_100));

        // Before the edge of what is known comes into view what is behind it is asked for.
        session.ShowView(Nth(0), Range("A3015:C3034"));
        await UntilIdleAsync(session);
        Assert.Equal("3000 3010 3020 3030 3040 3050", Bold(session, 2_900, 3_100));
    }

    [Fact]
    public async Task AMillionRowsWithAFormulaRuleCostTheView()
    {
        var session = await ReadAsync(File(Numbers(100), Rule("A1:A1048576", "$A1&gt;SUM($C$1:$C$1048576)")));
        Assert.Equal(0, session.AskedRules);

        // The view, and then the same with a page around it.
        session.ShowView(Nth(0), Range("A1001:C1020"));
        await UntilIdleAsync(session);
        Assert.Equal(20 + 60, session.AskedRules);

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1015", 7)));
        await UntilIdleAsync(session);
        Assert.Equal(2 * (20 + 60), session.AskedRules);
        Assert.Equal("1015", Bold(session, 1_001, 1_020));

        // The same view again asks nothing, and neither does one in the middle of what is known.
        session.ShowView(Nth(0), Range("A1001:C1020"));
        session.ShowView(Nth(0), Range("A1003:C1022"));
        await UntilIdleAsync(session);
        Assert.Equal(2 * (20 + 60), session.AskedRules);
    }

    [Fact]
    public async Task OldColoursAreShownForAMomentOnly()
    {
        // The rule goes by the last of many formulas, far from the view.
        var session = await ReadAsync(File(
            Rows(5_000, i => Formula($"B{i}", $"$C$1*{i}", i) + (i == 1 ? "<c r=\"C1\"><v>1</v></c>" + Formula("D1", "SUM(B1:B5000)", 12_502_500) : string.Empty)),
            Rule("A1:A10", "$D$1&gt;0")));
        session.ShowView(Nth(0), Range("A1:A20"));
        await UntilIdleAsync(session);
        Assert.Equal("1 2 3 4 5 6 7 8 9 10", Bold(session, 1, 10));

        var now = 0.0;
        var (left, uncoloured) = (0, 0);
        Clock = () => now += 0.5;
        OnPublished = s =>
        {
            var isColoured = Bold(s, 1, 10).Length > 0;
            left += isColoured ? 1 : 0;
            uncoloured += isColoured ? 0 : 1;
            Assert.True(!isColoured || now < 150, "an old colour stays");
        };
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "C1", -1)));
        await UntilIdleAsync(session);
        Assert.True(left > 0 && uncoloured > 1, $"{left} scenes with the old colours, {uncoloured} without");
        Assert.Equal(CellValue.Num(-12_502_500), ValueOf(session, 0, "D1"));

        OnPublished = null;
        await DoneAsync(session.EditAsync(editor => editor.Undo()));
        await UntilIdleAsync(session);
        Assert.Equal("1 2 3 4 5 6 7 8 9 10", Bold(session, 1, 10));
    }

    [Fact]
    public async Task ARuleWaitsForTheSheetItReads()
    {
        Rest.Reset();
        var session = await OpenAsync(File(Numbers(5), Rule("A1:A5", "$A1=Sheet2!$A$2") + Rule("A1:A5", "$A1=4", priority: 2), Numbers(1_000)));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilAsync(() => session.Scene(Nth(0))!.Facts.Answers is not null);
        Assert.Equal("4", Bold(session, 1, 5));

        Rest.Set();
        await UntilIdleAsync(session);
        Assert.Equal("2 4", Bold(session, 1, 5));
        Assert.Equal(0, session.Scene(Nth(0))!.SkippedRules);
    }

    [Fact]
    public async Task ARuleThatReadsAFormulaWithoutAValueWaitsForIt()
    {
        // Nobody asked for the formula by itself: it is outside the view, and found when the formulas are read.
        var coloured = new HashSet<string>();
        OnPublished = s =>
        {
            if (s.Scene(Nth(0))!.Facts.Answers is not null)
            {
                coloured.Add(Bold(s, 1, 5));
            }
        };
        Rest.Reset();
        var session = await OpenAsync(File(
            Rows(5, _ => string.Empty) + "<row r=\"500\">" + Formula("Y500", "Z500+0", 0) + Formula("Z500", "1+2", null) + "</row>",
            Rule("A1:A3", "$A1&gt;$Z$500") + Rule("A4:A5", "$A4&gt;$Y$500")));
        session.ShowView(Nth(0), Range("A1:C20"));
        Rest.Set();
        await UntilIdleAsync(session);

        Assert.Equal((CellValue.Num(3), "4 5"), (ValueOf(session, 0, "Z500"), Bold(session, 1, 5)));
        Assert.Equal(0, session.Scene(Nth(0))!.SkippedRules);
        Assert.Equal(["", "4 5"], coloured.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ARuleWaitsForASheetThatAnEditReachesThrough()
    {
        // C1 reads A1 by way of the second sheet, whose formula nobody knows yet when A1 is changed.
        Rest.Reset();
        var session = await OpenAsync(File(
            Rows(5, i => i == 1 ? Formula("C1", "Sheet2!B1", 1) : string.Empty),
            Rule("A2:A5", "$A2&gt;$C$1") + Rule("A2:A5", "$A2&gt;4", priority: 2, look: 1),
            "<row r=\"1\">" + Formula("B1", "Sheet1!A1", 1) + "</row>"));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilAsync(() => session.Scene(Nth(0))!.Facts.Answers is not null);
        Assert.Equal(("2 3 4 5", "5"), (Bold(session, 1, 5), Bold(session, 1, 5, italic: true)));

        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 3)));

        // The former colours go. What reads no formula is known all the same.
        await UntilAsync(() => (Bold(session, 1, 5), Bold(session, 1, 5, italic: true)) == (string.Empty, "5"));

        Rest.Set();
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(3), "4 5", "5"), (ValueOf(session, 0, "C1"), Bold(session, 1, 5), Bold(session, 1, 5, italic: true)));
    }

    [Fact]
    public async Task ARuleFollowsAFormulaThatEveryChangeReaches()
    {
        var session = await ReadAsync(File(
            Rows(5, i => i == 1 ? "<c r=\"B1\"><v>1</v></c>" + Formula("C1", "INDIRECT(&quot;B1&quot;)", 1) + Formula("D1", "C1+0", 1) : string.Empty),
            Rule("A2:A3", "$A2&gt;$C$1") + Rule("A4:A5", "$A4&gt;$D$1+1")));
        session.ShowView(Nth(0), Range("A1:D20"));
        await UntilIdleAsync(session);
        Assert.Equal("2 3 4 5", Bold(session, 1, 5));

        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "B1", 3)));
        await UntilIdleAsync(session);
        Assert.Equal(string.Empty, Bold(session, 1, 5));

        await session.SetManualAsync(false).WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(3), "5"), (ValueOf(session, 0, "D1"), Bold(session, 1, 5)));
    }

    [Fact]
    public async Task ARuleFollowsAValueThatNobodyKnewToBeOld()
    {
        // The file is calculated by hand, and what reads its formula without a value has one. That it is a wrong one is found by the calculation.
        var rows = Rows(5, i => i == 1 ? Formula("C1", "D1+0", 0) + Formula("D1", "1+2", null) : string.Empty);
        var session = await ReadAsync(Write(new XlsxBuilder().Styles(s_styles).Sheet(rows, after: Rule("A1:A5", "$A1&gt;$C$1"))
            .Workbook(after: "<calcPr calcMode=\"manual\"/>").Build()));
        session.ShowView(Nth(0), Range("A1:D20"));
        await UntilIdleAsync(session);

        await session.SetManualAsync(false).WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(3), "4 5"), (ValueOf(session, 0, "C1"), Bold(session, 1, 5)));
    }

    [Fact]
    public async Task ACopyThatCalculatesByHandColoursWhatItFound()
    {
        var session = await ReadAsync(File(Rows(5, i => i == 1 ? Formula("C1", "A1*1", 1) : string.Empty), Rule("A2:A5", "$A2&gt;$C$1")));
        session.ShowView(Nth(0), Range("A1:D20"));
        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A1", 3)));
        await UntilIdleAsync(session);
        Assert.Equal(string.Empty, Bold(session, 1, 5));

        // What is copied is calculated for that.
        await session.CopyOutAsync(Nth(0), Range("C1:C1"), Token).WaitAsync(Patience, Token);
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(3), "4 5"), (ValueOf(session, 0, "C1"), Bold(session, 1, 5)));
    }

    [Fact]
    public async Task OpeningAFileWithAllItsValuesAsksOnce()
    {
        var session = await OpenAsync(File(Rows(5, i => Formula($"B{i}", $"A{i}*2", 2 * i)), Rule("A1:A5", "$B1&gt;4"), Numbers(3)));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);

        // The view, and then the same with a page around it. The formulas are read behind that, and change nothing.
        Assert.Equal((5 + 5, "3 4 5"), (session.AskedRules, Bold(session, 1, 5)));
    }

    [Fact]
    public async Task OnlyRulesThatAreNotCalculatedAreSkipped()
    {
        var session = await OpenAsync(File(Numbers(5), Rule("A1:A5", "$A1=2") + Rule("A1:A5", "WEBSERVICE($A1)=4", priority: 2)));
        session.ShowView(Nth(0), Range("A1:C20"));
        await UntilIdleAsync(session);

        Assert.Equal((1, "2"), (session.Scene(Nth(0))!.SkippedRules, Bold(session, 1, 5)));
    }

    [Fact]
    public async Task WithTheCalculationByHandATypedFormulaHasItsResultAtOnce()
    {
        var session = await ReadAsync(Workbook(Rows(3, i => Formula($"B{i}", $"A{i}*2", 2 * i))));
        session.ShowView(Nth(0), Range("A1:D10"));
        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        await DoneAsync(session.EditAsync(Nth(0), Type(0, "A2", 10)));

        // As in Excel: from the values its cells have now, and nothing else is calculated.
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C1", "A2+1")));
        Assert.Equal((CellValue.Num(11), null), (ValueOf(session, 0, "C1"), MarkOf(session, 0, "C1")));
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C2", "B2+1")));
        Assert.Equal((CellValue.Num(5), CellMark.Waiting), (ValueOf(session, 0, "C2"), MarkOf(session, 0, "C2")));
        await UntilIdleAsync(session);
        Assert.Equal((CellValue.Num(4), CalcPhase.WaitsForUser), (ValueOf(session, 0, "B2"), session.Status.Calculation.Phase));

        await session.CalculateNowAsync().WaitAsync(Patience, Token);
        Assert.Equal((CellValue.Num(20), CellValue.Num(21), null), (ValueOf(session, 0, "B2"), ValueOf(session, 0, "C2"), MarkOf(session, 0, "C2")));
    }

    [Fact]
    public async Task ATypedFormulaThatTakesLongIsShownWhenItIsDone()
    {
        var session = await ReadAsync(Workbook(Numbers(2_000)));
        session.ShowView(Nth(0), Range("A1:D10"));
        await session.SetManualAsync(true).WaitAsync(Patience, Token);
        Tick = 5;
        await DoneAsync(session.EditAsync(Nth(0), TypeFormula(0, "C2", "SUM(A1:A2000)")));
        await UntilIdleAsync(session);

        Assert.Equal((CellValue.Num(2_001_000), null), (ValueOf(session, 0, "C2"), MarkOf(session, 0, "C2")));
        Assert.Equal(CalcPhase.Idle, session.Status.Calculation.Phase);
    }
}
