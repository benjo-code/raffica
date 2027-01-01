using System.Xml.Linq;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.Sheets.Xlsx.Reading;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

public sealed class ReaderElementTests
{
    private const string Main = XlsxBuilder.Main;
    private const string Rel = XlsxBuilder.Rel;
    private const string Ns = $" xmlns=\"{Main}\"";
    private const string Sheet1 = "xl/worksheets/sheet1.xml";
    private const string Xmlns = "http://www.w3.org/2000/xmlns/";

    private static CellRange Range(string a1) => CellRange.TryParse(a1, out var range) ? range : throw new ArgumentException(a1);

    private static XlsxFile ReadAll(XlsxBuilder builder)
    {
        var file = XlsxFile.Open(builder.Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        return file;
    }

    private static RawAttr Attr(string name, string value) => new("", name, "", value);

    [Fact]
    public void ViewColumnsRowsMergesAreRead()
    {
        const string Views = "<sheetViews><sheetView showGridLines=\"0\" rightToLeft=\"1\" zoomScale=\"85\" workbookViewId=\"0\"><pane xSplit=\"2\" ySplit=\"3\" topLeftCell=\"C4\" state=\"frozen\"/></sheetView></sheetViews>";
        using var file = ReadAll(new XlsxBuilder().Formats(5).Sheet(
            "<row r=\"1\" spans=\"1:3\" ht=\"21.5\" customHeight=\"1\"/><row r=\"2\" s=\"4\" customFormat=\"1\" hidden=\"true\" outlineLevel=\"2\" collapsed=\"1\"/>"
            + "<row r=\"3\" spans=\"1:3\"/><row r=\"4\" s=\"4\" thickBot=\"1\"/><row r=\"5\" customFormat=\"1\"/>",
            Views + "<cols><col min=\"1\" max=\"3\" width=\"12.5\" customWidth=\"1\" bestFit=\"1\"/><col min=\"5\" max=\"16384\" style=\"2\" hidden=\"1\"/></cols>",
            "<mergeCells count=\"2\"><mergeCell ref=\"A1:B2\"/><mergeCell ref=\"D4:D9\"/></mergeCells>"));
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal(new SheetView(3, 2, 85, false, true, Views.Replace("<sheetViews", "<sheetViews" + Ns, StringComparison.Ordinal).Replace("\"/>", "\" />", StringComparison.Ordinal)) { ScrollStart = new CellRef(3, 2) }, sheet.View);

        Assert.Equal([0, 1, 3, 4], sheet.RowInfos.Keys);
        Assert.Equal(new RowInfo(21.5, true, false, null, 0, false, sheet.RowInfos[0].OtherAttributes), sheet.RowInfos[0]);
        Assert.Empty(sheet.RowInfos[0].OtherAttributes);
        Assert.Equal(new RowInfo(null, false, true, 4, 2, true, sheet.RowInfos[1].OtherAttributes), sheet.RowInfos[1]);

        // A style that is not switched on is no row style, but it stays.
        Assert.Null(sheet.RowInfos[3].Style);
        Assert.Equal([Attr("s", "4"), Attr("thickBot", "1")], sheet.RowInfos[3].OtherAttributes);
        Assert.Equal(0, sheet.RowInfos[4].Style);

        Assert.Equal(2, sheet.Columns.Count);
        Assert.Equal(new ColumnInfo(0, 2, 12.5, true, false, 0, sheet.Columns[0].OtherAttributes), sheet.Columns[0]);
        Assert.Equal([Attr("bestFit", "1")], sheet.Columns[0].OtherAttributes);
        Assert.Equal(new ColumnInfo(4, 16383, null, false, true, 2, sheet.Columns[1].OtherAttributes), sheet.Columns[1]);

        Assert.Equal([Range("A1:B2"), Range("D4:D9")], sheet.Merges);
        Assert.Empty(sheet.Unknown.Elements);
    }

    // Google Sheets and others write what is so anyway; the writer has no form for a row that says nothing.
    [Fact]
    public void ARowThatSaysOnlyDefaultsHasNoInfo()
    {
        using var file = ReadAll(new XlsxBuilder().Sheet(
            "<row r=\"1\" outlineLevel=\"0\" hidden=\"0\"/><row r=\"2\" ht=\"20\"/><row r=\"2\" collapsed=\"false\"/><row r=\"3\" customHeight=\"0\"><x:b xmlns:x=\"urn:x\"/></row>"));

        var row = Assert.Single(file.Workbook.Sheets[0].RowInfos);
        Assert.Equal((2, "<x:b xmlns:x=\"urn:x\" />"), (row.Key, row.Value.ChildXml));
    }

    [Fact]
    public void UnknownChildrenOfARowAreKept()
    {
        using var file = ReadAll(new XlsxBuilder().Sheet(
            "<row r=\"1\" ht=\"20\"><c><v>1</v><x:c xmlns:x=\"urn:x\"/></c><x:a xmlns:x=\"urn:x\"/><extLst><ext uri=\"u\"/></extLst></row><row r=\"2\" ht=\"20\"/><row r=\"3\"><x:b xmlns:x=\"urn:x\"/></row>"));
        var rows = file.Workbook.Sheets[0].RowInfos;

        Assert.Equal([0, 1, 2], rows.Keys);
        Assert.Equal((20, $"<x:a xmlns:x=\"urn:x\" /><extLst{Ns}><ext uri=\"u\" /></extLst>"), (rows[0].Height, rows[0].ChildXml));
        Assert.Equal((20, null), (rows[1].Height, rows[1].ChildXml));
        Assert.Equal((null, "<x:b xmlns:x=\"urn:x\" />"), (rows[2].Height, rows[2].ChildXml));
        Assert.Equal("<x:c xmlns:x=\"urn:x\" />", file.Workbook.Sheets[0].Extras[default].ChildXml);
    }

    [Fact]
    public void ARowThatComesTwiceIsTheSecondOne()
    {
        using var file = ReadAll(new XlsxBuilder().Sheet(
            "<row r=\"1\" ht=\"20\"/><row r=\"1\" ht=\"30\"/><row r=\"2\" ht=\"20\"><x:b xmlns:x=\"urn:x\"/></row><row r=\"2\"/>"));

        var row = Assert.Single(file.Workbook.Sheets[0].RowInfos);
        Assert.Equal((0, 30, null), (row.Key, row.Value.Height, row.Value.ChildXml));
    }

    // As Excel reads them (probed 2026-12-23); it writes whole columns as A1:A1048576 itself.
    [Theory]
    [InlineData("A:A", "A1:A1048576")]
    [InlineData("$B:$A", "A1:B1048576")]
    [InlineData("1:2", "A1:XFD2")]
    [InlineData("$3:2", "A2:XFD3")]
    [InlineData("$A$1:$B$2", "A1:B2")]
    [InlineData("$b1:A$2", "A1:B2")]
    [InlineData("$C$4", "C4")]
    [InlineData("A:XFD", "A1:XFD1048576")]
    public void WholeColumnsRowsAndDollarsAreRanges(string text, string expected)
    {
        using var file = ReadAll(new XlsxBuilder().Sheet(
            $"<row><c><f t=\"array\" ref=\"{text}\">1</f></c></row>",
            after: $"<mergeCells><mergeCell ref=\"{text}\"/></mergeCells><conditionalFormatting sqref=\"D9 {text}\"><cfRule priority=\"1\"/></conditionalFormatting>"
                + $"<dataValidations><dataValidation sqref=\"{text}\"/></dataValidations><hyperlinks><hyperlink ref=\"{text}\"/></hyperlinks>"));
        var sheet = file.Workbook.Sheets[0];
        var range = Range(expected);

        Assert.Equal([range], sheet.Merges);
        Assert.Equal([Range("D9"), range], sheet.ConditionalFormats[0].Ranges);
        Assert.Equal([range], sheet.Validations[0].Ranges);
        Assert.Equal(range, sheet.Hyperlinks[0].Range);
        Assert.Equal(range, sheet.Formulas[0].Range);
    }

    // Excel decodes every one of them and drops their outer white space (probed 2026-12-23).
    [Fact]
    public void FormulasAndNamesOutsideCellsAreDecodedAndTrimmed()
    {
        const string Raw = "\n \"a_x0041_b_x005F_x0041_\" ";
        const string Text = "\"aAb_x0041_\"";
        using var file = ReadAll(new XlsxBuilder()
            .Workbook(after: $"<definedNames><definedName name=\"n_x0041_\">{Raw}</definedName><definedName name=\"k\" xml:space=\"preserve\"> 1</definedName></definedNames>")
            .Sheet(name: "S_x0041_", after: $"<conditionalFormatting sqref=\"A1\"><cfRule priority=\"1\"><formula>{Raw}</formula></cfRule></conditionalFormatting>"
                + $"<dataValidations><dataValidation sqref=\"A1\"><formula1>{Raw}</formula1><formula2 xml:space=\"preserve\"> 2</formula2></dataValidation></dataValidations>"));
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal("SA", sheet.Name);
        Assert.Equal([("nA", Text), ("k", " 1")], file.Workbook.Names.Select(n => (n.Name, n.Formula)));
        Assert.Equal([Text], sheet.ConditionalFormats[0].Rules[0].Formulas);
        Assert.Equal((Text, " 2"), (sheet.Validations[0].Formula1, sheet.Validations[0].Formula2));
    }

    [Fact]
    public void ASplitPaneFreezesNothing()
    {
        using var file = ReadAll(new XlsxBuilder().Sheet("", "<sheetViews><sheetView workbookViewId=\"0\"><pane xSplit=\"2400\" ySplit=\"1200\"/></sheetView></sheetViews>"));

        Assert.Equal((0, 0, 100, true, false), (file.Workbook.Sheets[0].View.FrozenRows, file.Workbook.Sheets[0].View.FrozenColumns, file.Workbook.Sheets[0].View.ZoomPercent, file.Workbook.Sheets[0].View.ShowGridLines, file.Workbook.Sheets[0].View.RightToLeft));
    }

    private static SheetView View(string attributes, string children = "")
    {
        using var file = ReadAll(new XlsxBuilder().Sheet("", $"<sheetViews><sheetView {attributes} workbookViewId=\"0\">{children}</sheetView></sheetViews>"));
        return file.Workbook.Sheets[0].View;
    }

    [Fact]
    public void PanesFrozenWhileScrolledKeepWhereTheyBegin()
    {
        var view = View(
            "topLeftCell=\"C5\"",
            "<pane xSplit=\"1\" ySplit=\"3\" topLeftCell=\"H20\" activePane=\"bottomLeft\" state=\"frozen\"/>"
            + "<selection activeCell=\"C5\"/><selection pane=\"bottomRight\" activeCell=\"I30\"/><selection pane=\"bottomLeft\" activeCell=\"C22\" sqref=\"C22:C30\"/>");

        Assert.Equal((3, 1, new CellRef(4, 2)), (view.FrozenRows, view.FrozenColumns, view.FrozenFrom));
        Assert.Equal((new CellRef(19, 7), new CellRef(21, 2)), (view.ScrollStart, view.ActiveCell));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<pane xSplit=\"2400\" ySplit=\"1200\" topLeftCell=\"D30\" state=\"split\"/>")]
    [InlineData("<pane state=\"frozen\"/>")]
    public void AViewThatIsNotFrozenStartsAtItsTopLeftCell(string pane)
    {
        var view = View("topLeftCell=\"B12\"", pane + "<selection activeCell=\"D14\" sqref=\"D14\"/>");

        Assert.Equal((default(CellRef), new CellRef(11, 1), new CellRef(13, 3)), (view.FrozenFrom, view.ScrollStart, view.ActiveCell));
    }

