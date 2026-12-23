using Raffica.Sheets.Tests.Support;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Corpus;

public sealed class CorpusRoundTripTests
{
    private static readonly string s_root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    public static TheoryData<string> Ids() => [.. CorpusManifest.Load(s_root).Files.Select(f => f.Id)];

    [Theory]
    [MemberData(nameof(Ids))]
    public void EveryCorpusFileOpensSavesKeepsUntouchedPartsAndRewritesEqually(string id)
    {
        var entry = CorpusManifest.Load(s_root).Files.Single(f => f.Id == id);
        using var folder = new TempFolder();

        var row = CorpusRun.RoundTrip(CorpusCheck.Resolve(s_root, entry.Path)!, folder.Path);

        Assert.Null(row.Problem);
        Assert.Equal((true, true, true, true), (row.Opens, row.Saves, row.UnloadedIdentical, row.RewriteEqual));
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
    }

    [Fact]
    public void TheCorpusPassesItsCheck() => Assert.Empty(CorpusCheck.Run(s_root));

    [Fact]
    public void TheCorpusIsSmall()
    {
        var sizes = CorpusManifest.Load(s_root).Files.Select(f => new FileInfo(CorpusCheck.Resolve(s_root, f.Path)!).Length).ToList();

        Assert.All(sizes, size => Assert.InRange(size, 1, 1024 * 1024));
        Assert.InRange(sizes.Sum(), 1, 15 * 1024 * 1024);
    }
}
