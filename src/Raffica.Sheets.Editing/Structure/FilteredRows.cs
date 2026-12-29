using System.Xml.Linq;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>Rows that a filter hides. A file does not say which of the hidden rows these are, so while a sheet is filtered all of them count.</summary>
internal static class FilteredRows
{
    public static bool AreIn(Worksheet sheet, CellRange range) => sheet.RowInfos.Any(row => IsHiddenIn(range, row)) && IsFiltered(sheet);

    /// <summary>The rows of a range that a user does not see and does not mean when others are there that he sees.</summary>
    public static HashSet<int> Unseen(Worksheet sheet, CellRange range)
    {
        var hidden = sheet.RowInfos.Where(row => IsHiddenIn(range, row)).Select(row => row.Key).ToHashSet();
        return hidden.Count == 0 || hidden.Count == range.Rows || !IsFiltered(sheet) ? [] : hidden;
    }

    private static bool IsHiddenIn(CellRange range, KeyValuePair<int, RowInfo> row) => row.Value.Hidden && row.Key >= range.First.Row && row.Key <= range.Last.Row;

    // A filter with its criteria in cells leaves nothing but a word in the properties of the sheet.
    private static bool IsFiltered(Worksheet sheet) =>
        sheet.Unknown.Elements.Any(element => element.LocalName switch
        {
            "autoFilter" => Holds(element.Xml, HasCondition),
            "sheetPr" => Holds(element.Xml, root => root.Attribute("filterMode")?.Value is "1" or "true"),
            _ => false,
        })
        || sheet.Tables.Any(table => Holds(table.Xml, HasCondition));

    // A column without a condition only has no arrow.
    private static bool HasCondition(XElement root) => root.DescendantsAndSelf(KeptXml.Main + "filterColumn").Any(column => column.HasElements);

    // What cannot be read counts as a filter.
    private static bool Holds(string xml, Func<XElement, bool> asked) => !KeptXml.TryParse(xml, out var root) || asked(root);
}
