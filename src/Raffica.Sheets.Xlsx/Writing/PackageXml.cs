using System.Xml;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>A relationship a save adds: to an address outside the package or to a part, for the first styles and for a sheet.</summary>
internal readonly record struct NewRelationship(string Id, string Type, string Target, bool IsExternal = true);

/// <summary>Copies a part that is a list, such as the two kinds that hold the package together, with single children left out, replaced or added and everything else as it was.</summary>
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

    /// <summary>Copies the content types without those given to the parts of <paramref name="removed"/>, and with those of <paramref name="added"/>.</summary>
    /// <param name="part">The new part.</param>
    /// <param name="old">The one of the file.</param>
    /// <param name="removed">Entries of parts.</param>
    /// <param name="added">Entries of parts with their types.</param>
    public static void WriteContentTypes(Stream part, XmlReader old, IEnumerable<string> removed, IEnumerable<KeyValuePair<string, string>> added)
    {
        var gone = removed.Select(Uri.UnescapeDataString).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var writer = XmlWriter.Create(part, PartWriter.Settings);
        Copy(old, writer, reader => reader.LocalName == "Override" && reader.GetAttribute("PartName") is { } name && gone.Contains(Uri.UnescapeDataString(name).TrimStart('/')), () =>
        {
            foreach (var (name, type) in added)
            {
                writer.WriteStartElement("Override", Names.ContentTypes);
                writer.WriteAttributeString("PartName", "/" + name);
                writer.WriteAttributeString("ContentType", type);
                writer.WriteEndElement();
            }
        });
    }

    /// <summary>Copies what <paramref name="reader"/> gives.</summary>
    /// <param name="reader">Stands before the root element.</param>
    /// <param name="writer">Takes the copy.</param>
    /// <param name="isLeftOut">Asked once on every child of the root, in their order. Before it says yes it can write something else in the place of the child.</param>
    /// <param name="append">Writes what comes behind the last child.</param>
    public static void Copy(XmlReader reader, XmlWriter writer, Func<XmlReader, bool> isLeftOut, Action append)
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
