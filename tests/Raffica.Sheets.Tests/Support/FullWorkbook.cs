namespace Raffica.Sheets.Tests.Support;

/// <summary>A workbook with something of everything the reader knows, and of much it does not.</summary>
internal static class FullWorkbook
{
    public const string Sheet = "xl/worksheets/sheet1.xml";
    public const string Rel = XlsxBuilder.Rel;

    private const string X14Ac = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac";
    private const string Xr = "http://schemas.microsoft.com/office/spreadsheetml/2014/revision";
    private const string X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private const string X12Ac = "http://schemas.microsoft.com/office/spreadsheetml/2011/1/ac";
    private const string Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string ContentTypes = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    private const string Root = $"xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{Rel}\" xmlns:mc=\"{Mc}\" mc:Ignorable=\"x14ac xr\" xmlns:x14ac=\"{X14Ac}\" xmlns:xr=\"{Xr}\"";

    private const string StylesRoot = $"xmlns=\"{XlsxBuilder.Main}\" xmlns:mc=\"{Mc}\" mc:Ignorable=\"x14ac x16r2\" xmlns:x14ac=\"{X14Ac}\" xmlns:x16r2=\"http://schemas.microsoft.com/office/spreadsheetml/2015/02/main\"";

    private const string Head =
        "<sheetPr><tabColor rgb=\"FFFF0000\"/></sheetPr><dimension ref=\"A1:ZZ99\"/>"
        + "<sheetViews><sheetView showGridLines=\"0\" tabSelected=\"1\" zoomScale=\"120\" zoomScaleNormal=\"120\" workbookViewId=\"0\"><pane xSplit=\"1\" ySplit=\"2\" topLeftCell=\"B3\" activePane=\"bottomRight\" state=\"frozen\"/><selection pane=\"topRight\"/><selection pane=\"bottomRight\" activeCell=\"C4\" sqref=\"C4\"/></sheetView></sheetViews>"
        + "<sheetFormatPr defaultRowHeight=\"15\" x14ac:dyDescent=\"0.25\"/>"
        + "<cols><col min=\"1\" max=\"1\" width=\"12.7109375\" customWidth=\"1\"/><col min=\"3\" max=\"4\" width=\"9.140625\" style=\"1\" hidden=\"1\" bestFit=\"1\"/></cols>";

    private const string Rows =
        "<row r=\"1\" spans=\"1:9\" ht=\"30\" customHeight=\"1\" x14ac:dyDescent=\"0.25\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" s=\"1\"><v>-0.1</v></c><c r=\"D1\"/><c r=\"E1\" t=\"b\"><v>1</v></c><c r=\"F1\" t=\"e\"><v>#N/A</v></c><c r=\"K1\" t=\"inlineStr\"><is><t>one</t></is></c><c r=\"L1\" t=\"inlineStr\"><is><t>two</t></is></c></row>"
        + "<row r=\"2\" s=\"2\" customFormat=\"1\"><c r=\"A2\" t=\"inlineStr\"><is><t xml:space=\"preserve\"> in line </t></is></c><c r=\"B2\" t=\"inlineStr\"><is><r><rPr><b/></rPr><t xml:space=\"preserve\">ri </t></r><r><t>ch</t></r></is></c><c r=\"C2\"/><c r=\"D2\" t=\"d\"><v>2026-12-23T00:00:00Z</v></c><c r=\"E2\" t=\"future\"><v>odd</v></c></row>"
        + "<row r=\"3\" s=\"2\" hidden=\"1\" outlineLevel=\"2\" collapsed=\"1\"><c r=\"A3\"><f t=\"shared\" ref=\"A3:A5\" si=\"7\" ca=\"1\">B3&amp;\"x\"</f><v>1E-300</v></c><c r=\"B3\"><f>1&lt;2</f><v>1</v></c></row>"
        + "<row r=\"4\"><c r=\"A4\" t=\"str\"><f t=\"shared\" si=\"7\" ca=\"1\"/><v xml:space=\"preserve\"> x</v></c><c r=\"B4\" cm=\"1\"><f t=\"array\" ref=\"B4:B5\" aca=\"1\">C1:C2</f><v>123456789012345680000</v></c></row>"
        + "<row r=\"5\"><c r=\"A5\" t=\"e\"><f t=\"shared\" si=\"7\" ca=\"1\"/><v>#DIV/0!</v></c><c r=\"B5\"><v>2</v></c><c r=\"C5\" vm=\"1\" ph=\"1\"/><c r=\"D5\"><f t=\"dataTable\" ref=\"D5:D6\" dt2D=\"0\" dtr=\"0\" r1=\"A1\"/><v>3</v></c></row>"
        + "<row r=\"2000\" ht=\"5\"/>";

