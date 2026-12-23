using System.Buffers.Binary;
using System.Text;

namespace Raffica.Sheets.Tests.Support;

/// <summary>Changes the records of a zip as a hostile file would. It expects the plain zips of <see cref="XlsxBuilder"/>: no comment and no zip64.</summary>
internal static class ZipPatch
{
    public const int Method = 10;
    public const int CompressedSize = 20;
    public const int Size = 24;
    public const int DiskStart = 34;
    public const int LocalOffset = 42;

    private const int EndLength = 22;

    /// <summary>The offset of the central directory header of an entry.</summary>
    public static int Header(byte[] zip, string name)
    {
        var position = (int)U32(zip, zip.Length - EndLength + 16);
        while (true)
        {
            var nameLength = U16(zip, position + 28);
            if (Encoding.UTF8.GetString(zip, position + 46, nameLength) == name)
            {
                return position;
            }

            position += 46 + nameLength + U16(zip, position + 30) + U16(zip, position + 32);
        }
    }

    public static uint U32(byte[] zip, int at) => BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(at));

    public static ushort U16(byte[] zip, int at) => BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(at));

    public static void Set32(byte[] zip, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(at), value);

    public static void Set16(byte[] zip, int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(at), value);

    /// <summary>A field of the end record.</summary>
    public static int End(byte[] zip, int field) => zip.Length - EndLength + field;

    /// <summary>Where the compressed bytes of an entry start and how many they are.</summary>
    public static (int Start, int Length) Data(byte[] zip, string name)
    {
        var header = Header(zip, name);
        var local = (int)U32(zip, header + LocalOffset);
        return (local + 30 + U16(zip, local + 26) + U16(zip, local + 28), (int)U32(zip, header + CompressedSize));
    }

    /// <summary>Gives the central header of an entry an extra field (it had none).</summary>
    public static byte[] WithExtra(byte[] zip, string name, byte[] extra)
    {
        var header = Header(zip, name);
        var at = header + 46 + U16(zip, header + 28);
        byte[] result = [.. zip[..at], .. extra, .. zip[at..]];
        Set16(result, header + 30, (ushort)extra.Length);
        Set32(result, End(result, 12), U32(result, End(result, 12)) + (uint)extra.Length);
        return result;
    }

    /// <summary>
    /// The end record names disk 0xFFFF, no entry and a directory where none starts, while a zip64 end record in front of it names the real one.
    /// </summary>
    public static byte[] HideBehindZip64(byte[] zip)
    {
        var end = zip.Length - EndLength;
        var record = new byte[56];
        Set32(record, 0, 0x06064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(4), 44);
        Set16(record, 12, 45);
        Set16(record, 14, 45);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(24), U16(zip, end + 10));
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(32), U16(zip, end + 10));
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(40), U32(zip, end + 12));
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(48), U32(zip, end + 16));
        var locator = new byte[20];
        Set32(locator, 0, 0x07064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(locator.AsSpan(8), (ulong)end);
        Set32(locator, 16, 1);
        var tail = zip[end..];
        Set16(tail, 4, 0xFFFF);
        Set16(tail, 6, 0xFFFF);
        Set16(tail, 8, 0);
        Set16(tail, 10, 0);
        Set32(tail, 16, 0);
        return [.. zip[..end], .. record, .. locator, .. tail];
    }
}
