using System.Globalization;

namespace SheetsCorpus.Generate;

/// <summary>The files about what stands on a sheet: tables, comments, a picture, a shape, a chart and a pivot table.</summary>
internal static class ObjectBooks
{
    private const string TypePrefix = "application/vnd.openxmlformats-officedocument.";
    private const string Selected = """<sheetViews><sheetView tabSelected="1" workbookViewId="0"/></sheetViews>""";
    private const string Margins = """<pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/>""";

    /// <summary>16 by 16 pixels, a checkerboard.</summary>
    private const string Picture = "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAAJElEQVR42mOYdCEAjuT9KuEIlzjDINRAjCJk8cGoYTQeBoUGAHTUTBAEaJiiAAAAAElFTkSuQmCC";

    private static readonly (string Zone, double Rules)[] s_rows = [("dmz", 12), ("lan", 30), ("vpn", 7), ("wan", 19)];

    public static BookBuilder Objects()
    {
        const string Drawing = "xl/drawings/drawing1.xml";
        const string Comments = "Comments go here.";
        var book = new BookBuilder { Styles = StyleSheets.Rich };
        var sheet = book.NextSheetPart;
        var table = book.Attach(sheet, "xl/tables/table1.xml", TypePrefix + "spreadsheetml.table+xml", "table", $"""<table xmlns="{BookBuilder.Main}" id="1" name="Zones" displayName="Zones" ref="A1:C6" totalsRowCount="1"><autoFilter ref="A1:C5"/><tableColumns count="3"><tableColumn id="1" name="Zone" totalsRowLabel="Total"/><tableColumn id="2" name="Rules" totalsRowFunction="sum"/><tableColumn id="3" name="Twice&#10;as many"><calculatedColumnFormula>Zones[[#This Row],[Rules]]*2</calculatedColumnFormula></tableColumn></tableColumns><tableStyleInfo name="TableStyleMedium2" showFirstColumn="0" showLastColumn="0" showRowStripes="1" showColumnStripes="0"/></table>""");
        var plain = book.Attach(sheet, "xl/tables/table2.xml", TypePrefix + "spreadsheetml.table+xml", "table", $"""<table xmlns="{BookBuilder.Main}" id="2" name="Plain" displayName="Plain" ref="E1:F3" headerRowCount="0" totalsRowShown="0"><tableColumns count="2"><tableColumn id="1" name="Column1"/><tableColumn id="2" name="Column2"/></tableColumns></table>""");
        var drawing = book.Attach(sheet, Drawing, TypePrefix + "drawing+xml", "drawing", DrawingXml());
        book.Package.Media("xl/media/image1.png", "image/png", Convert.FromBase64String(Picture));
        book.Package.Relate(Drawing, BookBuilder.Rel + "/image", "xl/media/image1.png");
        Charts.Add(book, Drawing, "Objects!$A$2:$A$5", [.. s_rows.Select(r => r.Zone)], "Objects!$B$2:$B$5", [.. s_rows.Select(r => r.Rules)]);
        book.Attach(sheet, "xl/comments1.xml", TypePrefix + "spreadsheetml.comments+xml", "comments", $"""<comments xmlns="{BookBuilder.Main}"><authors><author>Reviewer</author></authors><commentList><comment ref="B2" authorId="0"><text><r><rPr><b/><sz val="9"/><color indexed="81"/><rFont val="Tahoma"/><family val="2"/></rPr><t xml:space="preserve">Reviewer: </t></r><r><rPr><sz val="9"/><color indexed="81"/><rFont val="Tahoma"/><family val="2"/></rPr><t>{Comments}</t></r></text></comment><comment ref="H1" authorId="0"><text><t>A cell without a value.</t></text></comment></commentList></comments>""");
        book.Package.Media("xl/drawings/vmlDrawing1.vml", TypePrefix + "vmlDrawing", System.Text.Encoding.UTF8.GetBytes(CommentShapes((1, 1), (0, 7))));
        var shapes = book.Package.Relate(sheet, BookBuilder.Rel + "/vmlDrawing", "xl/drawings/vmlDrawing1.vml");
        book.Sheet(
            "Objects",
            cells =>
            {
                cells.Row(1).Text("Zone").Text("Rules").Text("Twice\nas many").At('E').Text("no").Text("header");
                for (var i = 0; i < s_rows.Length; i++)
                {
                    var (zone, rules) = s_rows[i];
                    cells.Row(i + 2).Text(zone).Number(rules).Formula("Zones[[#This Row],[Rules]]*2", (rules * 2).ToString(CultureInfo.InvariantCulture));
                    if (i < 2)
                    {
                        cells.At('E').Number(i).Number(i + 1);
                    }
                }

                cells.Row(6).Text("Total").Formula("SUBTOTAL(109,Zones[Rules])", "68");
            },
            before: Selected + """<cols><col min="1" max="3" width="14" customWidth="1"/></cols>""",
            after: $"""{Margins}<drawing r:id="{drawing}"/><legacyDrawing r:id="{shapes}"/><tableParts count="2"><tablePart r:id="{table}"/><tablePart r:id="{plain}"/></tableParts>""");
        return book;
    }

