using System.IO.Compression;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Corpus;

/// <summary>The proof must find a fault of a save without believing what the save says of itself.</summary>
public sealed class EntryProofTests : IDisposable
{
    private const string Chart = "xl/charts/chart1.xml";
    private const string Sheet = "xl/worksheets/sheet1.xml";
    private const string Styles = "xl/styles.xml";
    private const string Chain = "xl/calcChain.xml";

    private static readonly XlsxSaveReport s_nothing = new([], [], false);

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static string Corpus(string id) => Path.Combine(TestData.Root, "testdata", "sheets-corpus", id, id + ".xlsx");

    private async Task<(string Path, XlsxSaveReport Report)> SaveAsync(string source, bool rewriteAll)
    {
        var path = Path.Combine(_folder.Path, "saved.xlsx");
        using var file = XlsxFile.Open(source);
        return (path, await file.SaveAsync(path, new XlsxSaveOptions(RewriteAll: rewriteAll), TestContext.Current.CancellationToken));
    }

    // The package again, with its entries changed.
    private string Altered(string path, Func<List<(string Name, byte[] Content)>, IEnumerable<(string Name, byte[] Content)>> change)
    {
        var package = new SavedPackage(File.ReadAllBytes(path));
        var altered = Path.Combine(_folder.Path, "altered.xlsx");
        using var zip = ZipFile.Open(altered, ZipArchiveMode.Create);
        foreach (var (name, content) in change([.. package.Names.Select(n => (n, package[n]))]))
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(content);
        }

        return altered;
    }

    private static IEnumerable<(string, byte[])> Touched(IEnumerable<(string Name, byte[] Content)> entries, string name) =>
        entries.Select(e => e.Name == name ? (e.Name, [.. e.Content, (byte)' ']) : e);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveThatDoesWhatItMayIsFine(bool rewriteAll)
    {
        var source = Corpus("generated-objects");
        var (path, report) = await SaveAsync(source, rewriteAll);

        Assert.Null(EntryProof.Find(source, path, report, rewriteAll));
        Assert.Equal(rewriteAll, report.Rewritten.Count > 0);
        Assert.Null(EntryProof.Find(source, Altered(path, e => e), report, rewriteAll));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangedEntryIsFoundWhetherTheReportNamesItOrNot(bool rewriteAll)
    {
        var source = Corpus("generated-objects");
        var (path, report) = await SaveAsync(source, rewriteAll);
        var altered = Altered(path, entries => Touched(entries, Chart));

        Assert.Contains(Chart, EntryProof.Find(source, altered, report, rewriteAll), StringComparison.Ordinal);
        Assert.Contains(Chart, EntryProof.Find(source, altered, report with { Rewritten = [.. report.Rewritten, Chart] }, rewriteAll), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALostEntryIsFoundWhetherTheReportNamesItOrNot(bool rewriteAll)
    {
        // The calculation chain goes only when a value or a formula changed.
        var source = Corpus("generated-formulas");
        var (path, report) = await SaveAsync(source, rewriteAll);
        var altered = Altered(path, entries => entries.Where(e => e.Name != Chain));

        Assert.Contains(Chain, EntryProof.Find(source, altered, report, rewriteAll), StringComparison.Ordinal);
        Assert.Contains(Chain, EntryProof.Find(source, altered, report with { Removed = [Chain] }, rewriteAll), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewEntryAnotherOrderAndASecondEntryOfANameAreFound(bool rewriteAll)
    {
        var source = Corpus("generated-objects");
        var (path, report) = await SaveAsync(source, rewriteAll);

        foreach (var change in new Func<List<(string Name, byte[] Content)>, IEnumerable<(string, byte[])>>[]
        {
            entries => [.. entries, ("xl/new.xml", [])],
            entries => entries.AsEnumerable().Reverse(),
            entries => [.. entries, entries[0]],
        })
        {
            var altered = Altered(path, change);
            Assert.NotNull(EntryProof.Find(source, altered, report, rewriteAll));
            File.Delete(altered);
        }
    }

    [Fact]
    public async Task ASaveWithoutAChangeMayReportNothing()
    {
        var source = Corpus("generated-objects");
        var (path, _) = await SaveAsync(source, rewriteAll: false);

        Assert.Contains(Sheet, EntryProof.Find(source, path, s_nothing with { Rewritten = [Sheet] }, rewritesAll: false), StringComparison.Ordinal);
        Assert.Contains(Chart, EntryProof.Find(source, path, s_nothing with { Removed = [Chart] }, rewritesAll: false), StringComparison.Ordinal);

        // Nor may it change a part a full save would write.
        Assert.Contains(Styles, EntryProof.Find(source, Altered(path, entries => Touched(entries, Styles)), s_nothing, rewritesAll: false), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFullSaveMustReportWhatItHasToWrite()
    {
        var source = Corpus("generated-objects");
        var (path, report) = await SaveAsync(source, rewriteAll: true);

        Assert.Contains(Styles, EntryProof.Find(source, path, report with { Rewritten = [.. report.Rewritten.Where(n => n != Styles)] }, rewritesAll: true), StringComparison.Ordinal);
        Assert.NotNull(EntryProof.Find(source, path, s_nothing, rewritesAll: true));
    }
}
