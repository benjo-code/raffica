using System.Buffers.Binary;
using System.Text;

namespace Raffica.Sheets.Xlsx;

/// <summary>
/// Judges a package by its central directory alone (names, counts, methods and declared sizes) before anything is inflated. It reads the directory the way the zip
/// reader does (from the last end-of-central-directory record, entry after entry while the signature matches) and refuses whatever the reader could read another
/// way: disk numbers, a count that differs from the entries found, zip64 fields of another length, shared or overlapping data.
/// What a part can yield is then bounded by its declared size: the zip reader stops a deflated entry there, and a stored entry, which it reads by its compressed
/// size, must declare both the same. No other method is accepted.
/// </summary>
internal static class PackageScan
{
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint EntrySignature = 0x02014b50;
    private const int EntryFixedLength = 46;
    private const ushort Stored = 0;
    private const ushort Deflated = 8;

    // The package layer keeps every relationship and content type in memory as objects, so these parts get far less room than a sheet.
    private const long MaxMetadataBytes = 64L * 1024 * 1024;

    // The start of a compound file: what an encrypted workbook (and an old .xls) is.
    private static ReadOnlySpan<byte> CompoundFile => [0xD0, 0xCF, 0x11, 0xE0];

    // The end record with the longest comment, and the zip64 locator in front of it.
    private const int TailBytes = 22 + ushort.MaxValue + 20;

    /// <summary>Refuses a package over <paramref name="limits"/>. A file that is still read gives <paramref name="need"/>, which waits for bytes (start, count) before they are looked at.</summary>
    /// <exception cref="XlsxLimitException">A limit was exceeded.</exception>
    /// <exception cref="XlsxFormatException">The file is encrypted, no zip or a zip that could be read in two ways.</exception>
    public static void Check(ReadOnlySpan<byte> file, XlsxLimits limits, Action<int, int>? need = null)
    {
        ArgumentNullException.ThrowIfNull(limits);
        need?.Invoke(0, CompoundFile.Length);
        if (file.StartsWith(CompoundFile))
        {
            throw new XlsxFormatException("The workbook is encrypted or in the old binary format of Excel.");
        }

        need?.Invoke(Math.Max(0, file.Length - TailBytes), TailBytes);
        var (position, declared) = Directory(file, need);

        // The directory and everything behind it: no entry is read anywhere else.
        need?.Invoke(position, file.Length - position);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var offsets = new HashSet<ulong>();
        var count = 0;
        long total = 0;
        ulong compressedTotal = 0;
        while (position + 4 <= file.Length && BinaryPrimitives.ReadUInt32LittleEndian(file[position..]) == EntrySignature)
        {
            if (position + EntryFixedLength > file.Length)
            {
                throw Malformed();
            }

            var header = file[position..];
            var method = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
            var offset = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(header[42..]);
            var compressed = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
            var inflated = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(header[24..]);
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[30..]);
            int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
            var end = (long)position + EntryFixedLength + nameLength + extraLength + commentLength;
            if (end > file.Length)
            {
                throw Malformed();
            }

            count++;
            if (count > limits.MaxEntries)
            {
                throw new XlsxLimitException(XlsxLimitKind.Entries, string.Empty);
            }

            var name = Encoding.UTF8.GetString(header.Slice(EntryFixedLength, nameLength));
            var shown = "/" + name.TrimStart('/');
            if (!IsPlainName(name) || IsPiece(name) || !names.Add(name))
            {
                throw new XlsxLimitException(XlsxLimitKind.Names, shown);
            }

            if (inflated == uint.MaxValue || compressed == uint.MaxValue || offset == uint.MaxValue)
            {
                ReadZip64(header.Slice(EntryFixedLength + nameLength, extraLength), ref inflated, ref compressed, ref offset);
            }

            var startsOnThisDisk = BinaryPrimitives.ReadUInt16LittleEndian(header[34..]) == 0;
            if (!startsOnThisDisk || (method != Stored && method != Deflated) || (method == Stored && inflated != compressed) || !offsets.Add(offset))
            {
                throw Malformed();
            }

            // Entries that do not overlap hold together no more than the file. Each is judged first, so the sum cannot wrap around.
            if (compressed > (ulong)file.Length || (compressedTotal += compressed) > (ulong)file.Length)
            {
                throw Malformed();
            }

            var most = IsMetadata(name) ? Math.Min(limits.MaxPartBytes, MaxMetadataBytes) : limits.MaxPartBytes;
            if (inflated > (ulong)most)
            {
                throw new XlsxLimitException(XlsxLimitKind.PartSize, shown);
            }

            if (inflated > (ulong)limits.RatioFloorBytes && inflated > (ulong)limits.MaxRatio * Math.Max(compressed, 1UL))
            {
                throw new XlsxLimitException(XlsxLimitKind.Ratio, shown);
            }

            total += (long)inflated;
            if (total > limits.MaxTotalBytes)
            {
                throw new XlsxLimitException(XlsxLimitKind.TotalSize, string.Empty);
            }

            position = (int)end;
        }