    /// <summary>
    /// A filtered list with everything that has to go with its rows when some are inserted or deleted: notes on it and beside it, a picture beside it, a chart and a shape that
    /// read it, and a chart on another sheet.
    /// </summary>
    public static BookBuilder OnFilteredRows()
    {
        const string Drawing = "xl/drawings/drawing1.xml";
        const string Overview = "xl/drawings/drawing2.xml";
        const int Rows = 12;
        string Note(string cell, string text) => $"<comment ref=\"{cell}\" authorId=\"0\"><text><t>{text}</t></text></comment>";
        double Hits(int row) => ((row * 37) % 23) + 5;

        string[] names = [.. Enumerable.Range(1, Rows).Select(row => "rule " + row.ToString(CultureInfo.InvariantCulture))];
        double[] hits = [.. Enumerable.Range(1, Rows).Select(Hits)];
        var book = new BookBuilder { Styles = StyleSheets.Rich };
        var sheet = book.NextSheetPart;
        var drawing = book.Attach(sheet, Drawing, TypePrefix + "drawing+xml", "drawing", DrawingXml("Rules!$C$4", 16));
        book.Package.Media("xl/media/image1.png", "image/png", Convert.FromBase64String(Picture));
        book.Package.Relate(Drawing, BookBuilder.Rel + "/image", "xl/media/image1.png");
        Charts.Add(book, Drawing, "Rules!$A$2:$A$13", names, "Rules!$C$2:$C$13", hits);
        book.Attach(sheet, "xl/comments1.xml", TypePrefix + "spreadsheetml.comments+xml", "comments", $"""<comments xmlns="{BookBuilder.Main}"><authors><author>Reviewer</author></authors><commentList>{Note("B4", "The third rule.")}{Note("F1", "Above the list.")}{Note("A13", "The last rule.")}</commentList></comments>""");
        book.Package.Media("xl/drawings/vmlDrawing1.vml", TypePrefix + "vmlDrawing", System.Text.Encoding.UTF8.GetBytes(CommentShapes((3, 1), (0, 5), (12, 0))));
        var shapes = book.Package.Relate(sheet, BookBuilder.Rel + "/vmlDrawing", "xl/drawings/vmlDrawing1.vml");
        book.Sheet(
            "Rules",
            cells =>
            {
                cells.Row(1).Text("Rule").Text("Zone").Text("Hits");
                for (var row = 1; row <= Rows; row++)
                {
                    cells.Row(row + 1).Text(names[row - 1]).Text(s_rows[row % s_rows.Length].Zone).Number(Hits(row));
                }

                cells.Row(15).Text("Total").At('C').Formula("SUBTOTAL(9,C2:C13)", hits.Sum().ToString(CultureInfo.InvariantCulture));
            },
            before: Selected,
            after: $"""<autoFilter ref="A1:C13"/>{Margins}<drawing r:id="{drawing}"/><legacyDrawing r:id="{shapes}"/>""");

        var second = book.Attach(book.NextSheetPart, Overview, TypePrefix + "drawing+xml", "drawing", $"""<xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="{BookBuilder.Drawing}"><xdr:twoCellAnchor>{Anchor(1, 2, 8, 16)}{Charts.Frame(2, "rId1")}<xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""");
        Charts.Add(book, Overview, "Rules!$A$2:$A$5", names[..4], "Rules!$C$2:$C$5", hits[..4], "xl/charts/chart2.xml");
        book.Sheet("Overview", cells => cells.Row(1).Text("The first rules"), after: $"""{Margins}<drawing r:id="{second}"/>""");
        book.After = """<definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">Rules!$A$1:$C$13</definedName></definedNames>""";
        return book;
    }

