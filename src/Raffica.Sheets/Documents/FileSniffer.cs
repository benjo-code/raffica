using System.Buffers.Binary;
using System.Text;

namespace Raffica.Sheets.Documents;

internal enum FileContent
{
    Workbook,
    Text,
    OldWorkbook,
    EncryptedWorkbook,
    BinaryWorkbook,
    OpenDocument,
}

/// <summary>
/// Tells from a few bytes what a file is. It judges only what the readers cannot name themselves: whether a package is sound is found out when it is opened.
/// Every place and count in the file is taken for a guess, so a broken or hostile file costs a limited number of bytes and is never an exception.
/// </summary>
internal static class FileSniffer
{
    private const int MaxNameBytes = 64;
    private const int MaxTailBytes = 64 * 1024;
    private const int MaxListBytes = 512 * 1024;
    private const int MaxChain = 64;

    /// <summary>What the content is, whatever the name says. The name counts only for a file that is no package: called .xlsx or .xlsm it is a workbook, which no reader will find sound.</summary>
    /// <param name="file">A stream that can seek; its position afterwards is undefined.</param>
    public static FileContent Of(Stream file, string extension)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(extension);
        var head = Read(file, 0, 512);

        // The letters alone are no package: a column of keys is often called PK.
        if (head is [(byte)'P', (byte)'K', 3, 4, ..] or [(byte)'P', (byte)'K', 5, 6, ..] or [(byte)'P', (byte)'K', 7, 8, ..])
        {
            return IsOpenDocument(head) ? FileContent.OpenDocument : HasBinaryWorkbook(file) ? FileContent.BinaryWorkbook : FileContent.Workbook;
        }

        if (head is [0xD0, 0xCF, 0x11, 0xE0, ..])
        {
            return HasEncryptedPackage(file, head) ? FileContent.EncryptedWorkbook : FileContent.OldWorkbook;
        }

        return extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) || extension.Equals(".xlsm", StringComparison.OrdinalIgnoreCase) ? FileContent.Workbook : FileContent.Text;
    }

    // An OpenDocument file begins with an entry that holds nothing but its type, not compressed.
    private static bool IsOpenDocument(ReadOnlySpan<byte> head)
    {
        if (head.Length < 30)
        {
            return false;
        }

        var name = Slice(head, 30, BinaryPrimitives.ReadUInt16LittleEndian(head[26..]));
        var content = Slice(head, 30L + name.Length + BinaryPrimitives.ReadUInt16LittleEndian(head[28..]), head.Length);
        return name.SequenceEqual("mimetype"u8) && content.StartsWith("application/vnd.oasis.opendocument"u8);
    }

    private static bool HasBinaryWorkbook(Stream file)
    {
        // The end of the file says where the list of the entries is. Behind it stands a comment at most.
        var tail = Read(file, Math.Max(0, file.Length - MaxTailBytes - 22), MaxTailBytes + 22);
        var end = tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        if (end < 0 || tail.Length - end < 22)
        {
            return false;
        }

        var size = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 12));
        ReadOnlySpan<byte> list = Read(file, BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16)), (int)Math.Min(size, MaxListBytes));
        while (list.Length >= 46 && list.StartsWith("PK\u0001\u0002"u8))
        {
            var name = BinaryPrimitives.ReadUInt16LittleEndian(list[28..]);
            if (Ascii.EqualsIgnoreCase(Slice(list, 46, name), "xl/workbook.bin"u8))
            {
                return true;
            }

            list = Slice(list, 46L + name + BinaryPrimitives.ReadUInt16LittleEndian(list[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(list[32..]), list.Length);
        }

        return false;
    }

    // [MS-CFB]: the directory is a chain of sectors, and Excel puts the entry behind those of its first sector.
    private static bool HasEncryptedPackage(Stream file, byte[] header)
    {
        if (header.Length < 512)
        {
            return false;
        }

        int shift = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(0x1E));
        if (shift is not (9 or 12))
        {
            return false;
        }

        var sector = UInt32At(header, 0x30);
        for (var i = 0; i < MaxChain && sector is { } current; i++)
        {
            var entries = ReadSector(file, current, shift);
            for (var at = 0; at + 128 <= entries.Length; at += 128)
            {
                // The length is in bytes and counts the zero at the end.
                var length = BinaryPrimitives.ReadUInt16LittleEndian(entries.AsSpan(at + MaxNameBytes));
                if (length is > 2 and <= MaxNameBytes && Encoding.Unicode.GetString(entries, at, length - 2) == "EncryptedPackage")
                {
                    return true;
                }
            }

            sector = NextSector(file, header, current, shift);
        }

        return false;
    }

    /// <summary>The sector behind another one in its chain. The end of a chain is a number no sector has.</summary>
    private static uint? NextSector(Stream file, byte[] header, uint sector, int shift)
    {
        var perTable = 1u << (shift - 2);
        return TableOf(file, header, sector / perTable, shift) is { } table ? UInt32At(ReadSector(file, table, shift), (int)(sector % perTable) * 4) : null;
    }

    /// <summary>The place of a table of the chains: the header names the first 109, a chain of lists the others.</summary>
    private static uint? TableOf(Stream file, byte[] header, uint index, int shift)
    {
        if (index < 109)
        {
            return UInt32At(header, 0x4C + ((int)index * 4));
        }

        var perList = (1u << (shift - 2)) - 1;
        var list = UInt32At(header, 0x44);
        for (index -= 109; index >= perList && list is { } passed; index -= perList)
        {
            // Further lists only exist in files of many gigabytes.
            if (index / perList > MaxChain)
            {
                return null;
            }

            list = UInt32At(ReadSector(file, passed, shift), (int)perList * 4);
        }

        return list is { } last ? UInt32At(ReadSector(file, last, shift), (int)index * 4) : null;
    }

    private static uint? UInt32At(byte[] bytes, int at) => at + 4 <= bytes.Length ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) : null;

    private static byte[] ReadSector(Stream file, uint sector, int shift) => Read(file, (sector + 1L) << shift, 1 << shift);

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> bytes, long at, int length) =>
        at >= bytes.Length ? [] : bytes.Slice((int)at, Math.Min(length, bytes.Length - (int)at));

    /// <summary>The bytes at a place, as far as the file has them.</summary>
    private static byte[] Read(Stream file, long at, int length)
    {
        // Asked once: another program may cut the file off in the meantime.
        var there = file.Length - at;
        if (there <= 0)
        {
            return [];
        }

        file.Position = at;
        var bytes = new byte[Math.Min(length, there)];
        var read = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        return read == bytes.Length ? bytes : bytes[..read];
    }
}