    [Theory]
    [InlineData("A0")]
    [InlineData("XFE1")]
    [InlineData("A1048577")]
    [InlineData("")]
    public void ABrokenTopLeftCellIsIgnored(string cell)
    {
        var free = View($"topLeftCell=\"{cell}\"", $"<selection activeCell=\"{cell}\" sqref=\"A1\"/>");
        var frozen = View($"topLeftCell=\"{cell}\"", $"<pane ySplit=\"2\" topLeftCell=\"{cell}\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"{cell}\"/>");

        Assert.All([free, frozen], view => Assert.Equal((default(CellRef), null, null), (view.FrozenFrom, view.ScrollStart, view.ActiveCell)));
        Assert.Equal((0, 2), (free.FrozenRows, frozen.FrozenRows));
    }

    [Fact]
    public void ConditionalFormatsAndValidationsAreRead()
    {
        using var file = ReadAll(new XlsxBuilder().Sheet(after:
            "<conditionalFormatting sqref=\"A1:A9 C1\"><cfRule type=\"cellIs\" dxfId=\"3\" priority=\"2\" stopIfTrue=\"1\" operator=\"between\"><formula>1</formula><formula>B$1</formula></cfRule>"
            + "<cfRule type=\"colorScale\" priority=\"1\"><colorScale><cfvo type=\"min\"/></colorScale></cfRule></conditionalFormatting>"
            + "<conditionalFormatting pivot=\"1\" sqref=\"D1\"><cfRule type=\"top10\" priority=\"3\" rank=\"5\"/><extLst><ext uri=\"u\"/></extLst></conditionalFormatting>"
            + "<dataValidations count=\"2\" disablePrompts=\"1\"><dataValidation type=\"list\" allowBlank=\"1\" sqref=\"A1 B2:B3\"><formula1>\"a,b\"</formula1></dataValidation>"
            + "<dataValidation operator=\"lessThan\" sqref=\"C1\"><formula1>1</formula1><formula2>2</formula2><x:a xmlns:x=\"urn:x\"/></dataValidation></dataValidations>"));
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal(2, sheet.ConditionalFormats.Count);
        var first = sheet.ConditionalFormats[0];
        Assert.Equal([Range("A1:A9"), Range("C1")], first.Ranges);
        Assert.Empty(first.OtherAttributes);
        Assert.Null(first.ChildXml);
        Assert.Equal(new ConditionalRule("cellIs", 2, 3, true, "between", first.Rules[0].Formulas, first.Rules[0].OtherAttributes, null), first.Rules[0]);
        Assert.Equal(["1", "B$1"], first.Rules[0].Formulas);
        Assert.Empty(first.Rules[0].OtherAttributes);
        Assert.Equal($"<colorScale{Ns}><cfvo type=\"min\" /></colorScale>", first.Rules[1].ChildXml);
        Assert.Null(first.Rules[1].DxfId);
        var second = sheet.ConditionalFormats[1];
        Assert.Equal([Attr("pivot", "1")], second.OtherAttributes);
        Assert.Equal($"<extLst{Ns}><ext uri=\"u\" /></extLst>", second.ChildXml);
        Assert.Equal([Attr("rank", "5")], second.Rules[0].OtherAttributes);

        Assert.Equal(2, sheet.Validations.Count);
        var list = sheet.Validations[0];
        Assert.Equal(("list", null, "\"a,b\"", null, null), (list.Type, list.Operator, list.Formula1, list.Formula2, list.ChildXml));
        Assert.Equal([Range("A1"), Range("B2:B3")], list.Ranges);
        Assert.Equal([Attr("allowBlank", "1")], list.OtherAttributes);
        var any = sheet.Validations[1];
        Assert.Equal(("none", "lessThan", "1", "2", "<x:a xmlns:x=\"urn:x\" />"), (any.Type, any.Operator, any.Formula1, any.Formula2, any.ChildXml));

        // What a list element has of its own stays as an unknown element without the items.
        var shell = Assert.Single(sheet.Unknown.Elements);
        Assert.Equal(new UnknownElement("dataValidations", $"<dataValidations disablePrompts=\"1\"{Ns} />"), shell);
    }

