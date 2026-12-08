using System.Buffers.Binary;
using System.IO.Compression;
using Raffica.Write.Docx;

namespace WriteCorpus.Fuzz;

/// <summary>One entry of a package as the fuzzer holds it: a name and the inflated bytes.</summary>
internal sealed record ZipItem(string Name, byte[] Data);

/// <summary>Changes at the level of the zip container: whole entries, names, the sizes the central directory declares and the end record.</summary>
internal static class ZipMutations
{
    private const long MaxReadBytes = 96L * 1024 * 1024;
    private const uint EndSignature = 0x06054b50;
    private const uint CentralSignature = 0x02014b50;
    private const uint LocalSignature = 0x04034b50;
    private static readonly DateTimeOffset s_stamp = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The entries of a package, or null when the bytes are not one the framework reads or it is too large to hold.</summary>
    public static List<ZipItem>? Read(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var items = new List<ZipItem>(zip.Entries.Count);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                total += entry.Length;
                if (entry.Length > MaxReadBytes || total > MaxReadBytes)
                {
                    return null;
                }

                if (!CanBeWritten(entry.FullName))
                {
                    // A mutant (a spliced name length) can hold an entry the framework reads and cannot create again: this file does not fit an entry-level change.
                    return null;
                }

                using var data = entry.Open();
                using var buffer = new MemoryStream();
                data.CopyTo(buffer);
                items.Add(new ZipItem(entry.FullName, buffer.ToArray()));
            }

            return items;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether <see cref="ZipArchive"/> can create an entry of this name: not empty and at most 65,000 UTF-8 bytes (the limit is 65,535; the renames of <see cref="NewName"/> add a few characters, so there is room left).
    /// </summary>
    internal static bool CanBeWritten(string name) => name.Length > 0 && System.Text.Encoding.UTF8.GetByteCount(name) <= 65000;

    /// <summary>A package with these entries, in this order; the same entries always give the same bytes.</summary>
    public static byte[] Write(IReadOnlyList<ZipItem> items)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var item in items)
            {
                var entry = zip.CreateEntry(item.Name, CompressionLevel.Fastest);
                entry.LastWriteTime = s_stamp;
                using var data = entry.Open();
                data.Write(item.Data);
            }
        }

        return stream.ToArray();
    }

    public static byte[]? Apply(MutationKind kind, byte[] bytes, Rng rng) => kind switch
    {
        MutationKind.ZipDeclaredSize => DeclaredSize(bytes, rng),
        MutationKind.ZipSecondEndOfDirectory => SecondEnd(bytes, rng),
        _ => Structural(kind, bytes, rng),
    };

    private static byte[]? Structural(MutationKind kind, byte[] bytes, Rng rng)
    {
        var items = Read(bytes);
        if (items is null || items.Count == 0)
        {
            return null;
        }

        var at = rng.Below(items.Count);
        switch (kind)
        {
            case MutationKind.ZipDropEntry:
                items.RemoveAt(at);
                break;
            case MutationKind.ZipDuplicateEntry:
                items.Insert(rng.Below(items.Count + 1), items[at]);
                break;
            case MutationKind.ZipRenameEntry:
                items[at] = items[at] with { Name = NewName(items, at, rng) };
                break;
            case MutationKind.ZipSwapData:
                if (items.Count < 2)
                {
                    return null;
                }

                var other = (at + 1 + rng.Below(items.Count - 1)) % items.Count;
                (items[at], items[other]) = (items[at] with { Data = items[other].Data }, items[other] with { Data = items[at].Data });
                break;
            case MutationKind.ZipFloodEntries:
                var count = DocxLimits.Default.MaxEntries - items.Count + rng.Below(2);
                for (var i = 0; i < count; i++)
                {
                    items.Add(new ZipItem("flood/f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".bin", []));
                }

                break;
            default:
                return null;
        }

        return Write(items);
    }

    private static string NewName(List<ZipItem> items, int at, Rng rng)
    {
        var name = items[at].Name;
        return rng.Below(7) switch
        {
            0 => name.ToUpperInvariant(),
            1 => "../" + name,
            2 => name.Replace('/', '\\'),
            3 => "/" + name,
            4 => items[rng.Below(items.Count)].Name,
            5 => name + "x",
            _ => "./" + name,
        };
    }

    private static byte[]? DeclaredSize(byte[] bytes, Rng rng)
    {
        var entries = CentralEntries(bytes);
        if (entries.Count == 0)
        {
            return null;
        }

        var entry = entries[rng.Below(entries.Count)];
        uint[] values = [0, 1, uint.MaxValue];
        var value = values[rng.Below(values.Length)];
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(entry.Header + 24), value);
        if (rng.Chance(50) && entry.Local >= 0 && entry.Local + 26 <= copy.Length && BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(entry.Local)) == LocalSignature)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(entry.Local + 22), value);
        }

        return copy;
    }

    private static byte[]? SecondEnd(byte[] bytes, Rng rng)
    {
        var end = FindEnd(bytes);
        if (end < 0)
        {
            return null;
        }

        var record = bytes.AsSpan(end).ToArray();
        if (rng.Chance(50) && record.Length >= 20)
        {
            // A second record that points somewhere else.
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(16), (uint)rng.Below(bytes.Length));
        }

        var result = new byte[bytes.Length + record.Length];
        bytes.CopyTo(result, 0);
        record.CopyTo(result, bytes.Length);
        return result;
    }

    private static int FindEnd(byte[] bytes)
    {
        var from = bytes.Length - 22;
        var lowest = Math.Max(0, bytes.Length - 22 - 65535);
        for (var i = from; i >= lowest; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)) == EndSignature)
            {
                return i;
            }
        }

        return -1;
    }

    private static List<(int Header, int Local)> CentralEntries(byte[] bytes)
    {
        var result = new List<(int, int)>();
        var end = FindEnd(bytes);
        if (end < 0)
        {
            return result;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 10));
        long position = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 16));
        for (var i = 0; i < count && position + 46 <= bytes.Length; i++)
        {
            var header = (int)position;
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header)) != CentralSignature)
            {
                break;
            }

            var local = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header + 42));
            result.Add((header, local > int.MaxValue ? -1 : (int)local));
            position += 46 + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 28)) + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 30)) + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 32));
        }

        return result;
    }
}
