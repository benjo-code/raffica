using System.Xml;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Editing;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Support.ObjectBook;

namespace Raffica.Sheets.Tests.Xlsx;

public sealed partial class ShiftedSaveTests
{
    // The shift is followed with the name of its time, and the one behind the rename with the new one.
    [Fact]
    public void AShiftAndThenARenameLeaveTheChartOnTheRightCells()
    {
        var content = Build(s_noFilter);
        using var file = XlsxFile.Open(content);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
        Done(book.Editor.RenameSheet(Nth(0), "Jack's"));
        AssertFormulas("'Jack''s'!$A$3:$A$6", "'Jack''s'!$B$3:$B$6", "('Jack''s'!$A$4,'Jack''s'!$C$6)", "'Jack''s'!$B$4");
        Done(book.Editor.Insert(Nth(0), Range("B1"), ShiftKind.InsertColumns));
        AssertFormulas("'Jack''s'!$A$3:$A$6", "'Jack''s'!$C$3:$C$6", "('Jack''s'!$A$4,'Jack''s'!$D$6)", "'Jack''s'!$C$4");
        Done(book.Editor.RenameSheet(Nth(0), "Third"));
        Done(book.Editor.Delete(Nth(0), Range("A3"), ShiftKind.DeleteRows));
        AssertFormulas("Third!$A$3:$A$5", "Third!$C$3:$C$5", "(Third!$A$3,Third!$D$5)", "Third!$C$3");

        // What was found out before the undos is used again, and followed anew behind them.
        for (var i = 0; i < 3; i++)
        {
            Done(book.Editor.Undo());
        }

        AssertFormulas("'Jack''s'!$A$3:$A$6", "'Jack''s'!$B$3:$B$6", "('Jack''s'!$A$4,'Jack''s'!$C$6)", "'Jack''s'!$B$4");
        Done(book.Editor.RenameSheet(Nth(0), "Sheet9"));
        AssertFormulas("Sheet9!$A$3:$A$6", "Sheet9!$B$3:$B$6", "(Sheet9!$A$4,Sheet9!$C$6)", "Sheet9!$B$4");
        Assert.Equal(0, book.Editor.Failures);

        void AssertFormulas(string first, string second, string third, string link)
        {
            var moved = new MovedParts(content, file.Workbook);
            Assert.Equal([first, second, third, "[1]Other!$A$2", "aName"], moved.Texts(Chart, "f", "sqref"));
            Assert.Equal(link, moved.Load(Drawing).GetElementsByTagName("xdr:sp").OfType<XmlElement>().Single().GetAttribute("textlink"));
        }
    }

    // As Excel saves it, but for its error in the language of Excel (excel.tsv, delete/Data//file reference).
    [Fact]
    public async Task ADeletedSheetsSeriesInAChartIsAsExcelWritesIt()
    {
        var content = SheetBook.Builder(SheetBook.Category).Build();
        using var file = XlsxFile.Open(content);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.DeleteSheet(Nth(0)));
        var moved = new MovedParts(content, file.Workbook);

        Assert.Equal([SheetBook.Chart, SheetBook.Drawing], moved.Names.Order());
        Assert.Equal(["#REF!", "#REF!", "(#REF!,Last!$A$1)", "[0]!g_data", "[0]!g_last", "Last!$A$1:$A$3"], moved.Texts(SheetBook.Chart, "f"));
        const string OneValue = "<c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>1</c:v></c:pt></c:numCache>";
        Assert.Equal(
            [
                "<c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>#REF!</c:v></c:pt></c:strCache>",
                OneValue,
                OneValue,
                "<c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"0\"/></c:numCache>",
                "<c:numCache><c:formatCode>0.00</c:formatCode><c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>11</c:v></c:pt><c:pt idx=\"2\"><c:v>33</c:v></c:pt></c:numCache>",
                "<c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>kept</c:v></c:pt></c:strCache>",
            ],
            Caches(moved));
        Assert.DoesNotContain("Data!", moved[SheetBook.Chart], StringComparison.Ordinal);
        Assert.DoesNotContain("markerone", moved[SheetBook.Chart], StringComparison.Ordinal);
        Assert.Contains("textlink=\"#REF!\"", moved[SheetBook.Drawing], StringComparison.Ordinal);
        Assert.Contains("<a:t>markertwo</a:t>", moved[SheetBook.Drawing], StringComparison.Ordinal);
        Assert.Equal("#REF!", file.Workbook.Names[0].Formula);

