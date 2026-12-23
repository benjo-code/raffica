using System.Globalization;

namespace SheetsCorpus.Generate;

/// <summary>A plain column chart with the values it was drawn from.</summary>
internal static class Charts
{
    private const string Part = "xl/charts/chart1.xml";

    /// <summary>The frame of a chart in a drawing.</summary>
    public static string Frame(int id, string relationship) => string.Create(CultureInfo.InvariantCulture, $"""<xdr:graphicFrame macro=""><xdr:nvGraphicFramePr><xdr:cNvPr id="{id}" name="Chart {id}"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/></xdr:xfrm><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/chart"><c:chart xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:r="{BookBuilder.Rel}" r:id="{relationship}"/></a:graphicData></a:graphic></xdr:graphicFrame>""");

    /// <summary>Adds the part of the chart and gives the id of the relationship.</summary>
    public static string Add(BookBuilder book, string drawing, string names, string[] nameValues, string numbers, double[] values)
    {
        var points = string.Concat(nameValues.Select((v, i) => string.Create(CultureInfo.InvariantCulture, $"<c:pt idx=\"{i}\"><c:v>{CellWriter.Escape(v)}</c:v></c:pt>")));
        var heights = string.Concat(values.Select((v, i) => string.Create(CultureInfo.InvariantCulture, $"<c:pt idx=\"{i}\"><c:v>{v}</c:v></c:pt>")));
        var count = values.Length.ToString(CultureInfo.InvariantCulture);
        return book.Attach(drawing, Part, "application/vnd.openxmlformats-officedocument.drawingml.chart+xml", "chart", $"""<c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="{BookBuilder.Drawing}" xmlns:r="{BookBuilder.Rel}"><c:roundedCorners val="0"/><c:chart><c:autoTitleDeleted val="1"/><c:plotArea><c:layout/><c:barChart><c:barDir val="col"/><c:grouping val="clustered"/><c:varyColors val="0"/><c:ser><c:idx val="0"/><c:order val="0"/><c:spPr><a:solidFill><a:srgbClr val="1F4E79"/></a:solidFill></c:spPr><c:invertIfNegative val="0"/><c:cat><c:strRef><c:f>{CellWriter.Escape(names)}</c:f><c:strCache><c:ptCount val="{count}"/>{points}</c:strCache></c:strRef></c:cat><c:val><c:numRef><c:f>{CellWriter.Escape(numbers)}</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val="{count}"/>{heights}</c:numCache></c:numRef></c:val></c:ser><c:gapWidth val="150"/><c:axId val="111111111"/><c:axId val="222222222"/></c:barChart><c:catAx><c:axId val="111111111"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="b"/><c:numFmt formatCode="General" sourceLinked="1"/><c:majorTickMark val="out"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/><c:crossAx val="222222222"/><c:crosses val="autoZero"/><c:auto val="1"/><c:lblAlgn val="ctr"/><c:lblOffset val="100"/><c:noMultiLvlLbl val="0"/></c:catAx><c:valAx><c:axId val="222222222"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="l"/><c:majorGridlines/><c:numFmt formatCode="General" sourceLinked="1"/><c:majorTickMark val="out"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/><c:crossAx val="111111111"/><c:crosses val="autoZero"/><c:crossBetween val="between"/></c:valAx></c:plotArea><c:plotVisOnly val="1"/><c:dispBlanksAs val="gap"/></c:chart></c:chartSpace>""");
    }
}
