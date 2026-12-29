using System.IO.Compression;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>Writes a package from another one: every entry in its order with the same content, except those that are replaced or removed.</summary>
internal static class PackageWriter
{
    // The date Office gives every entry, so that a save does not tell when it was.
    private static readonly DateTimeOffset s_noDate = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <param name="source">The package to start from.</param>
    /// <param name="target">Takes the new package and stays open.</param>
    /// <param name="replace">What writes the content of an entry, by its name in the zip. An entry the source does not have comes at the end.</param>
    /// <param name="remove">The names of the entries that are left out.</param>
    /// <param name="compression">How everything is compressed that is not stored without.</param>
    /// <param name="wrap">For tests: gets the name and the stream of each entry and gives the one to write to, which it closes with itself.</param>
    /// <param name="token">Asked between two pieces of an entry.</param>
    public static void Write(
        ReadOnlyMemory<byte> source,
        Stream target,
        IReadOnlyDictionary<string, Action<Stream>> replace,
        IReadOnlySet<string> remove,
        CompressionLevel compression = CompressionLevel.Optimal,
        Func<string, Stream, Stream>? wrap = null,
        CancellationToken token = default)
    {
        using var from = OpenRead(source);
        using var to = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        var written = new HashSet<string>(StringComparer.Ordinal);
        var buffer = new byte[81920];
        foreach (var entry in from.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (remove.Contains(entry.FullName))
            {
                continue;
            }

            written.Add(entry.FullName);

            // What is stored without compression is a picture, mostly, that is compressed already.
            var isStored = entry.CompressedLength == entry.Length;
            var isReplaced = replace.TryGetValue(entry.FullName, out var write);
            var copy = to.CreateEntry(entry.FullName, isStored && !isReplaced ? CompressionLevel.NoCompression : compression);
            copy.LastWriteTime = entry.LastWriteTime;
            copy.ExternalAttributes = entry.ExternalAttributes;
            using var content = Open(copy);
            if (isReplaced)
            {
                write!(content);
                continue;
            }

            using var original = entry.Open();
            for (int read; (read = original.Read(buffer)) > 0;)
            {
                token.ThrowIfCancellationRequested();
                content.Write(buffer, 0, read);
            }
        }

        foreach (var (name, write) in replace.Where(r => !written.Contains(r.Key)).OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var added = to.CreateEntry(name, compression);
            added.LastWriteTime = s_noDate;
            using var content = Open(added);
            write(content);
        }

        Stream Open(ZipArchiveEntry entry)
        {
            var stream = entry.Open();
            return wrap?.Invoke(entry.FullName, stream) ?? stream;
        }
    }

    public static ZipArchive OpenRead(ReadOnlyMemory<byte> package) =>
        new(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(package, out var segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(package.ToArray(), writable: false));
}
