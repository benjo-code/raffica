using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Raffica.Write.Docx;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using Xunit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// The byte-level limits of a package (<see cref="DocxLimits"/>): the central directory is judged before anything is inflated, a file over a limit is refused whole with a
/// <see cref="DocxLimitException"/>, and the corpus and a large generated file still open under the defaults.
/// </summary>
public sealed class PackageLimitTests
{
    private static string Root => Path.Combine(Raffica.TestSupport.TestData.Root, "testdata", "write-corpus");

    private static DocxLimits Tiny => DocxLimits.Default with { MaxEntries = 8, MaxPartBytes = 1024 * 1024, MaxTotalBytes = 1024 * 1024, MaxRatio = 100 };

    private static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(data);
            }
        }

        return memory.ToArray();
    }

    private static byte[] Noise(int length)
    {
        var bytes = new byte[length];
        new Random(4242).NextBytes(bytes);
        return bytes;
    }

    // Rewrites the sizes a package declares for its first entry (the central directory and the local header; 0 keeps a value).
    private static byte[] Declaring(byte[] zip, uint inflated, uint compressed = 0)
    {
        var copy = (byte[])zip.Clone();
        for (var i = 0; i < copy.Length - 46; i++)
        {
            if (copy[i] != 'P' || copy[i + 1] != 'K')
            {
                continue;
            }

            var span = copy.AsSpan(i);
            if (span[2] == 3 && span[3] == 4 && BinaryPrimitives.ReadUInt16LittleEndian(span[6..]) == 0)
            {
                Patch(span[22..], inflated);
                Patch(span[18..], compressed);
            }
            else if (span[2] == 1 && span[3] == 2)
            {
                Patch(span[24..], inflated);
                Patch(span[20..], compressed);
            }
        }

        return copy;

        static void Patch(Span<byte> at, uint value)
        {
            if (value != 0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(at, value);
            }
        }
    }

    private static DocxLimitException Refused(byte[] package, DocxLimits limits) =>
        Assert.Throws<DocxLimitException>(() => PackageScan.Check(package, limits));

    [Fact]
    public void TooManyEntriesAreRefused()
    {
        var package = Zip(Enumerable.Range(0, 9).Select(i => ($"word/p{i}.xml", new byte[] { 1 })).ToArray());
        Assert.Equal(DocxLimitKind.Entries, Refused(package, Tiny).Kind);
        PackageScan.Check(Zip(Enumerable.Range(0, 8).Select(i => ($"word/p{i}.xml", new byte[] { 1 })).ToArray()), Tiny);
        Assert.Equal(DocxLimitKind.Entries, Assert.Throws<DocxLimitException>(() => DocxFile.Open(package, DocxParts.All, Tiny)).Kind);
    }

    [Fact]
    public void AnEntryOverThePartLimitIsRefusedBeforeItIsInflated()
    {
        // The entry itself is tiny: only the size the directory declares is over the limit, so nothing can have been inflated to find that out.
        var package = Declaring(Zip(("word/document.xml", Noise(100))), inflated: 2 * 1024 * 1024, compressed: 100);
        var ex = Refused(package, Tiny with { MaxRatio = int.MaxValue });
        Assert.Equal(DocxLimitKind.PartSize, ex.Kind);
        Assert.Equal("/word/document.xml", ex.PartName);
    }

    [Fact]
    public void TheTotalOverTheLimitIsRefused()
    {
        var package = Zip(("word/a.bin", Noise(400 * 1024)), ("word/b.bin", Noise(400 * 1024)), ("word/c.bin", Noise(400 * 1024)));
        Assert.Equal(DocxLimitKind.TotalSize, Refused(package, Tiny).Kind);
        PackageScan.Check(Zip(("word/a.bin", Noise(400 * 1024)), ("word/b.bin", Noise(400 * 1024))), Tiny);
    }

    [Fact]
    public void ARatioBombOverTheFloorIsRefusedAndASmallRepetitiveFileIsNot()
    {
        var limits = DocxLimits.Default with { MaxRatio = 100 };
        var bomb = Zip(("word/document.xml", new byte[8 * 1024 * 1024]));
        Assert.Equal(DocxLimitKind.Ratio, Refused(bomb, limits).Kind);

        // Under the floor of 1 MiB a repetitive part is legitimate, however well it compresses.
        PackageScan.Check(Zip(("word/document.xml", new byte[512 * 1024])), limits);
        PackageScan.Check(Zip(("word/document.xml", new byte[1024 * 1024])), limits);
    }

    [Fact]
    public void ADuplicateOrCaseDifferentEntryNameIsRefused()
    {
        Assert.Equal(DocxLimitKind.Names, Refused(Zip(("word/a.xml", [1]), ("word/A.xml", [2])), Tiny).Kind);
        Assert.Equal(DocxLimitKind.Names, Refused(Zip(("word/a.xml", [1]), ("word/a.xml", [2])), Tiny).Kind);
        PackageScan.Check(Zip(("word/a.xml", [1]), ("word/b.xml", [2])), Tiny);
    }

    [Theory]
    [InlineData("/word/abs.xml")]
    [InlineData("word/../x.xml")]
    [InlineData("../x.xml")]
    [InlineData("word\\a.xml")]
    public void AnAbsoluteOrDotDotOrBackslashEntryNameIsRefused(string name)
    {
        Assert.Equal(DocxLimitKind.Names, Refused(Zip((name, [1])), Tiny).Kind);
    }

    // What .NET 10 does with a size that lies (spike, 2026-12-06): an entry that deflates 64 MiB of zeros and whose central directory says 1 KiB is read
    // by ZipArchiveEntry.Open().CopyTo as exactly 1,024 bytes: the stream stops at the declared size, it does not throw and it does not read on. So a size that is too
    // small can only truncate (the part then fails as XML), never inflate more than was declared, and the declared sizes the scan checks are a true bound on memory;
    // no discard-inflate of the whole package is needed. A size that is too large ends the stream early, which ReadDeclared turns into LyingSize.
    [Fact]
    public void ALyingDeclaredSizeIsRefused()
    {
        using var folder = new TempFolder();
        var path = folder.File("lie.docx");
        DocxBuilder.Simple(path);
        var honest = File.ReadAllBytes(path);
        var length = EntryLength(honest, "word/document.xml");

        // Too large: the entry ends before the size it declared. A prefix open reads the main part by its declared size and refuses; a full open reads through the package layer, which yields what the entry has (never more than declared).
        var over = Declaring(honest, inflated: (uint)length + 4096);
        Assert.NotEqual(honest, over);
        var ex = Assert.Throws<DocxLimitException>(() => DocxFile.OpenPrefix(over, 64));
        Assert.Equal(DocxLimitKind.LyingSize, ex.Kind);
        Assert.Equal("/word/document.xml", ex.PartName);

        // Too small: the stream stops at the declared size (it does not throw and never reads more), so the part is cut and is no longer XML.
        var under = Declaring(honest, inflated: 40);
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(under));
    }

    [Fact]
    public void ADeclaredSizeStopsTheStreamAtThatSize()
    {
        var package = Declaring(Zip(("a.bin", new byte[64 * 1024 * 1024])), inflated: 1024);
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        using var read = new MemoryStream();
        using (var stream = zip.Entries[0].Open())
        {
            stream.CopyTo(read);
        }

        Assert.Equal(1024, read.Length);
    }

    private static long EntryLength(byte[] package, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        return zip.GetEntry(name)!.Length;
    }

    [Fact]
    public void NoLimitMessageNamesPartContent()
    {
        var secret = Encoding.UTF8.GetBytes("SECRET-DOCUMENT-TEXT");
        var ex = Refused(Declaring(Zip(("word/document.xml", secret)), inflated: 2 * 1024 * 1024, compressed: 10), Tiny with { MaxRatio = int.MaxValue });
        Assert.Contains("PartSize", ex.Message, StringComparison.Ordinal);
        Assert.Contains("/word/document.xml", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", ex.Message, StringComparison.Ordinal);

        // A name that is not printable ASCII comes out as question marks and is cut.
        var odd = Refused(Zip(("word/é中" + new string('x', 300) + "/../a", [1])), Tiny);
        Assert.Equal(DocxLimitKind.Names, odd.Kind);
        Assert.Equal(120, odd.PartName.Length);
        Assert.StartsWith("/word/??", odd.PartName, StringComparison.Ordinal);
    }

    [Fact]
    public void AMalformedDirectoryIsAFormatErrorNotALimit()
    {
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(Encoding.ASCII.GetBytes("this is no zip file at all, not even close"), DocxParts.All));
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(Array.Empty<byte>()));
    }

    [Fact]
    public void TheDefaultsArePinned()
    {
        var d = DocxLimits.Default;
        Assert.Equal(10_000, d.MaxEntries);
        Assert.Equal(256L * 1024 * 1024, d.MaxPartBytes);
        Assert.Equal(1024L * 1024 * 1024, d.MaxTotalBytes);
        Assert.Equal(1000, d.MaxRatio);
        Assert.Equal(1024L * 1024, d.RatioFloorBytes);
        Assert.Equal(256, d.MaxXmlDepth);
        Assert.Equal(256L * 1024 * 1024, d.MaxPartCharacters);
    }

    [Fact]
    public void AFileKnowsTheLimitsItWasOpenedWith()
    {
        using var folder = new TempFolder();
        var path = folder.File("a.docx");
        DocxBuilder.Simple(path);
        using var plain = DocxFile.Open(path);
        Assert.Same(DocxLimits.Default, plain.Limits);
        var own = DocxLimits.Default with { MaxEntries = 99 };
        using var custom = DocxFile.Open(path, DocxParts.All, own);
        Assert.Same(own, custom.Limits);
    }

    [Fact]
    public void TheCorpusAndALargeGeneratedFileOpenUnderTheDefaultLimits()
    {
        var count = 0;
        foreach (var entry in CorpusManifest.Load(Root).Files)
        {
            var path = CorpusCheck.Resolve(Root, entry.Path);
            Assert.NotNull(path);
            PackageScan.Check(File.ReadAllBytes(path), DocxLimits.Default);
            using var prefix = DocxFile.OpenPrefix(path, 64);
            count++;
        }

        Assert.True(count > 10, "the corpus is not empty");

        // About 3000 pages of text.
        using var folder = new TempFolder();
        var big = folder.File("big.docx");
        var paragraph = "<w:p><w:r><w:t>Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore.</w:t></w:r></w:p>";
        DocxBuilder.WithBody(big, string.Concat(Enumerable.Repeat(paragraph, 3000 * 40)));
        using var whole = DocxFile.Open(big);
        Assert.Equal(3000 * 40, whole.Model.Body.Blocks.Count);
    }
}
