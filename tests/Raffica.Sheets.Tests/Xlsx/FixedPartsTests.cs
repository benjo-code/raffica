using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What holds the cells of a sheet in their places, by the parts of the file and by what they are about.</summary>
public sealed class FixedPartsTests
{
    private const string Sheet1 = "xl/worksheets/sheet1.xml";
    private const string WorkbookPart = "xl/workbook.xml";
    private const string Cache = "<pivotCacheDefinition xmlns=\"" + XlsxBuilder.Main + "\"><cacheSource type=\"worksheet\">{0}</cacheSource></pivotCacheDefinition>";

    [Theory]
    [InlineData(Sheet1, "/pivotTable", "<x/>", MoveObstacle.PivotTable, MoveObstacle.None)]
    [InlineData(Sheet1, "/oleObject", "<x/>", MoveObstacle.Controls, MoveObstacle.None)]
    [InlineData(Sheet1, "/package", "<x/>", MoveObstacle.Controls, MoveObstacle.None)]
    [InlineData(Sheet1, "/control", "<x/>", MoveObstacle.Controls, MoveObstacle.None)]
    [InlineData(Sheet1, "/tableSingleCells", "<x/>", MoveObstacle.Other, MoveObstacle.None)]
    [InlineData(Sheet1, "/printerSettings", "<x/>", MoveObstacle.None, MoveObstacle.None)]
    [InlineData(WorkbookPart, "/pivotCacheDefinition", "<worksheetSource ref=\"A1:B3\" sheet=\"Sheet1\"/>", MoveObstacle.PivotTable, MoveObstacle.None)]
    [InlineData(WorkbookPart, "/pivotCacheDefinition", "<worksheetSource name=\"Sales\"/>", MoveObstacle.PivotTable, MoveObstacle.PivotTable)]
    [InlineData(WorkbookPart, "/pivotCacheDefinition", "<worksheetSource", MoveObstacle.Other, MoveObstacle.Other)]
    [InlineData(WorkbookPart, "/volatileDependencies", "<x/>", MoveObstacle.Other, MoveObstacle.Other)]
    [InlineData(WorkbookPart, "/connections", "<x><parameter cell=\"Sheet1!A1\"/></x>", MoveObstacle.Other, MoveObstacle.Other)]
    [InlineData(WorkbookPart, "/connections", "<x><parameter/></x>", MoveObstacle.None, MoveObstacle.None)]
    public void ASheetSaysWhatIsFixedOnIt(string owner, string relationship, string xml, MoveObstacle first, MoveObstacle second)
    {
        var content = relationship == "/pivotCacheDefinition" ? Cache.Replace("{0}", xml, StringComparison.Ordinal) : xml;
        using var file = XlsxFile.Open(new XlsxBuilder()
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>")
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>")
            .Part("xl/x/part1.xml", content, "application/xml", owner, XlsxBuilder.Rel + relationship)
            .Build());
        file.ReadAll(TestContext.Current.CancellationToken);

        Assert.Equal([first, second], file.Workbook.Sheets.Select(sheet => sheet.FixedParts));

        var editor = new EditBook(file.Workbook).Editor;
        foreach (var (sheet, obstacle) in ((int, MoveObstacle)[])[(0, first), (1, second)])
        {
            var outcome = editor.Insert(Nth(sheet), EditBook.Range("A1"), ShiftKind.InsertRows);
            Assert.Equal((obstacle == MoveObstacle.None ? EditRefusal.None : EditRefusal.CannotMove, obstacle), (outcome.Refusal, outcome.Obstacle));
        }
    }
}
