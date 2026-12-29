using System.Globalization;

namespace Raffica.Sheets.Tests.Support;

/// <summary>
/// A workbook with notes (one with a thread), a picture, a chart, a shape and a filter on its first sheet, and nothing on the two others. Rows 1 to 5 of columns A to C have
/// values, B2 and H1 a note; the picture is bound to H3, the chart covers A9:G23 and the shape H9:J12.
/// </summary>
internal static class ObjectBook
{
    public const string Sheet1 = "xl/worksheets/sheet1.xml";
    public const string Comments = "xl/comments1.xml";
    public const string Threads = "xl/threadedComments/threadedComment1.xml";
    public const string Shapes = "xl/drawings/vmlDrawing1.vml";
    public const string Drawing = "xl/drawings/drawing1.xml";
    public const string Chart = "xl/charts/chart1.xml";

    public const string CommentsType = Types + "spreadsheetml.comments+xml";
    public const string ShapesType = Types + "vmlDrawing";
    public const string DrawingType = Types + "drawing+xml";
    public const string ChartType = Types + "drawingml.chart+xml";

    private const string Types = "application/vnd.openxmlformats-officedocument.";
    private const string Microsoft = "http://schemas.microsoft.com/office/";
    private const string Office = "http://schemas.openxmlformats.org/";

    /// <param name="changes">Texts to replace in parts: each has to be there.</param>
    public static byte[] Build(params (string Part, string Old, string New)[] changes) => Builder(changes).Build();

