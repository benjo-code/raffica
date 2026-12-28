using System.Text;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>The calculation chain and the flag that asks for a calculation.</summary>
public sealed class CalcChainTests
{
    private const string Chain = "xl/calcChain.xml";
    private const string Types = "[Content_Types].xml";
    private const string WorkbookRelationships = "xl/_rels/workbook.xml.rels";
    private const string ChainType = "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml";

    private static byte[] Build(string? contentType = ChainType) => new XlsxBuilder()
        .Sheet("<row r=\"1\"><c r=\"A1\"><f>B1</f><v>1</v></c><c r=\"B1\"><v>1</v></c></row>")
        .Part(Chain, $"<calcChain xmlns=\"{XlsxBuilder.Main}\"><c r=\"A1\" i=\"1\"/></calcChain>", contentType, "xl/workbook.xml", XlsxBuilder.Rel + "/calcChain")
        .Build();

    private static XlsxFile OpenAll(byte[] bytes)
    {
        var file = XlsxFile.Open(bytes);
        file.ReadAll(TestContext.Current.CancellationToken);
        return file;
    }

    [Fact]
    public async Task ARemovedFormulaDropsCalcChainItsRelationshipAndContentType()
    {
        var before = Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 0), CellValue.Num(5));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([Chain], saved.Report!.Removed);
        Assert.DoesNotContain(Chain, saved.Names);
        Assert.Equal([Types, WorkbookRelationships, "xl/worksheets/sheet1.xml", "xl/workbook.xml"], saved.Report.Rewritten);
        Assert.Equal(saved.Report.Rewritten, saved.ChangedSince(before));

        // Nothing else in the two parts changed.
        var old = new SavedPackage(before);
        Assert.Equal(WithoutChain(old, Types), saved.Load(Types).DocumentElement!.InnerXml);
        Assert.Equal(WithoutChain(old, WorkbookRelationships), saved.Load(WorkbookRelationships).DocumentElement!.InnerXml);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task TheChainIsDroppedWhateverTheCaseOfTheNameOfTheContentTypes()
    {
        const string Lower = "[content_types].xml";
        var before = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Build()).Replace(Types, Lower, StringComparison.Ordinal));
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 0), CellValue.Num(5));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([Chain], saved.Report!.Removed);
        Assert.Equal([Lower, WorkbookRelationships, "xl/worksheets/sheet1.xml", "xl/workbook.xml"], saved.ChangedSince(before));
        Assert.DoesNotContain("calcChain", saved.Text(Lower), StringComparison.Ordinal);
        saved.AssertHolds(file.Workbook);
    }

    [Theory]
    [InlineData("<f t=\"shared\" si=\"0\"/>")]
    [InlineData("<f/>")]
    public async Task AFormulaTheModelCannotHoldDropsTheChainWhenItsSheetIsWritten(string lost)
    {
        // A cell of a shared formula in front of the one with the text, and a formula without a text: written from the model both are plain values, and Excel
        // refuses a file whose chain names a cell without a formula.
        var before = new XlsxBuilder()
            .Sheet($"<row r=\"1\"><c r=\"A1\">{lost}<v>1</v></c><c r=\"B1\"><v>1</v></c></row>"
                + "<row r=\"2\"><c r=\"A2\"><f t=\"shared\" ref=\"A1:A2\" si=\"0\">B2</f><v>1</v></c><c r=\"B2\"><v>1</v></c></row>")
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>")
            .Part(Chain, $"<calcChain xmlns=\"{XlsxBuilder.Main}\"><c r=\"A2\" i=\"1\"/><c r=\"A1\" i=\"1\"/></calcChain>", ChainType, "xl/workbook.xml", XlsxBuilder.Rel + "/calcChain")
            .Build();
        using var file = OpenAll(before);

        // The sheet is copied: nothing is lost.
        file.Workbook.Sheets[1].SetValue(default, CellValue.Num(5));
        Assert.Empty((await SavedPackage.SaveAsync(file)).Report!.Removed);

        file.Workbook.Sheets[0].SetValue(new CellRef(0, 1), CellValue.Num(5));
        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([Chain], saved.Report!.Removed);
        saved.AssertHolds(file.Workbook);
    }

    private static string WithoutChain(SavedPackage package, string part)
    {
        var root = package.Load(part).DocumentElement!;
        root.RemoveChild(root.ChildNodes.Cast<System.Xml.XmlNode>().Single(n => n.OuterXml.Contains("calcChain", StringComparison.Ordinal)));
        return root.InnerXml;
    }

    [Fact]
    public async Task AChangedValueKeepsCalcChainAndSetsFullCalcOnLoad()
    {
        var before = Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 1), CellValue.Num(5));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Empty(saved.Report!.Removed);
        Assert.True(saved.Report.FullCalcOnLoad);
        Assert.Equal(new SavedPackage(before)[Chain], saved[Chain]);
        Assert.Contains("<calcPr fullCalcOnLoad=\"1\" />", saved.Text("xl/workbook.xml"), StringComparison.Ordinal);
        Assert.True(file.Workbook.Calc.FullCalcOnLoad);
    }

    [Fact]
    public async Task CachedValuesAreCurrentLeavesTheFlagUnset()
    {
        var before = Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 1), CellValue.Num(5));

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));

        Assert.False(saved.Report!.FullCalcOnLoad);
        Assert.Equal(["xl/worksheets/sheet1.xml"], saved.ChangedSince(before));
    }

    [Fact]
    public async Task AFlagTheFileHadStays()
    {
        using var file = OpenAll(new XlsxBuilder().Sheet().Workbook(after: "<calcPr fullCalcOnLoad=\"1\"/>").Build());
        file.Workbook.Names.Add(new DefinedName("n", null, "1", false, []));

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: CachedValues.Current));

        Assert.True(saved.Report!.FullCalcOnLoad);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task APartThatIsNoCalcChainStaysThoughTheRelationshipSaysSo()
    {
        var before = Build("application/vnd.openxmlformats-officedocument.theme+xml");
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(new CellRef(0, 0), CellValue.Num(5));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Empty(saved.Report!.Removed);
        Assert.Equal(["xl/worksheets/sheet1.xml", "xl/workbook.xml"], saved.ChangedSince(before));
    }
}
