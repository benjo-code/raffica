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
    public void TheFuzzerFindingOfAMissingRelatedPartIsFixed() => AssertNoFinding("poi-bug54849", 0xfb198377389a6c6f, "ZipDropEntry");

    [Fact]
    public void TheFuzzerFindingOfACorruptPackageCopyIsFixed() => AssertNoFinding("poi-bug54849", 0xa4b7444cefc747a6, "ByteFlip");
}
