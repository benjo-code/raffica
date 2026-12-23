using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace SheetsCorpus.Generate;

/// <summary>
/// The parts of a package and what leads to them, written with a fixed time. A part is written when the package is, in the order the parts were added, so the shared
/// strings can be collected by the sheets in front of them.
/// </summary>
internal sealed class PackageBuilder
{
    public const string Prologue = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";

    private const string RelationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly DateTimeOffset s_time = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly UTF8Encoding s_utf8 = new(false);

    private readonly List<(string Name, Action<Stream> Write)> _parts = [];
    private readonly StringBuilder _overrides = new();
    private readonly SortedDictionary<string, string> _defaults = new(StringComparer.Ordinal)
    {
        ["rels"] = "application/vnd.openxmlformats-package.relationships+xml",
        ["xml"] = "application/xml",
    };

    // By the part they belong to, "" for the package.
    private readonly SortedDictionary<string, List<string>> _relationships = new(StringComparer.Ordinal);

    public void Part(string name, string contentType, Action<TextWriter> write)
    {
        _overrides.Append(CultureInfo.InvariantCulture, $"<Override PartName=\"/{name}\" ContentType=\"{contentType}\"/>");
        _parts.Add((name, stream =>
        {
            using var writer = new StreamWriter(stream, s_utf8, 1 << 16, leaveOpen: true);
            writer.Write(Prologue);
            write(writer);
        }
        ));
    }

    public void Part(string name, string contentType, string xml) => Part(name, contentType, writer => writer.Write(xml.ReplaceLineEndings("\n")));

    /// <summary>A part with the content type of its extension.</summary>
    public void Media(string name, string contentType, byte[] content)
    {
        _defaults[Path.GetExtension(name)[1..]] = contentType;
        _parts.Add((name, stream => stream.Write(content)));
    }

    /// <summary>Adds a relationship and gives its id.</summary>
    /// <param name="from">The part it belongs to, empty for the package.</param>
    /// <param name="type">Its type.</param>
    /// <param name="target">The name of a part, or an address when it leads out of the package.</param>
    /// <param name="isExternal">Whether it leads out of the package.</param>
    public string Relate(string from, string type, string target, bool isExternal = false)
    {
        if (!_relationships.TryGetValue(from, out var list))
        {
            _relationships[from] = list = [];
        }

        var id = "rId" + (list.Count + 1).ToString(CultureInfo.InvariantCulture);
        var address = isExternal ? SecurityElement.Escape(target) + "\" TargetMode=\"External" : "/" + target;
        list.Add($"<Relationship Id=\"{id}\" Type=\"{type}\" Target=\"{address}\"/>");
        return id;
    }

    /// <summary>The package with nothing compressed and nothing in it that depends on the system, so that the bytes are the same everywhere.</summary>
    public byte[] Build()
    {
        using var stream = new MemoryStream();
        Write(stream, CompressionLevel.NoCompression);
        var bytes = stream.ToArray();
        ClearSystem(bytes);
        return bytes;
    }

    public void Write(Stream stream, CompressionLevel level)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        var types = new StringBuilder("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
        foreach (var (extension, type) in _defaults)
        {
            types.Append(CultureInfo.InvariantCulture, $"<Default Extension=\"{extension}\" ContentType=\"{type}\"/>");
        }

        Entry("[Content_Types].xml", types.Append(_overrides).Append("</Types>").ToString());
        foreach (var (from, list) in _relationships)
        {
            var slash = from.LastIndexOf('/') + 1;
            Entry($"{from[..slash]}_rels/{from[slash..]}.rels", $"<Relationships xmlns=\"{RelationshipsNamespace}\">{string.Concat(list)}</Relationships>");
        }

        foreach (var (name, write) in _parts)
        {
            WriteEntry(name, write);
        }

        void Entry(string name, string xml) => WriteEntry(name, target => target.Write(s_utf8.GetBytes(Prologue + xml)));

        void WriteEntry(string name, Action<Stream> write)
        {
            var entry = zip.CreateEntry(name, level);
            entry.LastWriteTime = s_time;
            using var target = entry.Open();
            write(target);
        }
    }

    /// <summary>The directory of a ZIP file names the system it was made on and the permissions a file has there.</summary>
    private static void ClearSystem(Span<byte> zip)
    {
        const int HeaderLength = 46;
        const int EndLength = 22;
        var end = zip[^EndLength..];
        var at = BinaryPrimitives.ReadInt32LittleEndian(end[16..]);
        for (var i = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]); i > 0; i--)
        {
            var header = zip[at..];
            header[5] = 0;
            header.Slice(38, 4).Clear();
            at += HeaderLength + BinaryPrimitives.ReadUInt16LittleEndian(header[28..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
        }
    }
}
