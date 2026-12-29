using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using SheetsCorpus.Generate;
using Xunit;

namespace Raffica.Sheets.Tests.Corpus;

public sealed class CorpusToolTests : IDisposable
{
    private const string Secret = "TOPSECRET";
    private const string FormulaXml = "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1*2</f><v>2</v></c><c r=\"C1\"><f>A1*3</f><v>3</v></c></row>";

    private static readonly string s_corpus = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var code = Program.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private string At(params string[] parts) => Path.Combine([_folder.Path, .. parts]);

    private string Write(string name, byte[] content)
    {
        var path = At(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private string Write(string name, string content) => Write(name, Encoding.UTF8.GetBytes(content));

    private static byte[] WithChain() => new XlsxBuilder()
        .Sheet(FormulaXml)
        .Part("xl/calcChain.xml", $"<calcChain xmlns=\"{XlsxBuilder.Main}\"><c r=\"B1\" i=\"1\"/><c r=\"C1\"/></calcChain>", "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml")
        .Relationship("xl/workbook.xml", XlsxBuilder.Rel + "/calcChain", "calcChain.xml")
        .Build();

    // A corpus of two files.
    private string SmallCorpus()
    {
        var root = At("corpus");
        var licence = Write("LICENSE", "a licence");
        foreach (var (id, name, content) in new[] { ("one", "one.xlsx", WithChain()), ("two", "two.csv", "a,b\n1,2\n"u8.ToArray()) })
        {
            var file = Write(name, content);
            Assert.Equal((0, ""), Added(Run("add", file, "--root", root, "--id", id, "--source", "a test", "--license", "MIT", "--license-file", licence)));
        }

        return root;

        static (int, string) Added((int Code, string Output, string Error) result) => (result.Code, result.Error);
    }

    private static void Change(string root, Action<CorpusManifest> change)
    {
        var manifest = CorpusManifest.Load(root);
        change(manifest);
        manifest.Save(root);
    }

    [Fact]
    public void TheGeneratorGivesTheSameBytesTwice()
    {
        Assert.All(Generator.Files, file => Assert.Equal(file.Build(), file.Build()));

        Assert.Equal(0, Run("generate", "--out", At("first")).Code);
        var written = Directory.EnumerateFiles(At("first"), "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(At("first"), p).Replace('\\', '/'));
        Assert.Equal(Generator.Files.Select(f => f.Path).Order(StringComparer.Ordinal), written.Order(StringComparer.Ordinal));
        Assert.All(Generator.Files, file => Assert.Equal(file.Build(), File.ReadAllBytes(At("first", file.Path))));
    }

    [Fact]
    public void TheCommittedGeneratedFilesEqualTheGenerators()
    {
        var entries = CorpusManifest.Load(s_corpus).Files.Where(f => f.Id.StartsWith("generated-", StringComparison.Ordinal)).ToList();

        Assert.Equal(Generator.Files.Select(f => f.Path).Order(StringComparer.Ordinal), entries.Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.All(Generator.Files, file =>
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(file.Build()));
            Assert.Equal((hash, hash), (CorpusCheck.HashOf(Path.Combine(s_corpus, file.Path)), entries.Single(e => e.Path == file.Path).Sha256));
        });
    }

    [Fact]
    public void AGeneratedPackageDoesNotSayWhichSystemMadeIt()
    {
        var bytes = Generator.Files.First(f => f.Path.EndsWith(".xlsx", StringComparison.Ordinal)).Build();
        var directory = bytes.AsSpan().IndexOf("PK\x01\x02"u8);

        // The high byte of "version made by", and the attributes of the file.
        Assert.Equal(0, bytes[directory + 5]);
        Assert.Equal(0, BitConverter.ToInt32(bytes, directory + 38));
    }

    [Fact]
    public void CheckReportsAHashMismatchAnUnlistedFileABadLicenceAndAnUncoveredFeature()
    {
        var root = SmallCorpus();
        Assert.Equal(0, Run("check", "--root", root, "--allow-uncovered").Code);

        File.AppendAllText(Path.Combine(root, "two", "two.csv"), "3,4\n");
        File.WriteAllText(Path.Combine(root, "stray.XLSM"), "x");
        Change(root, m => m.Files[0].License = "Proprietary");
        var (code, output, error) = Run("check", "--root", root);

        Assert.Equal((1, ""), (code, error));
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Contains("two: the hash of two/two.csv differs from the manifest", lines);
        Assert.Contains("stray.XLSM: the file is not in the manifest", lines);
        Assert.Contains(lines, l => l.StartsWith("one: the licence 'Proprietary' is not in the allowed list", StringComparison.Ordinal));
        Assert.Contains("feature pivot-tables: no file of the corpus covers it", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("feature calc-chain", StringComparison.Ordinal) || l.StartsWith("feature csv", StringComparison.Ordinal));

        // Every tag that is required and not one of these files is reported.
        Assert.Equal(CorpusFeatures.Required.Count - 4, lines.Count(l => l.StartsWith("feature ", StringComparison.Ordinal)));
    }

    [Fact]
    public void CheckReportsWhatTheManifestSaysAndTheFilesDoNot()
    {
        var root = SmallCorpus();
        Change(root, m =>
        {
            m.Files[0].Features.Add("charts");
            m.Files[0].Retrieved = "yesterday";
            m.Files[1].LicenseFile = "licenses/none";
            m.Files.Add(new CorpusEntry { Id = "two", Path = "../two.csv", Source = "x", License = "MIT", LicenseFile = m.Files[0].LicenseFile, Retrieved = "2026-12-23" });
        });

        var output = Run("check", "--root", root, "--allow-uncovered").Output;

        Assert.Contains("one: the feature 'charts' is not found in one/one.xlsx", output, StringComparison.Ordinal);
        Assert.Contains("one: retrieved is missing", output, StringComparison.Ordinal);
        Assert.Contains("two: the licence file 'licenses/none' is missing", output, StringComparison.Ordinal);
        Assert.Contains("two: the id is used twice", output, StringComparison.Ordinal);
        Assert.Contains("two: the path '../two.csv' is not inside the corpus root", output, StringComparison.Ordinal);
    }

    [Fact]
    public void AddRefusesAnExistingIdAndAnUnlistedLicence()
    {
        var root = SmallCorpus();
        var before = Snapshot(root);
        string[] Add(string id, string licence, string file) => ["add", At(file), "--root", root, "--id", id, "--source", "a test", "--license", licence, "--license-file", At("LICENSE")];
        Write("broken.xlsx", "no package");

        Assert.Contains("already in the manifest", AssertRefused(Add("one", "MIT", "two.csv")), StringComparison.Ordinal);
        Assert.Contains("allowed list", AssertRefused(Add("three", "Proprietary", "two.csv")), StringComparison.Ordinal);
        Assert.Contains("lower-case", AssertRefused(Add("Th ree", "MIT", "two.csv")), StringComparison.Ordinal);
        Assert.Contains("not readable", AssertRefused(Add("three", "MIT", "broken.xlsx")), StringComparison.Ordinal);
        Assert.Contains("existing", AssertRefused(Add("three", "MIT", "LICENSE")), StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(root));

        static string AssertRefused(string[] args)
        {
            var (code, output, error) = Run(args);
            Assert.Equal((1, ""), (code, output));
            return error;
        }

        static string[] Snapshot(string root) => [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal), File.ReadAllText(CorpusManifest.PathIn(root))];
    }

    [Fact]
    public void AddFindsTheFeaturesOfAFile()
    {
        var files = CorpusManifest.Load(SmallCorpus()).Files;

        Assert.Equal(["calc-chain", "formulas", "values"], files[0].Features);
        Assert.Equal(["csv"], files[1].Features);
        Assert.Equal(("one/one.xlsx", "licenses/one-LICENSE"), (files[0].Path, files[0].LicenseFile));
    }

    [Fact]
    public void RunPrintsOneRowForEachFileAndFailsForABrokenOne()
    {
        var root = SmallCorpus();
        var good = Run("run", "--root", root, "--out", At("run.csv"));
        File.WriteAllText(Path.Combine(root, "one", "one.xlsx"), "broken");
        var bad = Run("run", "--root", root);

        Assert.Equal((0, ""), (good.Code, good.Error));
        Assert.Matches("^id,opens,saves,unloadedIdentical,rewriteEqual,ms\none,true,true,true,true,[0-9]+\ntwo,true,true,true,true,[0-9]+\n$", File.ReadAllText(At("run.csv")));
        Assert.Equal(1, bad.Code);
        Assert.Contains("one,false,false,false,false,", bad.Output, StringComparison.Ordinal);
        Assert.Contains("two,true,", bad.Output, StringComparison.Ordinal);
        Assert.StartsWith("one: ", bad.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void RunKeepsTheSavedWorkbooksForExcel()
    {
        var root = SmallCorpus();
        var source = Path.Combine(root, "one", "one.xlsx");

        Assert.Equal((0, ""), Kept(Run("run", "--root", root, "--keep", At("kept"))));
        Assert.Equal((0, ""), Kept(Run("run", "--root", root, "--keep", At("kept"))));

        // A CSV file has nothing to save yet.
        var written = Directory.EnumerateFiles(At("kept"), "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(At("kept"), p).Replace('\\', '/'));
        Assert.Equal(["plain/one.xlsx", "rewritten/one.xlsx"], written.Order(StringComparer.Ordinal));
        Assert.Equal(Package(source)["xl/worksheets/sheet1.xml"], Package(At("kept", "plain", "one.xlsx"))["xl/worksheets/sheet1.xml"]);
        Assert.NotEqual(Package(source)["xl/worksheets/sheet1.xml"], Package(At("kept", "rewritten", "one.xlsx"))["xl/worksheets/sheet1.xml"]);
        Assert.Equal(0, Run("compare", source, At("kept", "rewritten", "one.xlsx")).Code);

        static (int, string) Kept((int Code, string Output, string Error) result) => (result.Code, result.Error);
        static SavedPackage Package(string path) => new(File.ReadAllBytes(path));
    }

    [Fact]
    public void ACsvFileThatDoesNotPrintBackIsFound()
    {
        // The proof reads the file with a reader of its own.
        var path = Write("a.csv", "id;name;\r\n1;\"a \"\"b\"\";\r\n\r\nc\";\r\n2;x\r\n");
        using var file = CsvFile.Open(path);
        var import = file.ReadRest(TestContext.Current.CancellationToken);

        Assert.Null(CsvProof.Check(path, import));
        import.Workbook.Sheets[0].SetValue(new CellRef(2, 0), CellValue.Num(3));
        Assert.Equal("the cell A3 does not print back", CsvProof.Check(path, import));
    }

    [Fact]
    public void CompareSaysWhereTwoFilesDiffer()
    {
        var one = Write("one.xlsx", new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Build());
        var two = Write("two.xlsx", new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>2</v></c></row>").Build());

        Assert.Equal((0, "sheets-corpus compare: equal\n"), Result(Run("compare", one, one)));
        var (code, output, _) = Run("compare", one, two);

        Assert.Equal(1, code);
        Assert.Contains("A1", output, StringComparison.Ordinal);

        static (int, string) Result((int Code, string Output, string Error) result) => (result.Code, result.Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void EditSetsANumber()
    {
        var source = Write("source.xlsx", WithChain());

        Assert.Equal(0, Run("edit", "--in", source, "--out", At("edited.xlsx"), "--set", "0!A1=-2.5").Code);

        using var file = XlsxFile.Open(At("edited.xlsx"));
        file.ReadAll(TestContext.Current.CancellationToken);
        Assert.Equal(-2.5, file.Workbook.Sheets[0].Cells.Get(0, 0).Number);
        Assert.True(file.Workbook.Calc.FullCalcOnLoad);
        Assert.Contains("xl/calcChain.xml", new SavedPackage(File.ReadAllBytes(At("edited.xlsx"))).Names);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditClearsAFormulaAndKeepsTheChainOnlyWhenAsked(bool keeps)
    {
        var source = Write("source.xlsx", WithChain());
        string[] args = ["edit", "--in", source, "--out", At("edited.xlsx"), "--clear-formula", "0!B1"];

        Assert.Equal(0, Run([.. args, .. keeps ? ["--keep-calc-chain"] : Array.Empty<string>()]).Code);

        var saved = new SavedPackage(File.ReadAllBytes(At("edited.xlsx")));
        Assert.Equal(keeps, saved.Names.Contains("xl/calcChain.xml"));
        using var file = saved.Open();
        Assert.Equal((null, 2.0, "A1*3"), (file.Workbook.Sheets[0].FormulaText(new CellRef(0, 1)), file.Workbook.Sheets[0].Cells.Get(0, 1).Number, file.Workbook.Sheets[0].FormulaText(new CellRef(0, 2))));
    }

    [Fact]
    public void AnEditWithACurrentCalculationSetsNoFullCalcOnLoad()
    {
        // Also when the file asked for the calculation that it has got then.
        foreach (var calc in new[] { "", "<calcPr fullCalcOnLoad=\"1\"/>" })
        {
            var source = Write("source.xlsx", new XlsxBuilder().Sheet(FormulaXml).Workbook(after: calc).Build());

            Assert.Equal((0, ""), Edited(Run("edit", "--in", source, "--out", At("edited.xlsx"), "--set", "0!A1=5", "--calculate")));

            using var file = new SavedPackage(File.ReadAllBytes(At("edited.xlsx"))).Open();
            Assert.Equal((10.0, 15.0), (file.Workbook.Sheets[0].Cells.Get(0, 1).Number, file.Workbook.Sheets[0].Cells.Get(0, 2).Number));
            Assert.False(file.Workbook.Calc.FullCalcOnLoad);
        }

        static (int, string) Edited((int Code, string Output, string Error) result) => (result.Code, result.Error);
    }

    [Fact]
    public void AnEditAboveAnUnsupportedFormulaSetsIt()
    {
        var source = Path.Combine(s_corpus, "generated-unsupported", "generated-unsupported.xlsx");

        Assert.Equal(0, Run("edit", "--in", source, "--out", At("edited.xlsx"), "--set", "0!A1=9", "--calculate").Code);

        using var file = new SavedPackage(File.ReadAllBytes(At("edited.xlsx"))).Open();
        var sheet = file.Workbook.Sheets[0];
        Assert.True(file.Workbook.Calc.FullCalcOnLoad);
        Assert.Equal("MEDIAN(A1:A5)", sheet.FormulaText(new CellRef(0, 1)));

        // The median and what reads it keep their values, the sum has a new one.
        Assert.Equal([3.0, 6, 7, 60, 20], Enumerable.Range(0, 5).Select(row => sheet.Cells.Get(row, 1).Number));

        // A median is no reason as long as nothing it reads has changed. (What a structured reference reads is not known, so any change is one for it.)
        var median = Write("median.xlsx", new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>3</v></c><c r=\"B1\"><f>MEDIAN(A1:A5)</f><v>3</v></c></row>").Build());
        Assert.Equal(0, Run("edit", "--in", median, "--out", At("edited.xlsx"), "--set", "0!C1=1", "--calculate").Code);
        using var untouched = new SavedPackage(File.ReadAllBytes(At("edited.xlsx"))).Open();
        Assert.False(untouched.Workbook.Calc.FullCalcOnLoad);

        // Once it has an old value, no other change takes the question back.
        Assert.Equal(0, Run("edit", "--in", median, "--out", At("old.xlsx"), "--set", "0!A1=9", "--calculate").Code);
        Assert.Equal(0, Run("edit", "--in", At("old.xlsx"), "--out", At("again.xlsx"), "--set", "0!C1=1", "--calculate").Code);
        using var again = new SavedPackage(File.ReadAllBytes(At("again.xlsx"))).Open();
        Assert.True(again.Workbook.Calc.FullCalcOnLoad);
    }

    // Notes, the picture, the chart that reads the rows, the shape and the filter.
    [Theory]
    [InlineData("--insert-rows", "0!3:4", "B6 F1 A15", "A1:C15", "Rules!$C$2:$C$15", "4 18 32 10 14", "Rules!$C$2:$C$7")]
    [InlineData("--delete-rows", "0!2:2", "B3 F1 A12", "A1:C12", "Rules!$C$2:$C$12", "1 15 29 7 11", "Rules!$C$2:$C$4")]
    [InlineData("--delete-rows", "0!13:13", "B4 F1", "A1:C12", "Rules!$C$2:$C$12", "2 15 29 8 12", "Rules!$C$2:$C$5")]
    public void EditTakesWhatStandsOnRowsAlong(string option, string rows, string notes, string filter, string hits, string anchors, string first)
    {
        var source = Path.Combine(s_corpus, "generated-notes-chart-filter", "generated-notes-chart-filter.xlsx");

        var result = Run("edit", "--in", source, "--out", At("edited.xlsx"), option, rows, "--calculate");

        Assert.Equal((0, ""), (result.Code, result.Error));

        var saved = new SavedPackage(File.ReadAllBytes(At("edited.xlsx")));
        string All(string part, string element) => string.Join(' ', saved.Load(part).GetElementsByTagName(element).OfType<XmlElement>().Select(e => e.HasAttribute("ref") ? e.GetAttribute("ref") : e.InnerText));
        Assert.Equal((notes, filter), (All("xl/comments1.xml", "comment"), All("xl/worksheets/sheet1.xml", "autoFilter")));
        Assert.EndsWith(" " + hits, All("xl/charts/chart1.xml", "c:f"), StringComparison.Ordinal);
        Assert.EndsWith(" " + first, All("xl/charts/chart2.xml", "c:f"), StringComparison.Ordinal);
        Assert.Equal(anchors, All("xl/drawings/drawing1.xml", "xdr:row"));
        using var file = saved.Open();
        Assert.False(file.Workbook.Calc.FullCalcOnLoad);
    }

    [Theory]
    [InlineData("--insert-rows", "0!3", 0, "")]
    [InlineData("--delete-rows", "0!9:13", 1, "not saved (CellsMoved)")]
    [InlineData("--insert-rows", "0!1048576:1048576", 0, "")]
    [InlineData("--insert-rows", "0!2:1048576", 1, "refused (WouldPushCellsOff)")]
    [InlineData("--insert-rows", "0!4:3", 2, "")]
    [InlineData("--insert-rows", "0!0:3", 2, "")]
    [InlineData("--insert-rows", "0!3:4:5", 2, "")]
    [InlineData("--insert-rows", "0!B3", 2, "")]
    [InlineData("--delete-rows", "2!3:4", 2, "")]
    [InlineData("--delete-rows", "3:4", 2, "")]
    public void EditOfRowsSaysWhyItIsNotDone(string option, string rows, int code, string reason)
    {
        var source = Path.Combine(s_corpus, "generated-notes-chart-filter", "generated-notes-chart-filter.xlsx");

        var result = Run("edit", "--in", source, "--out", At("edited.xlsx"), option, rows);

        Assert.Equal(code, result.Code);
        Assert.Contains(reason, result.Output, StringComparison.Ordinal);
        Assert.Equal(code == 0, File.Exists(At("edited.xlsx")));
        Assert.Equal(2, Run("edit", "--in", source, "--out", At("both.xlsx"), option, rows, "--set", "0!A1=1").Code);
    }

    [Fact]
    public void CalculateFindsAPlantedDifference()
    {
        static byte[] Book(string sum, string now, string median) => new XlsxBuilder().Sheet(
            $"<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1+0.5</f><v>{sum}</v></c><c r=\"C1\"><f>NOW()</f><v>{now}</v></c><c r=\"D1\"><f>C1+1</f><v>{now}</v></c><c r=\"E1\"><f>MEDIAN(A1)</f><v>{median}</v></c></row>",
            name: Secret).Build();
        var right = Write("right.xlsx", Book("1.5", "46000", "1"));
        var wrong = Write("wrong.xlsx", Book("1.25", "45000", "1"));
        var other = Write("other.xlsx", Book("1.5", "45000", "2"));

        // The stored values of --in do not count, except for a formula that cannot be calculated.
        Assert.Equal((0, "sheets-corpus calculate: 4 formulas, 1 not calculated, 2 volatile cells left out, 0 difference(s)\n"), Result(Run("calculate", "--in", wrong, "--expect", right)));
        Assert.Equal((1, "sheet 1 B1: number, another number expected\nsheets-corpus calculate: 4 formulas, 1 not calculated, 2 volatile cells left out, 1 difference(s)\n"), Result(Run("calculate", "--in", right, "--expect", wrong)));
        Assert.Equal((1, "sheet 1 E1: number, another number expected (not calculated)\nsheets-corpus calculate: 4 formulas, 1 not calculated, 2 volatile cells left out, 1 difference(s)\n"), Result(Run("calculate", "--in", right, "--expect", other)));
        Assert.Equal(2, Run("calculate", "--in", right).Code);
        Assert.Equal(2, Run("calculate", "--in", right, "--expect", At("nothing.xlsx")).Code);

        static (int, string) Result((int Code, string Output, string Error) result) => (result.Code, result.Output.ReplaceLineEndings("\n"));
    }

    // Such a formula has no sign of its own in the text: it is refused at the values it meets, or because the file lost another one of its sheet.
    [Theory]
    [InlineData("<c r=\"C1\"><f>COUNTIF(A1:A3,\"1 Jan 2020\")</f><v>999</v></c><c r=\"D1\"><f>C1+1</f><v>1000</v></c><c r=\"E1\"><f>A1+1</f><v>9</v></c>", "3 formulas, 2 not", "")]
    [InlineData("<c r=\"B1\"><f t=\"shared\" si=\"5\"/><v>3</v></c><c r=\"C1\"><f>A1+1</f><v>777</v></c>", "1 formulas, 1 not", "sheet 1: a formula of the file cannot be read, so none of the sheet is calculated\n")]
    public void CalculateCountsWhatItCouldNotCalculate(string cells, string counts, string note)
    {
        byte[] Book(string content) => new XlsxBuilder().Sheet($"<row r=\"1\"><c r=\"A1\"><v>1</v></c>{content}</row>", name: Secret).Build();
        var source = Write("source.xlsx", Book(cells));
        var right = Write("right.xlsx", Book(cells.Replace("<v>9</v>", "<v>2</v>", StringComparison.Ordinal)));

        var (code, output, _) = Run("calculate", "--in", source, "--expect", right);

        Assert.Equal((0, $"{note}sheets-corpus calculate: {counts} calculated, 0 volatile cells left out, 0 difference(s)\n"), (code, output.ReplaceLineEndings("\n")));
    }

    [Fact]
    public void CalculateComparesTheCellsOfASpillAndTheErrorsExcelHasOtherNamesFor()
    {
        const string Array = "<c r=\"A1\" cm=\"1\"><f t=\"array\" ref=\"A1:A3\">_xlfn.SEQUENCE(3)</f><v>1</v></c>";
        var spilled = Write("spilled.xlsx", new XlsxBuilder().Sheet($"<row r=\"1\">{Array}</row><row r=\"2\"><c r=\"A2\"><v>2</v></c></row><row r=\"3\"><c r=\"A3\"><v>3</v></c></row>").Build());
        var shorter = Write("shorter.xlsx", new XlsxBuilder().Sheet($"<row r=\"1\">{Array}</row><row r=\"2\"><c r=\"A2\"><v>2</v></c></row>").Build());

        // Excel writes #VALUE! with value metadata for the errors a file cannot name.
        static byte[] Empty(string metadata) => new XlsxBuilder().Sheet(
            $"<row r=\"1\"><c r=\"A1\" t=\"e\" cm=\"1\"{metadata}><f t=\"array\" ref=\"A1\">_xlfn._xlws.FILTER(B1:B2,B1:B2&gt;0)</f><v>#VALUE!</v></c></row>").Build();
        var named = Write("named.xlsx", Empty(" vm=\"1\""));
        var plain = Write("plain.xlsx", Empty(""));

        Assert.Equal(0, Run("calculate", "--in", shorter, "--expect", spilled).Code);
        Assert.StartsWith("sheet 1 A3: number, nothing expected", Run("calculate", "--in", spilled, "--expect", shorter).Output, StringComparison.Ordinal);
        Assert.Equal(0, Run("calculate", "--in", plain, "--expect", named).Code);
        Assert.StartsWith("sheet 1 A1: error Calc, error Value expected", Run("calculate", "--in", named, "--expect", plain).Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--set", "0!A1")]
    [InlineData("--set", "7!A1=1")]
    [InlineData("--set", "x!A1=1")]
    [InlineData("--set", "0!A1=abc")]
    [InlineData("--clear-formula", "0!A1")]
    [InlineData("--clear-formula", "0!1A")]
    public void EditRefusesAPlaceThatIsNone(string option, string value)
    {
        var source = Write("source.xlsx", WithChain());

        Assert.Equal(2, Run("edit", "--in", source, "--out", At("edited.xlsx"), option, value).Code);
        Assert.False(File.Exists(At("edited.xlsx")));
    }

    [Fact]
    public void TheFunctionTableIsUpToDate()
    {
        var cases = Path.Combine(TestData.Root, "testdata", "sheets-functions", "cases.tsv");

        Assert.Equal((0, ""), Ran(Run("functions", "--out", At("functions.md"), "--cases", cases)));

        var committed = File.ReadAllText(Path.Combine(TestData.Root, "Docs", "sheets-functions.md")).ReplaceLineEndings("\n");
        Assert.Equal(committed, File.ReadAllText(At("functions.md")));

        static (int, string) Ran((int Code, string Output, string Error) result) => (result.Code, result.Error);
    }

    [Fact]
    public void TheFunctionTableCountsEachCaseOnceAndSaysTheArguments()
    {
        var cases = Write("cases.tsv", "SUM(1)+SUM(2)\n=_xlfn.XLOOKUP(1,A1,A1)\n\nIF(1,SUM(1))\n");

        Assert.Equal(0, Run("functions", "--out", At("functions.md"), "--cases", cases).Code);

        var text = File.ReadAllText(At("functions.md"));
        Assert.Contains("| SUM | 1 to 255 | no | 2 |\n", text, StringComparison.Ordinal);
        Assert.Contains("| XLOOKUP | 3 to 6 | no | 1 |\n", text, StringComparison.Ordinal);
        Assert.Contains("| COUNTIFS | 2 to 254, in steps of 2 | no | 0 |\n", text, StringComparison.Ordinal);
        Assert.Contains("| SORTBY | 2, 3, 5, 7, … 253 | no | 0 |\n", text, StringComparison.Ordinal);
        Assert.Contains("| NOW | 0 | yes | 0 |\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryFunctionOfTheEngineIsAFunctionOfExcel()
    {
        Assert.All(FunctionTable.All, function => Assert.True(ExcelFunctions.Names.Contains(function.Name), function.Name));
    }

    [Fact]
    public void TheCensusCountsFormulasAndNamesNothingElse()
    {
        var cells = "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f t=\"shared\" ref=\"B1:B2\" si=\"0\">SUM(A1)</f><v>1</v></c>"
            + $"<c r=\"C1\"><f>{Secret}({Secret}!A1)+MYSECRET(sum(1),SUM(2))</f><v>1</v></c><c r=\"D1\"><f>1+1</f><v>2</v></c><c r=\"E1\"><f>\"{Secret}</f><v>2</v></c></row>"
            + "<row r=\"2\"><c r=\"B2\"><f t=\"shared\" si=\"0\"/><v>0</v></c></row>";
        var rules = "<conditionalFormatting sqref=\"A1\"><cfRule type=\"expression\" priority=\"1\"><formula>SEARCH(\"a\",A1)</formula></cfRule></conditionalFormatting>"
            + "<dataValidations count=\"1\"><dataValidation type=\"list\" sqref=\"A1\"><formula1>_xlfn.XLOOKUP(1,A1,A1)</formula1></dataValidation></dataValidations>";
        var book = new XlsxBuilder()
            .Sheet(cells, after: rules, name: Secret)
            .Workbook(after: $"<definedNames><definedName name=\"{Secret}name\">COUNTIF({Secret}!A1,1)</definedName></definedNames>")
            .Build();
        var other = new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><f>SUM(1)</f><v>1</v></c></row>").Build();
        Write($"files/{Secret}.xlsx", book);
        Write($"files/{Secret}/{Secret}2.XLSM", other);
        Write($"files/{Secret}/broken.xlsx", "no package");
        Write($"files/{Secret}/notes.txt", "SUM(1)");

        var (code, output, error) = Run("census", "--root", At("files"));

        Assert.Equal((0, ""), (code, error));
        Assert.Equal(
            "function,files,formulas\nSUM,2,4\nCOUNTIF,1,1\nSEARCH,1,1\nXLOOKUP,1,1\nother,1,1\nunreadable,1,1\ntotal,2,9\n",
            output.ReplaceLineEndings("\n"));
        Assert.DoesNotContain(Secret, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("broken", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WrongArgumentsAreAUsageError()
    {
        string[][] wrong = [[], ["nothing"], ["check"], ["check", "--root"], ["run", "--rooot", "x"], ["compare", "a.xlsx"], ["table", "--root", "x"], ["generate"], ["edit", "--in", "a", "--out", "b"], ["calculate", "--in", "a"], ["functions"], ["census"], ["census", "x"]];

        Assert.All(wrong, args => Assert.Equal(2, Run(args).Code));
        Assert.Equal(1, Run("check", "--root", At("nothing")).Code);
        Assert.Equal(2, Run("compare", At("a.xlsx"), At("b.xlsx")).Code);
        Assert.Equal(2, Run("census", "--root", At("nothing")).Code);
        Assert.Equal(2, Run("functions", "--out", At("functions.md"), "--cases", At("nothing")).Code);
    }

    [Fact]
    public void TheTableIsTheSameOnEveryRunAndSortedById()
    {
        var root = SmallCorpus();
        Change(root, m => m.Files.Reverse());

        Assert.Equal(0, Run("table", "--root", root, "--out", At("one.md")).Code);
        Assert.Equal(0, Run("table", "--root", root, "--out", At("two.md")).Code);

        var text = File.ReadAllText(At("one.md"));
        Assert.Equal(text, File.ReadAllText(At("two.md")));
        Assert.DoesNotContain('\r', text);
        Assert.Contains("| one | a test | MIT | calc-chain, formulas, values | yes | yes | yes | yes |\n| two | a test | MIT | csv | yes | yes | – | – |\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ToolOutputHoldsNoCellText()
    {
        var root = At("corpus");
        var licence = Write("LICENSE", "a licence");
        byte[] Book(string text, string formula, string value) => new XlsxBuilder()
            .Sheet($"<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\"><f>{formula}</f><v>{value}</v></c></row>", name: Secret + text)
            .SharedStrings(Secret + text)
            .Workbook(after: $"<definedNames><definedName name=\"{Secret}{text}\">1</definedName></definedNames>")
            .Build();
        var one = Write("one.xlsx", Book("1", $"LEN(\"{Secret}\")", "9"));
        var two = Write("two.xlsx", Book("2", $"LEN(\"{Secret}2\")", "10"));
        var broken = Write("broken.xlsx", new XlsxBuilder().Sheet($"<row r=\"1\"><c r=\"A1\"><v>{Secret}</v></c></row>").Build());
        var unclosed = Write("unclosed.xlsx", new XlsxBuilder().Sheet().Part("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{XlsxBuilder.Main}\"><{Secret}></worksheet>").Build());
        var csv = Write("text.csv", $"{Secret},1\n\"{Secret}\"\"\",2\n");
        var binary = Write("binary.csv", $"{Secret}\0\n");
        var outputs = new List<(int Code, string Output, string Error)>();

        foreach (var file in new[] { one, two, broken, unclosed, csv, binary })
        {
            outputs.Add(Run("add", file, "--root", root, "--id", Path.GetFileNameWithoutExtension(file), "--source", "x", "--license", "MIT", "--license-file", licence));
        }

        outputs.Add(Run("check", "--root", root));
        outputs.Add(Run("run", "--root", root));
        outputs.Add(Run("table", "--root", root, "--out", At("table.md")));
        outputs.Add(Run("compare", one, two));
        outputs.Add(Run("compare", one, broken));
        outputs.Add(Run("compare", unclosed, one));
        outputs.Add(Run("edit", "--in", one, "--out", At("edited.xlsx"), "--set", "0!A1=1"));
        outputs.Add(Run("edit", "--in", broken, "--out", At("edited.xlsx"), "--set", "0!A1=1"));
        outputs.Add(Run("edit", "--in", one, "--out", At("edited.xlsx"), "--set", "0!A1=1", "--calculate"));
        outputs.Add(Run("calculate", "--in", one, "--expect", two));

        Assert.Equal([1, 1, 0, 1, 1, 2, 0, 0, 0, 1], outputs.Skip(6).Select(o => o.Code));
        Assert.All(outputs, o => Assert.DoesNotContain(Secret, o.Output + o.Error, StringComparison.OrdinalIgnoreCase));
        Assert.All(outputs, o => Assert.DoesNotContain(_folder.Path, o.Output + o.Error, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Secret, File.ReadAllText(At("table.md")) + File.ReadAllText(CorpusManifest.PathIn(root)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheFormulaWorkbookHoldsTheResultsOfTheEngine()
    {
        const int Rows = 1000;
        FormulaBooks.Write(At("formulas.xlsx"), Rows);
        using var file = XlsxFile.Open(At("formulas.xlsx"));
        file.ReadAll(TestContext.Current.CancellationToken);
        var calc = file.Workbook.Sheets[2];
        CellValue Cell(string cell) => calc.Cells.Get(CalcBook.At(cell).Row, CalcBook.At(cell).Col);

        Assert.Equal(["Rules", "Lookup", "Calc"], file.Workbook.Sheets.Select(sheet => sheet.Name));
        Assert.False(file.Workbook.Calc.FullCalcOnLoad);

        // Ten a rule, a chain, eight volatile ones, two blocks over the zones, six spills and the sum of one.
        Assert.Equal((11 * Rows) + 8 + 10 + 200 + 7, calc.Cells.CellsInRowOrder().Count(cell => calc.FormulaText(cell) is not null));
        Assert.Equal((1.0, 1000.0, 465.0), (Cell("K2").Number, Cell("K1001").Number, Cell("AM2").Number));
        Assert.Equal((30.0, 28.0), (Cell("AI11").Number, Cell("AG11").Number));
        Assert.All("A2 B2 C2 D2 H2 W2 Y2 AA2 AC3".Split(' '), cell => Assert.Equal(CellKind.Text, Cell(cell).Kind));
        Assert.DoesNotContain(calc.Cells.CellsInRowOrder(), cell => calc.Cells.Get(cell.Row, cell.Col).Kind == CellKind.Error);
        Assert.Equal(0, Run("calculate", "--in", At("formulas.xlsx"), "--expect", At("formulas.xlsx")).Code);

        FormulaBooks.Write(At("again.xlsx"), Rows);
        Assert.Equal(File.ReadAllBytes(At("formulas.xlsx")), File.ReadAllBytes(At("again.xlsx")));
    }

    [Fact]
    public void TheLargeFilesHoldTheSameRules()
    {
        const int Rows = 3000;
        LargeFiles.Write(_folder.Path, Rows);
        Assert.True(File.Exists(At(LargeFiles.FormulasName)));

        using var csv = CsvFile.Open(At(LargeFiles.CsvName));
        var import = csv.ReadRest(TestContext.Current.CancellationToken);
        using var xlsx = XlsxFile.Open(At(LargeFiles.WorkbookName));
        xlsx.ReadAll(TestContext.Current.CancellationToken);
        var (text, sheet) = (import.Workbook.Sheets[0], xlsx.Workbook.Sheets[0]);

        Assert.Null(CsvProof.Check(At(LargeFiles.CsvName), import));
        Assert.Equal((Rows + 1, 17), (text.Cells.RowCount, import.Columns.Count));
        Assert.Equal((Rows + 1, 17), (sheet.Cells.RowCount, sheet.Cells.ColumnCount));
        Assert.Equal(("rule id", "denied hits"), (sheet.Cells.Get(0, 0).Text, sheet.Cells.Get(0, 16).Text));
        Assert.Equal("IF(AND(D3001=\"deny\",M3001>0),M3001,0)", sheet.FormulaText(new CellRef(Rows, 16)));
        Assert.Equal((1, 17), (sheet.View.FrozenRows, sheet.Columns.Sum(c => c.Max - c.Min + 1)));
        Assert.All(Enumerable.Range(1, Rows), row => Assert.Equal(text.Cells.Get(row, 1).Text, sheet.Cells.Get(row, 1).Text));

        // A rule does not depend on how many there are.
        Assert.Equal(RuleTable.Row(7), RuleTable.Row(7));
        Assert.All(Enumerable.Range(0, 100), i => Assert.Equal(RuleTable.Row(i)[1], text.Cells.Get(i + 1, 1).Text));
    }
}
