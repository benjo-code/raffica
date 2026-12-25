using System.Globalization;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

public sealed class ReaderLimitTests
{
    private const string Main = XlsxBuilder.Main;
    private const string Secret = "SECRET";

    private static void Read(XlsxBuilder builder, XlsxLimits? limits = null)
    {
        using var file = XlsxFile.Open(builder.Build(), limits);
        file.ReadAll(TestContext.Current.CancellationToken);
    }

    private static XlsxLimitKind Limit(XlsxBuilder builder, XlsxLimits? limits = null)
    {
        var error = Assert.Throws<XlsxLimitException>(() => Read(builder, limits));
        Assert.DoesNotContain(Secret, error.ToString(), StringComparison.Ordinal);
        return error.Kind;
    }

    private static void Refused(XlsxBuilder builder)
    {
        var error = Assert.Throws<XlsxFormatException>(() => Read(builder));
        Assert.DoesNotContain(Secret, error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }

    private static XlsxBuilder Rows(string rows) => new XlsxBuilder().Sheet(rows, name: Secret);

    private static XlsxBuilder Formula(string formula) => Rows($"<row><c><f>{formula}</f></c></row>");

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    [Fact]
    public void ARowOrColumnPastTheSheetIsRefused()
    {
        Read(Rows("<row r=\"1048576\"><c r=\"XFD1048576\"><v>1</v></c></row>"));
        Assert.Equal(XlsxLimitKind.Row, Limit(Rows("<row r=\"1048577\"/>")));
        Assert.Equal(XlsxLimitKind.Row, Limit(Rows("<row r=\"99999999999999\"/>")));
        Assert.Equal(XlsxLimitKind.Row, Limit(Rows("<row r=\"1048576\"/><row/>")));
        Assert.Equal(XlsxLimitKind.Row, Limit(Rows("<row r=\"1\"><c r=\"A1048577\"/></row>")));
        Assert.Equal(XlsxLimitKind.Column, Limit(Rows("<row r=\"1\"><c r=\"XFE1\"/></row>")));
        Assert.Equal(XlsxLimitKind.Column, Limit(Rows("<row r=\"1\"><c r=\"AAAAAAAAAAAAAAAA1\"/></row>")));
        Assert.Equal(XlsxLimitKind.Column, Limit(Rows("<row r=\"1\"><c r=\"XFD1\"/><c/></row>")));
        Assert.Equal(XlsxLimitKind.Column, Limit(new XlsxBuilder().Sheet(before: "<cols><col min=\"1\" max=\"16385\"/></cols>")));
    }

    [Theory]
    [InlineData("str", "<v>{0}</v>")]
    [InlineData("inlineStr", "<is><t>{0}</t></is>")]
    [InlineData("inlineStr", "<is><r><t>{0}</t></r></is>")]
    public void ACellTextOver32767IsRefused(string type, string content)
    {
        string Row(string text) => $"<row><c t=\"{type}\">{string.Format(CultureInfo.InvariantCulture, content, text)}</c></row>";

        Read(Rows(Row(new string('x', 32_767))));
        Assert.Equal(XlsxLimitKind.CellText, Limit(Rows(Row(new string('x', 32_768)))));
        Assert.Equal(XlsxLimitKind.CellText, Limit(Rows(Row(new string('x', 1_000_000)))));

        // The characters of the cell count, not those of the file.
        Read(Rows(Row(Repeat("_x000D_", 32_767))));
        Assert.Equal(XlsxLimitKind.CellText, Limit(Rows(Row(Repeat("_x000D_", 32_768)))));
    }

    [Fact]
    public void ASharedTextOver32767IsRefused()
    {
        var fits = new string('x', 32_767);
        Read(new XlsxBuilder().Sheet().SharedStrings(fits));
        Assert.Equal(XlsxLimitKind.CellText, Limit(new XlsxBuilder().Sheet().SharedStrings(fits + "x")));
    }

    [Fact]
    public void ATextOfManyMegabytesIsRefusedWithoutHoldingIt()
    {
        var file = Rows($"<row><c t=\"str\"><v>{new string('x', 60_000_000)}</v></c></row>").Build();
        using var workbook = XlsxFile.Open(file, XlsxLimits.Default with { MaxRatio = 2000 });
        workbook.ReadRows(workbook.Workbook.Sheets[0], 0, TestContext.Current.CancellationToken);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(XlsxLimitKind.CellText, Assert.Throws<XlsxLimitException>(() => workbook.ReadSheet(workbook.Workbook.Sheets[0], TestContext.Current.CancellationToken)).Kind);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 4_000_000);
    }

