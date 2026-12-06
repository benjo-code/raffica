using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace WriteCorpus.Fuzz;

/// <summary>Changes inside one XML part: a part is parsed, one element or attribute is changed and the part is written again.</summary>
internal static class XmlMutations
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly string[] s_attributeValues = ["", "-1", "2147483647", "4294967296", "0", "9999999999999999999", "NaN", "1e308"];
    private static readonly int[] s_depths = [2, 5, 30, 100, 255, 257, 300, 600];

    public static byte[]? Apply(MutationKind kind, byte[] bytes, Rng rng)
    {
        var items = ZipMutations.Read(bytes);
        if (items is null)
        {
            return null;
        }

        var candidates = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || items[i].Name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(i);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        // Most of the interesting structure is in the main part.
        var main = candidates.FindIndex(i => string.Equals(items[i].Name, "word/document.xml", StringComparison.OrdinalIgnoreCase));
        var index = main >= 0 && rng.Chance(60) ? candidates[main] : candidates[rng.Below(candidates.Count)];
        var document = Parse(items[index].Data);
        if (document?.Root is null || !Mutate(kind, document, rng))
        {
            return null;
        }

        using var output = new MemoryStream();
        try
        {
            document.Save(output, SaveOptions.DisableFormatting);
        }
        catch (ArgumentException)
        {
            // A value the XML writer itself refuses (xml:space and the like): this change does not fit.
            return null;
        }

        items[index] = items[index] with { Data = output.ToArray() };
        return ZipMutations.Write(items);
    }

    private static XDocument? Parse(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 96L * 1024 * 1024 });
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static bool Mutate(MutationKind kind, XDocument document, Rng rng)
    {
        var root = document.Root!;
        var all = root.DescendantsAndSelf().ToList();
        var below = all.Where(e => e != root).ToList();
        switch (kind)
        {
            case MutationKind.XmlDeleteElement:
                if (below.Count == 0)
                {
                    return false;
                }

                below[rng.Below(below.Count)].Remove();
                return true;
            case MutationKind.XmlDuplicateElement:
                if (below.Count == 0)
                {
                    return false;
                }

                var original = below[rng.Below(below.Count)];
                original.AddAfterSelf(new XElement(original));
                return true;
            case MutationKind.XmlMoveElement:
                return Move(below, all, rng);
            case MutationKind.XmlAttributeValue:
                return SetAttribute(all, rng);
            case MutationKind.XmlWrapSubtree:
                return Wrap(below, rng);
            case MutationKind.XmlUnclosedField:
                return AddToParagraph(all, new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"))), rng);
            case MutationKind.XmlUnclosedBookmark:
                return AddToParagraph(all, new XElement(W + "bookmarkStart", new XAttribute(W + "id", rng.Below(1000).ToString(CultureInfo.InvariantCulture)), new XAttribute(W + "name", "fz" + rng.Below(1000).ToString(CultureInfo.InvariantCulture))), rng);
            case MutationKind.XmlNestedTable:
                return NestTable(root, rng);
            default:
                return false;
        }
    }

    private static bool Move(List<XElement> below, List<XElement> all, Rng rng)
    {
        if (below.Count < 2)
        {
            return false;
        }

        var moved = below[rng.Below(below.Count)];
        var target = all[rng.Below(all.Count)];
        if (target == moved || target.Ancestors().Contains(moved))
        {
            return false;
        }

        moved.Remove();
        var children = target.Elements().ToList();
        if (children.Count == 0 || rng.Chance(30))
        {
            target.Add(moved);
        }
        else
        {
            children[rng.Below(children.Count)].AddBeforeSelf(moved);
        }

        return true;
    }

    private static bool SetAttribute(List<XElement> all, Rng rng)
    {
        var withAttributes = all.Where(e => e.HasAttributes).ToList();
        if (withAttributes.Count == 0)
        {
            return false;
        }

        var element = withAttributes[rng.Below(withAttributes.Count)];
        var attributes = element.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name.Namespace != XNamespace.Xml).ToList();
        if (attributes.Count == 0)
        {
            return false;
        }

        var attribute = attributes[rng.Below(attributes.Count)];
        var choice = rng.Below(s_attributeValues.Length + 1);
        attribute.Value = choice == s_attributeValues.Length ? new string('9', 70_000) : s_attributeValues[choice];
        return true;
    }

    private static bool Wrap(List<XElement> below, Rng rng)
    {
        if (below.Count == 0)
        {
            return false;
        }

        var target = below[rng.Below(below.Count)];
        var depth = s_depths[rng.Below(s_depths.Length)];
        // The wrapper has the name of the element's parent (a paragraph in a paragraph, a table in a table) or a neutral container.
        var name = target.Parent is { } parent && rng.Chance(70) ? parent.Name : W + "sdtContent";
        var inner = new XElement(target);
        var wrapped = inner;
        for (var i = 0; i < depth; i++)
        {
            wrapped = new XElement(name, wrapped);
        }

        target.ReplaceWith(wrapped);
        return true;
    }

    private static bool AddToParagraph(List<XElement> all, XElement addition, Rng rng)
    {
        var paragraphs = all.Where(e => e.Name == W + "p").ToList();
        if (paragraphs.Count == 0)
        {
            return false;
        }

        var paragraph = paragraphs[rng.Below(paragraphs.Count)];
        var children = paragraph.Elements().ToList();
        if (children.Count == 0 || rng.Chance(50))
        {
            paragraph.Add(addition);
        }
        else
        {
            children[rng.Below(children.Count)].AddBeforeSelf(addition);
        }

        return true;
    }

    private static bool NestTable(XElement root, Rng rng)
    {
        var body = root.Name == W + "document" ? root.Element(W + "body") : null;
        if (body is null)
        {
            return false;
        }

        var depth = s_depths[rng.Below(s_depths.Length)];
        var table = new XElement(W + "tbl", new XElement(W + "tr", new XElement(W + "tc", new XElement(W + "p"))));
        for (var i = 0; i < depth; i++)
        {
            table = new XElement(W + "tbl", new XElement(W + "tr", new XElement(W + "tc", table, new XElement(W + "p"))));
        }

        var last = body.Elements().LastOrDefault(e => e.Name != W + "sectPr");
        if (last is not null && rng.Chance(60))
        {
            last.AddBeforeSelf(table);
        }
        else
        {
            body.AddFirst(table);
        }

        return true;
    }
}
