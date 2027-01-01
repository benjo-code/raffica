using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>What the cases of ExcelFunctionTests cannot ask: the time, the 1904 date system and the cost of a long REPT.</summary>
public sealed class DateFunctionTests
{
    private static CellValue One(CalcBook book, string formula, DateTime now)
    {
        var evaluator = new FormulaEvaluator(book.Workbook, new CalcOptions(book.Culture, () => now));
        return evaluator.Evaluate(Nth(0), default, formula, isArray: true)[0, 0];
    }

    [Fact]
    public void NowAndTodayComeFromTheOptions()
    {
        var book = new CalcBook();
        var now = new DateTime(2026, 12, 27, 18, 0, 0);

        Assert.Equal(CellValue.Num(46383.75), One(book, "NOW()", now));
        Assert.Equal(CellValue.Num(46383), One(book, "TODAY()", now));
        Assert.Equal(CellValue.Num(18), One(book, "HOUR(NOW())", now));
    }

    [Fact]
    public void OneFormulaSeesOneTime()
    {
        var book = new CalcBook();
        var minutes = 0;
        var evaluator = new FormulaEvaluator(book.Workbook, new CalcOptions(book.Culture, () => new DateTime(2026, 12, 27).AddMinutes(minutes++)));

        Assert.Equal(CellValue.Num(0), evaluator.Evaluate(Nth(0), default, "NOW()-NOW()", isArray: true)[0, 0]);
    }

    // The answers of Excel for a workbook with Date1904 (probed 2026-12-27).
    [Theory]
    [InlineData("DATE(1904,1,1)", 0d)]
    [InlineData("DATE(2000,1,1)", 35064d)]
    [InlineData("DATE(9999,12,31)", 2957003d)]
    [InlineData("DATE(1899,1,1)", 692136d)]
    [InlineData("DATE(4,1,1)", 0d)]
    [InlineData("DATE(3,13,1)", 0d)]
    [InlineData("YEAR(0)", 1904d)]
    [InlineData("MONTH(0)", 1d)]
    [InlineData("DAY(0)", 1d)]
    [InlineData("DAY(59)", 29d)]
    [InlineData("MONTH(59)", 2d)]
    [InlineData("YEAR(2957003)", 9999d)]
    [InlineData("DAY(\"2026-03-04\")", 4d)]
    public void The1904SystemCountsFrom1904(string formula, double expected)
    {
        var book = new CalcBook();
        book.Workbook.Date1904 = true;

        Assert.Equal(CellValue.Num(expected), book.One(formula));
    }

    [Theory]
    [InlineData("DATE(1903,12,31)")]
    [InlineData("DATE(1904,1,0)")]
    [InlineData("DATE(1900,2,29)")]
    [InlineData("DATE(0,1,1)")]
    [InlineData("YEAR(2957004)")]
    [InlineData("YEAR(-1)")]
    public void The1904SystemHasNoDaysBeforeOrAfterItsOwn(string formula)
    {
        var book = new CalcBook();
        book.Workbook.Date1904 = true;

        Assert.Equal(CellValue.Err(CellError.Num), book.One(formula));
    }

    [Fact]
    public void TodayCountsFrom1904Too()
    {
        var book = new CalcBook();
        book.Workbook.Date1904 = true;

        Assert.Equal(CellValue.Num(46383 - 1462), One(book, "TODAY()", new DateTime(2026, 12, 27)));
    }

    [Theory]
    [InlineData("REPT(\"x\",1E9)")]
    [InlineData("REPT(\"xxxxxxxxxx\",2000000000)")]
    [InlineData("SUBSTITUTE(REPT(\"a\",32767),\"a\",REPT(\"b\",32767))")]
    public void ALongReptIsAValueErrorWithoutTheMemory(string formula)
    {
        var book = new CalcBook();
        book.One("REPT(\"a\",2)");
        var before = GC.GetAllocatedBytesForCurrentThread();

        var result = book.One(formula);

        Assert.Equal(CellValue.Err(CellError.Value), result);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1_000_000);
    }
}