    [Fact]
    public void AFormulaOver8192OrNestedOver64IsRefused()
    {
        Read(Formula(new string('1', 8192)));
        Assert.Equal(XlsxLimitKind.FormulaLength, Limit(Formula(new string('1', 8193))));
        Assert.Equal(XlsxLimitKind.FormulaLength, Limit(Formula(new string('1', 200_000))));

        // Excel does not count the prefixes it writes in front of newer functions and names.
        Read(Formula(new string('1', 8000) + Repeat("+_xlfn.LET(_xlpm.a)", 10)));

        // 64 levels of nesting are 65 functions; Excel takes up to 256 open parentheses of any kind (both probed).
        Read(Formula(Repeat("ABS(", 65) + "1" + Repeat(")", 65)));
        Assert.Equal(XlsxLimitKind.FormulaDepth, Limit(Formula(Repeat("ABS(", 66) + "1" + Repeat(")", 66))));
        Read(Formula(Repeat("(", 256) + "1" + Repeat(")", 256)));
        Assert.Equal(XlsxLimitKind.FormulaDepth, Limit(Formula(Repeat("(", 257) + "1" + Repeat(")", 257))));

        // What stands in a text, a sheet name or a column name is no parenthesis.
        Read(Formula($"\"{Repeat("A(", 300)}\"&amp;'{Repeat("A(", 300)}'!A1&amp;T['[{Repeat("A(", 300)}]"));
        Read(Formula(string.Join('+', Enumerable.Repeat("ABS(1)", 300))));
    }

    [Theory]
    [InlineData("<row><c>", "</c></row>", "")]
    [InlineData("", "", "<conditionalFormatting sqref=\"A1\">|</conditionalFormatting>")]
    [InlineData("", "", "<dataValidations><dataValidation sqref=\"A1\">|</dataValidation></dataValidations>")]
    public void ManyUnknownChildrenCostNoMoreThanTheirLength(string before, string behind, string after)
    {
        var children = string.Concat(Enumerable.Repeat("<x:a xmlns:x=\"urn:x\"/>", 200_000));
        var rows = before.Length > 0 ? before + children + behind : string.Empty;
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet(rows, after: after.Replace("|", children, StringComparison.Ordinal)).Build(), XlsxLimits.Default with { MaxRatio = 2000 });

        // A string that grows with every child would copy about 900 GB.
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        file.ReadAll(TestContext.Current.CancellationToken);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - allocated, 0, 1L << 30);
    }

    [Fact]
    public void ATablePartThatIsNamedTwiceIsRefused()
    {
        const string Sheet = "xl/worksheets/sheet1.xml";
        const string Table = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";

        XlsxBuilder With(string parts) => new XlsxBuilder().Sheet(after: $"<tableParts>{parts}</tableParts>")
            .Part("xl/tables/table1.xml", $"<table xmlns=\"{Main}\" id=\"1\" displayName=\"T\" ref=\"A1:B2\"/>", "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml")
            .Relationship(Sheet, Table, "../tables/table1.xml")
            .Relationship(Sheet, Table, "/xl/tables/TABLE1.xml");

        Read(With("<tablePart r:id=\"rId1\"/>"));
        Read(With("<tablePart r:id=\"rId2\"/>"));
        Refused(With("<tablePart r:id=\"rId1\"/><tablePart r:id=\"rId2\"/>"));
    }

    [Fact]
    public void TooManyCellsAreRefused()
    {
        var limits = XlsxLimits.Default with { MaxCells = 4 };
        XlsxBuilder Book(int cells) => new XlsxBuilder().Sheet("<row>" + Repeat("<c><v>1</v></c>", 2) + "</row>").Sheet("<row>" + Repeat("<c/>", cells) + "</row>");

        Read(Book(2), limits);
        Assert.Equal(XlsxLimitKind.Cells, Limit(Book(3), limits));
    }

    [Fact]
    public void CellsSpreadOverTooManyBlocksAreRefused()
    {
        var limits = XlsxLimits.Default with { MaxCellBlocks = 3 };
        const string Row = "<row r=\"{0}\"><c><v>1</v></c><c><v>1</v></c><c/></row>";
        XlsxBuilder Book(int row) => new XlsxBuilder().Sheet("<row><c><v>1</v></c></row>").Sheet("<row><c><v>1</v></c><c><v>1</v></c></row>" + string.Format(CultureInfo.InvariantCulture, Row, row));

        Read(Book(1024), limits);
        Assert.Equal(XlsxLimitKind.Cells, Limit(Book(1025), limits));
    }

    [Fact]
    public void TooManySharedStringsAreRefused()
    {
        var limits = XlsxLimits.Default with { MaxSharedStrings = 2 };

        Read(new XlsxBuilder().Sheet().SharedStrings("a", "b"), limits);
        Assert.Equal(XlsxLimitKind.SharedStrings, Limit(new XlsxBuilder().Sheet().SharedStrings("a", "b", "c"), limits));
    }

    [Fact]
    public void TooManyCellFormatsAreRefused()
    {
        Read(new XlsxBuilder().Formats(65_490));
        Assert.Equal(XlsxLimitKind.CellFormats, Limit(new XlsxBuilder().Formats(65_491)));
    }

    // Every kind of thing outside the cells counts, in one sum for the file.
    [Theory]
    [InlineData("styles", "<numFmts><numFmt numFmtId=\"164\" formatCode=\"0\"/><numFmt numFmtId=\"164\" formatCode=\"0\"/><numFmt numFmtId=\"165\" formatCode=\"0\"/></numFmts>")]
    [InlineData("styles", "<fonts><font/><font/></fonts><fills><fill/></fills>")]
    [InlineData("styles", "<borders><border/><border/></borders><dxfs><dxf/></dxfs>")]
    [InlineData("styles", "<colors/><colors/><colors/>")]
    [InlineData("workbook", "<definedNames><definedName name=\"a\">1</definedName><definedName name=\"b\">1</definedName></definedNames>")]
    [InlineData("workbook", "<a/><a/>")]
    [InlineData("sheet", "<a/><a/><a/>")]
    [InlineData("sheet", "<mergeCells><mergeCell ref=\"A1\"/><mergeCell ref=\"A2\"/><mergeCell ref=\"A3\"/></mergeCells>")]
    [InlineData("sheet", "<conditionalFormatting sqref=\"A1\"><cfRule priority=\"1\"/></conditionalFormatting><a/>")]
    [InlineData("sheet", "<conditionalFormatting sqref=\"A1\"><cfRule priority=\"1\"><formula>1</formula></cfRule></conditionalFormatting>")]
    [InlineData("sheet", "<dataValidations><dataValidation sqref=\"A1\"/><dataValidation sqref=\"A2\"/></dataValidations><a/>")]
    [InlineData("sheet", "<hyperlinks><hyperlink ref=\"A1\"/><hyperlink ref=\"A2\"/></hyperlinks><a/>")]
    [InlineData("sheet", "<cols><col min=\"1\" max=\"1\"/><col min=\"2\" max=\"2\"/><col min=\"3\" max=\"3\"/></cols>")]
    public void TooManyItemsOutsideTheCellsAreRefused(string part, string xml)
    {
        // The sheets element is kept too, so it is the first one of a workbook.
        var builder = part switch
        {
            "styles" => new XlsxBuilder().Styles($"<styleSheet xmlns=\"{Main}\">{xml}</styleSheet>"),
            "workbook" => new XlsxBuilder().Workbook(after: xml),
            _ => new XlsxBuilder().Sheet(before: xml),
        };
        var items = part == "workbook" ? 3 : 4;

        Read(builder, XlsxLimits.Default with { MaxItems = items });
        Assert.Equal(XlsxLimitKind.Items, Limit(builder, XlsxLimits.Default with { MaxItems = items - 1 }));
    }

    [Fact]
    public void RowsWithSomethingOfTheirOwnCountAsCells()
    {
        var rows = Rows("<row ht=\"1\"/><row/><row ht=\"1\"/>");

        Read(rows, XlsxLimits.Default with { MaxCells = 2 });
        Assert.Equal(XlsxLimitKind.Cells, Limit(rows, XlsxLimits.Default with { MaxCells = 1 }));
    }

    [Fact]
    public void AStyleThatIsNotInTheTableIsRefusedExceptForARow()
    {
        Read(new XlsxBuilder().Sheet("<row><c s=\"0\"/></row>", "<cols><col min=\"1\" max=\"1\" style=\"0\"/></cols>"));
        Read(new XlsxBuilder().Formats(2).Sheet("<row><c s=\"1\"/></row>", "<cols><col min=\"1\" max=\"1\" style=\"1\"/></cols>"));
        Refused(new XlsxBuilder().Formats(2).Sheet("<row><c s=\"2\"/></row>"));
        Refused(new XlsxBuilder().Formats(2).Sheet(before: "<cols><col min=\"1\" max=\"1\" style=\"2\"/></cols>"));
        Refused(new XlsxBuilder().Sheet(before: "<cols><col min=\"1\" max=\"1\" style=\"-1\"/></cols>"));

        // Excel opens these and gives the row the default style, which hides the style of the column (probed 2026-12-23).
        foreach (var style in new[] { "2", "-1" })
        {
            using var file = XlsxFile.Open(new XlsxBuilder().Formats(2)
                .Sheet($"<row s=\"{style}\" customFormat=\"1\" ht=\"20\"><c r=\"A1\"/></row><row><c r=\"A2\"/></row>", "<cols><col min=\"1\" max=\"1\" style=\"1\"/></cols>").Build());
            file.ReadAll(TestContext.Current.CancellationToken);
            var sheet = file.Workbook.Sheets[0];
            Assert.Equal((0, 20), (sheet.RowInfos[0].Style, sheet.RowInfos[0].Height));
            Assert.Empty(sheet.RowInfos[0].OtherAttributes);

            // The blank cell needs no mark in this row, and one in the next, where the style of the column shows.
            Assert.Equal([new CellRef(1, 0)], sheet.Cells.CellsInRowOrder());
        }
    }

    [Theory]
    [InlineData("A")]
    [InlineData("1")]
    [InlineData("A1:B")]
    [InlineData("A:1")]
    [InlineData("A:XFE")]
    [InlineData("1:1048577")]
    [InlineData("0:1")]
    [InlineData("$")]
    [InlineData("$$A$1")]
    [InlineData("A$:B$")]
    [InlineData("A:B:C")]
    [InlineData(":")]
    [InlineData("")]
    public void ARangeThatIsNoneIsRefused(string range)
    {
        Refused(new XlsxBuilder().Sheet(after: $"<mergeCells><mergeCell ref=\"{range}\"/></mergeCells>"));
        Refused(new XlsxBuilder().Sheet(after: $"<dataValidations><dataValidation sqref=\"{range}\"/></dataValidations>"));
    }

    [Fact]
    public void AFormulaIsMeasuredAsItIsDecoded()
    {
        Read(Formula(Repeat("_x0031_", 8192)));
        Assert.Equal(XlsxLimitKind.FormulaLength, Limit(Formula(Repeat("_x0031_", 8193))));
        Assert.Equal(XlsxLimitKind.FormulaDepth, Limit(Formula(Repeat("_x0028_", 257))));
    }

    [Fact]
    public void ACellOfALaterRowMovesTheEndOfTheRows()
    {
        // The cell of row 3 comes first, so the blank one of the row itself is out of order and empties it.
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A3\"><v>1</v></c></row><row r=\"3\"><c r=\"A3\"/></row>").Build());
        file.ReadAll(TestContext.Current.CancellationToken);

