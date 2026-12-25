using System.Buffers.Binary;
using System.Text;
using Raffica.Sheets.Documents;
using Xunit;

namespace Raffica.SheetsApp.Tests.Documents;

public sealed class FileSnifferTests
{
    private static FileContent Of(byte[] file, string extension = ".csv")
    {
        using var stream = new MemoryStream(file, writable: false);
        return FileSniffer.Of(stream, extension);
    }

    [Fact]
    public void TheContentDecidesAndNotTheName()
    {
        foreach (var extension in new[] { ".csv", ".xlsx", ".XLSM", "" })
        {
            Assert.Equal(FileContent.Workbook, Of(SampleFiles.Workbook(3), extension));
            Assert.Equal(FileContent.OpenDocument, Of(SampleFiles.OpenDocument, extension));
            Assert.Equal(FileContent.BinaryWorkbook, Of(SampleFiles.BinaryWorkbook, extension));
            Assert.Equal(FileContent.OldWorkbook, Of(SampleFiles.OldWorkbook, extension));
            Assert.Equal(FileContent.EncryptedWorkbook, Of(SampleFiles.Encrypted(), extension));
        }
    }

    // Nothing else can be a workbook, so who calls it one is told that it is none.
    [Fact]
    public void WhatIsNoPackageIsTextUnlessItIsCalledAWorkbook()
    {
        foreach (var file in new[] { [], "a,b\n"u8.ToArray(), [0, 1, 2] })
        {
            Assert.Equal(FileContent.Text, Of(file));
            Assert.Equal(FileContent.Text, Of(file, ".xls"));
            Assert.Equal(FileContent.Workbook, Of(file, ".xlsx"));
            Assert.Equal(FileContent.Workbook, Of(file, ".XLSM"));
        }
    }

    // PK is what the column of a primary key is often called.
    [Fact]
    public void ATextThatBeginsLikeAPackageIsText() => Assert.Equal(FileContent.Text, Of("PK;Name\n1;a\n"u8.ToArray()));

    [Fact]
    public void ThePackageOfAnotherFormatIsLeftToTheReader()
    {
        Assert.Equal(FileContent.Workbook, Of(SampleFiles.Zip(("mimetype", "application/epub+zip"))));
        Assert.Equal(FileContent.Workbook, Of(SampleFiles.Zip(("a.xml", "x"), ("mimetype", "application/vnd.oasis.opendocument.spreadsheet"))));
        Assert.Equal(FileContent.Workbook, Of(SampleFiles.Zip(("xl/workbook.bin.xml", "x"))));
        Assert.Equal(FileContent.Workbook, Of(SampleFiles.Zip()));
    }

    [Theory]
    [InlineData(9, 2)]
    [InlineData(12, 2)]
    [InlineData(9, 126)]

    // The table of this sector is one of those the header has no room for.
    [InlineData(9, 14_000)]
    public void TheEncryptedPackageIsFoundWhereverTheDirectoryIs(int sectorShift, int directoryAt) =>
        Assert.Equal(FileContent.EncryptedWorkbook, Of(SampleFiles.Encrypted(sectorShift, directoryAt)));

    [Fact]
    public void TheNameOfTheEntryIsTakenByItsLength()
    {
        Assert.Equal(FileContent.OldWorkbook, Of(SampleFiles.Ole(9, 2, "Root Entry", "EncryptedPackage2")));
        var file = SampleFiles.Ole(9, 2, "EncryptedPackage");
        foreach (var length in new ushort[] { 0, 33, 65, ushort.MaxValue })
        {
            var changed = file.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(changed.AsSpan((3 * 512) + 64), length);
            Assert.Equal(FileContent.OldWorkbook, Of(changed));
        }
    }

    // A chain of sectors that goes round in a circle.
    [Fact]
    public void ADirectoryWithoutAnEndIsGivenUp()
    {
        var file = SampleFiles.Ole(9, 2, "Root Entry");
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan((2 * 512) + 8), 2);
        Assert.Equal(FileContent.OldWorkbook, Of(file));
    }

    [Fact]
    public void AShortOrBrokenFileIsNeverAnException()
    {
        var random = new Random(4242);
        foreach (var file in new[] { SampleFiles.Workbook(3), SampleFiles.OpenDocument, SampleFiles.BinaryWorkbook, SampleFiles.OldWorkbook, SampleFiles.Encrypted() })
        {
            for (var length = 0; length <= file.Length; length += length < 700 ? 1 : 61)
            {
                _ = Of(file[..length]);
            }

            for (var i = 0; i < 2_000; i++)
            {
                var changed = file.ToArray();
                for (var n = random.Next(1, 5); n > 0; n--)
                {
                    changed[random.Next(4, i % 2 == 0 ? Math.Min(512, changed.Length) : changed.Length)] = i % 3 == 0 ? (byte)0xFF : (byte)random.Next(256);
                }

                _ = Of(changed);
            }
        }
    }

    [Fact]
    public void OnlyAPartOfALargeFileIsRead()
    {
        using var file = new CountingStream(new MemoryStream([.. "PK\u0003\u0004"u8, .. new byte[64 * 1024 * 1024]]));
        Assert.Equal(FileContent.Workbook, FileSniffer.Of(file, ".xlsx"));
        Assert.InRange(file.BytesRead, 4, 1024 * 1024);

        using var text = new CountingStream(new MemoryStream(Encoding.UTF8.GetBytes(new string('a', 1_000_000))));
        Assert.Equal(FileContent.Text, FileSniffer.Of(text, ".csv"));
        Assert.InRange(text.BytesRead, 4, 1024);
    }

    // Another program can cut the file off at any moment.
    [Fact]
    public void AFileThatGetsShorterIsNeverAnException()
    {
        foreach (var file in new[] { SampleFiles.Workbook(3), SampleFiles.Encrypted() })
        {
            for (var asked = 1; asked < 8; asked++)
            {
                using var stream = new CountingStream(new MemoryStream(file)) { ShrinksAfter = asked };
                _ = FileSniffer.Of(stream, ".xlsx");
            }
        }
    }

    private sealed class CountingStream(Stream inner) : Stream
    {
        private int _asked;

        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        /// <summary>The file is empty after its length was asked for so many times.</summary>
        public int ShrinksAfter { get; init; } = int.MaxValue;

        public override long Length
        {
            get
            {
                var length = inner.Length;
                if (++_asked == ShrinksAfter)
                {
                    inner.SetLength(0);
                }

                return length;
            }
        }

        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        // In small pieces, as a file on a network may come.
        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer[..Math.Min(buffer.Length, 100)]);
            BytesRead += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void Flush() => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
