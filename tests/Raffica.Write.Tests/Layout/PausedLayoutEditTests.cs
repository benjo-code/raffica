using System.Text;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>
/// An edit inside a block that an unfinished layout has not reached yet is left to the fill: no page is laid out for it (a table of contents puts a bookmark on every heading it lists, and each of those once laid out the
/// last page again). The result must still be the one of a layout from scratch, wherever the edit lies relative to the place the layout stopped at.
/// </summary>
public sealed class PausedLayoutEditTests
{
    private const int Paragraphs = 90;

    // A page of about six lines; every ninth paragraph starts a run that keeps with the next one (one to eleven paragraphs, longer than the filler looks ahead), and every fortieth place holds a table.
    private static WordDocument Chains()
    {
        var body = new StringBuilder();
        var keep = 0;
        var chain = 0;
        for (var i = 0; i < Paragraphs; i++)
        {
            if (i % 9 == 2)
            {
                keep = 1 + (chain++ * 3 % 11);
            }

            body.Append(PageTestKit.P($"paragraph {i} of the text", keep > 0 ? "<w:keepNext/>" : string.Empty));
            keep--;
            if (i % 40 == 25)
            {
                body.Append("<w:tbl><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:tc>").Append(PageTestKit.P($"cell {i}")).Append("</w:tc></w:tr></w:tbl>");
            }
        }

        return LayoutModel.Document(body.Append(PageTestKit.TallFor(6)).ToString());
    }

    private static string Long { get; } = PageTestKit.Repeat(" and it grows by many more words", 12);

    // The paragraph grows to several lines in place, and every second one also changes whether it keeps with the next.
    private static BlockChange Change(WordDocument model, Paragraph paragraph, int seed)
    {
        var change = TestEdit.InsertText(model, paragraph, 0, Long);
        if (seed % 2 == 0)
        {
            XName keepNext = XName.Get("keepNext", LayoutModel.W);
            paragraph.Properties.SetFlag(keepNext, !paragraph.Properties.GetFlag(keepNext));
        }

        return change;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(11)]
    public void AnEditAnywhereAroundThePlaceALayoutStoppedAtEqualsAFullLayout(int through)
    {
        var left = 0;
        var laidOut = 0;
        var count = TestEdit.Paragraphs(Chains()).Count;
        for (var i = 0; i < count; i++)
        {
            var model = Chains();
            var layout = DocumentLayout.Create(model, PageTestKit.Fonts, new LayoutOptions());
            layout.LayOutThrough(through);
            Assert.False(layout.IsComplete);
            var revision = layout.Revision;

            layout.ApplyEdit(Change(model, TestEdit.Paragraphs(model)[i].Paragraph, i), through);

            Assert.True(layout.Revision > revision, "paragraph " + i);
            if (layout.PagesLaidOut == 0)
            {
                left++;
            }
            else
            {
                laidOut++;
            }

            LayoutOracle.AssertEqualToFull(layout, model, label: $"through {through}, paragraph {i}");
        }

        Assert.True(left > count / 8, "edits left to the fill: " + left);
        Assert.True(laidOut > through, "edits laid out: " + laidOut);
    }

    // The same after an edit that put the old pages back behind the ones it made: those were made by an earlier fill.
    [Fact]
    public void AnEditBehindPagesThatWerePutBackEqualsAFullLayout()
    {
        var count = TestEdit.Paragraphs(Chains()).Count;
        for (var i = 0; i < count; i++)
        {
            var model = Chains();
            var layout = DocumentLayout.Create(model, PageTestKit.Fonts, new LayoutOptions());
            layout.LayOutThrough(9);
            var first = TestEdit.Paragraphs(model)[0].Paragraph;
            layout.ApplyEdit(TestEdit.InsertText(model, first, 0, "x"), 1);

            layout.ApplyEdit(Change(model, TestEdit.Paragraphs(model)[i].Paragraph, i), 1);

            LayoutOracle.AssertEqualToFull(layout, model, label: "paragraph " + i);
        }
    }