        Assert.Equal(default, file.Workbook.Sheets[0].Cells.Get(2, 0));
        Assert.Empty(file.Workbook.Sheets[0].Cells.CellsInRowOrder());
    }

    [Fact]
    public void ADimensionThatClaimsAHugeSheetAllocatesNothing()
    {
        AllocatesLittle(new XlsxBuilder().Sheet("<row><c><v>1</v></c></row>", "<dimension ref=\"A1:XFD1048576\"/>"));
    }

    [Fact]
    public void ASharedStringCountThatLiesAllocatesNothing()
    {
        AllocatesLittle(new XlsxBuilder().Sheet("<row><c t=\"s\"><v>0</v></c></row>").SharedStrings()
            .Part("xl/sharedStrings.xml", $"<sst xmlns=\"{Main}\" count=\"2147483647\" uniqueCount=\"2147483647\"><si><t>a</t></si></sst>"));
    }

    private static void AllocatesLittle(XlsxBuilder builder)
    {
        Read(builder);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Read(builder);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 8_000_000);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("-1")]
    [InlineData("SECRET")]
    [InlineData("99999999999")]
    public void ASharedStringIndexThatIsNotInTheTableIsRefused(string index)
    {
        Refused(new XlsxBuilder().SharedStrings("a").Sheet($"<row><c t=\"s\"><v>{index}</v></c></row>"));
        Refused(new XlsxBuilder().Sheet($"<row><c t=\"s\"><v>{index}</v></c></row>"));
    }

    [Theory]
    [InlineData("<row r=\"0\"/>")]
    [InlineData("<row r=\"SECRET\"/>")]
    [InlineData("<row><c r=\"1A\"/></row>")]
    [InlineData("<row><c r=\"SECRET\"/></row>")]
    [InlineData("<row><c r=\"A0\"/></row>")]
    [InlineData("<row><c r=\"\"/></row>")]
    [InlineData("<row><c s=\"-1\"/></row>")]
    [InlineData("<row><c s=\"1\"/></row>")]
    [InlineData("<row ht=\"SECRET\"/>")]
    [InlineData("<row><c><f t=\"SECRET\">1</f></c></row>")]
    [InlineData("<row><c><f t=\"array\" ref=\"SECRET\">1</f></c></row>")]
    [InlineData("<row></SECRET>")]
    public void ACellPartThatCannotBeReadIsRefused(string rows) => Refused(Rows(rows));

    [Theory]
    [InlineData("<mergeCells><mergeCell ref=\"SECRET\"/></mergeCells>")]
    [InlineData("<mergeCells><mergeCell/></mergeCells>")]
    [InlineData("<conditionalFormatting sqref=\"SECRET\"/>")]
    [InlineData("<conditionalFormatting sqref=\"A1\"><cfRule priority=\"SECRET\"/></conditionalFormatting>")]
    [InlineData("<dataValidations><dataValidation/></dataValidations>")]
    [InlineData("<hyperlinks><hyperlink/></hyperlinks>")]
    [InlineData("<tableParts><tablePart r:id=\"SECRET\"/></tableParts>")]
    [InlineData("<cols><col min=\"2\" max=\"1\"/></cols>")]
    [InlineData("<sheetData/>")]
    public void AnElementThatCannotBeReadIsRefused(string after) => Refused(new XlsxBuilder().Sheet(after: after));

    [Theory]
    [InlineData("<definedNames><definedName>1</definedName></definedNames>")]
    [InlineData("<definedNames><definedName name=\"a\" localSheetId=\"1\">1</definedName></definedNames>")]
    public void AWorkbookElementThatCannotBeReadIsRefused(string after) => Refused(new XlsxBuilder().Workbook(after: after));

    [Fact]
    public void AnotherRootElementIsRefused()
    {
        Refused(new XlsxBuilder().Part("xl/worksheets/sheet1.xml", $"<chartsheet xmlns=\"{Main}\"/>"));
        Refused(new XlsxBuilder().Part("xl/worksheets/sheet1.xml", "<worksheet/>"));
        Refused(new XlsxBuilder().Styles("<styleSheet/>"));
    }

    [Fact]
    public void ASheetThatFailedIsNotLoadedAndFailsAgain()
    {
        var builder = new XlsxBuilder().SharedStrings("a")
            .Sheet("<row><c><v>1</v></c></row><row><c t=\"s\"><v>5</v></c></row><row><c><v>3</v></c></row>")
            .Sheet("<row><c><v>1</v></c></row>", after: "<mergeCells><mergeCell ref=\"A\"/></mergeCells>")
            .Sheet("<row><c t=\"s\"><v>0</v></c></row>");
        using var file = XlsxFile.Open(builder.Build());
        var token = TestContext.Current.CancellationToken;

        for (var i = 0; i < 2; i++)
        {
            Assert.Throws<XlsxFormatException>(() => file.ReadSheet(file.Workbook.Sheets[0], token));
            Assert.Throws<XlsxFormatException>(() => file.ReadSheet(file.Workbook.Sheets[1], token));
            Assert.Throws<XlsxFormatException>(() => file.ReadAll(token));
            Assert.Equal([false, false], file.Workbook.Sheets.Take(2).Select(s => s.IsLoaded));
        }

        // The other sheets are still there to be read.
        file.ReadSheet(file.Workbook.Sheets[2], token);
        Assert.Equal(CellValue.Str("a"), file.Workbook.Sheets[2].Cells.Get(0, 0));
        Assert.False(file.IsComplete);
    }

    [Fact]
    public void BrokenSharedStringsNeverCountAsComplete()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet("<row><c t=\"s\"><v>0</v></c></row>").SharedStrings()
            .Part("xl/sharedStrings.xml", $"<sst xmlns=\"{Main}\"><si><t>a</t></si><si><t>b</t></sst>").Build());
        var token = TestContext.Current.CancellationToken;

        Assert.Throws<XlsxFormatException>(() => file.ReadAll(token));
        Assert.Throws<XlsxFormatException>(() => file.ReadAll(token));
        Assert.True(file.Workbook.Sheets[0].IsLoaded);
        Assert.False(file.IsComplete);
    }
}
