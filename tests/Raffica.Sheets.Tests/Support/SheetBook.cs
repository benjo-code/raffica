namespace Raffica.Sheets.Tests.Support;

/// <summary>
/// The workbook in which Excel was asked what becomes of a chart and a shape (testdata/sheets-manage), as far as it has to do with them: the sheets Data, Home and Last, and
/// on Home a chart that reads Data, directly and by the name <c>g_data</c>, and a shape with a link to it.
/// </summary>
internal static class SheetBook
{
    public const string Data = "xl/worksheets/sheet1.xml";
    public const string Home = "xl/worksheets/sheet2.xml";
    public const string Drawing = "xl/drawings/drawing1.xml";
    public const string Chart = "xl/charts/chart1.xml";
    public const string WorkbookPart = "xl/workbook.xml";

    public const string Category = "<c:cat><c:strRef><c:f>Last!$A$1:$A$3</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>kept</c:v></c:pt></c:strCache></c:strRef></c:cat>";

    private const string Draw = "http://schemas.openxmlformats.org/drawingml/2006/";

    /// <param name="series">What stands behind the values of the last series.</param>
    /// <param name="shape">What the shape has: its link, or more.</param>
    /// <param name="names">Defined names besides <c>g_data</c>.</param>
    public static XlsxBuilder Builder(string series = "", string shape = "textlink=\"Data!$B$1\"", string names = "")
    {
        const string Rows = "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"2\"><c r=\"A2\"><v>2</v></c></row><row r=\"3\"><c r=\"A3\"><v>3</v></c></row>";
        return new XlsxBuilder()
            .Sheet(Rows, name: "Data")
            .Sheet(Rows, name: "Home", after: "<drawing r:id=\"rId1\"/>")
            .Sheet(Rows, name: "Last")
            .Workbook(after: $"<definedNames><definedName name=\"g_data\">Data!$A$1:$A$3</definedName><definedName name=\"g_last\">Last!$A$1</definedName>{names}</definedNames>")
            .Part(
                Drawing,
                $"<xdr:wsDr xmlns:xdr=\"{Draw}spreadsheetDrawing\" xmlns:a=\"{Draw}main\"><xdr:absoluteAnchor><xdr:sp macro=\"\" {shape}><xdr:txBody><a:p><a:r><a:t>markertwo</a:t></a:r></a:p></xdr:txBody></xdr:sp></xdr:absoluteAnchor></xdr:wsDr>",
                ObjectBook.DrawingType,
                Home,
                XlsxBuilder.Rel + "/drawing")
            .Part(
                Chart,
                $"<c:chartSpace xmlns:c=\"{Draw}chart\"><c:chart><c:plotArea><c:barChart>"
                + "<c:ser><c:tx><c:strRef><c:f>Data!$B$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>markerone</c:v></c:pt></c:strCache></c:strRef></c:tx>"
                + $"<c:val>{Values("Data!$A$1:$A$3")}</c:val></c:ser>"
                + $"<c:ser><c:val>{Values("(Data!$A$1,Last!$A$1)")}</c:val></c:ser>"
                + $"<c:ser><c:val>{Values("[0]!g_data")}</c:val></c:ser>"
                + $"<c:ser><c:val>{Values("[0]!g_last")}</c:val>{series}</c:ser>"
                + "</c:barChart></c:plotArea></c:chart></c:chartSpace>",
                ObjectBook.ChartType,
                Drawing,
                XlsxBuilder.Rel + "/chart");
    }

    public static string Values(string formula) =>
        $"<c:numRef><c:f>{formula}</c:f><c:numCache><c:formatCode>0.00</c:formatCode><c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>11</c:v></c:pt><c:pt idx=\"2\"><c:v>33</c:v></c:pt></c:numCache></c:numRef>";
}
