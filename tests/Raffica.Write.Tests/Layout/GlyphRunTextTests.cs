using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>The characters a glyph run shows and the cluster of each glyph (<see cref="GlyphRunItem.Text"/>, <see cref="GlyphRunItem.Clusters"/>), for the PDF writer and the printer.</summary>
public sealed class GlyphRunTextTests
{
    private static List<LaidOutPage> ThesisPages()
    {
        var bytes = File.ReadAllBytes(Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx"));
        using var file = DocxFile.Open(bytes);
        var layout = PageTestKit.Finish(DocumentLayout.Create(file.Model, PageTestKit.ShippedFonts, new LayoutOptions()));
        return PageTestKit.Pages(layout);
    }

    private static bool IsHyphen(GlyphRunItem run) => run.Text.Length == 0 && run.Glyphs.Length == 1;

    [Fact]
    public void EveryGlyphRunOfTheThesisHasItsText()
    {
        var pages = ThesisPages();
        var runs = 0;
        var hyphens = 0;
        foreach (var page in pages)
        {
            foreach (var run in PageTestKit.Runs(page))
            {
                if (run.Text.Length == 0)
                {
                    // Only the hyphen of automatic hyphenation shows no text: one glyph and no clusters.
                    Assert.True(IsHyphen(run), $"a run of {run.Glyphs.Length} glyphs on page {page.Index} has no text");
                    Assert.Equal(0, run.Clusters.Length);
                    hyphens++;
                    continue;
                }

                runs++;
                Assert.Equal(run.Glyphs.Length, run.Clusters.Length);
                var clusters = run.Clusters.Span;
                for (var g = 0; g < clusters.Length; g++)
                {
                    Assert.InRange(clusters[g], 0, run.Text.Length - 1);
                    if (g > 0)
                    {
                        Assert.True(clusters[g] >= clusters[g - 1], $"clusters decrease on page {page.Index}");
                    }
                }
            }
        }

        Assert.True(runs > 1000, $"only {runs} runs were checked");
    }

    [Fact]
    public void TheRunsOfAPageHoldTheLettersOfThePage()
    {
        var pages = ThesisPages();
        foreach (var index in new[] { 0, 2, pages.Count - 1 })
        {
            var page = pages[index];
            var fromRuns = new List<char>();
            foreach (var run in PageTestKit.Runs(page))
            {
                foreach (var c in run.Text.Span)
                {
                    if (char.IsLetterOrDigit(c))
                    {
                        fromRuns.Add(c);
                    }
                }
            }

            var fromPage = page.Text.Where(char.IsLetterOrDigit).ToList();
            fromRuns.Sort();
            fromPage.Sort();
            Assert.True(fromPage.Count > 0, $"page {index} has no letters");
            Assert.Equal(new string([.. fromPage]), new string([.. fromRuns]));
        }
    }

    [Fact]
    public void TheClustersRebuildTheTextOfARun()
    {
        var layout = PageTestKit.Complete(PageTestKit.P("office affluent fjord"));
        var runs = PageTestKit.Runs(layout.Page(0));
        Assert.NotEmpty(runs);
        var all = "";
        foreach (var run in runs)
        {
            var text = run.Text.Span;
            var clusters = run.Clusters.Span;
            Assert.Equal(run.Glyphs.Length, clusters.Length);
            Assert.Equal(0, clusters[0]);
            var rebuilt = new System.Text.StringBuilder();
            for (var g = 0; g < clusters.Length; g++)
            {
                if (g > 0 && clusters[g] == clusters[g - 1])
                {
                    continue;
                }

                var end = text.Length;
                for (var n = g + 1; n < clusters.Length; n++)
                {
                    if (clusters[n] != clusters[g])
                    {
                        end = clusters[n];
                        break;
                    }
                }

                rebuilt.Append(text[clusters[g]..end]);
            }

            Assert.Equal(text.ToString(), rebuilt.ToString());
            all += text.ToString();
        }

        Assert.Equal("office affluent fjord", all.TrimEnd());
    }

    [Fact]
    public void GhostTextAndAPreeditShowTheirOwnCharacters()
    {
        const string Who = "w:author=\"Ada Reviewer\" w:date=\"2026-01-01T00:00:00Z\"";
        var body = "<w:p><w:r><w:t xml:space=\"preserve\">alpha </w:t></w:r>"
            + $"<w:del w:id=\"1\" {Who}><w:r><w:delText xml:space=\"preserve\">gone </w:delText></w:r></w:del>"
            + "<w:r><w:t xml:space=\"preserve\">beta</w:t></w:r></w:p>" + PageTestKit.Sect();
        var document = LayoutModel.Document(body);
        var marked = PageTestKit.Finish(DocumentLayout.Create(document, PageTestKit.ShippedFonts, new LayoutOptions(Markup: true)));
        Assert.Equal("alpha gone beta", string.Concat(PageTestKit.Runs(marked.Page(0)).Select(r => r.Text.ToString())));

        var plain = LayoutModel.Document(PageTestKit.P("alpha beta") + PageTestKit.Sect());
        var layout = PageTestKit.Finish(DocumentLayout.Create(plain, PageTestKit.ShippedFonts, new LayoutOptions()));
        var paragraph = (Paragraph)plain.Body.Blocks[0];
        Assert.True(layout.SetPreedit(new TextPosition(StoryRef.Body, paragraph, 6), "XYZ"));
        Assert.Equal("alpha XYZbeta", string.Concat(PageTestKit.Runs(layout.Page(0)).Select(r => r.Text.ToString())));
    }
}