    // Many edits one after another, none brought to rest in between, as one step with many changes gives them.
    [Fact]
    public void ManyEditsOnOnePausedLayoutEqualAFullLayout()
    {
        var random = new Random(4242);
        for (var round = 0; round < 12; round++)
        {
            var model = Chains();
            var layout = DocumentLayout.Create(model, PageTestKit.Fonts, new LayoutOptions());
            var through = random.Next(6);
            layout.LayOutThrough(through);
            for (var step = 0; step < 15; step++)
            {
                var paragraphs = TestEdit.Paragraphs(model);
                var i = random.Next(paragraphs.Count);
                layout.ApplyEdit(Change(model, paragraphs[i].Paragraph, random.Next(2)), through);
            }

            LayoutOracle.AssertEqualToFull(layout, model, label: "round " + round);
        }
    }

    public static TheoryData<string, LayoutMode> CorpusFiles()
    {
        var data = new TheoryData<string, LayoutMode>();
        foreach (var entry in CorpusManifest.Load(Path.Combine(TestData.Root, "testdata", "write-corpus")).Files)
        {
            data.Add(entry.Id, LayoutMode.Pages);
            data.Add(entry.Id, LayoutMode.Flow);
        }

        return data;
    }

    // Over the compatibility corpus: a layout stopped after its first pages, then edits in place in up to some forty paragraphs spread over the body (table cells and content controls included).
    [Theory]
    [MemberData(nameof(CorpusFiles))]
    public void EditsOnAStoppedLayoutOfACorpusFileEqualAFullLayout(string id, LayoutMode mode)
    {
        using var file = DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", id, id + ".docx"));
        var model = file.Model;
        var options = new LayoutOptions(mode);
        var layout = DocumentLayout.Create(model, PageTestKit.Fonts, options);
        layout.LayOutThrough(1);
        var count = TestEdit.Paragraphs(model).Count;
        for (var i = 0; i < count; i += Math.Max(1, count / 40))
        {
            var paragraph = TestEdit.Paragraphs(model)[i].Paragraph;
            layout.ApplyEdit(TestEdit.InsertText(model, paragraph, 0, Long), 1);
        }

        LayoutOracle.AssertEqualToFull(layout, model, options, $"{id} {mode}");
    }

    [Fact]
    public async Task ATableOfContentsLaysOutNoPageForTheBookmarksBeyondThePagesInView()
    {
        using var file = DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx"));
        var model = file.Model;
        var layout = DocumentLayout.Create(model, PageTestKit.Fonts, new LayoutOptions());
        await layout.LayOutRestAsync(null, CancellationToken.None);
        var editor = new TextEditor(model, (story, paragraph) => layout.ProjectionHost(story, paragraph));
        var heading = model.Body.Blocks.OfType<Paragraph>().First(p => p.Properties.StyleId == "Heading1");
        var through = layout.Locate(TestEdit.TopLevelIndex(model, heading))!.Value.Page + 1;

        // The first insert makes the entry styles (and starts the layout over); undone, they stay, and the second one is an edit of blocks only.
        var options = new TocOptions(1, 3, true, true, TocLeader.Dots, null);
        Assert.NotNull(editor.InsertToc(new TextPosition(StoryRef.Body, heading, 0), options, new LayoutFieldHost(model, layout)));
        Assert.NotNull(editor.History.Undo());
        heading = model.Body.Blocks.OfType<Paragraph>().First(p => p.Properties.StyleId == "Heading1");
        layout.Restyle(through);
        await layout.LayOutRestAsync(null, CancellationToken.None);

        var result = editor.InsertToc(new TextPosition(StoryRef.Body, heading, 0), options, new LayoutFieldHost(model, layout))!;

        Assert.Null(result.Style);
        Assert.True(result.DerivedChanges!.Count > 50, "headings that got a bookmark: " + result.DerivedChanges.Count);
        var pages = 0;
        var changes = 0;
        foreach (var change in result.ChangesInApplyOrder())
        {
            layout.ApplyEdit(change, through);
            pages += layout.PagesLaidOut;
            changes++;
        }

        // The pages in view for the list itself, and no page again for each of the bookmarks (that was one page per heading).
        Assert.True(pages <= through + 3, $"{pages} pages laid out for {changes} changes through page {through}");
        LayoutOracle.AssertEqualToFull(layout, model);
    }
}
