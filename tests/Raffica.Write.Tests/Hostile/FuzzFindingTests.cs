using Raffica.Core.Saving;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Tests.Support;
using WriteCorpus.Fuzz;
using Xunit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// One test per finding of the fuzzer (<c>write-corpus fuzz</c>): the file that made it is made again from the corpus file and the seed, and the case must end in a typed refusal or run through. The kinds list pins that the
/// mutator still makes the same change; if the mutator changes, the hand-made case beside it keeps the proof.
/// </summary>
public sealed class FuzzFindingTests
{
    private static byte[] CorpusFile(string id) => File.ReadAllBytes(Path.Combine(TestData.Root, "testdata", "write-corpus", id, id + ".docx"));

    private static void AssertNoFinding(string id, ulong seed, string kinds)
    {
        var mutant = Mutator.Make(id, CorpusFile(id), seed);
        Assert.Equal(kinds, mutant.KindList);
        using var folder = new TempFolder();
        Exception? thrown = null;
        try
        {
            FuzzCase.Run(mutant.Bytes, seed, folder.Path, CancellationToken.None);
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        var verdict = FuzzVerdict.Judge(thrown);
        Assert.False(verdict.IsFinding, verdict.Kind + ": " + verdict.Detail);
    }

    /// <summary>The package of a corpus file without one entry.</summary>
    private static byte[] Without(string id, string entry)
    {
        var items = ZipMutations.Read(CorpusFile(id))!;
        Assert.Single(items, i => i.Name == entry);
        return ZipMutations.Write([.. items.Where(i => i.Name != entry)]);
    }

    [Fact]
    public async Task ASaveOverAPackageWhoseRelatedPartIsMissingFailsAsASaveFailure()
    {
        // Found by the fuzzer (poi-bug54849, ZipDropEntry): the package opens (the SDK reads lazily) and the save reads every part of it again; the SDK's InvalidOperationException escaped the save.
        using var folder = new TempFolder();
        using var file = DocxFile.Open(Without("poi-bug54849", "customXml/itemProps1.xml"));

        await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(folder.File("out.docx"), TestContext.Current.CancellationToken));
        Assert.Empty(folder.Names());
    }

    [Fact]
    public void ARelationshipWithATargetModeNumberTooBigForTheEnumIsABadFileNotAnOverflow()
    {
        // Found by the fuzzer (poi-test-document, XmlAttributeValue): the SDK parses TargetMode as an enum and throws an OverflowException for 4294967296, from the first read of the relationships.
        using var folder = new TempFolder();
        DocxBuilder.Simple(folder.File("simple.docx"));
        var items = ZipMutations.Read(File.ReadAllBytes(folder.File("simple.docx")))!;
        var index = items.FindIndex(i => i.Name == "word/_rels/document.xml.rels");
        Assert.True(index >= 0);
        var rels = System.Text.Encoding.UTF8.GetString(items[index].Data).Replace("<Relationship ", "<Relationship TargetMode=\"4294967296\" ", StringComparison.Ordinal);
        items[index] = items[index] with { Data = System.Text.Encoding.UTF8.GetBytes(rels) };
        var bytes = ZipMutations.Write(items);

        Assert.Throws<DocxFormatException>(() => DocxFile.Open(bytes));
        Assert.Throws<DocxFormatException>(() => DocxFile.OpenPrefix(bytes, 64));
    }