    [Fact]
    public void HyperlinksResolveTheirRelationship()
    {
        using var file = ReadAll(new XlsxBuilder()
            .Sheet(after: "<hyperlinks><hyperlink ref=\"A1\" r:id=\"rId1\" tooltip=\"t_x000a_u\"/><hyperlink ref=\"A2:B2\" location=\"Sheet1!A1\" display=\"d\" xr:uid=\"{1}\" xmlns:xr=\"urn:xr\"/>"
                + "<hyperlink ref=\"A3\" r:id=\"rId2\"/><hyperlink ref=\"A4\" r:id=\"rId9\"/><hyperlink ref=\"A5\" r:id=\"rId3\"/></hyperlinks>")
            .Relationship(Sheet1, Rel + "/hyperlink", "https://example.com/a b?c=1", external: true)
            .Relationship(Sheet1, Rel + "/hyperlink", "http://not a uri:x:y/", external: true)
            .Relationship(Sheet1, Rel + "/hyperlink", "/xl/workbook.xml"));
        var links = file.Workbook.Sheets[0].Hyperlinks;

        Assert.Equal(["https://example.com/a b?c=1", null, "http://not a uri:x:y/", null, null], links.Select(l => l.Target));
        Assert.Equal((Range("A1"), "t\nu"), (links[0].Range, links[0].Tooltip));
        Assert.Empty(links[0].OtherAttributes);
        Assert.Equal((Range("A2:B2"), "Sheet1!A1", "d", null), (links[1].Range, links[1].Location, links[1].Display, links[1].Tooltip));

        // An id that leads to no address outside the workbook stays an attribute.
        Assert.Equal([new RawAttr("r", "id", Rel, "rId9")], links[3].OtherAttributes);
        Assert.Equal([new RawAttr("r", "id", Rel, "rId3")], links[4].OtherAttributes);
        Assert.Contains(new RawAttr("xr", "uid", "urn:xr", "{1}"), links[1].OtherAttributes);
    }

