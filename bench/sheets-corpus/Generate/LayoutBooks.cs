namespace SheetsCorpus.Generate;

/// <summary>The files about how a sheet looks and what it checks.</summary>
internal static class LayoutBooks
{
    private const string Margins = """<pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/>""";
    private const string PageLayout = """<extLst><ext uri="{64002731-A6B0-56B0-2670-7721B7C09600}" xmlns:mx="http://schemas.microsoft.com/office/mac/excel/2008/main"><mx:PLV Mode="1" OnePage="0" WScale="0"/></ext></extLst>""";
    private const string DrawingType = "application/vnd.openxmlformats-officedocument.drawing+xml";

    /// <summary>Every cell format, rows and columns of all kinds, merged cells and frozen panes.</summary>
    public static BookBuilder Styles()
    {
        var book = new BookBuilder { Styles = StyleSheets.Rich };
        book.Sheet(
            "Formats",
            cells =>
            {
                cells.Row(1, " s=\"1\" customFormat=\"1\" ht=\"24\" customHeight=\"1\"").Text("format", StyleSheets.Bold).Text("number", StyleSheets.Bold).Text("text", StyleSheets.Bold);
                for (var style = 0; style < StyleSheets.RichCount; style++)
                {
                    cells.Row(style + 2, style is 4 or 5 ? " outlineLevel=\"1\" hidden=\"1\"" : style == 6 ? " collapsed=\"1\"" : string.Empty).Number(style).Number(1234.5678 * (style % 2 == 0 ? 1 : -1), style).Text("Text", style).Blank(style);
                }

                cells.Row(30).Text("merged", StyleSheets.FirstRich + 7).Blank(StyleSheets.FirstRich + 7).Blank(StyleSheets.FirstRich + 7);
                cells.Row(31).Blank(StyleSheets.FirstRich + 7).Blank(StyleSheets.FirstRich + 7).Blank(StyleSheets.FirstRich + 7);
            },
            before: """<sheetPr><tabColor rgb="FF92D050"/><outlinePr summaryBelow="0"/><pageSetUpPr fitToPage="1"/></sheetPr><dimension ref="A1:F40"/><sheetViews><sheetView showGridLines="0" tabSelected="1" zoomScale="110" zoomScaleNormal="110" workbookViewId="0"><pane xSplit="1" ySplit="1" topLeftCell="B2" activePane="bottomRight" state="frozen"/><selection pane="topRight" activeCell="B1" sqref="B1"/><selection pane="bottomLeft" activeCell="A2" sqref="A2"/><selection pane="bottomRight" activeCell="C5" sqref="C5:D6 B9"/></sheetView></sheetViews><sheetFormatPr baseColWidth="10" defaultRowHeight="15" outlineLevelRow="1" outlineLevelCol="1"/><cols><col min="1" max="1" width="9.140625" customWidth="1"/><col min="2" max="4" width="18.7109375" style="17" customWidth="1"/><col min="5" max="6" width="0" hidden="1" customWidth="1"/><col min="7" max="8" width="12" outlineLevel="1" collapsed="1" customWidth="1"/><col min="9" max="16384" width="10.5" customWidth="1"/></cols>""",
            after: $"""<mergeCells count="2"><mergeCell ref="A30:C31"/><mergeCell ref="J2:K2"/></mergeCells><printOptions horizontalCentered="1" gridLines="1"/>{Margins}<pageSetup paperSize="9" orientation="landscape" fitToHeight="0"/><headerFooter differentFirst="1"><oddHeader>&amp;L&amp;"Calibri,Bold"Report&amp;R&amp;D</oddHeader><oddFooter>&amp;CPage &amp;P of &amp;N</oddFooter><firstHeader>&amp;CFirst</firstHeader></headerFooter><rowBreaks count="1" manualBreakCount="1"><brk id="20" max="16383" man="1"/></rowBreaks><colBreaks count="1" manualBreakCount="1"><brk id="4" max="1048575" man="1"/></colBreaks>""");
        book.Sheet(
            "Split",
            cells => cells.Row(1).Number(1),
            before: """<sheetViews><sheetView rightToLeft="1" showFormulas="1" view="pageBreakPreview" zoomScale="80" workbookViewId="0"><pane ySplit="3" topLeftCell="A4" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        return book;
    }

    /// <summary>Conditional formats, data validation, hyperlinks, a filter and protection.</summary>
    public static BookBuilder Conditions()
    {
        var book = new BookBuilder
        {
            Styles = StyleSheets.Rich,
            After = """<definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">Conditions!$A$1:$C$21</definedName><definedName name="Choices">Lists!$A$1:$A$3</definedName></definedNames>""",
        };
        var part = book.NextSheetPart;
        string Link(string address) => book.Package.Relate(part, BookBuilder.Rel + "/hyperlink", address, isExternal: true);
        var (page, query) = (Link("https://example.com/"), Link("https://example.com/search?q=a&b=%C3%A4"));
        book.Sheet(
            "Conditions",
            cells =>
            {
                cells.Row(1).Text("name", StyleSheets.Bold).Text("value", StyleSheets.Bold).Text("action", StyleSheets.Bold).At('E').Text("a page", StyleSheets.Link).Text("a search", StyleSheets.Link).Text("a cell", StyleSheets.Link);
                for (var i = 0; i < 20; i++)
                {
                    cells.Row(i + 2, i % 7 == 3 ? " hidden=\"1\"" : string.Empty).Text($"row {i % 7}").Number(i * 5).Text(i % 3 == 0 ? "deny" : "allow");
                }
            },
            after: $"""<sheetProtection sheet="1" objects="1" scenarios="1" formatCells="0" sort="0" autoFilter="0"/><autoFilter ref="A1:C21"><filterColumn colId="0"><filters><filter val="row 0"/><filter val="row 1"/><filter val="row 2"/><filter val="row 4"/><filter val="row 5"/><filter val="row 6"/></filters></filterColumn></autoFilter><conditionalFormatting sqref="C2:C21 E5"><cfRule type="cellIs" dxfId="0" priority="1" stopIfTrue="1" operator="equal"><formula>"deny"</formula></cfRule></conditionalFormatting><conditionalFormatting sqref="B2:B21"><cfRule type="colorScale" priority="2"><colorScale><cfvo type="min"/><cfvo type="percentile" val="50"/><cfvo type="max"/><color rgb="FFF8696B"/><color rgb="FFFFEB84"/><color rgb="FF63BE7B"/></colorScale></cfRule><cfRule type="dataBar" priority="3"><dataBar showValue="0"><cfvo type="num" val="0"/><cfvo type="percent" val="100"/><color rgb="FF638EC6"/></dataBar></cfRule><cfRule type="iconSet" priority="4"><iconSet iconSet="3Arrows"><cfvo type="percent" val="0"/><cfvo type="percent" val="33"/><cfvo type="percent" val="67" gte="0"/></iconSet></cfRule><cfRule type="top10" dxfId="1" priority="5" percent="1" bottom="1" rank="10"/><cfRule type="aboveAverage" dxfId="2" priority="6" aboveAverage="0"/></conditionalFormatting><conditionalFormatting sqref="A2:C21"><cfRule type="expression" dxfId="1" priority="7"><formula>AND($B2&gt;50,MOD(ROW(),2)=0)</formula></cfRule><cfRule type="duplicateValues" dxfId="2" priority="8"/><cfRule type="containsText" dxfId="0" priority="9" operator="containsText" text="row 1"><formula>NOT(ISERROR(SEARCH("row 1",A2)))</formula></cfRule></conditionalFormatting><dataValidations count="5"><dataValidation type="list" allowBlank="1" showInputMessage="1" showErrorMessage="1" sqref="C2:C21"><formula1>"allow,deny,drop"</formula1></dataValidation><dataValidation type="list" allowBlank="1" showDropDown="1" showErrorMessage="1" sqref="H1:H5"><formula1>Choices</formula1></dataValidation><dataValidation type="whole" errorStyle="warning" operator="notBetween" allowBlank="1" showInputMessage="1" showErrorMessage="1" errorTitle="Value" error="Not from 1 to 10." promptTitle="Value" prompt="A whole number." sqref="B2:B21 H7"><formula1>1</formula1><formula2>10</formula2></dataValidation><dataValidation type="date" operator="greaterThan" showErrorMessage="1" sqref="H8"><formula1>45292</formula1></dataValidation><dataValidation type="custom" showErrorMessage="1" sqref="H9"><formula1>LEN(H9)&lt;5</formula1></dataValidation></dataValidations><hyperlinks><hyperlink ref="E1" r:id="{page}" tooltip="An example"/><hyperlink ref="F1" r:id="{query}" location="part"/><hyperlink ref="G1" location="Lists!A2" display="a cell"/></hyperlinks>{Margins}""");
        book.Sheet("Lists", cells => cells.Row(1).Text("one").Row(2).Text("two").Row(3).Text("three"));
        return book;
    }

