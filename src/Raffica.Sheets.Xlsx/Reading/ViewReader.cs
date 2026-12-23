using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>Reads what the model knows of a <c>sheetViews</c> element. The first view counts; the others stay in the XML.</summary>
internal static class ViewReader
{
    public static SheetView Read(string xml, string partName, XlsxLimits limits)
    {
        using var reader = XmlExtensions.OpenFragment(xml, partName, limits);
        reader.MoveToRoot("sheetViews", partName);
        while (reader.Read())
        {
            if (!reader.IsMain("sheetView") || reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            var attributes = new ElementAttributes(reader, partName);
            var (rows, columns) = (0, 0);
            var depth = reader.Depth;
            if (reader.Enter())
            {
                while (reader.NextChild(depth))
                {
                    // Without a frozen state the pane is split at a distance in points and not at a cell.
                    if (reader.IsMain("pane") && reader.GetAttribute("state") is "frozen" or "frozenSplit")
                    {
                        var pane = new ElementAttributes(reader, partName);
                        rows = Frozen(pane.TakeDouble("ySplit"), CellRef.MaxRows, partName);
                        columns = Frozen(pane.TakeDouble("xSplit"), CellRef.MaxColumns, partName);
                    }

                    reader.Skip();
                }
            }

            return new SheetView(rows, columns, attributes.TakeInt("zoomScale") ?? 100, attributes.TakeBool("showGridLines", absent: true), attributes.TakeBool("rightToLeft"), xml);
        }

        return new SheetView(0, 0, 100, true, false, xml);
    }

    private static int Frozen(double? split, int max, string partName) => split switch
    {
        null => 0,
        >= 0 when split < max => (int)split,
        _ => throw XlsxFormatException.ForPart(partName),
    };
}
