using System.IO.Compression;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>The bytes of a part, compressed.</summary>
internal sealed class KeptPart
{
    private readonly MemoryStream _bytes;

    private KeptPart(MemoryStream bytes) => _bytes = bytes;

    /// <param name="content">Is read to its end and closed.</param>
    public static KeptPart Of(Stream content)
    {
        var bytes = new MemoryStream();
        using (content)
        using (var target = new DeflateStream(bytes, CompressionLevel.Fastest, leaveOpen: true))
        {
            content.CopyTo(target);
        }

        return new KeptPart(bytes);
    }

    public Stream Open() => new DeflateStream(new MemoryStream(_bytes.GetBuffer(), 0, (int)_bytes.Length, writable: false), CompressionMode.Decompress);
}