    private const string Tail =
        "<sheetProtection sheet=\"1\"/><autoFilter ref=\"A1:C3\"/>"
        + "<mergeCells count=\"2\"><mergeCell ref=\"G1:H2\"/><mergeCell ref=\"G4:G9\"/></mergeCells>"
        + "<conditionalFormatting sqref=\"A1:B2 D4\" pivot=\"1\"><cfRule type=\"cellIs\" dxfId=\"0\" priority=\"2\" stopIfTrue=\"1\" operator=\"between\"><formula>1</formula><formula>\" a\"</formula></cfRule><cfRule type=\"dataBar\" priority=\"1\"><dataBar><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FF638EC6\"/></dataBar></cfRule></conditionalFormatting>"
        + "<conditionalFormatting sqref=\"A:A\"><cfRule type=\"duplicateValues\" dxfId=\"0\" priority=\"3\"/></conditionalFormatting>"
        + "<dataValidations xmlns:x12ac=\"" + X12Ac + "\" count=\"3\" disablePrompts=\"1\"><dataValidation type=\"list\" allowBlank=\"1\" sqref=\"E1:E9\"><mc:AlternateContent><mc:Choice Requires=\"x12ac\"><x12ac:list>a,\"b,c\"</x12ac:list></mc:Choice><mc:Fallback><formula1>\"a,b\"</formula1></mc:Fallback></mc:AlternateContent></dataValidation><dataValidation sqref=\"F1\"/><dataValidation type=\"whole\" operator=\"notBetween\" errorTitle=\"t\" sqref=\"F2 F4\"><formula1>1</formula1><formula2>2</formula2></dataValidation></dataValidations>"
        + "<hyperlinks><hyperlink ref=\"A1\" r:id=\"rId1\" tooltip=\"a_x000a_b\"/><hyperlink ref=\"A2\" location=\"Second!A1\" display=\"go\"/><hyperlink ref=\"A3\" r:id=\"rId2\" location=\"part\" xr:uid=\"{1}\"/></hyperlinks>"
        + "<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/><pageSetup orientation=\"landscape\"/><rowBreaks count=\"1\" manualBreakCount=\"1\"><brk id=\"4\" max=\"16383\" man=\"1\"/></rowBreaks>"
        + "<drawing r:id=\"rId4\"/><legacyDrawing r:id=\"rId5\"/><mc:AlternateContent><mc:Choice Requires=\"x14\"><controls/></mc:Choice></mc:AlternateContent>"
        + "<tableParts count=\"1\"><tablePart r:id=\"rId3\"/></tableParts>"
        + "<extLst><ext xmlns:x14=\"" + X14 + "\" uri=\"{78C0D931-6437-407d-A8EE-F0AAD7539E65}\"><x14:conditionalFormattings/></ext></extLst>";

    private const string StylesXml =
        $"<styleSheet {StylesRoot}><numFmts count=\"2\"><numFmt numFmtId=\"164\" formatCode=\"0.0&quot; m&quot;\"/><numFmt numFmtId=\"170\" formatCode=\"[$-1000000]0\" x16r2:formatCode16=\"[$-10000]0\"/></numFmts>"
        + "<fonts count=\"2\" x14ac:knownFonts=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
        + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
        + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
        + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
        + "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"164\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/><xf numFmtId=\"14\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"><alignment wrapText=\"1\"/></xf></cellXfs>"
        + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles><dxfs count=\"1\"><dxf><font><color rgb=\"FF9C0006\"/></font></dxf></dxfs><tableStyles count=\"0\"/></styleSheet>";

