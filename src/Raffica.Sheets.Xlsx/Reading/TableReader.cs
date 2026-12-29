using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>Reads the part of a table.</summary>
internal static class TableReader
{
    public static SheetTable Read(XmlReader part, string partName, XlsxLimits limits, ReadTotals totals)
    {
        part.MoveToRoot("table", partName);
        var xml = XmlCapture.Element(part, partName);

        // The part to its end, so that what is broken behind the table is noticed.
        while (part.Read())
        {
        }

        return Parse(xml, partName, limits, totals);
    }

    /// <summary>What the XML of a table says.</summary>
    public static SheetTable Parse(string xml, string partName, XlsxLimits limits, ReadTotals totals)
    {
        using var reader = XmlExtensions.OpenFragment(xml, partName, limits);
        reader.MoveToRoot("table", partName);
        var attributes = new ElementAttributes(reader, partName);
        var columns = new List<string>();
        string? style = null;
        if (reader.Enter())
        {
            while (reader.NextChild(0))
            {
                if (reader.IsMain("tableColumns"))
                {
                    ReadColumns(reader, columns, partName, totals);
                    continue;
                }

                style = reader.IsMain("tableStyleInfo") ? reader.GetAttribute("name") : style;
                reader.Skip();
            }
        }

        return new SheetTable(
            ElementAttributes.Int(attributes.TakeRequired("id"), partName),
            attributes.TakeRequired("displayName"),
            attributes.TakeRange("ref"),
            attributes.TakeInt("headerRowCount") != 0,
            attributes.TakeInt("totalsRowCount") is > 0,
            columns,
            style,
            xml);
    }

    private static void ReadColumns(XmlReader reader, List<string> columns, string partName, ReadTotals totals)
    {
        var depth = reader.Depth;
        if (!reader.Enter())
        {
            return;
        }

        while (reader.NextChild(depth))
        {
            if (reader.IsMain("tableColumn"))
            {
                totals.AddItems(1, partName);
                columns.Add(EscapedText.Unescape(reader.GetAttribute("name") ?? throw XlsxFormatException.ForPart(partName)));
            }

            reader.Skip();
        }
    }
}
