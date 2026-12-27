using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class EvaluatorTests
{
    private static CellValue Num(double value) => CellValue.Num(value);

    private static CellValue Err(CellError error) => CellValue.Err(error);

    [Fact]
    public void ANormalFormulaIntersects()
    {
        var book = CalcBook.With(("A1", 10), ("A2", 20), ("A3", 30));

        Assert.Equal(Num(40), book.One("A1:A3*2", "B2", isArray: false));
        Assert.Equal(Err(CellError.Value), book.One("A1:A3*2", "B9", isArray: false));
        Assert.Equal(Num(20), book.One("A1:A3", "B2", isArray: false));
        Assert.Equal(Num(60), book.One("SUM(A1:A3)", "B9", isArray: false));
        Assert.Equal(Num(2), book.One("{1,2}*2", "B9", isArray: false));
    }

    [Fact]
    public void AnArrayFormulaCalculatesTheWholeRange()
    {
        var book = CalcBook.With(("A1", 1), ("A2", 2), ("A3", 3));

        var result = book.Evaluate("A1:A3*2", "B9");

        Assert.Equal((3, 1), (result.GetLength(0), result.GetLength(1)));
        Assert.Equal([Num(2), Num(4), Num(6)], new[] { result[0, 0], result[1, 0], result[2, 0] });
    }

    [Fact]
    public void IfEvaluatesOnlyTheBranchItTakes()
    {
        var book = CalcBook.With(("A1", 1), ("Z1", 5));
        var watcher = new Watcher();

        var outcome = book.Evaluator.Calculate(Tree(book, "IF(A1=1,2,Z1)"), 0, default, isArray: false, watcher, out var result);

        Assert.Equal(Outcome.Calculated, outcome);
        Assert.Equal(Num(2), result![0, 0]);
        Assert.Equal(["0!A1"], watcher.Read);

        watcher.Read.Clear();
        book.Evaluator.Calculate(Tree(book, "IFERROR(A1,Z1)"), 0, default, isArray: false, watcher, out _);
        Assert.Equal(["0!A1"], watcher.Read);
    }

    [Fact]
    public void AnInterruptedCalculationGivesNoResult()
    {
        var book = CalcBook.With(("A1", 1));
        var watcher = new Watcher { IsInterrupted = true };

        var outcome = book.Evaluator.Calculate(Tree(book, "IFERROR(SUM(A:A),1)"), 0, default, isArray: false, watcher, out var result);

        Assert.Equal(Outcome.Interrupted, outcome);
        Assert.Null(result);
    }

    [Fact]
    public void WhatCannotBeCalculatedIsRefused()
    {
        var book = CalcBook.With(("A1", 1));

        foreach (var formula in new[] { "MEDIAN(A1)", "IFERROR(MEDIAN(A1),1)", "IFERROR(SUM(OFFSET(A1,{0,1},0)),1)", "IFERROR(_xlfn.XMATCH(1,A1:A2,3),1)", "IFERROR((A1,A1),1)" })
        {
            var outcome = book.Evaluator.Calculate(Tree(book, formula), 0, default, isArray: false, null, out var result);

            Assert.True(outcome == Outcome.Refused && result is null, formula);
            Assert.Equal(Err(CellError.Name), book.One(formula));
        }
    }

    [Fact]
    public void SeveralTextsOfIndirectAreTheFirstOneInANormalFormulaAndRefusedInAnArrayFormula()
    {
        var book = CalcBook.With(("A1", 1), ("A2", 2));

        Assert.Equal(Num(1), book.One("SUM(INDIRECT({\"A1\",\"A2\"}))", "C1", isArray: false));
        Assert.Equal(Err(CellError.Name), book.One("SUM(INDIRECT({\"A1\",\"A2\"}))", "C1"));
    }

    [Fact]
    public void ASheetThatWasNotReadIsNotCalculatedFrom()
    {
        var book = new CalcBook(sheets: ["A", "B"]);
        book.Workbook.Sheets[1].IsLoaded = false;

        Assert.Equal(Outcome.Refused, book.Evaluator.Calculate(Tree(book, "B!A1"), 0, default, isArray: false, null, out _));
    }

    [Fact]
    public void AWholeColumnReadsOnlyStoredBlocks()
    {
        var book = CalcBook.With(("A1", 1), ("A1000000", 2), ("B500000", "x"), ("XFD1048576", 3));

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(Num(3), book.One("SUM(A:A)", "C1"));
        Assert.Equal(Num(4), book.One("COUNTA(A:XFD)", "C1"));
        Assert.Equal(Num(6), book.One("SUM(1:1048576)", "C1"));

        // An array of the whole column alone would take far more.
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 4_000_000);
    }

    [Fact]
    public void AnArrayOverTheLimitIsNum()
    {
        var book = CalcBook.With(("A1", 1));

        Assert.Equal(Err(CellError.Num), book.One("A:XFD*2"));
        Assert.Equal(Err(CellError.Num), book.One("A:XFD"));
    }

    [Fact]
    public void AChainOf4000AdditionsIsCalculated()
    {
        var formula = "1" + string.Concat(Enumerable.Repeat("+1", 3999));

        Assert.Equal(Num(4000), OnASmallStack(() => CalcBook.With().One(formula)));
    }

    [Fact]
    public void ADeepTreeIsCalculatedOrRefusedOnASmallStack()
    {
        static string Nested(int depth)
        {
            var formula = "1";
            for (var i = 0; i < depth; i++)
            {
                formula = $"ABS(-(1+0*(1&{formula})^1))";
            }

            return formula;
        }

        Assert.Equal(Num(1), OnASmallStack(() => CalcBook.With().One(Nested(4))));

        var deep = OnASmallStack(() => CalcBook.With().One(Nested(64)));

        // Refused (#NAME?) or the value, never another one.
        Assert.True(deep == Num(1) || deep == Err(CellError.Name), $"{deep.Kind} {deep.Error}");
    }

    [Fact]
    public void AFormulaThatWouldHoldTooManyCharactersIsRefused()
    {
        var book = CalcBook.With(("A1", 1), ("B1", new string('a', 32_767)));
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(Err(CellError.Name), book.One("SUM((A1:A100000&B1)=1)"));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1_000_000_000);
    }

    [Fact]
    public void AFormulaThatWouldHoldTooManyValuesIsRefused()
    {
        var book = CalcBook.With(("A1", 1));
        var options = new CalcOptions(book.Culture, () => default) { MaxValuesHeld = 1_000 };
        var evaluator = new FormulaEvaluator(book.Workbook, options);

        // 400 cells read and 400 results; then more than 1,000 together.
        Assert.Equal(Num(1), evaluator.Evaluate(0, default, "SUM(A1:J40*1)", isArray: true)[0, 0]);
        Assert.Equal(Err(CellError.Name), evaluator.Evaluate(0, default, "SUM(A1:J40*1)+SUM(A1:J20*1)", isArray: true)[0, 0]);
    }

    [Fact]
    public void AConstantBelowTheSmallestNormalNumberIsZero() => Assert.Equal(Num(1), CalcBook.With().One("1E-320*1E+300+5E-324+1E-400+1"));

    [Fact]
    public void GermanCultureReadsAndWritesCommas()
    {
        var book = new CalcBook(CultureInfo.GetCultureInfo("de-DE"));

        Assert.Equal(Num(2.5), book.One("\"1,5\"+1"));
        Assert.Equal(CellValue.Str("1,5"), book.One("1.5&\"\""));
    }

    [Fact]
    public void ATextIsCutAt32767Characters()
    {
        var book = CalcBook.With(("A1", new string('a', 30_000)));

        Assert.Equal(32_767, book.One("A1&A1").TextLength);
    }

    private static FormulaTree Tree(CalcBook book, string formula) => new TreeCache(book.Workbook).Of(0, default, formula);

    private static CellValue OnASmallStack(Func<CellValue> calculate)
    {
        CellValue result = default;
        var thread = new Thread(() => result = calculate(), 256 * 1024);
        thread.Start();
        thread.Join();
        return result;
    }

    private sealed class Watcher : IReadWatcher
    {
        public List<string> Read { get; } = [];

        public bool IsInterrupted { get; set; }

        public void Reads(int sheet, CellRange range) => Read.Add($"{sheet}!{range}");
    }

    [Theory]
    [InlineData("LEN(\"\U0001F600\")")]
    [InlineData("LEN(A1)")]
    [InlineData("LEFT(\"\U0001F600ab\",2)")]
    [InlineData("RIGHT(\"ab\U0001F600\")")]
    [InlineData("MID(\"\U0001F600ab\",2,1)")]
    [InlineData("FIND(\"a\",\"\U0001F600a\")")]
    [InlineData("FIND(\"\U0001F600\",\"a\")")]
    [InlineData("SEARCH(\"?b\",\"\U0001F600b\")")]
    [InlineData("IFERROR(LEN(\"\U0001F600\"),1)")]
    public void CharactersOfTwoUnitsAreNotCountedInAFileOfCompatibilityVersion2(string formula)
    {
        var book = CalcBook.With(("A1", "\U0001F600"));
        book.Workbook.CompatibilityVersion = 2;

        var outcome = book.Evaluator.Calculate(Tree(book, formula), 0, default, isArray: false, null, out var result);

        Assert.True(outcome == Outcome.Refused && result is null, formula);
    }

    [Fact]
    public void WithoutTheSettingACharacterOfTwoUnitsCountsAsTwo()
    {
        var book = new CalcBook();

        Assert.Equal(Num(2), book.One("LEN(\"\U0001F600\")"));
        book.Workbook.CompatibilityVersion = 1;
        Assert.Equal(Num(2), book.One("LEN(\"\U0001F600\")"));
        book.Workbook.CompatibilityVersion = 2;
        Assert.Equal(Num(2), book.One("LEN(\"ab\")"));
        Assert.Equal(CellValue.Str("\U0001F600"), book.One("TRIM(\" \U0001F600 \")"));
    }

    // Excel reads a date in these, or may in another language: Sheets cannot, so it gives no value.
    [Theory]
    [InlineData("de-DE", "4. März 2026")]
    [InlineData("de-DE", "4.März.2026")]
    [InlineData("de-DE", "4M\u00C4RZ")]
    [InlineData("de-DE", "4. Mär. 2026")]
    [InlineData("de-DE", "4. Mrz 2026")]
    [InlineData("de-DE", "4. Septem 2026")]
    [InlineData("de-DE", "4. Dez. 2026")]
    [InlineData("de-DE", "4 Okt 2026")]
    [InlineData("de-DE", "März 2026")]
    [InlineData("de-DE", "Mär 4")]
    [InlineData("de-DE", "4. März 2026 12:00")]
    [InlineData("de-DE", "March 4, 2026")]
    [InlineData("de-DE", "4-Mar")]
    [InlineData("en-US", "4 May")]
    [InlineData("de-DE", "4.3")]
    [InlineData("de-DE", "4/3")]
    [InlineData("de-DE", "4-3")]
    [InlineData("de-DE", "4 / 3")]
    [InlineData("de-DE", "1.20")]
    [InlineData("de-DE", "10/20")]
    [InlineData("de-DE", "3/2026")]
    [InlineData("de-DE", "4. 3. 2026")]
    [InlineData("de-DE", "4/3 12:00 PM")]
    [InlineData("en-US", "4/3")]
    [InlineData("en-US", "12:00 4-3")]
    public void ADateTextThatSheetsCannotReadIsRefused(string culture, string text)
    {
        var book = CalcBook.With(("A1", text));
        var evaluator = new FormulaEvaluator(book.Workbook, new CalcOptions(CultureInfo.GetCultureInfo(culture), () => default));

        foreach (var formula in new[] { "A1+0", "YEAR(A1)", "-A1", "IFERROR(MONTH(A1),0)" })
        {
            var tree = Tree(book, formula);
            var outcome = evaluator.Calculate(tree, 0, default, isArray: false, null, out var result);

            Assert.True(outcome == Outcome.Refused && result is null, formula);
        }
    }

    [Theory]
    [InlineData("de-DE", "abc")]
    [InlineData("de-DE", "März")]
    [InlineData("de-DE", "Item 4")]
    [InlineData("de-DE", "Marz 4")]
    [InlineData("de-DE", "4 3")]
    [InlineData("de-DE", "4.3.")]
    [InlineData("de-DE", "4/3/")]
    [InlineData("de-DE", "1/2/3/4")]
    [InlineData("en-US", "1.2.3.4")]
    public void AnOtherTextIsNoNumber(string culture, string text)
    {
        var book = CalcBook.With(("A1", text));
        var evaluator = new FormulaEvaluator(book.Workbook, new CalcOptions(CultureInfo.GetCultureInfo(culture), () => default));

        Assert.Equal(Err(CellError.Value), evaluator.Evaluate(0, default, "A1+0", isArray: false)[0, 0]);
    }
}