    /// <summary>A pivot table with its records.</summary>
    public static BookBuilder Pivot()
    {
        const string Cache = "xl/pivotCache/pivotCacheDefinition1.xml";
        const string Table = "xl/pivotTables/pivotTable1.xml";
        string[] zones = ["dmz", "lan", "wan"];
        (int Zone, string Rule, int Hits)[] rows = [(0, "web", 10), (1, "print", 3), (0, "mail", 5), (2, "vpn", 8), (1, "backup", 4)];
        var totals = zones.Select((_, zone) => rows.Where(r => r.Zone == zone).Sum(r => r.Hits)).ToArray();
        string Shown(int number) => number.ToString(CultureInfo.InvariantCulture);

        var book = new BookBuilder();
        book.Sheet("Data", cells =>
        {
            cells.Row(1).Text("Zone").Text("Rule").Text("Hits");
            for (var i = 0; i < rows.Length; i++)
            {
                cells.Row(i + 2).Text(zones[rows[i].Zone]).Text(rows[i].Rule).Number(rows[i].Hits);
            }
        });
        var pivotSheet = book.NextSheetPart;
        book.Sheet(
            "Pivot",
            cells =>
            {
                cells.Row(3).Text("Row Labels").Text("Sum of Hits");
                for (var i = 0; i < zones.Length; i++)
                {
                    cells.Row(i + 4).Text(zones[i]).Number(totals[i]);
                }

                cells.Row(7).Text("Grand Total").Number(totals.Sum());
            },
            before: Selected);

        var items = string.Concat(zones.Select(z => $"<s v=\"{z}\"/>"));
        var records = string.Concat(rows.Select(r => $"<r><x v=\"{Shown(r.Zone)}\"/><s v=\"{r.Rule}\"/><n v=\"{Shown(r.Hits)}\"/></r>"));
        var recordsId = book.Attach(Cache, "xl/pivotCache/pivotCacheRecords1.xml", TypePrefix + "spreadsheetml.pivotCacheRecords+xml", "pivotCacheRecords", $"""<pivotCacheRecords xmlns="{BookBuilder.Main}" count="{Shown(rows.Length)}">{records}</pivotCacheRecords>""");
        var cacheId = book.Attach("xl/workbook.xml", Cache, TypePrefix + "spreadsheetml.pivotCacheDefinition+xml", "pivotCacheDefinition", $"""<pivotCacheDefinition xmlns="{BookBuilder.Main}" xmlns:r="{BookBuilder.Rel}" r:id="{recordsId}" refreshedBy="sheets-corpus" refreshedDate="46023" createdVersion="6" refreshedVersion="6" minRefreshableVersion="3" recordCount="{Shown(rows.Length)}"><cacheSource type="worksheet"><worksheetSource ref="A1:C{Shown(rows.Length + 1)}" sheet="Data"/></cacheSource><cacheFields count="3"><cacheField name="Zone" numFmtId="0"><sharedItems count="{Shown(zones.Length)}">{items}</sharedItems></cacheField><cacheField name="Rule" numFmtId="0"><sharedItems/></cacheField><cacheField name="Hits" numFmtId="0"><sharedItems containsSemiMixedTypes="0" containsString="0" containsNumber="1" containsInteger="1" minValue="{Shown(rows.Min(r => r.Hits))}" maxValue="{Shown(rows.Max(r => r.Hits))}"/></cacheField></cacheFields></pivotCacheDefinition>""");
        book.Attach(pivotSheet, Table, TypePrefix + "spreadsheetml.pivotTable+xml", "pivotTable", $"""<pivotTableDefinition xmlns="{BookBuilder.Main}" name="PivotTable1" cacheId="1" applyNumberFormats="0" applyBorderFormats="0" applyFontFormats="0" applyPatternFormats="0" applyAlignmentFormats="0" applyWidthHeightFormats="1" dataCaption="Values" updatedVersion="6" minRefreshableVersion="3" useAutoFormatting="1" itemPrintTitles="1" createdVersion="6" indent="0" outline="1" outlineData="1" multipleFieldFilters="0"><location ref="A3:B7" firstHeaderRow="1" firstDataRow="1" firstDataCol="1"/><pivotFields count="3"><pivotField axis="axisRow" showAll="0"><items count="4"><item x="0"/><item x="1"/><item x="2"/><item t="default"/></items></pivotField><pivotField showAll="0"/><pivotField dataField="1" showAll="0"/></pivotFields><rowFields count="1"><field x="0"/></rowFields><rowItems count="4"><i><x/></i><i><x v="1"/></i><i><x v="2"/></i><i t="grand"><x/></i></rowItems><colItems count="1"><i/></colItems><dataFields count="1"><dataField name="Sum of Hits" fld="2" baseField="0" baseItem="0"/></dataFields><pivotTableStyleInfo name="PivotStyleLight16" showRowHeaders="1" showColHeaders="1" showRowStripes="0" showColStripes="0" showLastColumn="1"/></pivotTableDefinition>""");
        book.Package.Relate(Table, BookBuilder.Rel + "/pivotCacheDefinition", Cache);
        book.After = $"<pivotCaches><pivotCache cacheId=\"1\" r:id=\"{cacheId}\"/></pivotCaches>";
        return book;
    }

