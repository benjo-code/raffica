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
        var result = evaluator.Evaluate(Nth(0), new CellRef(0, 5), "COUNTIFS(A1:A60000,\"t1*\",B1:B60000,\"x\")", isArray: true);

        // t1 and t10 to t19 are 11 of the 100 texts; the column of "x" is judged only where the first criterion holds.
        Assert.Equal(5_500, result[0, 0].Number);
        Assert.Equal(101, evaluator.TextsJudged);
    }

    // The ranges are walked block by block. Whatever blocks they begin in and wherever cells are missing, the result is that of looking at one cell after the other.
    [Fact]
    public void RangesThatBeginAnywhereInTheirBlocksGiveWhatTheirCellsSay()
    {
        const int Rows = 3_300;
        string[] asked = [">=5", "a", "<>a", "a*", "", "<>", "=", "5", "TRUE", "#N/A", "<b"];
        var random = new Random(533);
        var book = new CalcBook();
        var sheet = book.Workbook.Sheets[0];
        for (var column = 0; column < 7; column++)
        {
            for (var row = 0; row < Rows; row++)
            {
                // The middle block of every other column was never written, one column has nothing but numbers, and one more texts than are remembered without a hash.
                if (column % 2 == 0 || row is < 1_024 or >= 2_048)
                {
                    var value = column switch
                    {
                        5 => CellValue.Num(random.Next(12)),
                        4 => CellValue.Str("abc"[random.Next(3)] + random.Next(700).ToString(s_culture)),
                        _ => s_values[random.Next(s_values.Length)],
                    };
                    if (value.Kind != CellKind.Empty)
                    {
                        sheet.SetValue(new CellRef(row, column), value);
                    }
                }
            }
        }

        var errors = 0;
        for (var i = 0; i < 400; i++)
        {
            var (height, width) = (random.Next(1, 2_600), random.Next(1, 3));
            var ranges = Enumerable.Range(0, 3).Select(_ => new CellRef(random.Next(0, 1_100), random.Next(0, 6))).ToArray();
            var texts = new[] { asked[random.Next(asked.Length)], asked[random.Next(asked.Length)] };
            var criteria = texts.Select(text => Criteria.Parse(CellValue.Str(text), s_culture)).ToArray();
            var (count, sum) = LookAtEach(sheet, ranges, criteria, height, width);
            var pairs = $"{Name(1)},\"{texts[0]}\",{Name(2)},\"{texts[1]}\"";
            Assert.Equal(count, book.One($"COUNTIFS({pairs})", "J1").Number);
            Assert.Equal(sum, book.One($"SUMIFS({Name(0)},{pairs})", "J1"));
            errors += sum.Kind == CellKind.Error ? 1 : 0;

            string Name(int range) => $"{ranges[range]}:{new CellRef(ranges[range].Row + height - 1, ranges[range].Col + width - 1)}";
        }

        Assert.InRange(errors, 20, 380);
    }

    // So wide that the rows of a block are taken in several parts, and with columns between them that have no cells. The range to add up of a SUMIF has any size: only its first cell counts.
    [Fact]
    public void WideRangesAndASumRangeOfAnotherSizeGiveWhatTheirCellsSay()
    {
        string[] asked = [">=5", "<>a", "", "<>", "5", "<b"];
        var random = new Random(5333);
        var book = new CalcBook();
        var sheet = book.Workbook.Sheets[0];
        for (var column = 0; column < 260; column++)
        {
            for (var row = 0; row < 1_300; row++)
            {
                // Numbers mostly: with an error in nearly every range no sum would be compared.
                if (column % 7 != 3 && random.Next(20) == 0)
                {
                    sheet.SetValue(new CellRef(row, column), random.Next(4) == 0 ? CellValue.Str("abc"[random.Next(3)].ToString()) : CellValue.Num(random.Next(12)));
                }
            }
        }

        for (var i = 0; i < 24; i++)
        {
            var (height, width) = (random.Next(1, 1_200), random.Next(65, 130));
            var ranges = Enumerable.Range(0, 3).Select(_ => new CellRef(random.Next(0, 300), random.Next(0, 120))).ToArray();
            var texts = new[] { asked[random.Next(asked.Length)], asked[random.Next(asked.Length)] };
            var criteria = texts.Select(text => Criteria.Parse(CellValue.Str(text), s_culture)).ToArray();
            var (count, sum) = LookAtEach(sheet, ranges, criteria, height, width);
            var pairs = $"{Name(1, height, width)},\"{texts[0]}\",{Name(2, height, width)},\"{texts[1]}\"";
            Assert.Equal(count, book.One($"COUNTIFS({pairs})", "ZZ1").Number);
            Assert.Equal(sum, book.One($"SUMIFS({Name(0, height, width)},{pairs})", "ZZ1"));

            var (_, one) = LookAtEach(sheet, ranges[..2], criteria[..1], height, width);
            foreach (var (rows, columns) in new[] { (1, 1), (height + 1, width - 3), (Math.Max(1, height - 7), width + 90) })
            {
                Assert.Equal(one, book.One($"SUMIF({Name(1, height, width)},\"{texts[0]}\",{Name(0, rows, columns)})", "ZZ1"));
            }

            string Name(int range, int rows, int columns) => $"{ranges[range]}:{new CellRef(ranges[range].Row + rows - 1, ranges[range].Col + columns - 1)}";
        }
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

    /// <summary>What COUNTIFS and SUMIFS are, one cell after the other: how many places meet all criteria, and the sum there, or its first error.</summary>
    /// <param name="ranges">The first cells of the range to add up and of those the criteria look at.</param>
    private static (int Count, CellValue Sum) LookAtEach(Worksheet sheet, CellRef[] ranges, Criteria[] criteria, int height, int width)
    {
        var (count, sum) = (0, CellValue.Num(0));
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                if (criteria.Select((criterion, i) => criterion.Matches(At(i + 1))).All(matches => matches))
                {
                    count++;
                    sum = (sum.Kind, At(0)) switch
                    {
                        (CellKind.Error, _) => sum,
                        (_, { Kind: CellKind.Error } error) => error,
                        (_, { Kind: CellKind.Number } number) => CellValue.Num(sum.Number + number.Number),
                        _ => sum,
                    };
                }

                CellValue At(int range) => sheet.Cells.Get(ranges[range].Row + row, ranges[range].Col + column);
            }
        }

        return (count, sum);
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