    public static XlsxBuilder Builder(params (string Part, string Old, string New)[] changes)
    {
        string Changed(string part, string xml)
        {
            foreach (var (_, old, text) in changes.Where(change => change.Part == part))
            {
                xml = xml.Contains(old, StringComparison.Ordinal) ? xml.Replace(old, text, StringComparison.Ordinal) : throw new ArgumentException("Not in the part: " + old, nameof(changes));
            }

            return xml;
        }

        var rows = string.Concat(Enumerable.Range(1, 5).Select(row => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{row}\"><c r=\"A{row}\"><v>{row}</v></c><c r=\"B{row}\"><v>{row * 10}</v></c><c r=\"C{row}\"><v>{row * 100}</v></c></row>")));
        return new XlsxBuilder()
            .Sheet(rows, after: Changed(Sheet1, "<autoFilter ref=\"A1:C5\"/><drawing r:id=\"rId1\"/><legacyDrawing r:id=\"rId2\"/>"))
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>")
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>")
            .Part(Drawing, Changed(Drawing, DrawingXml), DrawingType, Sheet1, XlsxBuilder.Rel + "/drawing")
            .Part(Shapes, Changed(Shapes, ShapesXml), ShapesType, Sheet1, XlsxBuilder.Rel + "/vmlDrawing")
            .Part(Comments, Changed(Comments, CommentsXml), CommentsType, Sheet1, XlsxBuilder.Rel + "/comments")
            .Part(Threads, Changed(Threads, ThreadsXml), "application/vnd.ms-excel.threadedcomments+xml", Sheet1, Microsoft + "2017/10/relationships/threadedComment")
            .Part(Chart, Changed(Chart, ChartXml), ChartType, Drawing, XlsxBuilder.Rel + "/chart");
    }

    private const string CommentsXml =
        $"<comments xmlns=\"{XlsxBuilder.Main}\"><authors><author>tc={{1}}</author><author>one</author></authors><commentList>\n  <comment ref=\"B2\" authorId=\"0\" shapeId=\"0\"><text><t xml:space=\"preserve\"> a &amp; b\n</t></text></comment>\n  <comment ref=\"H1\" authorId=\"1\"><text><r><rPr><b/></rPr><t>two</t></r></text></comment>\n</commentList></comments>";

    private const string ThreadsXml =
        $"<ThreadedComments xmlns=\"{Microsoft}spreadsheetml/2018/threadedcomments\"><threadedComment ref=\"B2\" dT=\"2026-01-01T00:00:00\" personId=\"{{2}}\" id=\"{{1}}\"><text>a</text></threadedComment><threadedComment ref=\"B2\" dT=\"2026-01-01T00:00:01\" personId=\"{{2}}\" id=\"{{3}}\" parentId=\"{{1}}\"><text>b</text></threadedComment></ThreadedComments>";

    // As Excel writes it, without a declaration and with line breaks in the text of the anchor.
    private const string ShapesXml =
        "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\"\n xmlns:o=\"urn:schemas-microsoft-com:office:office\"\n xmlns:x=\"urn:schemas-microsoft-com:office:excel\">\n <o:shapelayout v:ext=\"edit\"><o:idmap v:ext=\"edit\" data=\"1\"/></o:shapelayout><v:shapetype id=\"_x0000_t202\" o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\"><v:stroke joinstyle=\"miter\"/></v:shapetype>"
        + "<v:shape id=\"_x0000_s1025\" type=\"#_x0000_t202\" style='position:absolute;\n  visibility:hidden' fillcolor=\"#ffffe1\"><v:textbox><div style='text-align:left'></div></v:textbox><x:ClientData ObjectType=\"Note\">\n   <x:MoveWithCells/>\n   <x:Anchor>\n    2, 15, 1, 2, 4, 31, 5, 1</x:Anchor>\n   <x:Row>1</x:Row>\n   <x:Column>1</x:Column>\n  </x:ClientData>\n </v:shape>"
        + "<v:shape id=\"_x0000_s1026\" type=\"#_x0000_t202\"><x:ClientData ObjectType=\"Note\"><x:Anchor>8, 15, 0, 2, 10, 31, 4, 1</x:Anchor><x:Row>0</x:Row><x:Column>7</x:Column></x:ClientData></v:shape></xml>";

    private const string DrawingXml =
        $"<xdr:wsDr xmlns:xdr=\"{Office}drawingml/2006/spreadsheetDrawing\" xmlns:a=\"{Office}drawingml/2006/main\">"
        + "<xdr:oneCellAnchor><xdr:from><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>2</xdr:row><xdr:rowOff>5</xdr:rowOff></xdr:from><xdr:ext cx=\"609600\" cy=\"609600\"/><xdr:pic/><xdr:clientData/></xdr:oneCellAnchor>"
        + $"<xdr:twoCellAnchor><xdr:from><xdr:col>0</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>8</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>6</xdr:col><xdr:colOff>7</xdr:colOff><xdr:row>22</xdr:row><xdr:rowOff>9</xdr:rowOff></xdr:to><xdr:graphicFrame macro=\"\"><a:graphic><a:graphicData uri=\"{Office}drawingml/2006/chart\"><c:chart xmlns:c=\"{Office}drawingml/2006/chart\" xmlns:r=\"{XlsxBuilder.Rel}\" r:id=\"rId1\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>"
        + "<xdr:twoCellAnchor editAs=\"oneCell\"><xdr:from><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>8</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>10</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>12</xdr:row><xdr:rowOff>3</xdr:rowOff></xdr:to><xdr:sp macro=\"\" textlink=\"Sheet1!$B$3\"><xdr:txBody><a:p><a:r><a:t>text</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>";

    private const string ChartXml =
        $"<c:chartSpace xmlns:c=\"{Office}drawingml/2006/chart\"><c:chart><c:plotArea><c:barChart><c:ser><c:cat><c:strRef><c:f>Sheet1!$A$2:$A$5</c:f><c:strCache><c:ptCount val=\"4\"/></c:strCache></c:strRef></c:cat><c:val><c:numRef><c:f>Sheet1!$B$2:$B$5</c:f></c:numRef></c:val>"
        + $"<c:extLst><c:ext uri=\"{{1}}\" xmlns:c15=\"{Microsoft}drawing/2012/chart\"><c15:datalabelsRange><c15:f>(Sheet1!$A$3,Sheet1!$C$5)</c15:f></c15:datalabelsRange><c15:fullRef><c15:sqref>[1]Other!$A$2</c15:sqref></c15:fullRef></c:ext></c:extLst></c:ser><c:ser><c:tx><c:strRef><c:f>aName</c:f></c:strRef></c:tx></c:ser></c:barChart></c:plotArea></c:chart></c:chartSpace>";
}
