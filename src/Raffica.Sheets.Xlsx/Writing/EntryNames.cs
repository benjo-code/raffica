using System.IO.Compression;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Finds the entry of a zip that holds a part. The name of a part differs from it by the slash in front, by the case and by percent signs for some characters.</summary>
internal sealed class EntryNames
{
    public const string ContentTypes = "[Content_Types].xml";

    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    public EntryNames(ReadOnlyMemory<byte> package)
    {
        using var zip = PackageWriter.OpenRead(package);
        Add(zip);
    }

    public EntryNames(ZipArchive zip) => Add(zip);

    /// <summary>Takes one more name, which a save will give an entry or has to keep free.</summary>
    public void Add(string entry) => _names.TryAdd(Uri.UnescapeDataString(entry), entry);

    private void Add(ZipArchive zip)
    {
        foreach (var entry in zip.Entries)
        {
            Add(entry.FullName);
        }
    }

    /// <summary>The entry of a part, null when there is none.</summary>
    public string? Find(string partName) => _names.GetValueOrDefault(Uri.UnescapeDataString(partName.TrimStart('/')));

    public string Of(Uri part) => Find(part.OriginalString) ?? throw XlsxFormatException.ForPart(part.OriginalString);

    /// <summary>The entry for the relationships of a part, and whether it is there.</summary>
    public (string Name, bool Exists) RelationshipsOf(Uri part)
    {
        var name = Of(part);
        var slash = name.LastIndexOf('/') + 1;
        var own = $"{name[..slash]}_rels/{name[slash..]}.rels";
        return Find(own) is { } found ? (found, true) : (own, false);
    }

    public static bool AreSame(string partName, string other) =>
        string.Equals(Uri.UnescapeDataString(partName), Uri.UnescapeDataString(other), StringComparison.OrdinalIgnoreCase);
}
