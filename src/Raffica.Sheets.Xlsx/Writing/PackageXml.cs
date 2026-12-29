using System.Xml;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>A relationship a save adds: to an address outside the package or, for the first styles, to a part.</summary>
internal readonly record struct NewRelationship(string Id, string Type, string Target, bool IsExternal = true);

/// <summary>Copies the two kinds of parts that hold the package together, with single children left out or added and everything else as it was.</summary>
internal static class PackageXml
{
    public static void WriteRelationships(Stream part, XmlReader? old, Func<PartRelationship, bool> isRemoved, IReadOnlyList<NewRelationship> added)
    {
        using var writer = XmlWriter.Create(part, PartWriter.Settings);
        if (old is null)
        {
            writer.WriteStartDocument(standalone: true);
            writer.WriteStartElement("Relationships", Names.PackageRelationships);
            Add();
            writer.WriteEndElement();
            return;
        }

        Copy(old, writer, reader => reader.LocalName == "Relationship" && isRemoved(PackageIndex.RelationshipOf(reader)), Add);

        void Add()
        {
            foreach (var relationship in added)
            {
                writer.WriteStartElement("Relationship", Names.PackageRelationships);
                writer.WriteAttributeString("Id", relationship.Id);
                writer.WriteAttributeString("Type", relationship.Type);
                writer.WriteAttributeString("Target", relationship.Target);
                if (relationship.IsExternal)
                {
                    writer.WriteAttributeString("TargetMode", "External");
                }

                writer.WriteEndElement();
            }
        }
    }

    /// <summary>Copies the content types without those given to the parts of <paramref name="removed"/>, and with that of the styles for <paramref name="styles"/>.</summary>
    public static void WriteContentTypes(Stream part, XmlReader old, IReadOnlyList<string> removed, string? styles)
    {
        using var writer = XmlWriter.Create(part, PartWriter.Settings);
        Copy(old, writer, reader => reader.LocalName == "Override" && reader.GetAttribute("PartName") is { } name && removed.Any(each => EntryNames.AreSame(name, each)), () =>
        {
            if (styles is not null)
            {
                writer.WriteStartElement("Override", Names.ContentTypes);
                writer.WriteAttributeString("PartName", styles);
                writer.WriteAttributeString("ContentType", Names.StylesContentType);
                writer.WriteEndElement();
            }
        });
    }

    private static void Copy(XmlReader reader, XmlWriter writer, Func<XmlReader, bool> isLeftOut, Action append)
    {
        writer.WriteStartDocument(standalone: true);
        reader.Read();
        while (!reader.EOF)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.XmlDeclaration:
                    reader.Read();
                    break;
                case XmlNodeType.Element when reader.Depth == 0:
                    writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                    writer.WriteAttributes(reader, false);
                    if (reader.IsEmptyElement)
                    {
                        append();
                        writer.WriteEndElement();
                    }

                    reader.Read();
                    break;
                case XmlNodeType.EndElement when reader.Depth == 0:
                    append();
                    writer.WriteEndElement();
                    reader.Read();
                    break;
                case XmlNodeType.Element when reader.Depth == 1 && isLeftOut(reader):
                    reader.Skip();
                    break;
                default:
                    writer.WriteNode(reader, false);
                    break;
            }
        }
    }
}