    public static XlsxBuilder Builder() => new XlsxBuilder()
        .Sheet(name: "First & <one>")
        .Sheet("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>1</v></c></row>", name: "Second")
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>3</v></c></row>", name: "Third", state: "hidden")
        .Workbook(
            "<fileVersion appName=\"xl\" lastEdited=\"7\"/><workbookPr defaultThemeVersion=\"166925\"/><bookViews><workbookView xWindow=\"1\" yWindow=\"2\" activeTab=\"1\"/></bookViews>",
            "<definedNames><definedName name=\"Rate\" comment=\"c\">'First &amp; &lt;one>'!$C$1</definedName><definedName name=\"_xlnm.Print_Area\" localSheetId=\"1\" hidden=\"1\">Second!$A$1</definedName></definedNames><calcPr calcId=\"191029\" iterate=\"1\"/><extLst><ext uri=\"{B}\"/></extLst>")
        .SharedStrings("text", "a\nb")
        .Styles(StylesXml)
        .Part(Sheet, $"<?xml version=\"1.0\"?><worksheet {Root} xr:uid=\"{{0}}\">{Head}<sheetData>{Rows}</sheetData>{Tail}</worksheet>")
        .Relationship(Sheet, Rel + "/hyperlink", "https://a.example/?q=1&x=ü y", external: true)
        .Relationship(Sheet, Rel + "/hyperlink", "https://b.example/", external: true)
        .Part("xl/tables/table1.xml", TableXml, ContentTypes + "table+xml", Sheet, Rel + "/table")
        .Part("xl/drawings/drawing1.xml", "<d/>", "application/vnd.openxmlformats-officedocument.drawing+xml", Sheet, Rel + "/drawing")
        .Part("xl/drawings/vml1.vml", "<v/>", "application/vnd.openxmlformats-officedocument.vmlDrawing", Sheet, Rel + "/vmlDrawing")
        .Part("xl/comments1.xml", $"<comments xmlns=\"{XlsxBuilder.Main}\"/>", ContentTypes + "comments+xml", Sheet, Rel + "/comments")
        .Part("xl/namedSheetViews/namedSheetView1.xml", "<n/>", "application/vnd.ms-excel.namedsheetviews+xml", Sheet, "http://schemas.microsoft.com/office/2019/04/relationships/namedSheetView")
        .Part("xl/metadata.xml", $"<metadata xmlns=\"{XlsxBuilder.Main}\"/>", ContentTypes + "sheetMetadata+xml", "xl/workbook.xml", Rel + "/sheetMetadata")
        .Part("xl/calcChain.xml", $"<calcChain xmlns=\"{XlsxBuilder.Main}\"><c r=\"A3\" i=\"1\"/></calcChain>", ContentTypes + "calcChain+xml", "xl/workbook.xml", Rel + "/calcChain")
        .Part("docProps/thumbnail.bin", [1, 2, 3, 255, 0], "application/octet-stream", string.Empty, "urn:thumbnail");

    private const string TableXml =
        $"<table xmlns=\"{XlsxBuilder.Main}\" id=\"1\" name=\"Table1\" displayName=\"Table1\" ref=\"K1:L4\" totalsRowShown=\"0\"><autoFilter ref=\"K1:L4\"/><tableColumns count=\"2\"><tableColumn id=\"1\" name=\"one\"/><tableColumn id=\"2\" name=\"two\"><calculatedColumnFormula>1</calculatedColumnFormula></tableColumn></tableColumns><tableStyleInfo name=\"TableStyleMedium2\" showRowStripes=\"1\"/></table>";
}