    [Fact]
    public void TablesAreReadFromTheirParts()
    {
        const string Type = "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml";
        using var file = ReadAll(new XlsxBuilder()
            .Sheet(after: "<tableParts count=\"2\"><tablePart r:id=\"rId2\"/><tablePart r:id=\"rId1\"/></tableParts>")
            .Part("xl/tables/table1.xml", $"<?xml version=\"1.0\"?><table{Ns} id=\"4\" name=\"n\" displayName=\"Sales\" ref=\"A1:B5\" totalsRowCount=\"1\"><autoFilter ref=\"A1:B4\"/><tableColumns count=\"2\"><tableColumn id=\"1\" name=\"a_x000a_b\"/><tableColumn id=\"2\" name=\"c\"><calculatedColumnFormula>1</calculatedColumnFormula></tableColumn></tableColumns><tableStyleInfo name=\"TableStyleMedium2\" showRowStripes=\"1\"/></table>", Type, Sheet1, Rel + "/table")
            .Part("xl/tables/table2.xml", $"<table{Ns} id=\"5\" displayName=\"Plain\" ref=\"D1:D2\" headerRowCount=\"0\"><tableColumns><tableColumn id=\"1\" name=\"x\"/></tableColumns></table>", Type, Sheet1, Rel + "/table"));
        var tables = file.Workbook.Sheets[0].Tables;

        Assert.Equal(2, tables.Count);
        Assert.Equal((5, "Plain", Range("D1:D2"), false, false, null), (tables[0].Id, tables[0].Name, tables[0].Range, tables[0].HasHeader, tables[0].HasTotals, tables[0].StyleName));
        Assert.Equal((4, "Sales", Range("A1:B5"), true, true, "TableStyleMedium2"), (tables[1].Id, tables[1].Name, tables[1].Range, tables[1].HasHeader, tables[1].HasTotals, tables[1].StyleName));
        Assert.Equal(["a\nb", "c"], tables[1].Columns);
        Assert.StartsWith($"<table id=\"4\" name=\"n\"", tables[1].Xml.Replace(Ns, "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("<calculatedColumnFormula>1</calculatedColumnFormula>", tables[1].Xml, StringComparison.Ordinal);
        Assert.Equal([new TablePart(5, "rId2", new Uri("/xl/tables/table2.xml", UriKind.Relative)), new TablePart(4, "rId1", new Uri("/xl/tables/table1.xml", UriKind.Relative))], file.TablePartsOf(file.Workbook.Sheets[0]));
        Assert.Empty(file.Workbook.Sheets[0].Unknown.Elements);
    }

    [Fact]
    public void DefinedNamesCalcSettingsAndDate1904AreRead()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet().Sheet().Sheet()
            .Workbook(
                "<fileVersion appName=\"xl\"/><workbookPr date1904=\"1\" defaultThemeVersion=\"1\"/><bookViews><workbookView xWindow=\"1\" activeTab=\"2\"/><workbookView activeTab=\"1\"/></bookViews>",
                "<definedNames><definedName name=\"Rate\" comment=\"c\">Sheet1!$A$1</definedName><definedName name=\"_xlnm.Print_Area\" localSheetId=\"1\" hidden=\"1\">Sheet2!$A$1:$B$2</definedName></definedNames>"
                + "<calcPr calcId=\"191029\" calcMode=\"manual\" fullCalcOnLoad=\"1\"/>")
            .Build());
        var workbook = file.Workbook;

        Assert.Equal(["Sheet1", "Sheet2", "Sheet3"], workbook.Sheets.Select(s => s.Name));
        Assert.Equal(Nth(2), workbook.ActiveSheet);
        Assert.True(workbook.Date1904);
        Assert.Equal(new DefinedName("Rate", null, "Sheet1!$A$1", false, workbook.Names[0].OtherAttributes), workbook.Names[0]);
        Assert.Equal([Attr("comment", "c")], workbook.Names[0].OtherAttributes);
        Assert.Equal(new DefinedName("_xlnm.Print_Area", Nth(1), "Sheet2!$A$1:$B$2", true, workbook.Names[1].OtherAttributes), workbook.Names[1]);
        Assert.Equal((true, true), (workbook.Calc.Manual, workbook.Calc.FullCalcOnLoad));
        Assert.Equal([Attr("calcId", "191029")], workbook.Calc.OtherAttributes);

        // The active sheet is only in the model, the file version nowhere; the sheets element stays as it is.
        Assert.Equal(["workbookPr", "bookViews", "sheets"], workbook.Unknown.Elements.Select(e => e.LocalName));
        Assert.Equal($"<bookViews{Ns}><workbookView xWindow=\"1\" /><workbookView activeTab=\"1\" /></bookViews>", workbook.Unknown.Elements[1].Xml);
        Assert.Contains("sheetId=\"3\"", workbook.Unknown.Elements[2].Xml, StringComparison.Ordinal);
        Assert.False(workbook.IsDirty);
    }