        // Fewer or more than declared, or none: the zip reader may see another directory than this walk did.
        if (count == 0 || (ulong)count != declared)
        {
            throw Malformed();
        }
    }

    // A segment of an interleaved part ("name/[0].piece"): the package layer joins them into one part, whose size and kind no single entry shows.
    private static bool IsPiece(string name) =>
        name.EndsWith(".piece", StringComparison.OrdinalIgnoreCase) && name.AsSpan(name.LastIndexOf('/') + 1).StartsWith('[');

    private static bool IsMetadata(string name) =>
        name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) || name.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase);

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

    // The values a header leaves to its zip64 field stand there in this order. The field must hold exactly them: readers differ on what a longer or shorter one means.
    private static void ReadZip64(ReadOnlySpan<byte> extra, ref ulong inflated, ref ulong compressed, ref ulong offset)
    {
        var wanted = (inflated == uint.MaxValue ? 8 : 0) + (compressed == uint.MaxValue ? 8 : 0) + (offset == uint.MaxValue ? 8 : 0);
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
                if (size != wanted)
                {
                    throw Malformed();
                }

                var data = extra.Slice(4, size);
                if (inflated == uint.MaxValue)
                {
                    inflated = BinaryPrimitives.ReadUInt64LittleEndian(data);
                    data = data[8..];
                }

                if (compressed == uint.MaxValue)
                {
                    compressed = BinaryPrimitives.ReadUInt64LittleEndian(data);
                    data = data[8..];
                }

                if (offset == uint.MaxValue)
                {
                    offset = BinaryPrimitives.ReadUInt64LittleEndian(data);
                }

                return;
            }

            extra = extra[(4 + size)..];
        }

        throw Malformed();
    }

    // Where the central directory starts and how many entries the file says it has.
    private static (int Start, ulong Entries) Directory(ReadOnlySpan<byte> data, Action<int, int>? need)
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

            // A package is never split over disks. 0xFFFF sends the zip reader to the zip64 record.
            ulong entries = BinaryPrimitives.ReadUInt16LittleEndian(data[(i + 10)..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(data[(i + 4)..]) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(data[(i + 8)..]) != entries)
            {
                throw Malformed();
            }

            ulong offset = BinaryPrimitives.ReadUInt32LittleEndian(data[(i + 16)..]);
            if (offset == uint.MaxValue || entries == ushort.MaxValue)
            {
                // Zip64: the locator sits in front of the end record and names the zip64 end record.
                if (i < 20 || BinaryPrimitives.ReadUInt32LittleEndian(data[(i - 20)..]) != Zip64LocatorSignature)
                {
                    throw Malformed();
                }

                var recordAt = BinaryPrimitives.ReadUInt64LittleEndian(data[(i - 20 + 8)..]);
                if (recordAt > (ulong)data.Length || (ulong)data.Length - recordAt < 56)
                {
                    throw Malformed();
                }

                need?.Invoke((int)recordAt, 56);
                if (BinaryPrimitives.ReadUInt32LittleEndian(data[(int)recordAt..]) != Zip64EndSignature)
                {
                    throw Malformed();
                }

                var record = data[(int)recordAt..];
                entries = BinaryPrimitives.ReadUInt64LittleEndian(record[32..]);
                if (BinaryPrimitives.ReadUInt64LittleEndian(record[16..]) != 0 || BinaryPrimitives.ReadUInt64LittleEndian(record[24..]) != entries)
                {
                    throw Malformed();
                }

                offset = BinaryPrimitives.ReadUInt64LittleEndian(record[48..]);
            }

            return offset > (ulong)data.Length ? throw Malformed() : ((int)offset, entries);
        }

        throw Malformed();
    }

    private static XlsxFormatException Malformed() => new();
}
