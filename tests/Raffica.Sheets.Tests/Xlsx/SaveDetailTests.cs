using System.Text;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What Excel shows or refuses because of something small beside the cells: attributes, prefixes, the selected sheets and the header of a table.</summary>
public sealed class SaveDetailTests
{
    private const string SheetOne = "xl/worksheets/sheet1.xml";
    private const string SheetTwo = "xl/worksheets/sheet2.xml";
    private const string SheetThree = "xl/worksheets/sheet3.xml";
    private const string WorkbookPart = "xl/workbook.xml";
    private const string Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string X12Ac = "http://schemas.microsoft.com/office/spreadsheetml/2011/1/ac";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static CellRange Range(string a1) => CellRange.TryParse(a1, out var range) ? range : throw new ArgumentException(a1);

    private static XlsxFile OpenAll(byte[] bytes)
    {
        var file = XlsxFile.Open(bytes);
        file.ReadAll(Token);
        return file;
    }

    // Attributes of a number format.

    [Fact]
    public async Task ANumberFormatKeepsItsOtherAttributes()
    {
        const string Xr = "http://schemas.microsoft.com/office/spreadsheetml/2015/02/main";
        using var file = OpenAll(FullWorkbook.Builder().Build());
        file.Workbook.Styles.AddNumberFormat("0.000");

        var saved = await SavedPackage.SaveAsync(file);

        var formats = saved.Load("xl/styles.xml").DocumentElement!["numFmts"]!.ChildNodes.OfType<XmlElement>().ToArray();
        Assert.Equal(["", "[$-10000]0", ""], formats.Select(f => f.GetAttribute("formatCode16", Xr)));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public void TheComparerSeesTheOtherAttributesOfANumberFormat()
    {
        XlsxBuilder With(string attribute) => new XlsxBuilder().Sheet()
            .Styles($"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><numFmts><numFmt numFmtId=\"164\" formatCode=\"0\" {attribute}/></numFmts></styleSheet>");
        using var one = OpenAll(With("a=\"1\"").Build());
        using var other = OpenAll(With("a=\"2\"").Build());

        Assert.Equal(["styles number format 164: attributes"], WorkbookComparer.Differences(one.Workbook, other.Workbook));
    }

    // Prefixes that stand in a value.

    [Theory]
    [InlineData("<dataValidations xmlns:x12ac=\"" + X12Ac + "\"><dataValidation type=\"list\" sqref=\"A1\">", "</dataValidation></dataValidations>")]
    [InlineData("<dataValidations><dataValidation type=\"list\" sqref=\"A1\" xmlns:x12ac=\"" + X12Ac + "\">", "</dataValidation></dataValidations>")]
    [InlineData("<conditionalFormatting sqref=\"A1\" xmlns:x12ac=\"" + X12Ac + "\"><cfRule type=\"expression\" priority=\"1\"><formula>1</formula>", "</cfRule></conditionalFormatting>")]
    [InlineData("<hyperlinks xmlns:x12ac=\"" + X12Ac + "\"><hyperlink ref=\"A1\" location=\"A2\"/>", "</hyperlinks>")]
    public async Task APrefixNamedInAnAlternativeStaysDeclared(string open, string close)
    {
        const string Alternative = "<mc:AlternateContent xmlns:mc=\"" + Mc + "\"><mc:Choice Requires=\"x12ac\"><q/></mc:Choice><mc:Fallback/></mc:AlternateContent>";
        using var file = OpenAll(new XlsxBuilder().Sheet(after: open + Alternative + close).Build());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        var choice = Assert.Single(saved.Load(SheetOne).GetElementsByTagName("Choice", Mc).OfType<XmlElement>());
        Assert.Equal(X12Ac, choice.GetNamespaceOfPrefix("x12ac"));
        saved.AssertHolds(file.Workbook);
    }

    [Theory]
    [InlineData("Ignorable", "q")]
    [InlineData("MustUnderstand", "q")]
    [InlineData("ProcessContent", "q:a q:b")]
    public async Task APrefixNamedInAnAttributeOfTheAlternativesStaysDeclared(string attribute, string value)
    {
        // On an element the model knows and on one it does not, with the declaration on the element and above it.
        using var file = OpenAll(new XlsxBuilder().Sheet(
            $"<row r=\"1\" xmlns:q=\"urn:q\" xmlns:mc=\"{Mc}\" mc:{attribute}=\"{value}\"><c r=\"A1\"><v>1</v><f mc:{attribute}=\"{value}\">1</f></c></row>",
            after: $"<mergeCells xmlns:q=\"urn:q\" xmlns:mc=\"{Mc}\"><mergeCell ref=\"A1:B1\"/><extLst mc:{attribute}=\"{value}\"/></mergeCells><hyperlinks xmlns:q=\"urn:q\"><hyperlink ref=\"A1\" location=\"B1\" xmlns:mc=\"{Mc}\" mc:{attribute}=\"{value}\"/></hyperlinks>").Build());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        var named = saved.Load(SheetOne).SelectNodes("//*")!.OfType<XmlElement>().Where(e => e.HasAttribute(attribute, Mc)).ToArray();
        Assert.Equal(["row", "f", "extLst", "hyperlink"], named.Select(e => e.LocalName));
        Assert.All(named, e => Assert.Equal("urn:q", e.GetNamespaceOfPrefix("q")));
        saved.AssertHolds(file.Workbook);
    }

    // The selected sheets.

    private static string Views(string attributes, string more = "") => $"<sheetViews><sheetView {attributes} workbookViewId=\"0\"/>{more}</sheetViews>";

    private static XlsxBuilder ThreeSheets(string one = "showGridLines=\"0\" tabSelected=\"1\"", string two = "zoomScale=\"90\"", string three = "tabSelected=\"0\"") => new XlsxBuilder()
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", before: "<sheetPr codeName=\"Übersicht 😀\"/>\r\n" + Views(one))
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>2</v></c></row>", before: Views(two))
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>3</v></c></row>", before: Views(three));