    /// <summary>What later versions of Excel put behind the elements of the first one: data bars and rules of the 2010 kind, sparklines, and attributes a reader may ignore.</summary>
    public static BookBuilder Extensions()
    {
        const string Prefixes = " xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" mc:Ignorable=\"x14ac xr\" xmlns:x14ac=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac\" xmlns:xr=\"http://schemas.microsoft.com/office/spreadsheetml/2014/revision\" xr:uid=\"{00000000-0001-0000-0000-000000000000}\"";
        var book = new BookBuilder { Styles = StyleSheets.Rich };
        book.Sheet(
            "Trends",
            cells =>
            {
                for (var row = 1; row <= 5; row++)
                {
                    cells.Row(row, " spans=\"1:7\" x14ac:dyDescent=\"0.25\"");
                    for (var i = 0; i < 5; i++)
                    {
                        cells.Number((row * i % 4) - 1);
                    }
                }
            },
            before: """<sheetViews><sheetView tabSelected="1" workbookViewId="0"/></sheetViews><sheetFormatPr defaultRowHeight="15" x14ac:dyDescent="0.25"/>""",
            after: $$"""<conditionalFormatting sqref="A1:E1"><cfRule type="dataBar" priority="1"><dataBar><cfvo type="min"/><cfvo type="max"/><color rgb="FF638EC6"/></dataBar><extLst><ext uri="{B025F937-C7B1-47D3-B67F-A62EFF666E3E}" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main"><x14:id>{00000000-0002-0000-0000-000001000000}</x14:id></ext></extLst></cfRule></conditionalFormatting>{{Margins}}<extLst><ext uri="{78C0D931-6437-407d-A8EE-F0AAD7539E65}" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main"><x14:conditionalFormattings><x14:conditionalFormatting xmlns:xm="http://schemas.microsoft.com/office/excel/2006/main"><x14:cfRule type="dataBar" id="{00000000-0002-0000-0000-000001000000}"><x14:dataBar minLength="0" maxLength="100" border="1" negativeBarBorderColorSameAsPositive="0"><x14:cfvo type="autoMin"/><x14:cfvo type="autoMax"/><x14:borderColor rgb="FF638EC6"/><x14:negativeFillColor rgb="FFFF0000"/><x14:negativeBorderColor rgb="FFFF0000"/><x14:axisColor rgb="FF000000"/></x14:dataBar></x14:cfRule><xm:sqref>A1:E1</xm:sqref></x14:conditionalFormatting></x14:conditionalFormattings></ext><ext uri="{05C60535-1F16-4fd2-B633-F4F36F0B64E0}" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main"><x14:sparklineGroups xmlns:xm="http://schemas.microsoft.com/office/excel/2006/main"><x14:sparklineGroup type="column" displayEmptyCellsAs="gap" negative="1"><x14:colorSeries rgb="FF376092"/><x14:colorNegative rgb="FFD00000"/><x14:colorAxis rgb="FF000000"/><x14:colorMarkers rgb="FFD00000"/><x14:colorFirst rgb="FFD00000"/><x14:colorLast rgb="FFD00000"/><x14:colorHigh rgb="FFD00000"/><x14:colorLow rgb="FFD00000"/><x14:sparklines><x14:sparkline><xm:f>Trends!A2:E2</xm:f><xm:sqref>G2</xm:sqref></x14:sparkline><x14:sparkline><xm:f>Trends!A3:E3</xm:f><xm:sqref>G3</xm:sqref></x14:sparkline></x14:sparklines></x14:sparklineGroup></x14:sparklineGroups></ext></extLst>""",
            attributes: Prefixes);
        return book;
    }

