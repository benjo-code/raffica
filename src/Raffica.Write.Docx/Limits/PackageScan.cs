using System.Buffers.Binary;
using System.Text;

namespace Raffica.Write.Docx;

/// <summary>
/// Judges a package by its central directory alone (names, counts and declared sizes) before anything is inflated. It reads the directory the way the zip reader
/// does (from the last end-of-central-directory record, entry after entry while the signature matches), so what it judges is what the reader would read.
/// </summary>
internal static class PackageScan
{
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint EntrySignature = 0x02014b50;
    private const int EntryFixedLength = 46;

    /// <summary>Refuses a package over <paramref name="limits"/>.</summary>
    /// <exception cref="DocxLimitException">A limit was exceeded.</exception>
    /// <exception cref="DocxFormatException">The central directory cannot be read.</exception>
    public static void Check(ReadOnlySpan<byte> snapshot, DocxLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var position = DirectoryStart(snapshot);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        long total = 0;
        while (position + 4 <= snapshot.Length && BinaryPrimitives.ReadUInt32LittleEndian(snapshot[position..]) == EntrySignature)
        {
            if (position + EntryFixedLength > snapshot.Length)
            {
                throw Malformed();
            }

            var header = snapshot[position..];
            var compressed = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
            var inflated = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(header[24..]);
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[30..]);
            int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
            var end = (long)position + EntryFixedLength + nameLength + extraLength + commentLength;
            if (end > snapshot.Length)
            {
                throw Malformed();
            }

            count++;
            if (count > limits.MaxEntries)
            {
                throw new DocxLimitException(DocxLimitKind.Entries, string.Empty);
            }

            var rawName = header.Slice(EntryFixedLength, nameLength);
            var name = Encoding.UTF8.GetString(rawName);
            var shown = "/" + name.TrimStart('/');
            if (!IsPlainName(name) || !names.Add(name))
            {
                throw new DocxLimitException(DocxLimitKind.Names, shown);
            }

            if (inflated == uint.MaxValue || compressed == uint.MaxValue)
            {
                ReadZip64Sizes(header.Slice(EntryFixedLength + nameLength, extraLength), inflated == uint.MaxValue, compressed == uint.MaxValue, ref inflated, ref compressed);
            }

            // A compressed size larger than the file that holds it is malformed (and its product with the ratio could wrap around).
            if (compressed > (ulong)snapshot.Length)
            {
                throw Malformed();
            }

            if (inflated > (ulong)limits.MaxPartBytes)
            {
                throw new DocxLimitException(DocxLimitKind.PartSize, shown);
            }

            if (inflated > (ulong)limits.RatioFloorBytes && inflated > (ulong)limits.MaxRatio * Math.Max(compressed, 1UL))
            {
                throw new DocxLimitException(DocxLimitKind.Ratio, shown);
            }

            total += (long)inflated;
            if (total > limits.MaxTotalBytes)
            {
                throw new DocxLimitException(DocxLimitKind.TotalSize, string.Empty);
            }

            position = (int)end;
        }
    }

    // A plain relative name: not empty, not absolute, no backslash, no ".." segment.
    private static bool IsPlainName(string name)
    {
        if (name.Length == 0 || name[0] == '/' || name.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var segment in name.Split('/'))
        {
            if (segment == "..")
            {
                return false;
            }
        }

        return true;
    }

    private static void ReadZip64Sizes(ReadOnlySpan<byte> extra, bool wantInflated, bool wantCompressed, ref ulong inflated, ref ulong compressed)
    {
        while (extra.Length >= 4)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(extra);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[2..]);
            if (4 + size > extra.Length)
            {
                break;
            }

            if (id == 1)
            {
                var data = extra.Slice(4, size);
                var at = 0;
                if (wantInflated)
                {
                    if (data.Length < at + 8)
                    {
                        throw Malformed();
                    }

                    inflated = BinaryPrimitives.ReadUInt64LittleEndian(data[at..]);
                    at += 8;
                }

                if (wantCompressed)
                {
                    if (data.Length < at + 8)
                    {
                        throw Malformed();
                    }

                    compressed = BinaryPrimitives.ReadUInt64LittleEndian(data[at..]);
                }

                return;
            }

            extra = extra[(4 + size)..];
        }

        throw Malformed();
    }

    private static int DirectoryStart(ReadOnlySpan<byte> data)
    {
        if (data.Length < 22)
        {
            throw Malformed();
        }

        // The last end record within the comment's reach (65,535 bytes) from the end.
        var from = data.Length - 22;
        var floor = Math.Max(0, from - ushort.MaxValue);
        for (var i = from; i >= floor; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(data[i..]) != EndSignature)
            {
                continue;
            }

            ulong offset = BinaryPrimitives.ReadUInt32LittleEndian(data[(i + 16)..]);
            if (offset == uint.MaxValue || BinaryPrimitives.ReadUInt16LittleEndian(data[(i + 10)..]) == ushort.MaxValue)
            {
                // Zip64: the locator sits in front of the end record and names the zip64 end record.
                if (i < 20 || BinaryPrimitives.ReadUInt32LittleEndian(data[(i - 20)..]) != Zip64LocatorSignature)
                {
                    throw Malformed();
                }

                var recordAt = BinaryPrimitives.ReadUInt64LittleEndian(data[(i - 20 + 8)..]);
                if (recordAt > (ulong)data.Length || (ulong)data.Length - recordAt < 56 || BinaryPrimitives.ReadUInt32LittleEndian(data[(int)recordAt..]) != Zip64EndSignature)
                {
                    throw Malformed();
                }

                offset = BinaryPrimitives.ReadUInt64LittleEndian(data[((int)recordAt + 48)..]);
            }

            return offset > (ulong)data.Length ? throw Malformed() : (int)offset;
        }

        throw Malformed();
    }

    private static DocxFormatException Malformed() => new("The file is not a usable DOCX package.");
}
