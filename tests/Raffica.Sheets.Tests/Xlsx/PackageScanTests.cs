using System.Text;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

public sealed class PackageScanTests
{
    private const string WorkbookPart = "xl/workbook.xml";
    private const string Rel = XlsxBuilder.Rel;

    private static PackageIndex Open(byte[] file, XlsxLimits? limits = null) => PackageIndex.Open(file, limits ?? XlsxLimits.Default);

    private static XlsxLimitException Limit(byte[] file, XlsxLimits? limits = null) =>
        Assert.Throws<XlsxLimitException>(() => Open(file, limits).Dispose());

    private static XlsxFormatException Format(byte[] file) =>
        Assert.Throws<XlsxFormatException>(() => Open(file).Dispose());

    private static void ReadToEnd(string xml, XlsxLimits limits)
    {
        using var reader = LimitedReader.CreateReader(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "/xl/worksheets/sheet1.xml", new NameTable(), limits);
        while (reader.Read())
        {
            _ = reader.Value;
        }
    }

    private static string Nested(int elements) =>
        string.Concat(Enumerable.Repeat("<a>", elements)) + "x" + string.Concat(Enumerable.Repeat("</a>", elements));

    [Fact]
    public void TheDefaultLimitsAreTheOnesOfTheSpec()
    {
        Assert.Equal(new XlsxLimits(10_000, 2L << 30, 4L << 30, 1000, 1 << 20, 256, 8_000_000, 50_000_000, 250_000), XlsxLimits.Default);
    }

    [Fact]
    public void AZipBombIsRefusedByItsRatio()
    {
        var file = new XlsxBuilder().Part("xl/bomb.bin", new byte[8 << 20]).Build();

        var error = Limit(file, XlsxLimits.Default with { MaxRatio = 200 });

        Assert.Equal(XlsxLimitKind.Ratio, error.Kind);
        Assert.Equal("/xl/bomb.bin", error.PartName);
    }

    [Fact]
    public void ASmallRepetitivePartIsNotJudgedByItsRatio()
    {
        var file = new XlsxBuilder().Part("xl/small.bin", new byte[1 << 20]).Build();

        using var index = Open(file, XlsxLimits.Default with { MaxRatio = 2 });
    }

    [Fact]
    public void TooManyEntriesAreRefused()
    {
        var file = new XlsxBuilder().Build();

        Assert.Equal(XlsxLimitKind.Entries, Limit(file, XlsxLimits.Default with { MaxEntries = 3 }).Kind);
    }

    [Fact]
    public void TooLargeAPartAndTooLargeATotalAreRefused()
    {
        var file = new XlsxBuilder().Part("xl/a.bin", new byte[3000]).Build();

        Assert.Equal(XlsxLimitKind.PartSize, Limit(file, XlsxLimits.Default with { MaxPartBytes = 2999 }).Kind);
        Assert.Equal(XlsxLimitKind.TotalSize, Limit(file, XlsxLimits.Default with { MaxTotalBytes = 3000 }).Kind);
    }

    [Fact]
    public void AHugeRelationshipPartIsRefusedBelowThePartLimit()
    {
        // The package layer holds every relationship in memory, so those parts have a lower limit of their own.
        var file = new XlsxBuilder().Entry("xl/worksheets/_rels/sheet1.xml.rels", new byte[(64 << 20) + 1]).Build();

        Assert.Equal(XlsxLimitKind.PartSize, Limit(file, XlsxLimits.Default with { MaxRatio = int.MaxValue }).Kind);
    }

    [Theory]
    [InlineData("xl/../evil.xml")]
    [InlineData("/xl/evil.xml")]
    [InlineData("xl\\evil.xml")]
    [InlineData("XL/WORKBOOK.XML")]
    [InlineData("xl/workbook.xml")]
    public void ADuplicateOrDotDotNameIsRefused(string name)
    {
        var file = new XlsxBuilder().Entry(name, [1]).Build();

        Assert.Equal(XlsxLimitKind.Names, Limit(file).Kind);
    }