    [Theory]
    [InlineData("4294967296")]
    [InlineData("-99999999999999999999")]
    [InlineData("7")]
    [InlineData("&#x2603;")]
    public async Task ARelationshipValueOfAPartTheOpenNeverReadsFailsTheSaveAsASaveFailureNotAnOverflow(string targetMode)
    {
        // Found by the fuzzer (poi-60316, XmlAttributeValue, run seed of run 47755449186): the open reads the relationships of the main part only, so a bad TargetMode in the relationships of the settings part opens fine; the save lets the
        // package layer read every part and its OverflowException (or, for a number that is no member, its own refusal) escaped the save.
        var items = ZipMutations.Read(CorpusFile("poi-60316"))!;
        var index = items.FindIndex(i => i.Name == "word/_rels/settings.xml.rels");
        Assert.True(index >= 0);
        var original = System.Text.Encoding.UTF8.GetString(items[index].Data);
        Assert.Contains("TargetMode=\"External\"", original, StringComparison.Ordinal);
        var rels = original.Replace("TargetMode=\"External\"", $"TargetMode=\"{targetMode}\"", StringComparison.Ordinal);
        items[index] = items[index] with { Data = System.Text.Encoding.UTF8.GetBytes(rels) };
        using var folder = new TempFolder();
        using var file = DocxFile.Open(ZipMutations.Write(items));

        var failure = await Assert.ThrowsAsync<SaveFailureException>(() => file.SaveAsync(folder.File("out.docx"), TestContext.Current.CancellationToken));

        Assert.Equal(SaveFailureReason.WriteFailed, failure.Reason);
        Assert.Empty(folder.Names());
    }

    [Fact]
    public void TheFuzzerFindingOfAnUnreadRelationshipPartIsFixed() => AssertNoFinding("poi-60316", 0x0c6003593f554e4d, "XmlAttributeValue");

    [Fact]
    public void AnOverflowOfOurOwnCodeInsideASaveIsNotToldAsAPackageFault()
    {
        // The rule that tells the package layer from us reads the first frame that is neither the framework nor the SDK: an arithmetic bug of ours is not a bad file.
        Exception ours;
        try
        {
            ThrowOverflowFromOurCode();
            throw new InvalidOperationException("nothing was thrown");
        }
        catch (OverflowException ex)
        {
            ours = ex;
        }

        Assert.True(FuzzVerdict.IsOurs(ours));
        Assert.False(DocxFile.IsPackageLayerFault(ours));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ThrowOverflowFromOurCode() => _ = checked((int)(long.MaxValue - new Random(1).Next(0, 1)));

    [Fact]
    public void TheFuzzerFindingOfAnOverflowingRelationshipIsFixed() => AssertNoFinding("poi-test-document", 0xbebb7fae4f8507b4, "XmlAttributeValue,XmlDeleteElement");

    [Theory]
    [InlineData("<w:document xmlns:w=\"urn:w\"><w:body><w:p/></w:body</w:document>")]
    [InlineData("<w:document xmlns:w=\"urn:w\"><w:body><w:p/></w:body></w:document")]
    [InlineData("<w:document xmlns:w=\"urn:w\"><w:body><w:sectPr></w:sectPr></w:body</w:document>")]
    [InlineData("</w:document>")]
    [InlineData("</w:body></w:document>")]
    public void AMainPartWhoseEndTagsAreCutOffIsUnsupportedNotAnIndexError(string xml)
    {
        // Found by the fuzzer (poi-60316, ByteFlip): the backwards scan for the final section cut the range from the bracket of the next tag, past the end, and the ArgumentOutOfRangeException was told as a bad file.
        var root = new Raffica.Write.Model.OoxmlRoot(System.Xml.Linq.XName.Get("document", "urn:w"), []);
        var kind = Raffica.Write.Docx.Xml.FinalSectionFinder.Find(System.Text.Encoding.UTF8.GetBytes(xml), root, out _, out _, out _);

        Assert.Equal(Raffica.Write.Docx.Xml.FinalSectionKind.Unsupported, kind);
    }

    [Fact]
    public void TheFuzzerFindingOfACutOffMainPartEndIsFixed() => AssertNoFinding("poi-60316", 0x0b0d6fad8ff0e36c, "ByteFlip");

    [Fact]
    public void TheFuzzerFindingOfAMissingRelatedPartIsFixed() => AssertNoFinding("poi-bug54849", 0xfb198377389a6c6f, "ZipDropEntry");

    [Fact]
    public void TheFuzzerFindingOfACorruptPackageCopyIsFixed() => AssertNoFinding("poi-bug54849", 0xa4b7444cefc747a6, "ByteFlip");
}
