using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>Reads what the model knows of a <c>sheetViews</c> element. The first view counts; the others stay in the XML.</summary>
internal static class ViewReader
{
    // The pane of a view that is not divided, and of a selection that names none.
    private const string FirstPane = "topLeft";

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
            var topLeft = attributes.TakePlace("topLeftCell");
            var (activePane, isSelectionFound) = (FirstPane, false);
            CellRef? paneTopLeft = null, active = null;
            var depth = reader.Depth;
            if (reader.Enter())
            {
                while (reader.NextChild(depth))
                {
                    if (reader.IsMain("pane"))
                    {
                        var pane = new ElementAttributes(reader, partName);
                        activePane = pane.Take("activePane") ?? FirstPane;

                        // Without a frozen state the pane is split at a distance in points and not at a cell.
                        if (pane.Take("state") is "frozen" or "frozenSplit")
                        {
                            rows = Frozen(pane.TakeDouble("ySplit"), CellRef.MaxRows, partName);
                            columns = Frozen(pane.TakeDouble("xSplit"), CellRef.MaxColumns, partName);
                            paneTopLeft = pane.TakePlace("topLeftCell");
                        }
                    }
                    else if (!isSelectionFound && reader.IsMain("selection") && (reader.GetAttribute("pane") ?? FirstPane) == activePane)
                    {
                        // In the schema the pane stands before the selections.
                        isSelectionFound = true;
                        active = new ElementAttributes(reader, partName).TakePlace("activeCell");
                    }

                    reader.Skip();
                }
            }

            var isFrozen = rows > 0 || columns > 0;
            return new SheetView(rows, columns, attributes.TakeInt("zoomScale") ?? 100, attributes.TakeBool("showGridLines", absent: true), attributes.TakeBool("rightToLeft"), xml)
            {
                FrozenFrom = isFrozen ? topLeft ?? default : default,
                ScrollStart = isFrozen ? paneTopLeft : topLeft,
                ActiveCell = active,
            };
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
