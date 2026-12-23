using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx.Reading;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Brings the XML of a table in line with its other properties. What did not change stays as it is.</summary>
internal static class TablePatch
{
    private static readonly XName s_columns = Fragment.Main + "tableColumns";
    private static readonly XName s_column = Fragment.Main + "tableColumn";
    private static readonly XName s_style = Fragment.Main + "tableStyleInfo";
    private static readonly XName s_filter = Fragment.Main + "autoFilter";

    public static SheetTable Apply(SheetTable table, string partName, XlsxLimits limits)
    {
        var old = TableReader.Parse(table.Xml, partName, limits, new ReadTotals(limits));
        if (old.Columns.SequenceEqual(table.Columns, StringComparer.Ordinal) && old with { Columns = table.Columns } == table)
        {
            return table;
        }

        var root = Fragment.Parse(table.Xml, partName, limits);
        if (table.Name != old.Name)
        {
            root.SetAttributeValue("displayName", table.Name);
            if (root.Attribute("name") is { } name && name.Value == old.Name)
            {
                name.Value = table.Name;
            }
        }

        if ((table.Range, table.HasHeader, table.HasTotals) != (old.Range, old.HasHeader, old.HasTotals))
        {
            Resize(root, table, old);
        }

        if (!old.Columns.SequenceEqual(table.Columns, StringComparer.Ordinal))
        {
            Rename(root, table.Columns);
        }

        if (table.StyleName != old.StyleName)
        {
            if (root.Element(s_style) is not { } style)
            {
                style = new XElement(s_style, new XAttribute("showFirstColumn", 0), new XAttribute("showLastColumn", 0), new XAttribute("showRowStripes", 1), new XAttribute("showColumnStripes", 0));
                root.Element(s_columns)?.AddAfterSelf(style);
            }

            style.SetAttributeValue("name", table.StyleName);
        }

        return table with { Xml = Fragment.TextOf(root, partName, limits) };
    }

    private static void Resize(XElement root, SheetTable table, SheetTable old)
    {
        root.SetAttributeValue("ref", table.Range.ToString());
        if (table.HasHeader != old.HasHeader)
        {
            root.SetAttributeValue("headerRowCount", table.HasHeader ? null : "0");
        }

        if (table.HasTotals != old.HasTotals)
        {
            root.SetAttributeValue("totalsRowCount", table.HasTotals ? "1" : null);
            root.SetAttributeValue("totalsRowShown", table.HasTotals ? null : "0");
        }

        // An order of rows that are no longer the same.
        root.Element(Fragment.Main + "sortState")?.Remove();
        if (root.Element(s_filter) is not { } filter)
        {
            return;
        }

        if (!table.HasHeader)
        {
            filter.Remove();
            return;
        }

        // The filter does not take in the row of totals.
        var (first, last) = table.Range;
        filter.SetAttributeValue("ref", new CellRange(first, table.HasTotals ? last with { Row = last.Row - 1 } : last).ToString());
        filter.Element(Fragment.Main + "sortState")?.Remove();
        var width = last.Col - first.Col + 1;
        filter.Elements(Fragment.Main + "filterColumn").Where(c => (int?)c.Attribute("colId") >= width).Remove();
    }

    // A column keeps its element by its name, or by its place when a column was only renamed: the element has its formulas and formats.
    private static void Rename(XElement root, IReadOnlyList<string> names)
    {
        var columns = root.Element(s_columns);
        if (columns is null)
        {
            columns = new XElement(s_columns);
            root.Add(columns);
        }

        var old = columns.Elements(s_column).ToList();
        var byName = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var column in old)
        {
            byName.TryAdd(XmlText.Unescape((string?)column.Attribute("name") ?? string.Empty), column);
        }

        var chosen = names.Select(name => byName.Remove(name, out var column) ? column : null).ToList();
        var taken = chosen.OfType<XElement>().ToHashSet();
        var nextId = old.Select(c => (int?)c.Attribute("id") ?? 0).DefaultIfEmpty().Max() + 1;
        old.Remove();
        for (var i = 0; i < names.Count; i++)
        {
            var column = chosen[i];
            if (column is null)
            {
                column = names.Count == old.Count && taken.Add(old[i]) ? old[i] : new XElement(s_column, new XAttribute("id", nextId++));
                column.SetAttributeValue("name", XmlText.Escape(names[i]).Replace("\n", "_x000a_", StringComparison.Ordinal));
            }

            columns.Add(column);
        }

        columns.SetAttributeValue("count", names.Count.ToString(CultureInfo.InvariantCulture));
    }
}