    /// <summary>Sheets that are not shown, an empty one, odd names and a sheet that is a chart.</summary>
    public static BookBuilder Sheets()
    {
        const string ChartSheet = "xl/chartsheets/sheet1.xml";
        const string Drawing = "xl/drawings/drawing1.xml";
        var book = new BookBuilder { Before = """<bookViews><workbookView xWindow="0" yWindow="0" windowWidth="24000" windowHeight="12000" tabRatio="700" firstSheet="0" activeTab="3"/></bookViews>""" };
        book.Sheet("Data & more", cells => cells.Row(1).Text("a").Number(3).Row(2).Text("b").Number(5).Row(3).Text("c").Number(4));
        book.Sheet("Hidden", cells => cells.Row(1).Number(1), state: "hidden");
        book.Sheet("Very hidden", cells => cells.Row(1).Number(2), state: "veryHidden");
        book.Sheet("Größe ≤ 31 Zeichen 日本 (x)", _ => { }, before: """<sheetViews><sheetView tabSelected="1" workbookViewId="0"/></sheetViews>""");

        var drawing = book.Attach(ChartSheet, Drawing, DrawingType, "drawing", $"""<xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="{BookBuilder.Drawing}"><xdr:absoluteAnchor><xdr:pos x="0" y="0"/><xdr:ext cx="9296400" cy="6070600"/>{Charts.Frame(2, "rId1")}<xdr:clientData/></xdr:absoluteAnchor></xdr:wsDr>""");
        Charts.Add(book, Drawing, "'Data & more'!$A$1:$A$3", ["a", "b", "c"], "'Data & more'!$B$1:$B$3", [3, 5, 4]);
        book.ChartSheet("Chart", ChartSheet, $"""<chartsheet xmlns="{BookBuilder.Main}" xmlns:r="{BookBuilder.Rel}"><sheetPr/><sheetViews><sheetView zoomScale="90" workbookViewId="0"/></sheetViews>{Margins}<drawing r:id="{drawing}"/></chartsheet>""");
        return book;
    }

    /// <summary>Two sheets with the extension in which Excel for Mac keeps how it shows a sheet as pages. It names no cells, so rows can be inserted all the same.</summary>
    public static BookBuilder ExcelForMac()
    {
        var book = new BookBuilder();
        book.Sheet(
            "Costs",
            cells =>
            {
                cells.Row(1).Text("item").Text("price");
                for (var row = 2; row <= 6; row++)
                {
                    cells.Row(row).Number(row - 1).Number(row * 2.5);
                }

                cells.Row(7).Text("sum").Formula("SUM(B2:B6)", "50");
            },
            before: """<sheetViews><sheetView view="pageLayout" tabSelected="1" workbookViewId="0"/></sheetViews><sheetFormatPr baseColWidth="10" defaultRowHeight="15"/>""",
            after: Margins + PageLayout);
        book.Sheet("Total", cells => cells.Row(1).Text("sum").Formula("Costs!B7", "50"), after: Margins + PageLayout);
        return book;
    }
}
