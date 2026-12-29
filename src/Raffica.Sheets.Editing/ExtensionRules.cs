using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>
/// The rules, validations and halves of data bars that Excel keeps in the extension list of a sheet since 2010. Sheets keeps them as they are and cannot give them other
/// ranges, so an edit that would have to is refused.
/// </summary>
internal static class ExtensionRules
{
    private const string X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";

    /// <summary>Whether one applies to a cell of a range. What cannot be read may do so.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="range">The range.</param>
    /// <param name="withSparklines">Whether a sparkline in a cell of the range counts too.</param>
    public static bool HasIn(Worksheet sheet, CellRange range, bool withSparklines = false)
    {
        foreach (var extensions in sheet.Unknown.Elements.Where(element => element.LocalName == "extLst"))
        {
            try
            {
                using var reader = UnknownXml.Open(extensions);
                if (HasIn(reader, range, withSparklines))
                {
                    return true;
                }
            }
            catch (XmlException)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasIn(XmlReader reader, CellRange range, bool withSparklines)
    {
        // The depth of the rule the reader is in. A sparkline has a cell of its own, which is no rule.
        var rule = -1;
        while (reader.Read())
        {
            if (reader.Depth <= rule)
            {
                rule = -1;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName is "conditionalFormatting" or "dataValidation" or "sparkline" && (withSparklines || reader.LocalName != "sparkline") && reader.NamespaceURI == X14)
            {
                rule = reader.Depth;
            }
            else if (rule >= 0 && reader.LocalName == "sqref" && IsIn(reader, range))
            {
                return true;
            }
        }

        return false;
    }

    // Leaves the reader on the end of the element.
    private static bool IsIn(XmlReader reader, CellRange range)
    {
        var (depth, text) = (reader.Depth, string.Empty);
        while (!reader.IsEmptyElement && reader.Read() && reader.Depth > depth)
        {
            text += reader.Value;
        }

        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(part => !RangeText.TryParse(part, out var cells) || cells.Overlaps(range));
    }
}