    [Fact]
    public void AnEncryptedWorkbookIsRefusedAsSuch()
    {
        byte[] file = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[504]];

        Assert.Contains("encrypted", Format(file).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABinaryFileIsNotAPackage()
    {
        var noise = new byte[4096];
        new Random(1).NextBytes(noise);

        Assert.DoesNotContain("encrypted", Format(noise).Message, StringComparison.Ordinal);
        Format([]);
        Format("PK"u8.ToArray());
    }

    [Fact]
    public void ATruncatedPackageIsAFormatError()
    {
        var file = new XlsxBuilder().Build();

        Format(file[..(file.Length / 2)]);
    }

    [Fact]
    public void APackageWithoutAWorkbookIsAFormatError()
    {
        using var stream = new MemoryStream();
        using (new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
        }

        Format(stream.ToArray());
    }

    [Fact]
    public void AStrictWorkbookIsRefused()
    {
        var byNamespace = new XlsxBuilder()
            .Part(WorkbookPart, "<workbook xmlns=\"http://purl.oclc.org/ooxml/spreadsheetml/main\"><sheets/></workbook>")
            .Build();
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var types = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
            {
                types.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                    + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/></Types>");
            }

            using var writer = new StreamWriter(zip.CreateEntry("_rels/.rels").Open());
            writer.Write("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        }

        Assert.Contains("Strict", Format(byNamespace).Message, StringComparison.Ordinal);
        Assert.Contains("Strict", Format(stream.ToArray()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADeeplyNestedPartIsRefused()
    {
        var deep = $"<workbook xmlns=\"{XlsxBuilder.Main}\">{Nested(300)}</workbook>";

        var error = Limit(new XlsxBuilder().Part(WorkbookPart, deep).Build());

        Assert.Equal(XlsxLimitKind.Depth, error.Kind);
        Assert.Equal("/xl/workbook.xml", error.PartName);
    }

    [Fact]
    public void AnElementAtTheDepthLimitIsAllowedAndOneDeeperIsNotAlsoWhenSkipped()
    {
        var limits = XlsxLimits.Default with { MaxXmlDepth = 4 };

        ReadToEnd(Nested(5), limits);
        Assert.Equal(XlsxLimitKind.Depth, Assert.Throws<XlsxLimitException>(() => ReadToEnd(Nested(6), limits)).Kind);
        using var reader = LimitedReader.CreateReader(new MemoryStream(Encoding.UTF8.GetBytes(Nested(6))), "/p.xml", new NameTable(), limits);
        reader.Read();
        Assert.Throws<XlsxLimitException>(reader.Skip);
    }

    [Theory]
    [InlineData("<!DOCTYPE a [<!ENTITY e \"SECRET\">]><a>&e;</a>")]
    [InlineData("<a>SECRET</b>")]
    [InlineData("<a>SECRET")]
    public void ADtdIsRefused(string xml)
    {
        var error = Assert.Throws<XlsxFormatException>(() => ReadToEnd(xml, XlsxLimits.Default));

        Assert.DoesNotContain("SECRET", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("/xl/worksheets/sheet1.xml", error.Message, StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void ALimitMessageHoldsOnlyKindAndPartName()
    {
        var error = new XlsxLimitException(XlsxLimitKind.Cells, "/xl/é\n" + new string('a', 200));

        Assert.Equal("/xl/??" + new string('a', 114), error.PartName);
        Assert.Equal($"The part '{error.PartName}' is over a limit (Cells).", error.Message);
        Assert.Equal("The package is over a limit (Entries).", new XlsxLimitException(XlsxLimitKind.Entries, string.Empty).Message);
    }

    [Fact]
    public void AMissingSheetPartIsAFormatError()
    {
        var workbook = $"<workbook xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{Rel}\"><sheets><sheet name=\"a\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>";
        var missingId = workbook.Replace("rId1", "rId9", StringComparison.Ordinal);
        var missingPart = new XlsxBuilder()
            .Part(WorkbookPart, workbook.Replace("rId1", "rId2", StringComparison.Ordinal))
            .Relationship(WorkbookPart, Rel + "/worksheet", "worksheets/nothing.xml")
            .Build();

        Format(missingPart);
        Format(new XlsxBuilder().Part(WorkbookPart, missingId).Build());
    }

    [Fact]
    public void AMissingStylesPartIsAFormatErrorAndAMissingCalcChainIsNot()
    {
        Format(new XlsxBuilder().Relationship(WorkbookPart, Rel + "/styles", "styles.xml").Build());
        using var index = Open(new XlsxBuilder().Relationship(WorkbookPart, Rel + "/calcChain", "calcChain.xml").Build());
        Assert.Null(index.CalcChain);
    }

    [Fact]
    public void ABrokenRelationshipPartIsAFormatError()
    {
        var file = new XlsxBuilder().Relationship(WorkbookPart, Rel + "/styles", "http://example.invalid/x").Build();

        Format(file);
    }

    [Fact]
    public void TwoSheetsOfOnePartAreAFormatError()
    {
        var workbook = $"<workbook xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{Rel}\"><sheets><sheet name=\"a\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"b\" sheetId=\"2\" r:id=\"rId1\"/></sheets></workbook>";

        Format(new XlsxBuilder().Part(WorkbookPart, workbook).Build());
    }

    [Fact]
    public void TheIndexNamesTheSheetsInOrderAndTheSharedParts()
    {
        var file = new XlsxBuilder()
            .Sheet(name: "First")
            .Sheet(name: "Second", state: "hidden")
            .Sheet(name: "Third", state: "veryHidden")
            .Workbook(before: "<bookViews><workbookView activeTab=\"1\"/></bookViews>")
            .Styles($"<styleSheet xmlns=\"{XlsxBuilder.Main}\"/>")
            .SharedStrings("a")
            .Part("xl/calcChain.xml", $"<calcChain xmlns=\"{XlsxBuilder.Main}\"/>", "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml", relFrom: WorkbookPart, relType: Rel + "/calcChain")
            .Build();

        using var index = Open(file);

        Assert.Equal("/xl/workbook.xml", index.Workbook.OriginalString);
        Assert.Equal(["First", "Second", "Third"], index.Sheets.Select(s => s.Name));
        Assert.Equal([SheetVisibility.Visible, SheetVisibility.Hidden, SheetVisibility.VeryHidden], index.Sheets.Select(s => s.Visibility));
        Assert.Equal("/xl/worksheets/sheet2.xml", index.Sheets[1].Part.OriginalString);
        Assert.All(index.Sheets, s => Assert.Equal(Rel + "/worksheet", s.RelationshipType));
        Assert.Equal(1, index.ActiveTab);
        Assert.Equal("/xl/sharedStrings.xml", index.SharedStrings?.OriginalString);
        Assert.Equal("/xl/styles.xml", index.Styles?.OriginalString);
        Assert.Equal("/xl/calcChain.xml", index.CalcChain?.OriginalString);
        using var reader = index.CreateReader(index.Sheets[0].Part, new NameTable());
        Assert.Equal(XmlNodeType.Element, reader.MoveToContent());
        Assert.Equal("worksheet", reader.LocalName);
    }

    [Fact]
    public void AnActiveTabPastTheSheetsIsTheFirstSheet()
    {
        var file = new XlsxBuilder().Workbook(before: "<bookViews><workbookView activeTab=\"7\"/></bookViews>").Build();

        using var index = Open(file);

        Assert.Equal(0, index.ActiveTab);
        Assert.Null(index.SharedStrings);
        Assert.Null(index.Styles);
        Assert.Null(index.CalcChain);
    }
}
