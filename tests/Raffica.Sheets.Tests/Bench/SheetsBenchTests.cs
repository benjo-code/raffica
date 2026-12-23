using System.Globalization;
using Raffica.Sheets.Tests.Support;
using Raffica.TestSupport;
using SheetsBench;
using Xunit;

namespace Raffica.Sheets.Tests.Bench;

public sealed class SheetsBenchTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var code = Program.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void ARunOfABuildWithAJitIsRefusedBeforeItMeasures()
    {
        var csv = Path.Combine(_folder.Path, "out.csv");

        var (code, output, error) = Run("run", "--data", _folder.Path, "--machine", "test", "--commit", "none", "--out", csv);

        Assert.Equal((2, string.Empty), (code, output));
        Assert.Contains("not a Native AOT publish", error, StringComparison.Ordinal);
        Assert.False(File.Exists(csv));
    }

    [Theory]
    [InlineData]
    [InlineData("measure")]
    [InlineData("first-screen")]
    [InlineData("first-screen", "--file", "missing.xlsx")]
    [InlineData("raw", "--file", "missing.xlsx")]
    public void WrongUseGivesTheUsageAndExitCode2(params string[] args)
    {
        var (code, _, error) = Run(args);
        Assert.Equal(2, code);
        Assert.Contains("usage:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AFirstScreenIsOneLineAndNoMoreThanItsRows()
    {
        var rows = string.Concat(Enumerable.Range(1, 500).Select(i => $"<row r=\"{i}\"><c><v>{i}</v></c></row>"));
        var xlsx = Path.Combine(_folder.Path, "a.xlsx");
        File.WriteAllBytes(xlsx, new XlsxBuilder().Sheet(rows).Build());
        Assert.Equal((0, "rows=101" + Environment.NewLine, string.Empty), Run("first-screen", "--file", xlsx));

        var csv = Path.Combine(_folder.Path, "a.csv");
        File.WriteAllText(csv, "a,b\n1,2\n3,4\n");
        Assert.Equal((0, "rows=3" + Environment.NewLine, string.Empty), Run("first-screen", "--file", csv));
    }

    [Fact]
    public void AFileThatIsNoWorkbookFailsWithoutItsPath()
    {
        var path = Path.Combine(_folder.Path, "a.xlsx");
        File.WriteAllText(path, "no zip");
        var (code, _, error) = Run("first-screen", "--file", path);
        Assert.Equal(1, code);
        Assert.DoesNotContain(_folder.Path, error, StringComparison.Ordinal);
    }

    [Fact]
    public void AWholeSampleReadsLooksAndSavesAndLeavesNoFile()
    {
        var file = Path.Combine(TestData.Root, "testdata", "sheets-corpus", "excel-formulas");
        var xlsx = Directory.EnumerateFiles(file, "*.xlsx").First();

        var (code, output, error) = Run("whole", "--file", xlsx);

        Assert.Equal((0, string.Empty), (code, error));
        var names = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[..line.IndexOf('=', StringComparison.Ordinal)]);
        Assert.Equal(["read", "read-cpu", "read-memory", "viewport", "save-unchanged", "save-one-cell", "save-memory"], names);
    }

    [Fact]
    public void TheJudgedFiguresAreTheThreeOfTheSpecWithTheirLimits()
    {
        var figures = Measurement.Figures(SamplesWith(read: [10, 30, 20], raw: [10, 9, 11]));

        Assert.Equal(
            [("first-screen", Measurement.CsvName, 100d), ("first-screen", Measurement.WorkbookName, 100d), ("span-over-raw", Measurement.WorkbookName, 2d), ("viewport", Measurement.WorkbookName, 2d)],
            figures.Where(figure => figure.Limit is not null).Select(figure => (figure.Metric, figure.File, figure.Limit!.Value)));

        // The medians 20 and 10: exactly at the limit is inside it.
        var ratio = figures.Single(figure => figure.Metric == "span-over-raw");
        Assert.Equal((2d, false), (ratio.Median, ratio.IsMissed));
        Assert.Equal("MiB", figures.Single(figure => figure.Metric == "read-memory").Unit);
    }

    [Fact]
    public void OneFigureOverItsLimitFailsTheVerdict()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        Assert.True(Report.Judge(Measurement.Figures(SamplesWith(read: [20], raw: [10])), output));
        Assert.False(Report.Judge(Measurement.Figures(SamplesWith(read: [20.1], raw: [10])), output));
        Assert.Contains("limit 2.000: MISSED", output.ToString(), StringComparison.Ordinal);
        Assert.True(new Figure("a", "b", "ms", 1, [double.NaN]).IsMissed);
    }

    [Fact]
    public void TheReportGrowsAndHasOneHeader()
    {
        var csv = Path.Combine(_folder.Path, "sub", "out.csv");
        Report.Append(csv, [new Figure("a", "b", "ms", 1, [3, 1, 2, 4])], "a, machine", "abc");
        Report.Append(csv, [new Figure("c", "d", "ms", null, [5])], "a, machine", "abc");

        var lines = File.ReadAllLines(csv);
        Assert.Equal(3, lines.Length);
        Assert.Equal(Report.Header, lines[0]);
        Assert.EndsWith(",a,b,2.500,1.000,4.000,4,ms,1.000,abc", lines[1], StringComparison.Ordinal);
        Assert.All(lines, line => Assert.Equal(11, line.Count(c => c == ',')));
    }

    private static Dictionary<(string Metric, string File), List<double>> SamplesWith(List<double> read, List<double> raw) => new()
    {
        [("first-screen", Measurement.CsvName)] = [1],
        [("first-screen", Measurement.WorkbookName)] = [1],
        [("viewport", Measurement.WorkbookName)] = [1],
        [("read", Measurement.WorkbookName)] = read,
        [("raw", Measurement.WorkbookName)] = raw,
        [("read-memory", Measurement.WorkbookName)] = [1],
    };
}
