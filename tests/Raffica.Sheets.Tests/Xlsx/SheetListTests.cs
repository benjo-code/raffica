using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

public sealed class SheetListTests
{
    private const string Main = XlsxBuilder.Main;
    private const string Rel = XlsxBuilder.Rel;
    private const string WorkbookPart = "xl/workbook.xml";
    private const string ContentTypePrefix = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static XlsxFile ReadAll(XlsxBuilder builder)
    {
        var file = XlsxFile.Open(builder.Build());
        file.ReadAll(Token);
        return file;
    }

    // One worksheet, then a chart, a dialog, a macro and an unknown kind of sheet, in this order.
    private static XlsxBuilder OtherSheets(string chartState = "", string activeTab = "0") => new XlsxBuilder()
        .Sheet("<row><c><v>1</v></c></row>")
        .Part(
            WorkbookPart,
            $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><bookViews><workbookView activeTab=\"{activeTab}\"/></bookViews><sheets>"
            + "<sheet name=\"a\" sheetId=\"1\" r:id=\"rId1\"/>"
            + $"<sheet name=\"b\" sheetId=\"2\" {chartState} r:id=\"rId2\"/>"
            + "<sheet name=\"c\" sheetId=\"3\" r:id=\"rId3\"/><sheet name=\"d\" sheetId=\"4\" r:id=\"rId4\"/><sheet name=\"e\" sheetId=\"5\" r:id=\"rId5\"/>"
            + "</sheets></workbook>",
            ContentTypePrefix + "sheet.main+xml")
        .Part("xl/chartsheets/sheet1.xml", $"<chartsheet xmlns=\"{Main}\"/>", ContentTypePrefix + "chartsheet+xml", WorkbookPart, Rel + "/chartsheet")
        .Part("xl/dialogsheets/sheet1.xml", $"<dialogsheet xmlns=\"{Main}\"/>", ContentTypePrefix + "dialogsheet+xml", WorkbookPart, Rel + "/dialogsheet")
        .Part("xl/macrosheets/sheet1.xml", "<macrosheet/>", "application/vnd.ms-excel.macrosheet+xml", WorkbookPart, "http://schemas.microsoft.com/office/2006/relationships/xlMacrosheet")

        // The name of a part says nothing about its kind.
        .Part("xl/worksheets/sheet9.xml", $"<worksheet xmlns=\"{Main}\"/>", ContentTypePrefix + "worksheet+xml", WorkbookPart, "urn:raffica:test");

    private static XlsxBuilder ThreeSheets(string? one = null, string? two = null, string? three = null, string activeTab = "0") => new XlsxBuilder()
        .Sheet("<row><c><v>1</v></c></row>", state: one)
        .Sheet("<row><c><v>2</v></c></row>", state: two)
        .Sheet("<row><c><v>3</v></c></row>", state: three)
        .Workbook(before: $"<bookViews><workbookView activeTab=\"{activeTab}\"/></bookViews>");

    [Fact]
    public void TheFileSaysWhichSheetsAreHidden()
    {
        using var file = ReadAll(ThreeSheets(two: "hidden", three: "veryHidden"));

        Assert.Equal([SheetVisibility.Visible, SheetVisibility.Hidden, SheetVisibility.VeryHidden], file.Workbook.Sheets.Select(s => s.Visibility));
        Assert.All(file.Workbook.Sheets, s => Assert.Equal(SheetKind.Cells, s.Kind));
    }

    [Fact]
    public void AChartSheetIsNoSheetOfCells()
    {
        using var file = ReadAll(OtherSheets(chartState: "state=\"hidden\""));

        Assert.Equal([SheetKind.Cells, SheetKind.Chart, SheetKind.Other, SheetKind.Other, SheetKind.Other], file.Workbook.Sheets.Select(s => s.Kind));
        Assert.Equal([true, false, false, false, false], file.Workbook.Sheets.Select(s => s.IsLoaded));
        Assert.Equal(SheetVisibility.Hidden, file.Workbook.Sheets[1].Visibility);
    }

    // The guard of a save lets go of one sheet after the other and compares the list of sheets all the same.
    [Fact]
    public void ASheetThatIsForgottenKeepsItsKindAndItsVisibility()
    {
        using var cells = ReadAll(ThreeSheets(two: "hidden", three: "veryHidden"));
        using var others = ReadAll(OtherSheets(chartState: "state=\"hidden\""));
        foreach (var file in new[] { cells, others })
        {
            var before = Facts(file);
            for (var i = 0; i < file.Workbook.Sheets.Count; i++)
            {
                file.Forget(Nth(i));
            }

            Assert.Equal(before, Facts(file));
            Assert.All(file.Workbook.Sheets, s => Assert.Equal((false, 0), (s.IsLoaded, s.Cells.RowCount)));
        }

        static (string, SheetKind, SheetVisibility)[] Facts(XlsxFile file) => [.. file.Workbook.Sheets.Select(s => (s.Name, s.Kind, s.Visibility))];
    }

    [Fact]
    public void ASheetAddedInCodeIsAVisibleSheetOfCells()
    {
        var sheet = new Workbook().AddSheet("a");

        Assert.Equal((SheetKind.Cells, SheetVisibility.Visible), (sheet.Kind, sheet.Visibility));
    }

    [Theory]
    [InlineData(null, null, null, "0", 0)]
    [InlineData(null, null, null, "2", 2)]
    [InlineData(null, "hidden", null, "1", 0)]
    [InlineData("hidden", "veryHidden", null, "0", 2)]
    public void TheFirstSheetToShowSkipsHiddenSheets(string? one, string? two, string? three, string activeTab, int expected)
    {
        using var file = ReadAll(ThreeSheets(one, two, three, activeTab));

        Assert.Equal(Nth(expected), file.Workbook.FirstSheetToShow());
    }

    [Fact]
    public void TheFirstSheetToShowSkipsChartSheets()
    {
        using var file = ReadAll(OtherSheets(activeTab: "1"));

        Assert.Equal(Nth(1), file.Workbook.ActiveSheet);
        Assert.Equal(Nth(0), file.Workbook.FirstSheetToShow());
    }

    [Fact]
    public void AnActiveTabOutOfRangeGivesTheFirstVisibleSheet()
    {
        using var file = ReadAll(ThreeSheets(one: "hidden", activeTab: "7"));

        Assert.Equal(Nth(1), file.Workbook.FirstSheetToShow());
    }

    [Fact]
    public void AWorkbookWithoutASheetOfCellsGivesMinusOne()
    {
        using var file = ReadAll(ThreeSheets("hidden", "hidden", "veryHidden"));

        Assert.Equal(SheetId.None, file.Workbook.FirstSheetToShow());
        Assert.Equal(SheetId.None, new Workbook().FirstSheetToShow());
    }

    [Fact]
    public void ReadingLeavesTheWorkbookClean()
    {
        using var file = ReadAll(OtherSheets(chartState: "state=\"veryHidden\""));

        Assert.False(file.Workbook.IsDirty);
        Assert.All(file.Workbook.Sheets, s => Assert.False(s.IsDirty));
    }

    [Fact]
    public async Task ASaveKeepsWhichSheetsAreHidden()
    {
        using var file = ReadAll(ThreeSheets(two: "hidden", three: "veryHidden"));
        file.Workbook.Sheets[0].SetValue(default, CellValue.Num(7));

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        Assert.Contains("state=\"hidden\"", saved.Text(WorkbookPart), StringComparison.Ordinal);
        Assert.Contains("state=\"veryHidden\"", saved.Text(WorkbookPart), StringComparison.Ordinal);
        saved.AssertHolds(file.Workbook);
    }
}
