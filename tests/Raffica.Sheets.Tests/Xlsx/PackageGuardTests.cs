using System.Text;
using System.Xml;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>Crafted files that try to get past the package scan and the limited reader.</summary>
public sealed class PackageGuardTests
{
    private const string WorkbookPart = "xl/workbook.xml";
    private const string SheetPartName = "xl/worksheets/sheet1.xml";

    private static byte[] Package() => new XlsxBuilder().Part("xl/a.bin", new byte[3000], "application/octet-stream").Build();

    private static void Open(byte[] file, XlsxLimits? limits = null) => PackageIndex.Open(file, limits ?? XlsxLimits.Default).Dispose();

    private static void Refused(byte[] file) => Assert.Throws<XlsxFormatException>(() => Open(file));

    private static XlsxLimitKind Limit(byte[] file) => Assert.Throws<XlsxLimitException>(() => Open(file)).Kind;

    private static byte[] Zip64Extra(params ulong[] values) =>
        [1, 0, (byte)(values.Length * 8), 0, .. values.SelectMany(BitConverter.GetBytes)];

    [Fact]
    public void ADirectoryHiddenBehindAZip64RecordIsRefused()
    {
        var file = ZipPatch.HideBehindZip64(Package());

        // The zip reader does read every entry of it, so a scan that walks nothing judges nothing.
        using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(file)))
        {
            Assert.NotEmpty(zip.Entries);
        }

        Assert.Throws<XlsxFormatException>(() => Open(file, XlsxLimits.Default with { MaxPartBytes = 100 }));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void ANonzeroDiskNumberIsRefused(int field)
    {
        var file = Package();
        ZipPatch.Set16(file, ZipPatch.End(file, field), 1);

        Refused(file);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void AnEntryCountThatDiffersFromTheDirectoryIsRefused(int difference)
    {
        var file = Package();
        var count = (ushort)(ZipPatch.U16(file, ZipPatch.End(file, 10)) + difference);
        ZipPatch.Set16(file, ZipPatch.End(file, 8), count);
        ZipPatch.Set16(file, ZipPatch.End(file, 10), count);

        Refused(file);
    }

    [Fact]
    public void AnEmptyDirectoryIsRefused()
    {
        byte[] file = [0x50, 0x4B, 0x05, 0x06, .. new byte[18]];

        Assert.Throws<XlsxFormatException>(() => PackageScan.Check(file, XlsxLimits.Default));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(12)]
    public void ACompressionMethodOtherThanStoredAndDeflateIsRefused(int method)
    {
        var file = Package();
        ZipPatch.Set16(file, ZipPatch.Header(file, "xl/a.bin") + ZipPatch.Method, (ushort)method);

        Refused(file);
    }

    [Fact]
    public void AStoredEntryThatDeclaresLessThanItHoldsIsRefused()
    {
        var file = Package();
        var header = ZipPatch.Header(file, "xl/a.bin");
        ZipPatch.Set16(file, header + ZipPatch.Method, 0);
        ZipPatch.Set32(file, header + ZipPatch.Size, 1);

        Refused(file);
    }

    [Fact]
    public void TwoEntriesOfOneLocalHeaderAreRefused()
    {
        var file = Package();
        var offset = ZipPatch.U32(file, ZipPatch.Header(file, "xl/a.bin") + ZipPatch.LocalOffset);
        ZipPatch.Set32(file, ZipPatch.Header(file, WorkbookPart) + ZipPatch.LocalOffset, offset);

        Refused(file);
    }

    [Fact]
    public void EntriesThatTogetherHoldMoreThanTheFileAreRefused()
    {
        var file = Package();
        ZipPatch.Set32(file, ZipPatch.Header(file, "xl/a.bin") + ZipPatch.CompressedSize, (uint)file.Length - 10);

        Refused(file);
    }

    [Fact]
    public void TheZipReaderStopsADeflatedPartAtItsDeclaredSize()
    {
        var file = Package();
        ZipPatch.Set32(file, ZipPatch.Header(file, "xl/a.bin") + ZipPatch.Size, 10);

        using var index = PackageIndex.Open(file, XlsxLimits.Default);
        using var part = index.OpenPart(new Uri("/xl/a.bin", UriKind.Relative));
        using var read = new MemoryStream();
        part.CopyTo(read);

        Assert.True(read.Length <= 10);
    }

    [Fact]
    public void AZip64FieldOfAnotherLengthThanTheWantedValuesIsRefused()
    {
        var file = Package();
        var header = ZipPatch.Header(file, "xl/a.bin");
        var size = ZipPatch.U32(file, header + ZipPatch.Size);
        ZipPatch.Set32(file, header + ZipPatch.Size, uint.MaxValue);

        Open(ZipPatch.WithExtra(file, "xl/a.bin", Zip64Extra(size)));
        Refused(ZipPatch.WithExtra(file, "xl/a.bin", Zip64Extra(1, size)));
    }

    [Theory]
    [InlineData("xl/worksheets/_rels/sheet1.xml.rels/[0].piece")]
    [InlineData("xl/worksheets/sheet9.xml/[0].PIECE")]
    [InlineData("xl/worksheets/sheet9.xml/[1].last.piece")]
    [InlineData("[Content_Types].xml/[0].last.piece")]
    public void AnInterleavedPartIsRefused(string name)
    {
        Assert.Equal(XlsxLimitKind.Names, Limit(new XlsxBuilder().Entry(name, [1]).Build()));
    }

    [Fact]
    public void ACorruptDeflatedPartIsAFormatError()
    {
        var file = new XlsxBuilder().Sheet(name: "a").Build();
        var (start, length) = ZipPatch.Data(file, SheetPartName);
        file.AsSpan(start, length).Fill(0xFF);
        using var index = PackageIndex.Open(file, XlsxLimits.Default);

        var error = Assert.Throws<XlsxFormatException>(() => index.CreateReader(index.Sheets[0].Part, new NameTable()).Dispose());

        Assert.Contains(SheetPartName, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStreamThatFailsAtTheStartIsDisposedAndAFormatError()
    {
        var part = new FailingStream();

        Assert.Throws<XlsxFormatException>(() => LimitedReader.CreateReader(part, "/p.xml", new NameTable(), XlsxLimits.Default));
        Assert.True(part.Disposed);
    }

    [Fact]
    public void ALongTextIsReadInChunks()
    {
        var text = string.Concat(Enumerable.Range(0, 5000).Select(i => (i % 10).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        using var reader = Reader($"<a>{text}</a>");
        reader.Read();
        reader.Read();

        Assert.True(reader.CanReadValueChunk);
        var chunk = new char[64];
        var read = new StringBuilder();
        int count;
        while ((count = reader.ReadValueChunk(chunk, 0, chunk.Length)) > 0)
        {
            read.Append(chunk, 0, count);
        }

        Assert.Equal(text, read.ToString());
    }

    [Fact]
    public void ABrokenTextReadInChunksIsAFormatError()
    {
        using var reader = Reader("<a>" + new string('x', 100_000) + "\u0001SECRET</a>");

        var error = Assert.Throws<XlsxFormatException>(() =>
        {
            var chunk = new char[64];
            reader.Read();
            reader.Read();
            while (reader.ReadValueChunk(chunk, 0, chunk.Length) > 0)
            {
            }
        });

        Assert.DoesNotContain("SECRET", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TwoSheetsOfOnePartInTwoSpellingsAreAFormatError()
    {
        var workbook = $"<workbook xmlns=\"{XlsxBuilder.Main}\" xmlns:r=\"{XlsxBuilder.Rel}\"><sheets><sheet name=\"a\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"b\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>";
        var file = new XlsxBuilder()
            .Part(WorkbookPart, workbook)
            .Relationship(WorkbookPart, XlsxBuilder.Rel + "/worksheet", "worksheets/SHEET1.xml")
            .Build();

        Refused(file);
    }

    [Theory]
    [InlineData("#f")]
    [InlineData("?q")]
    [InlineData(" ")]
    [InlineData("worksheets/SHEET1.xml")]
    [InlineData("styles.xml")]
    [InlineData("calcChain.")]
    public void ACalcChainTargetThatNamesNoPartOfItsOwnIsIgnored(string target)
    {
        // A save removes the chain, so it must never be the workbook or a part with something else in it.
        var file = new XlsxBuilder()
            .Relationship(WorkbookPart, XlsxBuilder.Rel + "/calcChain", target)
            .Styles($"<styleSheet xmlns=\"{XlsxBuilder.Main}\"/>")
            .Build();

        using var index = PackageIndex.Open(file, XlsxLimits.Default);

        Assert.Null(index.CalcChain);
    }

    private static XmlReader Reader(string xml) =>
        LimitedReader.CreateReader(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "/p.xml", new NameTable(), XlsxLimits.Default);

    // Over a hidden buffer: the XML reader takes the bytes of a visible one without a read.
    private sealed class FailingStream() : MemoryStream(new byte[8])
    {
        public bool Disposed { get; private set; }

        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidDataException("SECRET");

        public override int Read(Span<byte> buffer) => throw new InvalidDataException("SECRET");

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