        // What is left is followed on, and the sheet that comes back has everything as it was.
        Done(book.Editor.Insert(Nth(2), Range("A1"), ShiftKind.InsertRows));
        moved = new MovedParts(content, file.Workbook);
        Assert.Equal(["#REF!", "#REF!", "(#REF!,Last!$A$2)", "[0]!g_data", "[0]!g_last", "Last!$A$2:$A$4"], moved.Texts(SheetBook.Chart, "f"));
        Assert.Equal(OneValue, Caches(moved)[2]);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Done(book.Editor.Redo());
        Done(book.Editor.Undo());
        Assert.Empty(new MovedParts(content, file.Workbook).Names);

        // The sheet with the insert was changed, if only to and fro.
        Assert.Empty((await Save(file)).ChangedSince(content).Except([SheetBook.WorkbookPart, "xl/worksheets/sheet3.xml"]));
        Assert.Equal(0, book.Editor.Failures);

        static string[] Caches(MovedParts moved) =>
            [.. moved.Load(SheetBook.Chart).GetElementsByTagName("*").OfType<XmlElement>().Where(each => each.LocalName.EndsWith("Cache", StringComparison.Ordinal))
                .Select(each => each.OuterXml.Replace($" xmlns:c=\"{each.NamespaceURI}\"", string.Empty, StringComparison.Ordinal).Replace(" />", "/>", StringComparison.Ordinal))];
    }

    [Fact]
    public async Task ARenameAndItsUndoLeaveThePartsByteForByte()
    {
        using var file = OpenBook(s_noFilter);
        var (content, book) = (await File.ReadAllBytesAsync(BookPath, Token), new EditBook(file.Workbook));

        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.RenameSheet(Nth(0), "New"));
            Assert.Equal([Chart, Drawing], new MovedParts(content, file.Workbook).Names.Order());
            Done(book.Editor.Undo());
        }

        Assert.Empty(file.Workbook.Changes);
        Assert.Empty((await SaveOver(file)).ChangedSince(content).Except([WorkbookPart]));

        // A save between the two is no matter: nothing of it was followed.
        Done(book.Editor.Redo());
        Done(book.Editor.Undo());
        Assert.Empty((await SaveOver(file)).ChangedSince(content).Except([WorkbookPart]));
        Assert.Equal(0, book.Editor.Failures);
    }

    // A name can read the sheet by another name, or by a text in which nobody finds it.
    [Theory]
    [InlineData("Data!$A$1", true)]
    [InlineData("SUM(g_data)", true)]
    [InlineData("INDIRECT(\"Data!A1:A3\")", true)]
    [InlineData("other", true)]
    [InlineData("SUM(Last!g_data)", true)]
    [InlineData("Last!$A$1:$A$3", false)]
    [InlineData("SUM(g_last)", false)]
    [InlineData("\"Data!A1\"", false)]
    public void WhatANameReadsOfADeletedSheetIsNotKeptInTheChart(string formula, bool isLost)
    {
        var content = SheetBook.Builder(
            "<c:bubbleSize>" + SheetBook.Values("[0]!asked") + "</c:bubbleSize>",
            names: $"<definedName name=\"asked\">{formula}</definedName><definedName name=\"other\">g_data+1</definedName>").Build();
        using var file = XlsxFile.Open(content);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.DeleteSheet(Nth(0)));
        var moved = new MovedParts(content, file.Workbook);

        Assert.Equal("[0]!asked", moved.Texts(SheetBook.Chart, "f")[^1]);
        Assert.Equal(isLost ? "General" : "0.001133", moved.Texts(SheetBook.Chart, "numCache")[^1]);
    }

    // The name that counts is the one of the sheet in front of it, when that sheet has one.
    [Theory]
    [InlineData("Last!twice", false)]
    [InlineData("Home!twice", true)]
    [InlineData("[0]!twice", true)]
    public void ANameOfAnotherSheetIsAskedForByItsSheet(string formula, bool isLost)
    {
        var content = SheetBook.Builder(
            "<c:cat>" + SheetBook.Values(formula) + "</c:cat>",
            names: "<definedName name=\"twice\">Data!$A$1</definedName><definedName name=\"twice\" localSheetId=\"2\">Last!$A$1</definedName>").Build();
        using var file = XlsxFile.Open(content);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.DeleteSheet(Nth(0)));

        Assert.Equal(isLost ? "General" : "0.001133", new MovedParts(content, file.Workbook).Texts(SheetBook.Chart, "numCache")[^1]);
    }

    // What stands on the deleted sheet goes with it, whatever it reads, and stands in nobody's way.
    [Fact]
    public async Task WhatStandsOnADeletedSheetGoesWithIt()
    {
        using var file = OpenBook(s_noFilter);
        var (content, book) = (await File.ReadAllBytesAsync(BookPath, Token), new EditBook(file.Workbook));

        Done(book.Editor.Insert(Nth(0), Range("A2"), ShiftKind.InsertRows));
        Done(book.Editor.DeleteSheet(Nth(0)));
        Done(book.Editor.Insert(Nth(1), Range("A1"), ShiftKind.InsertRows));
        Assert.Equal(["Sheet1!$A$3:$A$6", "Sheet1!$B$3:$B$6"], new MovedParts(content, file.Workbook).Texts(Chart, "f")[..2]);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());

        Assert.Equal(["Sheet1!$A$3:$A$6", "Sheet1!$B$3:$B$6"], Formulas(await Save(file))[..2]);
        Assert.Equal(0, book.Editor.Failures);
    }

    // The shapes in a chart have links too, and the chart that they are in stands on a sheet.
    [Theory]
    [InlineData(0, "Data!$A$1", "#REF!")]
    [InlineData(0, "$A$1", "$A$1")]
    [InlineData(1, "Data!$A$1", null)]
    public void TheLinksOfShapesInAChartFollow(int sheet, string link, string? now)
    {
        const string ChartShapes = "xl/drawings/drawing2.xml";
        var content = SheetBook.Builder()
            .Part(ChartShapes, $"<c:userShapes xmlns:c=\"urn:c\"><c:sp textlink=\"{link}\"/></c:userShapes>", "application/vnd.openxmlformats-officedocument.drawingml.chartshapes+xml", SheetBook.Chart, XlsxBuilder.Rel + "/chartUserShapes")
            .Build();
        using var file = XlsxFile.Open(content);
        file.ReadAll(Token);
        var book = new EditBook(file.Workbook);

        Done(book.Editor.DeleteSheet(Nth(sheet)));
        var moved = new MovedParts(content, file.Workbook);

        Assert.Equal(now is null || now == link, !moved.Names.Contains(ChartShapes));
        if (now is not null && now != link)
        {
            Assert.Contains($"textlink=\"{now}\"", moved[ChartShapes], StringComparison.Ordinal);
        }
    }

    // The elements of a cache come in other ways too: empty, and with a prefix of their own or none.
    [Fact]
    public void ACacheIsMadeAnewInTheFormOfItsChart()
    {
        var content = SheetBook.Builder(
            "<cat xmlns=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><multiLvlStrRef><f>[0]!g_data</f><multiLvlStrCache><ptCount val=\"1\"/><lvl><pt idx=\"0\"><v>gone</v></pt></lvl></multiLvlStrCache></multiLvlStrRef></cat>"
            + "<c:tx><c:strRef><c:f>Data!$A$1</c:f><c:strCache/></c:strRef></c:tx>").Build();
        using var file = XlsxFile.Open(content);
        file.ReadAll(Token);

        Done(new EditBook(file.Workbook).Editor.DeleteSheet(Nth(0)));
        var chart = new MovedParts(content, file.Workbook)[SheetBook.Chart];

        Assert.Contains("<multiLvlStrCache><ptCount val=\"0\" /></multiLvlStrCache>", chart, StringComparison.Ordinal);
        Assert.Contains("<c:f>#REF!</c:f><c:strCache><c:ptCount val=\"1\" /><c:pt idx=\"0\"><c:v>#REF!</c:v></c:pt></c:strCache>", chart, StringComparison.Ordinal);
    }
}
