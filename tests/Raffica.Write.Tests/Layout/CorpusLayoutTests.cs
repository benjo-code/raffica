using System.Diagnostics;
using Raffica.TestSupport;
using Raffica.Write.Editing;
using WriteCorpus;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>Write's own layout of every corpus file, as the corpus tool reads it (<see cref="WriteLayoutFacts"/>).</summary>
public sealed class CorpusLayoutTests
{
    private static string Root => Path.Combine(TestData.Root, "testdata", "write-corpus");

    private static string Docx(string id) => Path.Combine(Root, id, id + ".docx");

    [Fact]
    public void EveryCorpusFileLaysOutWithoutAnException()
    {
        var entries = CorpusManifest.Load(Root).Files;
        var clock = Stopwatch.StartNew();
        var counted = 0;
        foreach (var entry in entries)
        {
            var facts = WriteLayoutFacts.Load(Docx(entry.Id));
            Assert.True(facts.PageCount >= 1, entry.Id);
            Assert.Equal(facts.PageCount, facts.PageTexts.Count);
            counted++;
        }

        Assert.Equal(entries.Count, counted);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"the corpus took {clock.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public void LayoutFactsAreDeterministic()
    {
        foreach (var id in new[] { "thesis", "poi-test-document", "poi-table-footnotes" })
        {
            var first = WriteLayoutFacts.Load(Docx(id));
            var second = WriteLayoutFacts.Load(Docx(id));
            Assert.Equal(first.PageCount, second.PageCount);
            Assert.Equal(first.PageTexts, second.PageTexts);
        }
    }

    [Fact]
    public void ThePageTextsAreNormalised()
    {
        var facts = WriteLayoutFacts.Load(Docx("thesis"));
        Assert.All(facts.PageTexts, text => Assert.Equal(TextNormalizer.Normalize(text), text));
    }

    [Fact]
    public void AcceptViewHasNoDeletedText()
    {
        // poi-tika-792 has no surviving word: its runs are the deleted "s" and "." and an "b" that was moved away, so the
        // accepted-changes view is one page without text.
        var facts = WriteLayoutFacts.Load(Docx("poi-tika-792"));
        Assert.Equal(1, facts.PageCount);
        Assert.Equal("", string.Join(' ', facts.PageTexts));
    }

    [Fact]
    public void AcceptViewShowsInsertedAndHidesDeletedText()
    {
        using var folder = new Raffica.Write.Tests.Support.TempFolder();
        var path = folder.File("revisions.docx");
        Raffica.Write.Tests.Support.DocxBuilder.WithBody(
            path,
            "<w:p><w:r><w:t>kept </w:t></w:r><w:ins w:id=\"1\" w:author=\"A\"><w:r><w:t>inserted </w:t></w:r></w:ins>"
            + "<w:del w:id=\"2\" w:author=\"A\"><w:r><w:delText>removed </w:delText></w:r></w:del><w:r><w:t>tail</w:t></w:r></w:p>");
        var words = string.Join(' ', WriteLayoutFacts.Load(path).PageTexts).Split(' ');
        Assert.Equal(["kept", "inserted", "tail"], words);
    }

    /// <summary>The corpus files with tracked changes.</summary>
    public static TheoryData<string> TrackedFiles()
    {
        var data = new TheoryData<string>();
        foreach (var entry in CorpusManifest.Load(Root).Files.Where(e => e.Features.Contains("tracked-changes", StringComparer.Ordinal)))
        {
            data.Add(entry.Id);
        }

        return data;
    }

    // The differences from Word that are known and named, never a looser tolerance: (id, action) -> what Write's pages read like (the text it makes, which must stay as it is) and why Word's differs.
    private static readonly Dictionary<(string Id, RevisionAction Action), (string WriteText, string Reason)> s_allowances = new()
    {
        [("poi-tika-792", RevisionAction.Reject)] = (
            "s",
            "Unexplained, different-content move pair, cause not established: the moveTo holds a deleted '.', the moveFrom an inserted 'b' and the range end of the moveTo runs on into the next paragraph (an Apache POI file made by hand). Word prints \"s.\" when it rejects everything, Write \"s\". Nine variants were probed, none gave a rule (Docs/write-word-check.md, \"Accept and reject against Word's PDFs and Word's own texts\")."),
    };

    [Theory]
    [MemberData(nameof(TrackedFiles))]
    public async Task AcceptAllAndRejectAllMatchWordsPdfsOnTheCorpus(string id)
    {
        var folder = Path.Combine(Root, id);
        var missing = new[] { CorpusTable.WordAcceptPdf, CorpusTable.WordRejectPdf }.Where(name => !File.Exists(Path.Combine(folder, name))).ToList();
        Assert.SkipWhen(missing.Count > 0, $"{string.Join(" and ", missing)} is absent for {id} (the owner's Word PDF, see testdata/write-corpus/README.md)");

        foreach (var (action, pdf) in new[] { (RevisionAction.Accept, CorpusTable.WordAcceptPdf), (RevisionAction.Reject, CorpusTable.WordRejectPdf) })
        {
            var word = await PdfPageFacts.ReadAsync(Path.Combine(folder, pdf), TestContext.Current.CancellationToken);
            var write = WriteLayoutFacts.Load(Docx(id), null, action);
            var result = PageComparer.Compare(word, write);
            Assert.True(result.PageCountEqual, $"{id} {action}: {result.CandidatePages} pages against Word's {result.ReferencePages}");
            if (s_allowances.TryGetValue((id, action), out var allowance))
            {
                // Named and exact: Write's text is what the allowance says, so a change of either side shows.
                Assert.Equal(allowance.WriteText, string.Join(' ', write.PageTexts));
                Assert.True(result.MeanDice < 0.9, $"{id} {action}: the allowance ({allowance.Reason}) is not needed any more");
                continue;
            }

            Assert.True(result.MeanDice >= 0.9, $"{id} {action}: mean dice {result.MeanDice:0.0000}, first different page {result.FirstDifferentPage}; {Surplus(word, write)}");
        }
    }

    // The words that one side has and the other has not (multiset difference), for a failure message.
    private static string Surplus(PageFacts word, PageFacts write)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in word.PageTexts)
        {
            foreach (var w in TextNormalizer.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                counts[w] = counts.GetValueOrDefault(w) + 1;
            }
        }

        foreach (var text in write.PageTexts)
        {
            foreach (var w in TextNormalizer.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                counts[w] = counts.GetValueOrDefault(w) - 1;
            }
        }

        return "only in Word: " + string.Join(' ', counts.Where(p => p.Value > 0).Select(p => $"{p.Key}x{p.Value}")) + "; only in Write: " + string.Join(' ', counts.Where(p => p.Value < 0).Select(p => $"{p.Key}x{-p.Value}"));
    }
}
