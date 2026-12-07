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

    private static byte[] WithSettingsRelationships(Func<string, string> change)
    {
        var items = ZipMutations.Read(CorpusFile("poi-60316"))!;
        var index = items.FindIndex(i => i.Name == "word/_rels/settings.xml.rels");
        Assert.True(index >= 0);
        var original = System.Text.Encoding.UTF8.GetString(items[index].Data);
        Assert.Contains("TargetMode=\"External\"", original, StringComparison.Ordinal);
        var changed = change(original);
        Assert.NotEqual(original, changed);
        items[index] = items[index] with { Data = System.Text.Encoding.UTF8.GetBytes(changed) };
        return ZipMutations.Write(items);
    }

    [Theory]
    [InlineData("4294967296")]
    [InlineData("-99999999999999999999")]
    [InlineData("7")]
    [InlineData("external")]
    [InlineData("&#x2603;")]
    public void ARelationshipValueOfAPartTheOpenNeverReadsIsRefusedAtOpenNotAtEverySave(string targetMode)
    {
        // Found by the fuzzer (poi-60316, XmlAttributeValue, run 47755449186): the TargetMode of a relationship in the settings part. The SDK reads the relationships of a part when it first needs them, so the open never saw it and the
        // save (which reads every part, also for Save as: it copies the same package) threw the framework's OverflowException; the file could be edited and never saved. The open now refuses it.
        var bytes = WithSettingsRelationships(rels => rels.Replace("TargetMode=\"External\"", $"TargetMode=\"{targetMode}\"", StringComparison.Ordinal));

        var whole = Assert.Throws<DocxFormatException>(() => DocxFile.Open(bytes));
        var prefix = Assert.Throws<DocxFormatException>(() => DocxFile.OpenPrefix(bytes, 64));
        foreach (var refusal in new[] { whole, prefix })
        {
            Assert.Null(refusal.InnerException);
            Assert.DoesNotContain(targetMode, refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AValidTargetModeStillOpensAndSaves()
    {
        // Word writes External for every address (kept, with a harmless space); Internal needs a relative target.
        using var folder = new TempFolder();
        var external = WithSettingsRelationships(rels => rels.Replace("TargetMode=\"External\"", "TargetMode=\"External\" ", StringComparison.Ordinal));
        var internalRelative = WithSettingsRelationships(rels => System.Text.RegularExpressions.Regex.Replace(rels.Replace("TargetMode=\"External\"", "TargetMode=\"Internal\"", StringComparison.Ordinal), " Target=\"[^\"]*\"", " Target=\"document.xml\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)));

        // The relative internal target names no part of the package, so only the open is asked of it; the External file also saves.
        using (DocxFile.Open(internalRelative))
        using (DocxFile.OpenPrefix(internalRelative, 64))
        {
        }

        using var file = DocxFile.Open(external);
        using var prefix = DocxFile.OpenPrefix(external, 64);
        await file.SaveAsync(folder.File("out.docx"), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void AnAbsoluteAddressInAnInternalRelationshipIsRefusedAtOpen()
    {
        // The package layer throws an ArgumentException for it when it adds the relationship (found by the first test of the valid modes): no TargetMode and TargetMode="Internal" both mean internal.
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(WithSettingsRelationships(rels => rels.Replace("TargetMode=\"External\"", "TargetMode=\"Internal\"", StringComparison.Ordinal))));
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(WithSettingsRelationships(rels => rels.Replace(" TargetMode=\"External\"", string.Empty, StringComparison.Ordinal))));
    }

    [Theory]
    [InlineData("Target=\"", "Targe=\"")]
    [InlineData("Type=\"", "Typ=\"")]
    [InlineData("Id=\"", "Ide=\"")]
    public void ARelationshipThatLacksAnAttributeThePackageLayerNeedsIsRefusedAtOpen(string from, string to)
    {
        var bytes = WithSettingsRelationships(rels => rels.Replace(from, to, StringComparison.Ordinal).Replace("TargetMode=\"External\"", "TargetMode=\"External\" ", StringComparison.Ordinal));

        Assert.Throws<DocxFormatException>(() => DocxFile.Open(bytes));
    }

    [Fact]
    public void ARelationshipIdThatIsNoXmlNameOrIsUsedTwiceIsRefusedAtOpen()
    {
        var bad = WithSettingsRelationships(rels => System.Text.RegularExpressions.Regex.Replace(rels, "Id=\"[^\"]*\"", "Id=\"1 2\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)));
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(bad));

        var twice = WithSettingsRelationships(rels =>
        {
            var start = rels.IndexOf("<Relationship ", StringComparison.Ordinal);
            var end = rels.IndexOf("/>", start, StringComparison.Ordinal) + 2;
            return rels.Insert(end, rels[start..end]);
        });
        Assert.Throws<DocxFormatException>(() => DocxFile.Open(twice));
    }

    [Fact]
    public void ThePackageLayerFaultOfAnUnreadRelationshipPartIsStillToldAsOneAtSave()
    {
        // Defence in depth: the open now refuses the value, but the save keeps its own classification of the framework's exception, so a value the open check does not know cannot escape a save. The exception is made by the SDK itself,
        // the way a save reads every part (a package opened for writing, then closed).
        var bytes = ZipMutations.Read(CorpusFile("poi-60316"))!;
        var index = bytes.FindIndex(i => i.Name == "word/_rels/settings.xml.rels");
        bytes[index] = bytes[index] with { Data = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes[index].Data).Replace("TargetMode=\"External\"", "TargetMode=\"4294967296\"", StringComparison.Ordinal)) };
        var package = ZipMutations.Write(bytes);

        var thrown = Assert.ThrowsAny<Exception>(() =>
        {
            using var opened = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(package), true, new DocumentFormat.OpenXml.Packaging.OpenSettings { AutoSave = false });
        });

        Assert.IsType<OverflowException>(thrown);
        Assert.True(DocxFile.IsPackageLayerFault(thrown));
    }

    [Fact]
    public void TheFuzzerFindingOfAnUnreadRelationshipPartIsRefusedAtOpen()
    {
        var mutant = Mutator.Make("poi-60316", CorpusFile("poi-60316"), 0x0c6003593f554e4d);
        Assert.Equal("XmlAttributeValue", mutant.KindList);
        using var folder = new TempFolder();

        Assert.Throws<DocxFormatException>(() => DocxFile.Open(mutant.Bytes));
        Assert.False(FuzzCase.Run(mutant.Bytes, mutant.Seed, folder.Path, CancellationToken.None));
        Assert.Equal("refused-open", FuzzVerdict.Judge(new DocxFormatException("x")).Kind);
        AssertNoFinding("poi-60316", 0x0c6003593f554e4d, "XmlAttributeValue");
    }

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
