using System.Xml.Linq;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Fill;

/// <summary>
/// What a copy does to the elements that the model only keeps: the errors that a user has chosen to ignore are shown again in the target, and the protected ranges that
/// some people may change go along (probed, testdata/sheets-copies).
/// </summary>
internal static class CopiedElements
{
    private const string Ignored = "ignoredErrors";
    private const string Protected = "protectedRanges";

    /// <summary>The elements of the target sheet after a copy. False when one cannot be read, or would have to go to another sheet.</summary>
    public static bool TryPaste(Worksheet from, Worksheet to, Tiling tiling, out List<UnknownElement> elements)
    {
        elements = [];
        foreach (var element in from == to ? [] : from.Unknown.Elements.Where(element => element.LocalName == Protected))
        {
            if (!TryItems(element, out _, out var items) || items.Exists(item => item.Ranges.Exists(tiling.Source.Overlaps)))
            {
                return false;
            }
        }

        foreach (var element in to.Unknown.Elements)
        {
            if (element.LocalName is not (Ignored or Protected))
            {
                elements.Add(element);
                continue;
            }

            if (!TryItems(element, out var root, out var items))
            {
                return false;
            }

            var isOther = false;
            foreach (var (item, ranges) in items)
            {
                if (CopiedRules.Images(from == to && element.LocalName == Protected ? ranges : [], tiling) is not { } images)
                {
                    return false;
                }

                if (images.Count == 0 && !ranges.Exists(tiling.Target.Overlaps))
                {
                    continue;
                }

                isOther = true;
                var now = Rectangles.Joined([.. ranges.SelectMany(range => Rectangles.Without(range, tiling.Target)), .. images]);
                if (now.Count == 0)
                {
                    item.Remove();
                }
                else
                {
                    item.SetAttributeValue("sqref", KeptXml.TextOf(now));
                }
            }

            if (!isOther)
            {
                elements.Add(element);
            }
            else if (items.Exists(item => item.Element.Parent is not null))
            {
                elements.Add(element with { Xml = KeptXml.TextOf(root) });
            }
        }

        return true;
    }

    /// <summary>Whether a cell of a range is in a protected range, or may be because these cannot be read.</summary>
    public static bool HasProtected(Worksheet sheet, CellRange range) => sheet.Unknown.Elements.Any(element =>
        element.LocalName == Protected && (!TryItems(element, out _, out var items) || items.Exists(item => item.Ranges.Exists(range.Overlaps))));

    private static bool TryItems(UnknownElement element, out XElement root, out List<(XElement Element, List<CellRange> Ranges)> items)
    {
        items = [];
        if (!KeptXml.TryParse(element.Xml, out var read))
        {
            root = new XElement(element.LocalName);
            return false;
        }

        root = read;
        foreach (var item in root.Elements().Where(item => item.Name.LocalName is "ignoredError" or "protectedRange"))
        {
            if (!KeptXml.TryRanges(item.Attribute("sqref"), out var ranges))
            {
                return false;
            }

            items.Add((item, ranges));
        }

        return true;
    }
}