    private static bool[] Selected(SavedPackage saved, params string[] parts) =>
        [.. parts.Select(p => ((XmlElement)saved.Load(p).GetElementsByTagName("sheetView", XlsxBuilder.Main)[0]!).GetAttribute("tabSelected") is "1" or "true")];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewActiveSheetIsTheOnlySelectedOne(bool isRead)
    {
        var before = ThreeSheets().Build();
        using var file = isRead ? OpenAll(before) : XlsxFile.Open(before);
        file.Workbook.ActiveSheet = Nth(1);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([false, true, false], Selected(saved, SheetOne, SheetTwo, SheetThree));
        Assert.Equal([WorkbookPart, SheetOne, SheetTwo], saved.Report!.Rewritten.OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(saved.ChangedSince(before), saved.Report.Rewritten);

        // Nothing but the attribute.
        var old = new SavedPackage(before);
        Assert.Equal(old.Text(SheetOne).Replace("tabSelected=\"1\"", "tabSelected=\"0\"", StringComparison.Ordinal), saved.Text(SheetOne));
        Assert.Equal(old.Text(SheetTwo).Replace("<sheetView ", "<sheetView tabSelected=\"1\" ", StringComparison.Ordinal), saved.Text(SheetTwo));
        file.ReadAll(Token);
        if (isRead)
        {
            saved.AssertHolds(file.Workbook);
        }
    }

    [Fact]
    public async Task ADirtySheetIsSelectedOrNotAsTheOthers()
    {
        using var file = OpenAll(ThreeSheets().Build());
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(7));
        file.Workbook.Sheets[2].SetValue(default, CellValue.Num(7));
        file.Workbook.Sheets[2].View = file.Workbook.Sheets[2].View with { FrozenRows = 1 };
        file.Workbook.ActiveSheet = Nth(2);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([false, false, true], Selected(saved, SheetOne, SheetTwo, SheetThree));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task AChartSheetIsSelectedOrNotAsTheOthers()
    {
        const string Chart = "xl/chartsheets/sheet1.xml";
        var builder = ThreeSheets("tabSelected=\"true\"")
            .Part(Chart, $"<c:chartsheet xmlns:c=\"{XlsxBuilder.Main}\"><c:sheetViews><c:sheetView zoomScale='80' workbookViewId='0'/></c:sheetViews><c:drawing/></c:chartsheet>", "application/vnd.openxmlformats-officedocument.spreadsheetml.chartsheet+xml", WorkbookPart, XlsxBuilder.Rel + "/chartsheet")
            .Part(WorkbookPart, $"<workbook xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{XlsxBuilder.Rel}\"><sheets><sheet name=\"a\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"c\" sheetId=\"2\" r:id=\"rId4\"/></sheets></workbook>");
        using var file = OpenAll(builder.Build());
        file.Workbook.ActiveSheet = Nth(1);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([false, true], Selected(saved, SheetOne, Chart));
        saved.AssertHolds(file.Workbook);

        // And back again from there.
        using var again = XlsxFile.Open(saved.Bytes);
        again.Workbook.ActiveSheet = Nth(0);
        var back = await SavedPackage.SaveAsync(again);
        Assert.Equal([true, false], Selected(back, SheetOne, Chart));
    }

    [Fact]
    public async Task AGroupOfSheetsStaysUntilAnotherSheetIsActive()
    {
        var before = ThreeSheets(two: "tabSelected=\"1\"").Build();
        using var file = OpenAll(before);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(7));

        var kept = await SavedPackage.SaveAsync(file);
        Assert.Equal([SheetOne, WorkbookPart], kept.ChangedSince(before));
        Assert.Equal([true, true, false], Selected(kept, SheetOne, SheetTwo, SheetThree));

        file.Workbook.ActiveSheet = Nth(2);
        var saved = await SavedPackage.SaveAsync(file);
        Assert.Equal([false, false, true], Selected(saved, SheetOne, SheetTwo, SheetThree));
        saved.AssertHolds(file.Workbook);

        // The file on disk still is the first one, and so is the sheet that is shown again.
        file.Workbook.ActiveSheet = Nth(0);
        var back = await SavedPackage.SaveAsync(file);
        Assert.Equal([true, true, false], Selected(back, SheetOne, SheetTwo, SheetThree));
        back.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ASheetReadAfterTheSaveKnowsThatItIsNoLongerSelected()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, ThreeSheets().Build(), Token);
        using var file = XlsxFile.Open(path);
        file.Workbook.ActiveSheet = Nth(1);
        await file.SaveAsync(path, token: Token);

