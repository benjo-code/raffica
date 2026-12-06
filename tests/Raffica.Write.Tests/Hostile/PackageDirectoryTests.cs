using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Raffica.Write.Docx;
using Xunit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// The hand-parsed end of a zip (end-of-directory record, zip64 locator and record, zip64 extra fields) of <see cref="PackageScan"/>, built byte by byte. A mismatch with the way
/// .NET reads the same bytes is the classic way to hide an entry, so each case is a typed refusal or an agreement with <see cref="ZipArchive"/>, never an accidental exception.
/// </summary>
public sealed class PackageDirectoryTests
{
    private const uint Max32 = uint.MaxValue;

    private static DocxLimits Limits => DocxLimits.Default;

    private static byte[] Entry(string name, uint compressed, uint inflated, byte[]? extra = null)
    {
        extra ??= [];
        var name8 = Encoding.UTF8.GetBytes(name);
        var bytes = new byte[46 + name8.Length + extra.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x02014b50);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 45);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 45);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24), inflated);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28), (ushort)name8.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(30), (ushort)extra.Length);
        name8.CopyTo(bytes, 46);
        extra.CopyTo(bytes, 46 + name8.Length);
        return bytes;
    }

    private static byte[] Zip64Extra(params ulong[] values)
    {
        var bytes = new byte[4 + (values.Length * 8)];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), (ushort)(values.Length * 8));
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(4 + (i * 8)), values[i]);
        }

        return bytes;
    }

    private static byte[] End(uint directoryOffset, ushort count = 1, byte[]? comment = null)
    {
        comment ??= [];
        var bytes = new byte[22 + comment.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), count);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), count);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), directoryOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20), (ushort)comment.Length);
        comment.CopyTo(bytes, 22);
        return bytes;
    }

    // The zip64 end record (56 bytes) and its locator (20 bytes) that name the directory at directoryOffset.
    private static byte[] Zip64End(ulong recordOffset, ulong directoryOffset)
    {
        var record = new byte[56];
        BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(4), 44);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(48), directoryOffset);
        return record.Concat(Locator(recordOffset)).ToArray();
    }

    private static byte[] Locator(ulong recordOffset)
    {
        var locator = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(locator, 0x07064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(locator.AsSpan(8), recordOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(locator.AsSpan(16), 1);
        return locator;
    }

    private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static T Refused<T>(byte[] package)
        where T : Exception => Assert.Throws<T>(() => PackageScan.Check(package, Limits));

    [Fact]
    public void AZip64EntryWithAnExtraFieldOverThePartLimitIsRefusedByName()
    {
        var entry = Entry("word/big.bin", compressed: 10, inflated: Max32, Zip64Extra(300UL * 1024 * 1024));
        var ex = Refused<DocxLimitException>(Join(entry, End(0)));
        Assert.Equal(DocxLimitKind.PartSize, ex.Kind);
        Assert.Equal("/word/big.bin", ex.PartName);
    }

    [Fact]
    public void AFullZip64EndRecordAndLocatorLeadToTheSameEntries()
    {
        var entry = Entry("word/big.bin", compressed: 100, inflated: Max32, Zip64Extra(300UL * 1024 * 1024));
        var package = Join(entry, Zip64End(recordOffset: (ulong)entry.Length, directoryOffset: 0), End(Max32));
        Assert.Equal(DocxLimitKind.PartSize, Refused<DocxLimitException>(package).Kind);

        // The same layout with small sizes is accepted.
        var small = Entry("word/small.bin", compressed: 100, inflated: Max32, Zip64Extra(5000));
        PackageScan.Check(Join(small, Zip64End((ulong)small.Length, 0), End(Max32)), Limits);
    }

    [Fact]
    public void AZip64CompressedSizeNearTheTopOfTheRangeIsMalformedAndNeverWrapsTheRatio()
    {
        // 1000 * ulong.MaxValue wraps to a huge number in 64 bits, which once let a bomb pass the ratio check; a compressed size larger than the file is malformed.
        var entry = Entry("word/document.xml", compressed: Max32, inflated: 200 * 1024 * 1024, Zip64Extra(ulong.MaxValue));
        var package = Join(entry, End(0));
        Refused<DocxFormatException>(package);

        var both = Entry("word/document.xml", compressed: Max32, inflated: Max32, Zip64Extra(200UL * 1024 * 1024, ulong.MaxValue - 1));
        Refused<DocxFormatException>(Join(both, End(0)));
    }

    [Fact]
    public void ACompressedSizeLargerThanTheFileIsMalformed()
    {
        var entry = Entry("word/document.xml", compressed: 5_000_000, inflated: 5_000_001);
        Refused<DocxFormatException>(Join(entry, End(0)));
        PackageScan.Check(Join(Entry("word/document.xml", compressed: 20, inflated: 21), End(0)), Limits);
    }

    [Fact]
    public void AZip64FlagWithoutAUsableExtraFieldIsMalformed()
    {
        Refused<DocxFormatException>(Join(Entry("a.bin", 10, Max32), End(0)));
        Refused<DocxFormatException>(Join(Entry("a.bin", 10, Max32, Zip64Extra()), End(0)));
        var cut = Zip64Extra(5000);
        cut[2] = 200; // the field says it is longer than the extra data
        Refused<DocxFormatException>(Join(Entry("a.bin", 10, Max32, cut), End(0)));
    }

    [Fact]
    public void ATruncatedEndRecordIsMalformed()
    {
        var entry = Entry("word/a.xml", 10, 10);
        var package = Join(entry, End(0));
        Refused<DocxFormatException>(package[..^1]);
        Refused<DocxFormatException>(package[..^10]);
        Refused<DocxFormatException>(package[..entry.Length]);
        Refused<DocxFormatException>([]);
        Refused<DocxFormatException>(new byte[21]);
        Refused<DocxFormatException>(new byte[22]);
    }

    [Fact]
    public void AnEndRecordTooShortForItsZip64LocatorIsMalformed()
    {
        Refused<DocxFormatException>(End(Max32));

        // The locator is in place but names a record outside the file, or one that is no record, or one too short to hold its fields.
        Refused<DocxFormatException>(Join(Locator(ulong.MaxValue), End(Max32)));
        Refused<DocxFormatException>(Join(Locator(1_000_000), End(Max32)));
        Refused<DocxFormatException>(Join(new byte[56], Locator(0), End(Max32)));
        Refused<DocxFormatException>(Join(Entry("a.bin", 10, 10), Locator(0), End(Max32)));
    }

    [Fact]
    public void AZip64RecordCutShortByTheLocatorIsMalformed()
    {
        // The record signature is at 0 and the locator starts at 4, so the 56 bytes the record needs run past the end of the file.
        var record = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06064b50);
        var package = Join(record, Locator(0), End(Max32));
        Assert.True(package.Length < 56);
        Refused<DocxFormatException>(package);
    }

    [Fact]
    public void ADirectoryOffsetOutsideTheFileIsMalformed()
    {
        Refused<DocxFormatException>(Join(Entry("a.bin", 10, 10), End(1_000_000)));
        Refused<DocxFormatException>(Join(Entry("a.bin", 10, 10), Zip64End(46 + 5, ulong.MaxValue), End(Max32)));
    }

    [Fact]
    public void AnEndRecordCopiedIntoTheCommentIsReadAsDotNetReadsIt()
    {
        // A real package whose end record carries a comment; the comment holds a forged directory (one entry of 300 MiB) and a forged end record that points at it.
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = zip.CreateEntry("word/document.xml").Open();
            stream.Write("<w:document/>"u8);
        }

        var real = memory.ToArray();
        var forgedEntry = Entry("word/forged.bin", 10, 300 * 1024 * 1024);
        var forged = Join(forgedEntry, End((uint)real.Length)); // the forged directory starts right after the real end record
        var package = Join(real, forged);
        BinaryPrimitives.WriteUInt16LittleEndian(package.AsSpan(real.Length - 2), (ushort)forged.Length);

        // What .NET sees (or that it refuses the file) and what the scan sees must be the same.
        var dotNetSeesForged = false;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            dotNetSeesForged = archive.Entries.Any(e => e.Length > Limits.MaxPartBytes);
        }
        catch (InvalidDataException)
        {
            dotNetSeesForged = true;
        }

        var scanRefused = false;
        try
        {
            PackageScan.Check(package, Limits);
        }
        catch (Exception ex) when (ex is DocxLimitException or DocxFormatException)
        {
            scanRefused = true;
        }

        Assert.Equal(dotNetSeesForged, scanRefused);
    }
}
