using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.Sheets.Xlsx.Reading;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What other threads read while the sheet is read: parts over a megabyte, and the shared strings behind the first ones.</summary>
public sealed class ReadAheadTests : IDisposable
{
    private const int Rows = 30_000;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static string Text(int row) => "text number " + row.ToString(CultureInfo.InvariantCulture);

    // Both parts are longer than what is read directly.
    private static XlsxBuilder Large(int rows = Rows, string last = "") => new XlsxBuilder()
        .SharedStrings([.. Enumerable.Range(0, rows).Select(Text)])
        .Sheet(string.Concat(Enumerable.Range(0, rows).Select(i => $"<row r=\"{i + 1}\"><c r=\"A{i + 1}\" t=\"s\"><v>{i}</v></c><c r=\"B{i + 1}\"><v>{i}</v></c></row>")) + last)
        .Sheet("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>5</v></c></row>");

    private static void AssertRows(Workbook workbook)
    {
        var cells = workbook.Sheets[0].Cells;
        Assert.Equal(Rows, cells.RowCount);
        for (var row = 0; row < Rows; row++)
        {
            Assert.Equal((Text(row), CellValue.Num(row)), (cells.Get(row, 0).Text, cells.Get(row, 1)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(PartStream.DirectBytes)]
    [InlineData(PartStream.DirectBytes + 1)]
    [InlineData(PartStream.DirectBytes + PartStream.BufferBytes)]
    [InlineData(PartStream.DirectBytes + (5 * PartStream.BufferBytes) + 17)]
    public void APartReadAheadIsThePart(int length)
    {
        var content = new byte[length];
        new Random(4242).NextBytes(content);
        using var part = new PartStream(new MemoryStream(content), new Lock(), readsAhead: true);
        using var read = new MemoryStream();
        part.CopyTo(read, 4099);
        Assert.Equal(SHA256.HashData(content), SHA256.HashData(read.ToArray()));
        Assert.Equal(0, part.Read(new byte[10]));
    }

    [Fact]
    public void AFailureAheadReachesTheReaderEachTime()
    {
        using var part = new PartStream(new BrokenStream(PartStream.DirectBytes + PartStream.BufferBytes), new Lock(), readsAhead: true);
        part.ReadExactly(new byte[PartStream.DirectBytes]);
        var buffer = new byte[2 * PartStream.BufferBytes];
        Assert.Throws<InvalidDataException>(() => part.ReadExactly(buffer));
        Assert.Throws<InvalidDataException>(() => part.ReadExactly(buffer));
    }

    [Fact]
    public void ALargeSheetAndItsStringsAreReadWhole()
    {
        using var file = XlsxFile.Open(Large().Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        AssertRows(file.Workbook);
        Assert.Equal(Text(5), file.Workbook.Sheets[1].Cells.Get(0, 0).Text);
    }

    [Fact]
    public void AnotherSheetIsReadWhileALargeOneIsHalfRead()
    {
        using var file = XlsxFile.Open(Large().Build());
        file.ReadRows(file.Workbook.Sheets[0], 20_000, TestContext.Current.CancellationToken);
        file.ReadSheet(file.Workbook.Sheets[1], TestContext.Current.CancellationToken);
        Assert.Equal(Text(5), file.Workbook.Sheets[1].Cells.Get(0, 0).Text);

        // Entries that were read ahead are not in the pool before a cell needs them.
        Assert.Equal(20_000, file.Workbook.Strings.Count);

        file.ReadAll(TestContext.Current.CancellationToken);
        AssertRows(file.Workbook);
    }

    [Fact]
    public async Task ASaveOfAHalfReadFileIsWhole()
    {
        var target = Path.Combine(_folder.Path, "saved.xlsx");
        using (var file = XlsxFile.Open(Large().Build()))
        {
            file.ReadRows(file.Workbook.Sheets[0], 20_000, TestContext.Current.CancellationToken);
            await file.SaveAsync(target, null, TestContext.Current.CancellationToken);
            file.ReadAll(TestContext.Current.CancellationToken);
            AssertRows(file.Workbook);
        }

        using var saved = XlsxFile.Open(target);
        saved.ReadAll(TestContext.Current.CancellationToken);
        AssertRows(saved.Workbook);
    }

    [Fact]
    public void AFileMayBeClosedWhileOthersReadAhead()
    {
        var bytes = Large().Build();
        for (var rows = 10_000; rows < Rows; rows += 1_000)
        {
            using var file = XlsxFile.Open(bytes);
            file.ReadRows(file.Workbook.Sheets[0], rows, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void BrokenXmlBehindTheFirstMegabyteIsRefused()
    {
        using var file = XlsxFile.Open(Large(last: "<row></wrong>").Build());
        file.ReadRows(file.Workbook.Sheets[0], 101, TestContext.Current.CancellationToken);
        Assert.Throws<XlsxFormatException>(() => file.ReadAll(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ALimitOfTheSharedStringsHoldsForBatchesAndIsRefusedEachTime()
    {
        const int Max = SharedStrings.BatchSize * 3;
        var bytes = Large(Max + 1).Build();
        using var file = XlsxFile.Open(bytes, XlsxLimits.Default with { MaxSharedStrings = Max });
        var sheet = file.Workbook.Sheets[0];

        // The entries before the limit are given, the limit comes with the first cell behind it.
        file.ReadRows(sheet, Max, TestContext.Current.CancellationToken);
        Assert.Equal(Max, file.Workbook.Strings.Count);
        Assert.Equal(XlsxLimitKind.SharedStrings, Assert.Throws<XlsxLimitException>(() => file.ReadSheet(sheet, TestContext.Current.CancellationToken)).Kind);
        Assert.Equal(XlsxLimitKind.SharedStrings, Assert.Throws<XlsxLimitException>(() => file.ReadAll(TestContext.Current.CancellationToken)).Kind);

        using var fits = XlsxFile.Open(bytes, XlsxLimits.Default with { MaxSharedStrings = Max + 1 });
        fits.ReadAll(TestContext.Current.CancellationToken);
        Assert.True(fits.IsComplete);
    }

    [Theory]
    [InlineData(FileImage.PieceBytes)]
    [InlineData(FileImage.PieceBytes + 1)]
    [InlineData((2 * FileImage.PieceBytes) + 1)]
    [InlineData(17_000_000)]
    public void AFileOfManyPiecesIsReadAsItIs(int length)
    {
        // A part of noise brings the file to the length.
        var noise = Noise(length);
        XlsxBuilder With(int size) => new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>").Part("xl/noise.bin", noise[..size], "application/octet-stream");
        var size = length;
        var bytes = With(size).Build();
        for (var i = 0; i < 5 && bytes.Length != length; i++)
        {
            size -= bytes.Length - length;
            bytes = With(size).Build();
        }

        Assert.Equal(length, bytes.Length);
        var path = Path.Combine(_folder.Path, "noise.xlsx");
        File.WriteAllBytes(path, bytes);

        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        Assert.Equal(CellValue.Num(7), file.Workbook.Sheets[0].Cells.Get(0, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2 * FileImage.PieceBytes)]
    [InlineData((3 * FileImage.PieceBytes) + 5)]
    public void AnImageIsTheFileAndClosesIt(int length)
    {
        var content = Noise(length);
        var path = Path.Combine(_folder.Path, "image.bin");
        File.WriteAllBytes(path, content);

        using var image = FileImage.Read(path);
        using (var stream = image.OpenStream())
        {
            stream.Seek(-(length / 3), SeekOrigin.End);
            var tail = new byte[length / 3];
            stream.ReadExactly(tail);
            Assert.True(content.AsSpan(length - tail.Length).SequenceEqual(tail));
            Assert.Equal(-1, stream.ReadByte());
        }

        Assert.True(content.AsSpan().SequenceEqual(image.All().Span));

        // Nobody else has it open now.
        using var alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void ManyMayNeedTheSamePiecesAtOnce()
    {
        var content = Noise((9 * FileImage.PieceBytes) + 3);
        var path = Path.Combine(_folder.Path, "image.bin");
        File.WriteAllBytes(path, content);
        using var image = FileImage.Read(path);
        Parallel.For(0, 64, i =>
        {
            var start = (int)((long)content.Length * (63 - i) / 64);
            var part = new byte[Math.Min(FileImage.PieceBytes, content.Length - start)];
            using var stream = image.OpenStream();
            stream.Position = start;
            stream.ReadExactly(part);
            Assert.True(content.AsSpan(start, part.Length).SequenceEqual(part));
        });
    }

    [Fact]
    public void AnImageThatIsGivenUpClosesItsFile()
    {
        var path = Path.Combine(_folder.Path, "image.bin");
        File.WriteAllBytes(path, Noise(10 * FileImage.PieceBytes));
        for (var i = 0; i < 20; i++)
        {
            FileImage.Read(path).Dispose();
            using var alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70_000)]
    public void TheScanAsksForEveryByteItLooksAt(int shift)
    {
        // The directory is larger than the end of the file that is read first.
        var builder = new XlsxBuilder().Sheet();
        for (var i = 0; i < 3_000; i++)
        {
            builder.Part($"xl/a/{i:000000}-{new string('n', 60)}.bin", [1, 2, 3], "application/octet-stream");
        }

        byte[] file = [.. new byte[shift], .. builder.Build()];
        var asked = new byte[file.Length];
        var answer = Record.Exception(() => PackageScan.Check(file, XlsxLimits.Default, (start, count) => file.AsSpan(start, Math.Min(count, file.Length - start)).CopyTo(asked.AsSpan(start))));

        Assert.False(asked.AsSpan().SequenceEqual(file));
        Assert.Equal(answer?.GetType(), Record.Exception(() => PackageScan.Check(asked, XlsxLimits.Default))?.GetType());
        Assert.Equal(shift > 0, answer is not null);
    }

    private static byte[] Noise(int length)
    {
        var noise = new byte[length];
        new Random(1).NextBytes(noise);
        return noise;
    }

    private sealed class BrokenStream(int good) : MemoryStream(new byte[good + 1])
    {
        public override int Read(Span<byte> buffer) =>
            Position >= good ? throw new InvalidDataException("broken") : base.Read(buffer[..(int)Math.Min(buffer.Length, good - Position)]);
    }
}
