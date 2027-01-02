using System.IO.Compression;
using System.Xml;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>What a package says of the kind of each of its parts.</summary>
internal sealed class ContentTypeMap
{
    private readonly Dictionary<string, string?> _defaults = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _overrides = new(StringComparer.OrdinalIgnoreCase);

    public ContentTypeMap(ZipArchive zip, XlsxLimits limits)
    {
        // Without this entry, whatever the case of its name, the package would not have been opened.
        var entry = zip.Entries.First(e => EntryNames.AreSame(e.FullName, EntryNames.ContentTypes));
        using var reader = LimitedReader.CreateReader(entry.Open(), entry.FullName, new NameTable(), limits);
        while (reader.Read())
        {
            if (reader is not { NodeType: XmlNodeType.Element, Depth: 1 })
            {
                continue;
            }

            if (reader.LocalName == "Default")
            {
                _defaults[reader.GetAttribute("Extension") ?? string.Empty] = reader.GetAttribute("ContentType");
            }
            else if (reader.LocalName == "Override")
            {
                _overrides[Uri.UnescapeDataString(reader.GetAttribute("PartName") ?? string.Empty).TrimStart('/')] = reader.GetAttribute("ContentType");
            }
        }
    }

    public string? TypeOf(string entry)
    {
        var name = Uri.UnescapeDataString(entry);
        return _overrides.TryGetValue(name, out var type) ? type : DefaultOf(entry);
    }

    /// <summary>The type an entry has when nothing is said of it alone.</summary>
    public string? DefaultOf(string entry) => _defaults.GetValueOrDefault(Path.GetExtension(Uri.UnescapeDataString(entry)).TrimStart('.'));
}
