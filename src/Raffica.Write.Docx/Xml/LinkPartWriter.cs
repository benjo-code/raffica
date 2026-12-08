using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Raffica.Write.Docx.Xml;

/// <summary>What the package layer needs to know about hyperlink relationships: reading the ones a part has and adding the new ones of a <c>LinkTargets</c> to a written package.</summary>
internal static class LinkPartWriter
{
    public const string RelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";

    /// <summary>A new external hyperlink relationship of one part (its name with the leading slash).</summary>
    public sealed record NewRelationship(string PartName, string RelationshipId, string Target);

    /// <summary>
    /// The relationships of a part (name with the leading slash), read from the package bytes (not through the package layer): id, type and target as written. Empty when the
    /// part has none or its relationships cannot be read.
    /// </summary>
    public static List<(string Id, string Type, string Target)> Read(byte[] package, string partName, DocxLimits? limits = null)
    {
        var found = new List<(string Id, string Type, string Target)>();
        try
        {
            using var memory = new MemoryStream(package, writable: false);
            using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
            if (Find(zip, MediaPartWriter.RelationshipsPartOf(partName).TrimStart('/')) is not { } entry)
            {
                return found;
            }

            using var stream = entry.Open();
            using var reader = XmlKit.CreateReader(stream, limits, partName);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Relationship" && reader.GetAttribute("Id") is { } id)
                {
                    found.Add((id, reader.GetAttribute("Type") ?? string.Empty, reader.GetAttribute("Target") ?? string.Empty));
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or DocxLimitException)
        {
            // An unreadable relationships part names no address; the save refuses a colliding id itself.
        }

        return found;
    }

    /// <summary>
    /// Adds the relationships to the package at <paramref name="packagePath"/>, each to the relationships part of its part (made when the part has none), as an external
    /// hyperlink under its own id with the address as given. Every other entry stays as it is. An id the part already uses is refused (<see cref="DocxSaveReason.PartsChanged"/>).
    /// </summary>
    public static void AddTo(string packagePath, IReadOnlyList<NewRelationship> links)
    {
        if (links.Count == 0)
        {
            return;
        }

        using var file = new FileStream(packagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var zip = new ZipArchive(file, ZipArchiveMode.Update);
        foreach (var part in links.GroupBy(l => l.PartName, StringComparer.Ordinal))
        {
            var entry = Find(zip, MediaPartWriter.RelationshipsPartOf(part.Key).TrimStart('/'));
            var name = entry?.FullName ?? MediaPartWriter.RelationshipsPartOf(part.Key).TrimStart('/');
            var relationships = entry is null ? new XDocument(new XElement(MediaPartWriter.PackageRelationships + "Relationships")) : MediaPartWriter.LoadXml(entry);
            var used = relationships.Root!.Elements().Select(e => (string?)e.Attribute("Id")).ToHashSet(StringComparer.Ordinal);
            foreach (var link in part)
            {
                if (!used.Add(link.RelationshipId))
                {
                    throw new DocxSaveException(DocxSaveReason.PartsChanged, "/" + name);
                }

                relationships.Root.Add(new XElement(
                    MediaPartWriter.PackageRelationships + "Relationship",
                    new XAttribute("Id", link.RelationshipId),
                    new XAttribute("Type", RelationshipType),
                    new XAttribute("Target", link.Target),
                    new XAttribute("TargetMode", "External")));
            }

            try
            {
                MediaPartWriter.Replace(zip, name, relationships);
            }
            catch (ArgumentException)
            {
                // An address with a character XML cannot hold; the inner exception would quote it, so it is dropped.
                throw new DocxSaveException(DocxSaveReason.PartsChanged, "/" + name);
            }
        }
    }

    // The entry of a name; part names are compared without case, as the package rules do.
    private static ZipArchiveEntry? Find(ZipArchive zip, string name) =>
        zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase));
}
