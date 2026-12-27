using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Functions;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

public sealed class CriteriaTests
{
    // M1:M18 of testdata/sheets-functions/inputs.tsv: every kind of value.
    private static readonly CellValue[] s_values =
    [
        CellValue.Num(5), CellValue.Str("5"), CellValue.Str("abc"), CellValue.Str("ABC"), CellValue.Bool(true), CellValue.Bool(false),
        CellValue.Err(CellError.NA), default, CellValue.Str(""), CellValue.Num(10), CellValue.Str("a*c"), CellValue.Str("~"), CellValue.Str(""),
        CellValue.Str("TRUE"), CellValue.Num(-3), CellValue.Str(">5"), CellValue.Str("abcd"), CellValue.Err(CellError.Div0),
    ];

    private static readonly CultureInfo s_culture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(">=5", "\">=5\"")]
    [InlineData("<>", "\"<>\"")]
    [InlineData("", "\"\"")]
    [InlineData("a*", "\"a*\"")]
    [InlineData("~*", "\"~*\"")]
    [InlineData("=TRUE", "\"=WAHR\"")]
    [InlineData("5", "\"5\"")]
    [InlineData("=", "\"=\"")]
    [InlineData("<>a*", "\"<>a*\"")]
    public void TheCountIsExcels(string criterion, string inCases)
    {
        var criteria = Criteria.Parse(CellValue.Str(criterion), s_culture);

        Assert.Equal(CountOfExcel($"COUNTIF(Inputs!M1:M18,{inCases})"), s_values.Count(value => criteria.Matches(value)));
    }

    [Fact]
    public void ANumberCriterionMatchesTheNumberAndTextsThatReadAsIt()
    {
        var criteria = Criteria.Parse(CellValue.Num(5), s_culture);

        Assert.True(criteria.Matches(CellValue.Num(5)));
        Assert.True(criteria.Matches(CellValue.Str(" 5.0")));
        Assert.False(criteria.Matches(CellValue.Bool(true)));
        Assert.False(criteria.Matches(default));
    }

    [Fact]
    public void ACriterionThatMayBeADateIsRefused()
    {
        Assert.Throws<CalculationStoppedException>(() => Criteria.Parse(CellValue.Str(">=1 May"), s_culture));
        Assert.Throws<CalculationStoppedException>(() => Criteria.Parse(CellValue.Num(5), s_culture).Matches(CellValue.Str("1 May")));
    }

    [Fact]
    public void CountifsOver50000RowsReadsEachTextOnce()
    {
        var book = new CalcBook();
        var sheet = book.Workbook.Sheets[0];
        for (var row = 0; row < 50_000; row++)
        {
            sheet.SetValue(new CellRef(row, 0), CellValue.Str("t" + (row % 100).ToString(s_culture)));
            sheet.SetValue(new CellRef(row, 1), CellValue.Str("x"));
        }

        var evaluator = book.Evaluator;
        var result = evaluator.Evaluate(0, new CellRef(0, 5), "COUNTIFS(A1:A60000,\"t1*\",B1:B60000,\"x\")", isArray: true);

        // t1 and t10 to t19 are 11 of the 100 texts; the column of "x" is judged only where the first criterion holds.
        Assert.Equal(5_500, result[0, 0].Number);
        Assert.Equal(101, evaluator.TextsJudged);
    }

    [Fact]
    public void WholeColumnsAreCountedWithoutWalkingThem()
    {
        var book = CalcBook.With(("A1", 1), ("B2", "x"));

        Assert.Equal((2 * 1_048_576) - 2, book.One("COUNTIF(A:B,\"\")", "D1").Number);
        Assert.Equal(1_048_575, book.One("COUNTIFS(A:A,\"\",C:C,\"\")", "D1").Number);
    }

    [Fact]
    public void TwoCellsFarApartAreCountedWithoutWalkingTheCellsBetween()
    {
        var book = CalcBook.With(("A1", 1), ("XFD100000", 2));
        var watch = Stopwatch.StartNew();

        Assert.Equal((16_384L * 100_000) - 2, book.One("COUNTIF(A1:XFD100000,\"\")", "A200000").Number);
        Assert.Equal(1, book.One("COUNTIF(A1:XFD100000,2)", "A200000").Number);
        Assert.Equal(2, book.One("SUMIF(A1:XFD100000,\">1\")", "A200000").Number);
        Assert.Equal(3, book.One("SUMIF(A1:XFD100000,\"<>x\")", "A200000").Number);

        // Walking the box took more than ten seconds for one of these.
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 4);
    }

    [Fact]
    public void UniqueKeepsNoCopyOfTheTextsItCompares()
    {
        var book = new CalcBook();
        var sheet = book.Workbook.Sheets[0];
        var text = new string('\u00e4', 32_000);
        for (var row = 0; row < 500; row++)
        {
            for (var column = 0; column < 20; column++)
            {
                sheet.SetValue(new CellRef(row, column), CellValue.Str(text));
            }
        }

        for (var row = 0; row < 70_000; row++)
        {
            sheet.SetValue(new CellRef(row, 30), CellValue.Str("t"));
        }

        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(1, book.Evaluate("ROWS(_xlfn.UNIQUE(A1:T500))", "AA1")[0, 0].Number);
        Assert.Equal(1, book.Evaluate("COLUMNS(_xlfn.UNIQUE(AE1:AE70000,TRUE))", "AA1")[0, 0].Number);

        // A key of the texts of a line held 640,000 characters for each of 500 lines.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 40_000_000);
    }

    [Fact]
    public void SequenceOfABillionIsNum()
    {
        var book = new CalcBook();

        Assert.Equal(CellError.Num, book.One("SEQUENCE(1000000,1000)").Error);

        // More rows than a sheet has is #VALUE! in Excel.
        Assert.Equal(CellError.Value, book.One("SEQUENCE(1E9)").Error);
    }

    private static int CountOfExcel(string formula)
    {
        string[] Lines(string name) => File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-functions", name));

        var number = Array.IndexOf(Lines("cases.tsv"), formula) + 1;
        Assert.True(number > 0, "No case: " + formula);
        var line = Lines("excel.tsv").Single(l => l.StartsWith(number.ToString(CultureInfo.InvariantCulture) + "\t", StringComparison.Ordinal));
        return int.Parse(line.Split('\t')[4], CultureInfo.InvariantCulture);
    }
}
