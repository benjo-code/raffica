using System.Globalization;
using Raffica.Sheets.Tests.Support;
using Raffica.TestSupport;
using SheetsBench;
using SheetsCorpus.Generate;
using SkiaSharp;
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
    [InlineData("scroll", "--file", "missing.xlsx")]
    [InlineData("render", "--file", "missing.xlsx", "--out", "a.png")]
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
    public void AScrollSampleGivesItsTwoPercentilesAndNothingElse()
    {
        foreach (var file in new[] { SmallWorkbook(), SmallCsv() })
        {
            var (code, output, error) = Run("scroll", "--file", file);

            Assert.Equal((0, string.Empty), (code, error));
            var values = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('=')).ToList();
            Assert.Equal(["scroll-p95", "scroll-p99"], values.Select(value => value[0]));
            var (p95, p99) = (double.Parse(values[0][1], CultureInfo.InvariantCulture), double.Parse(values[1][1], CultureInfo.InvariantCulture));
            Assert.True(p95 > 0 && p99 >= p95);
        }
    }

    [Fact]
    public void AScrollSampleIsAWheelAndAThumbOverTheWholeSheet()
    {
        var places = Scroll.Places(1_000_000).ToList();

        Assert.Equal(1000, places.Count);
        Assert.Equal(Enumerable.Range(1, 500).Select(i => i * 48d), places[..500]);
        Assert.Equal(1_000_000, places[^1]);
        Assert.Equal(Enumerable.Range(1, 500).Select(i => i * 2000d), places[500..]);
    }

    [Fact]
    public void ThePercentileIsTheValueThatSoManyOfAHundredDoNotPass()
    {
        double[] times = [.. Enumerable.Range(1, 1000).Reverse().Select(i => (double)i)];
        Assert.Equal((950d, 990d), (Samples.Percentile(times, 95), Samples.Percentile(times, 99)));
    }

    [Theory]
    [InlineData("1", 1536, 864)]
    [InlineData("1.25", 1920, 1080)]
    [InlineData("2", 3072, 1728)]
    public void ARenderedPictureHasTheAskedSizeAndNoTextOfTheFileInTheOutput(string scale, int width, int height)
    {
        var png = Path.Combine(_folder.Path, "a.png");

        var (code, output, error) = Run("render", "--file", SmallWorkbook(), "--out", png, "--scale", scale);

        Assert.Equal((0, string.Empty), (code, error));
        Assert.Equal($"width={width} height={height}" + Environment.NewLine, output);
        using var picture = SKBitmap.Decode(png);
        Assert.Equal((width, height), (picture.Width, picture.Height));
    }

    [Fact]
    public void ARenderedPictureShowsTheAskedSheetFromTheAskedCell()
    {
        var file = Path.Combine(_folder.Path, "two.xlsx");
        File.WriteAllBytes(file, new XlsxBuilder().Sheet("<row r=\"1\"><c><v>1</v></c></row>").Sheet("<row r=\"400\"><c><v>1</v></c></row>").Build());

        byte[] Picture(params string[] options)
        {
            var png = Path.Combine(_folder.Path, "b.png");
            Assert.Equal(0, Run(["render", "--file", file, "--out", png, .. options]).Code);
            return File.ReadAllBytes(png);
        }

        var first = Picture();
        var second = Picture("--sheet", "2");
        Assert.Equal(first, Picture("--sheet", "1"));
        Assert.NotEqual(first, second);
        Assert.NotEqual(second, Picture("--sheet", "2", "--at", "A390"));
        Assert.Equal(1, Run("render", "--file", file, "--out", Path.Combine(_folder.Path, "c.png"), "--sheet", "3").Code);
        Assert.False(File.Exists(Path.Combine(_folder.Path, "c.png")));
    }

    [Theory]
    [InlineData]
    [InlineData("--out", "a.xlsx")]
    [InlineData("--out", "a.png", "--at", "nowhere")]
    [InlineData("--out", "a.png", "--sheet", "0")]
    [InlineData("--out", "a.png", "--scale", "0")]
    [InlineData("--out", "a.png", "--scale", "NaN")]
    [InlineData("--out", "a.png", "--scale", "100")]
    [InlineData("--out", "a.png", "--scale")]
    [InlineData("--out", "a.png", "--zoom", "2")]
    public void WrongOptionsOfRenderGiveTheUsageAndLeaveTheFile(params string[] options)
    {
        var file = SmallWorkbook();
        var before = File.ReadAllBytes(file);

        var (code, output, error) = Run(["render", "--file", file, .. options]);

        Assert.Equal((2, string.Empty), (code, output));
        Assert.Contains("usage:", error, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Fact]
    public void TheJudgedFiguresAreThoseOfTheSpecWithTheirLimits()
    {
        var figures = Measurement.Figures(SamplesWith(read: [10, 30, 20], raw: [10, 9, 11]));

        Assert.Equal(
            [("first-screen", Measurement.CsvName, 100d), ("first-screen", Measurement.WorkbookName, 100d), ("span-over-raw", Measurement.WorkbookName, 2d), ("viewport", Measurement.WorkbookName, 2d),
                ("scroll-p95", Measurement.CsvName, 16d), ("scroll-p99", Measurement.CsvName, 25d), ("scroll-p95", Measurement.WorkbookName, 16d), ("scroll-p99", Measurement.WorkbookName, 25d),
                ("first-edit", Measurement.WorkbookName, 16d), ("edit-few", Measurement.WorkbookName, 16d), ("calc-viewport", Measurement.WorkbookName, 2d),
                ("first-edit", Measurement.FormulasName, 16d), ("edit-few", Measurement.FormulasName, 16d), ("calc-viewport", Measurement.FormulasName, 2d)],
            figures.Where(figure => figure.Limit is not null).Select(figure => (figure.Metric, figure.File, figure.Limit!.Value)));

        Assert.Equal(figures.Count, figures.Select(figure => (figure.Metric, figure.File)).Distinct().Count());

        // The medians 20 and 10: exactly at the limit is inside it.
        var ratio = figures.Single(figure => figure.Metric == "span-over-raw");
        Assert.Equal((2d, false), (ratio.Median, ratio.IsMissed));
        Assert.Equal("MiB", figures.Single(figure => figure.Metric == "read-memory").Unit);
    }

    [Fact]
    public void TheEngineFiguresCarryTheirLimits()
    {
        var samples = SamplesWith(read: [1], raw: [1]);
        foreach (var metric in new[] { "prepare", "edit-many", "full", "calc-memory" })
        {
            samples[(metric, Measurement.FormulasName)] = [500];
        }

        var figures = Measurement.Figures(samples).Where(figure => figure.File == Measurement.FormulasName).ToList();

        Assert.Equal(
            [("first-edit", 16d), ("edit-few", 16d), ("calc-viewport", 2d)],
            figures.Where(figure => figure.Limit is not null).Select(figure => (figure.Metric, figure.Limit!.Value)));
        Assert.Equal(
            [("prepare", "ms"), ("edit-many", "ms"), ("full", "ms"), ("calc-memory", "MiB")],
            figures.Where(figure => figure.Limit is null).Select(figure => (figure.Metric, figure.Unit)));
    }

    [Fact]
    public void TheCalculateSampleRunsOnASmallFile()
    {
        var folder = Path.Combine(TestData.Root, "testdata", "sheets-corpus", "excel-formulas");

        var (code, output, error) = Run("calculate", "--file", Directory.EnumerateFiles(folder, "*.xlsx").First());

        Assert.Equal((0, string.Empty), (code, error));
        Assert.Equal(["prepare", "first-edit", "edit-few", "calc-viewport", "calc-memory"], Names(output));
    }

    [Fact]
    public void TheCalculateSampleMakesEveryEditOfTheLargeWorkbooks()
    {
        LargeFiles.Write(_folder.Path, rows: 200);

        var (code, output, error) = Run("calculate", "--file", Path.Combine(_folder.Path, Measurement.FormulasName));

        Assert.Equal((0, string.Empty), (code, error));
        Assert.Equal(["prepare", "first-edit", "edit-few", "edit-many", "edit-hits", "edit-name", "edit-zone", "calc-viewport", "full", "calc-memory"], Names(output));

        (code, output, error) = Run("calculate", "--file", Path.Combine(_folder.Path, Measurement.WorkbookName));

        Assert.Equal((0, string.Empty), (code, error));
        Assert.Equal(["prepare", "first-edit", "edit-few", "calc-viewport", "calc-memory"], Names(output));
    }

    [Fact]
    public void ItsOutputHoldsNoCellText()
    {
        var (code, output, error) = Run("calculate", "--file", SmallWorkbook());

        Assert.Equal((0, string.Empty), (code, error));
        Assert.All(
            output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries),
            line => Assert.Matches("^[a-z-]+=[0-9]+\\.[0-9]+$", line));
    }

    private static IEnumerable<string> Names(string output) =>
        output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(line => line[..line.IndexOf('=', StringComparison.Ordinal)]);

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

    private string SmallWorkbook()
    {
        var path = Path.Combine(_folder.Path, "small.xlsx");
        var rows = string.Concat(Enumerable.Range(1, 200).Select(i => $"<row r=\"{i}\"><c t=\"inlineStr\"><is><t>secret{i}</t></is></c><c><v>{i}</v></c></row>"));
        File.WriteAllBytes(path, new XlsxBuilder().Sheet(rows).Build());
        return path;
    }

    private string SmallCsv()
    {
        var path = Path.Combine(_folder.Path, "small.csv");
        File.WriteAllLines(path, Enumerable.Range(1, 200).Select(i => $"secret{i},{i}"));
        return path;
    }

    private static Dictionary<(string Metric, string File), List<double>> SamplesWith(List<double> read, List<double> raw) => new()
    {
        [("first-edit", Measurement.WorkbookName)] = [1],
        [("first-edit", Measurement.FormulasName)] = [1],
        [("edit-few", Measurement.WorkbookName)] = [1],
        [("edit-few", Measurement.FormulasName)] = [1],
        [("calc-viewport", Measurement.WorkbookName)] = [1],
        [("calc-viewport", Measurement.FormulasName)] = [1],
        [("first-screen", Measurement.CsvName)] = [1],
        [("first-screen", Measurement.WorkbookName)] = [1],
        [("viewport", Measurement.WorkbookName)] = [1],
        [("scroll-p95", Measurement.CsvName)] = [1],
        [("scroll-p95", Measurement.WorkbookName)] = [1],
        [("scroll-p99", Measurement.CsvName)] = [1],
        [("scroll-p99", Measurement.WorkbookName)] = [1],
        [("read", Measurement.WorkbookName)] = read,
        [("raw", Measurement.WorkbookName)] = raw,
        [("read-memory", Measurement.WorkbookName)] = [1],
    };
}