    [Fact]
    public void AWorkbookWithoutSettingsHasTheDefaults()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Workbook(after: "<calcPr calcMode=\"autoNoTable\"/>").Build());

        Assert.Equal((false, false, Nth(0)), (file.Workbook.Date1904, file.Workbook.Calc.Manual, file.Workbook.ActiveSheet));
        Assert.Equal([Attr("calcMode", "autoNoTable")], file.Workbook.Calc.OtherAttributes);
        Assert.Empty(file.Workbook.Styles.CellFormats);
    }

    [Fact]
    public void StylesAreRead()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Styles(
            $"<styleSheet{Ns} xmlns:a=\"urn:a\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"0.0&quot;_x000a_&quot;\"/></numFmts><fonts count=\"2\" a:known=\"1\"><font/><font><b/></font></fonts>"
            + "<fills count=\"1\"><fill/></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"9\"/></cellStyleXfs>"
            + "<cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"164\" fontId=\"1\" fillId=\"2\" borderId=\"3\" xfId=\"4\"><alignment wrapText=\"1\"/></xf></cellXfs>"
            + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\"/></cellStyles><dxfs count=\"1\"><dxf><font><i/></font></dxf></dxfs></styleSheet>").Build());
        var styles = file.Workbook.Styles;

        Assert.Equal("0.0\"\n\"", Assert.Single(styles.NumberFormats).Value);
        Assert.Equal([$"<font{Ns} />", $"<font{Ns}><b /></font>"], styles.Fonts.Select(f => f.Xml));
        Assert.Equal((1, 1, 1), (styles.Fills.Count, styles.Borders.Count, styles.Differentials.Count));
        Assert.Equal(2, styles.CellFormats.Count);
        Assert.Equal(new CellFormat(164, 1, 2, 3, 4, styles.CellFormats[1].Xml), styles.CellFormats[1]);
        Assert.Contains("<alignment wrapText=\"1\" />", styles.CellFormats[1].Xml, StringComparison.Ordinal);
        Assert.Equal(["fonts", "cellStyleXfs", "cellStyles"], styles.Unknown.Elements.Select(e => e.LocalName));
        Assert.Equal($"<fonts a:known=\"1\" xmlns:a=\"urn:a\"{Ns} />", styles.Unknown.Elements[0].Xml);
        Assert.Equal([new RawAttr("", "xmlns", Xmlns, Main), new RawAttr("xmlns", "a", Xmlns, "urn:a")], styles.Unknown.RootAttributes);
        Assert.False(styles.IsDirty);
    }

    // Hancom Office writes formats this way; without them every cell would refer to a wrong format or to none.
    [Fact]
    public async Task FormatsInAnAlternativeKeepTheirPlace()
    {
        const string Start = "<mc:AlternateContent><mc:Choice Requires=\"hs\"><font hs:a=\"1\"><i/></font></mc:Choice><mc:Fallback>";
        const string End = "</mc:Fallback></mc:AlternateContent>";
        using var file = ReadAll(new XlsxBuilder()
            .Sheet("<row r=\"1\"><c r=\"A1\" s=\"2\"/></row>")
            .Styles($"<styleSheet{Ns} xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:hs=\"urn:hs\">"
                + $"<fonts count=\"3\"><font/>{Start}<font><b/></font>{End}<font><u/></font></fonts>"
                + $"<cellXfs count=\"3\"><xf/><mc:AlternateContent><mc:Choice Requires=\"hs\"><xf fontId=\"7\"/></mc:Choice><mc:Fallback><xf fontId=\"1\"/>{End}<xf fontId=\"2\"/></cellXfs>"
                + "<dxfs count=\"1\"><dxf/><mc:AlternateContent><mc:Choice Requires=\"hs\"><dxf/></mc:Choice></mc:AlternateContent></dxfs></styleSheet>"));
        var styles = file.Workbook.Styles;

        Assert.Equal([$"<font{Ns} />", $"<font{Ns}><b /></font>", $"<font{Ns}><u /></font>"], styles.Fonts.Select(f => f.Xml));
        Assert.Equal([0, 1, 2], styles.CellFormats.Select(f => f.FontId));

        // One that offers nothing to a program that does not know it is no format, and it stays.
        Assert.Single(styles.Differentials);
        Assert.Equal("dxfs", Assert.Single(styles.Unknown.Elements).LocalName);

        (await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true))).AssertHolds(file.Workbook);
    }

    [Fact]
    public void UnknownElementsAndRootNamespacesAreKept()
    {
        const string Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        var xml = $"<worksheet{Ns} xmlns:r=\"{Rel}\" xmlns:mc=\"{Mc}\" xmlns:x14ac=\"urn:ac\" mc:Ignorable=\"x14ac\"><sheetPr><tabColor rgb=\"FF00FF00\"/></sheetPr><dimension ref=\"A1\"/><sheetFormatPr defaultRowHeight=\"15\" x14ac:dyDescent=\"0.25\"/>"
            + "<sheetData><row r=\"1\" x14ac:dyDescent=\"0.25\"/><row r=\"2\" x14ac:dyDescent=\"0.25\"/></sheetData><sheetProtection sheet=\"1\"/><autoFilter ref=\"A1:B2\"/><pageMargins left=\"0.7\"/><drawing r:id=\"rId1\"/>"
            + "<mc:AlternateContent><mc:Choice Requires=\"x14\"><controls/></mc:Choice></mc:AlternateContent><extLst><ext uri=\"u\"><t>a&#13;&lt;b</t></ext></extLst></worksheet>";
        using var file = ReadAll(new XlsxBuilder().Part(Sheet1, xml));
        var sheet = file.Workbook.Sheets[0];

        Assert.Equal(["sheetPr", "sheetFormatPr", "sheetProtection", "autoFilter", "pageMargins", "drawing", "AlternateContent", "extLst"], sheet.Unknown.Elements.Select(e => e.LocalName));
        Assert.Equal($"<sheetPr{Ns}><tabColor rgb=\"FF00FF00\" /></sheetPr>", sheet.Unknown.Elements[0].Xml);
        Assert.Equal($"<extLst{Ns}><ext uri=\"u\"><t>a&#xD;&lt;b</t></ext></extLst>", sheet.Unknown.Elements[^1].Xml);
        Assert.Equal(
            [new RawAttr("", "xmlns", Xmlns, Main), new RawAttr("xmlns", "r", Xmlns, Rel), new RawAttr("xmlns", "mc", Xmlns, Mc), new RawAttr("xmlns", "x14ac", Xmlns, "urn:ac"), new RawAttr("mc", "Ignorable", Mc, "x14ac")],
            sheet.Unknown.RootAttributes);

        // Rows that are alike share one record.
        Assert.Equal([new RawAttr("x14ac", "dyDescent", "urn:ac", "0.25")], sheet.RowInfos[0].OtherAttributes);
        Assert.Same(sheet.RowInfos[0], sheet.RowInfos[1]);
    }

    [Theory]
    [InlineData("<extLst><ext uri=\"{A}\" xmlns:x14=\"urn:x14\"><x14:a b=\"1&#xA;2&#x9;3&quot;&lt;\"/><x14:f>A1&gt;0&amp;\"q\"</x14:f></ext></extLst>")]
    [InlineData("<extLst xmlns:p=\"urn:p\"><p:a xmlns:p=\"urn:q\"><p:b/> <p:c xml:space=\"preserve\"> x&#xD;&#xA; </p:c></p:a><p:d></p:d><![CDATA[<&]]></extLst>")]
    public void ACapturedElementComesOutTheSameWhenItIsReadAgain(string element)
    {
        using var first = ReadAll(new XlsxBuilder().Sheet(after: element));
        var xml = Assert.Single(first.Workbook.Sheets[0].Unknown.Elements).Xml;
        using var second = ReadAll(new XlsxBuilder().Sheet(after: xml));

        Assert.Equal(xml, Assert.Single(second.Workbook.Sheets[0].Unknown.Elements).Xml);
        Assert.True(XNode.DeepEquals(Normal(element), Normal(xml)));

        static XElement Normal(string xml)
        {
            var root = XElement.Parse($"<r xmlns=\"{XlsxBuilder.Main}\">{xml}</r>", LoadOptions.PreserveWhitespace);
            root.DescendantsAndSelf().Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
            foreach (var data in root.DescendantNodes().OfType<XCData>().ToList())
            {
                data.ReplaceWith(new XText(data.Value));
            }

            foreach (var empty in root.Descendants().Where(e => !e.IsEmpty && !e.Nodes().Any()).ToList())
            {
                empty.RemoveNodes();
            }

            return XElement.Parse(root.ToString(SaveOptions.DisableFormatting), LoadOptions.PreserveWhitespace);
        }
    }

    [Theory]
    [InlineData(1021)]
    [InlineData(1022)]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(2047)]
    [InlineData(4095)]
    public void ACharacterOfTwoHalvesIsNeverCutInACapture(int before)
    {
        var text = new string('a', before) + string.Concat(Enumerable.Repeat("\U0001F600", 5000));
        using var file = ReadAll(new XlsxBuilder().Sheet(after: $"<extLst><ext>{text}</ext></extLst>"));

        Assert.Contains($"<ext>{text}</ext>", Assert.Single(file.Workbook.Sheets[0].Unknown.Elements).Xml, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptySheetDataAndAPrefixedMainNamespaceAreRead()
    {
        using var file = ReadAll(new XlsxBuilder().Sheet().Sheet()
            .Part(Sheet1, $"<worksheet{Ns}><sheetData/><mergeCells><mergeCell ref=\"A1:B1\"/></mergeCells></worksheet>")
            .Part("xl/worksheets/sheet2.xml", $"<x:worksheet xmlns:x=\"{Main}\"><x:sheetData><x:row r=\"1\"><x:c r=\"A1\"><x:f>1+1</x:f><x:v>2</x:v></x:c><c r=\"B1\"><v>9</v></c></x:row></x:sheetData><x:mergeCells><x:mergeCell ref=\"A1:B1\"/></x:mergeCells></x:worksheet>"));
        var (empty, prefixed) = (file.Workbook.Sheets[0], file.Workbook.Sheets[1]);

        Assert.True(empty.IsLoaded);
        Assert.Equal((0, 1), (empty.Cells.RowCount, empty.Merges.Count));
        Assert.Equal((CellValue.Num(2), "1+1"), (prefixed.Cells.Get(0, 0), prefixed.FormulaText(default)));
        Assert.Equal((1, 1), (prefixed.Merges.Count, prefixed.Cells.ColumnCount));
    }

    [Fact]
    public void ASheetThatIsNoWorksheetIsNeverLoaded()
    {
        using var file = ReadAll(new XlsxBuilder().Sheet("<row><c><v>1</v></c></row>")
            .Workbook(after: "")
            .Part("xl/workbook.xml", $"<workbook{Ns} xmlns:r=\"{Rel}\"><sheets><sheet name=\"a\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"chart\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")
            .Part("xl/chartsheets/sheet1.xml", $"<chartsheet{Ns}/>", "application/vnd.openxmlformats-officedocument.spreadsheetml.chartsheet+xml", "xl/workbook.xml", Rel + "/chartsheet"));

        Assert.Equal([true, false], file.Workbook.Sheets.Select(s => s.IsLoaded));
        Assert.True(file.IsComplete);
        Assert.Throws<InvalidOperationException>(() => file.Workbook.Sheets[1].SetValue(default, default));
    }

    [Theory]
    [InlineData("<xlwcv:version setVersion=\"2\"/>", 2)]
    [InlineData("<xlwcv:version setVersion=\"1\"/>", 1)]
    [InlineData("<xlwcv:version/>", 0)]
    [InlineData("<xlwcv:version setVersion=\"new\"/>", 2)]
    public void TheCompatibilityVersionOfTheWorkbookIsRead(string element, int expected)
    {
        var extensions = "<extLst><ext uri=\"{D14903EA-33C4-47F7-8F05-3474C54BE107}\" "
            + $"xmlns:xlwcv=\"http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion\">{element}</ext></extLst>";

        using var file = XlsxFile.Open(new XlsxBuilder().Sheet().Workbook(after: extensions).Build());

        Assert.Equal(expected, file.Workbook.CompatibilityVersion);
        Assert.Contains(file.Workbook.Unknown.Elements, e => e.LocalName == "extLst" && e.Xml.Contains("xlwcv:version", StringComparison.Ordinal));
    }
}