    // The picture is the first relationship of the drawing, the chart the second.
    private static string DrawingXml(string link = "", int chartRow = 8) => $"""<xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="{BookBuilder.Drawing}"><xdr:oneCellAnchor><xdr:from><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>2</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:ext cx="609600" cy="609600"/><xdr:pic><xdr:nvPicPr><xdr:cNvPr id="2" name="Picture 1" descr="A checkerboard"/><xdr:cNvPicPr><a:picLocks noChangeAspect="1"/></xdr:cNvPicPr></xdr:nvPicPr><xdr:blipFill><a:blip xmlns:r="{BookBuilder.Rel}" r:embed="rId1"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="609600" cy="609600"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:oneCellAnchor><xdr:twoCellAnchor>{Anchor(0, chartRow, 6, chartRow + 14)}{Charts.Frame(3, "rId2")}<xdr:clientData/></xdr:twoCellAnchor><xdr:twoCellAnchor editAs="oneCell">{Anchor(7, 8, 10, 12)}<xdr:sp macro="" textlink="{link}"><xdr:nvSpPr><xdr:cNvPr id="4" name="Shape 3"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="1828800" cy="762000"/></a:xfrm><a:prstGeom prst="roundRect"><a:avLst/></a:prstGeom><a:solidFill><a:srgbClr val="92D050"/></a:solidFill></xdr:spPr><xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang="en-US"/><a:t>A shape</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""";

    private static string Anchor(int col, int row, int toCol, int toRow) => string.Create(CultureInfo.InvariantCulture, $"<xdr:from><xdr:col>{col}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>{toCol}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{toRow}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>");

    /// <summary>The boxes of the comments, for which Excel still uses VML.</summary>
    private static string CommentShapes(params (int Row, int Col)[] cells)
    {
        var shapes = cells.Select(((int Row, int Col) cell, int i) => string.Create(CultureInfo.InvariantCulture, $"""<v:shape id="_x0000_s{1025 + i}" type="#_x0000_t202" style="position:absolute;margin-left:60pt;margin-top:1.5pt;width:108pt;height:60pt;z-index:{i + 1};visibility:hidden" fillcolor="#ffffe1" o:insetmode="auto"><v:fill color2="#ffffe1"/><v:shadow on="t" color="black" obscured="t"/><v:path o:connecttype="none"/><v:textbox style="mso-direction-alt:auto"><div style="text-align:left"></div></v:textbox><x:ClientData ObjectType="Note"><x:MoveWithCells/><x:SizeWithCells/><x:Anchor>{cell.Col + 1}, 15, {cell.Row}, 2, {cell.Col + 3}, 31, {cell.Row + 4}, 1</x:Anchor><x:AutoFill>False</x:AutoFill><x:Row>{cell.Row}</x:Row><x:Column>{cell.Col}</x:Column></x:ClientData></v:shape>"""));
        return $"""<xml xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office" xmlns:x="urn:schemas-microsoft-com:office:excel"><o:shapelayout v:ext="edit"><o:idmap v:ext="edit" data="1"/></o:shapelayout><v:shapetype id="_x0000_t202" coordsize="21600,21600" o:spt="202" path="m,l,21600r21600,l21600,xe"><v:stroke joinstyle="miter"/><v:path gradientshapeok="t" o:connecttype="rect"/></v:shapetype>{string.Concat(shapes)}</xml>""";
    }
}
