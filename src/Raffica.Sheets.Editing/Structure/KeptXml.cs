using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>XML that the model keeps as the file has it, as a tree for the few places that a shift changes. What it writes is in the form in which a reader keeps it.</summary>
internal static class KeptXml
{
    public static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly XmlReaderSettings s_reading = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
    private static readonly XmlWriterSettings s_writing = new() { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize, ConformanceLevel = ConformanceLevel.Fragment };

    public static bool TryParse(string xml, [NotNullWhen(true)] out XElement? element) => TryParse(xml, int.MaxValue, out element);

    /// <summary>The same for an element that may come from elsewhere: false also when more elements are inside each other than there may be, before a tree is made of them.</summary>
    public static bool TryParse(string xml, int maxDepth, [NotNullWhen(true)] out XElement? element)
    {
        element = null;
        try
        {
            if (maxDepth < int.MaxValue)
            {
                // The time that a tree takes grows with the square of its depth.
                using var scan = XmlReader.Create(new StringReader(xml), s_reading);
                while (scan.Read())
                {
                    if (scan.Depth > maxDepth)
                    {
                        return false;
                    }
                }
            }

            using var reader = XmlReader.Create(new StringReader(xml), s_reading);
            element = XElement.Load(reader, LoadOptions.PreserveWhitespace);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    /// <summary>The elements that stand one after the other in a text, without one around them.</summary>
    public static bool TryParseAll(string xml, out List<XNode> nodes)
    {
        var isRead = TryParse("<x>" + xml + "</x>", out var root);
        nodes = isRead ? [.. root!.Nodes()] : [];
        nodes.ForEach(node => node.Remove());
        return isRead;
    }

    public static string TextOf(params IEnumerable<XNode> nodes)
    {
        var text = new StringBuilder();
        foreach (var node in nodes)
        {
            // One writer for each, or the second would leave out a namespace that the first has said.
            using var writer = XmlWriter.Create(text, s_writing);
            node.WriteTo(writer);
        }

        return text.ToString();
    }

    /// <summary>The ranges of an attribute with several of them. False when it has none or one that cannot be read.</summary>
    public static bool TryRanges(XAttribute? attribute, out List<CellRange> ranges)
    {
        ranges = [];
        foreach (var part in (attribute?.Value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!RangeText.TryParse(part, out var range))
            {
                return false;
            }

            ranges.Add(range);
        }

        return ranges.Count > 0;
    }

    public static bool TryRange(XAttribute? attribute, out CellRange range) => RangeText.TryParse(attribute?.Value, out range);

    /// <summary>Gives an attribute the place that a move takes its range to. False when it cannot be read.</summary>
    public static bool TryMove(XAttribute? attribute, MovePlaces places)
    {
        if (!TryRange(attribute, out var range))
        {
            return false;
        }

        attribute!.Value = places.Moved(range).ToString();
        return true;
    }

    public static string TextOf(IEnumerable<CellRange> ranges) => string.Join(' ', ranges);
}