        file.ReadAll(Token);
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(7));
        await file.SaveAsync(path, token: Token);

        var saved = new SavedPackage(await File.ReadAllBytesAsync(path, Token));
        Assert.Equal([false, true, false], Selected(saved, SheetOne, SheetTwo, SheetThree));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task TheSelectionOfAnotherWindowStays()
    {
        const string Second = "<sheetView tabSelected=\"1\" workbookViewId=\"1\"/>";
        var before = new XlsxBuilder().Sheet(before: Views("tabSelected=\"1\"", Second)).Sheet(before: Views(string.Empty, "<sheetView workbookViewId=\"1\"/>"))
            .Workbook("<bookViews><workbookView/><workbookView/></bookViews>").Build();
        using var file = OpenAll(before);
        file.Workbook.ActiveSheet = Nth(1);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal([false, true], Selected(saved, SheetOne, SheetTwo));
        Assert.Contains(Second, saved.Text(SheetOne), StringComparison.Ordinal);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ASheetInUtf16OrWithoutAViewCanBeActiveToo()
    {
        var wide = $"<?xml version=\"1.0\" encoding=\"utf-16\"?><worksheet xmlns=\"{XlsxBuilder.Main}\"><sheetPr codeName=\"ü\"/>{Views("tabSelected='1'")}<sheetData/></worksheet>";
        var before = new XlsxBuilder().Sheet().Sheet().Part(SheetOne, [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(wide)]).Build();
        using var file = OpenAll(before);
        file.Workbook.ActiveSheet = Nth(1);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal(wide.Replace("'1'", "'0'", StringComparison.Ordinal), Encoding.Unicode.GetString(saved[SheetOne].AsSpan(2)));
        Assert.Equal([SheetOne, WorkbookPart], saved.ChangedSince(before));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ALargeSheetIsCopiedToItsEnd()
    {
        var before = new XlsxBuilder()
            .Sheet(string.Concat(Enumerable.Range(1, 30_000).Select(r => $"<row r=\"{r}\"><c r=\"A{r}\"><v>{r}</v></c></row>")), before: Views("tabSelected=\"1\""))
            .Sheet(before: Views(string.Empty)).Build();
        using var file = XlsxFile.Open(before);
        file.Workbook.ActiveSheet = Nth(1);

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal(new SavedPackage(before).Text(SheetOne).Replace("tabSelected=\"1\"", "tabSelected=\"0\"", StringComparison.Ordinal), saved.Text(SheetOne));
    }

    // The header of a table. Excel 16 was asked which files it takes (2026-12-23).

    private static XlsxFile WithHeader(CellValue header, string column, bool hasHeader = true)
    {
        var file = OpenAll(FullWorkbook.Builder().Build());
        var sheet = file.Workbook.Sheets[0];
        sheet.Tables[0] = sheet.Tables[0] with { Columns = ["one", column], HasHeader = hasHeader };
        sheet.SetValue(new CellRef(0, 11), header);
        return file;
    }

    public static TheoryData<CellValue, string> RefusedHeaders => new()
    {
        { CellValue.Str("other"), "two" },
        { CellValue.Str("two "), "two" },
        { CellValue.Str("a\r\nb"), "a\nb" },
        { CellValue.Str("a\nb"), "a b" },
        { default, "two" },
        { CellValue.Num(2024), "2024" },
        { CellValue.Bool(true), "TRUE" },
        { CellValue.Err(CellError.NA), "#N/A" },
    };

    [Theory]
    [MemberData(nameof(RefusedHeaders))]
    public async Task ATableWhoseHeaderIsNotItsColumnNameIsRefused(CellValue header, string column)
    {
        using var folder = new TempFolder();
        using var file = WithHeader(header, column);

        var failure = await Assert.ThrowsAsync<XlsxSaveException>(() => file.SaveAsync(Path.Combine(folder.Path, "a.xlsx"), token: Token));

        Assert.Equal((XlsxSaveProblem.TableHeader, Nth(0), new CellRef(0, 11)), (failure.Problem, failure.Sheet, failure.Cell));
        Assert.DoesNotContain("First", failure.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
        Assert.False(file.Workbook.Calc.FullCalcOnLoad);
        Assert.Equal(column, file.Workbook.Sheets[0].Tables[0].Columns[1]);
    }

    [Theory]
    [InlineData("two", "two", true)]
    [InlineData("TWO", "two", true)]
    [InlineData("a\nb", "a\nb", true)]
    [InlineData("a\r\nb", "a\r\nb", true)]
    [InlineData("2024", "2024", true)]
    [InlineData("other", "two", false)]
    public async Task ATableWhoseHeaderIsItsColumnNameIsSaved(string header, string column, bool hasHeader)
    {
        using var file = WithHeader(CellValue.Str(header), column, hasHeader);

        (await SavedPackage.SaveAsync(file)).AssertHolds(file.Workbook);
    }

    // The rest.

    [Fact]
    public async Task AnAddressOfAnotherKindOfRelationshipIsNoHyperlink()
    {
        const string Address = "https://a.example/";
        using var file = OpenAll(new XlsxBuilder().Sheet().Relationship(SheetOne, XlsxBuilder.Rel + "/image", Address, external: true).Build());
        file.Workbook.Sheets[0].Hyperlinks.Add(new Hyperlink(Range("A1"), Address, null, null, null));

        var saved = await SavedPackage.SaveAsync(file);

        var relationships = saved.Load("xl/worksheets/_rels/sheet1.xml.rels").DocumentElement!.ChildNodes.OfType<XmlElement>().ToArray();
        Assert.Equal([XlsxBuilder.Rel + "/image", XlsxBuilder.Rel + "/hyperlink"], relationships.Select(r => r.GetAttribute("Type")));
        Assert.Contains($"r:id=\"{relationships[1].GetAttribute("Id")}\"", saved.Text(SheetOne), StringComparison.Ordinal);
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task WithoutRangesNoListIsLeft()
    {
        using var file = OpenAll(new XlsxBuilder().Sheet().Build());
        var sheet = file.Workbook.Sheets[0];
        sheet.Validations.Add(new DataValidation([], "whole", null, "1", "2", []));
        sheet.ConditionalFormats.Add(new ConditionalFormat([], [new ConditionalRule("uniqueValues", 1, null, false, null, [], [], null)]));

        var saved = await SavedPackage.SaveAsync(file);

        Assert.Equal(["dimension", "sheetData"], saved.Children(SheetOne));
        saved.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task ANumberThatIsNoneStaysAsTheFileHasIt()
    {
        using var file = OpenAll(new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>NaN</v></c><c r=\"B1\"><v>1E999</v></c><c r=\"C1\"><v>-Infinity</v></c></row>").Build());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        Assert.Contains("<c r=\"A1\"><v>NaN</v></c><c r=\"B1\"><v>1E999</v></c><c r=\"C1\"><v>-Infinity</v></c>", saved.Text(SheetOne), StringComparison.Ordinal);
        saved.AssertHolds(file.Workbook);
    }
}
