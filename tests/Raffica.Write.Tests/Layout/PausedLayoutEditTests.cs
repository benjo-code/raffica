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
            var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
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
            var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
            layout.LayOutThrough(9);
            var first = TestEdit.Paragraphs(model)[0].Paragraph;
            layout.ApplyEdit(TestEdit.InsertText(model, first, 0, "x"), 1);
            Assert.True(layout.PagesLaidOut < 10 && layout.LaidOutPages == 10 && !layout.IsComplete, $"the old pages behind the edit were put back: {layout.PagesLaidOut} laid out of {layout.LaidOutPages}");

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
            var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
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

    // A layout of the chains stopped after page 1: the last paragraph is far beyond what it has looked at.
    private static (WordDocument Model, DocumentLayout Layout, Paragraph Far) Stopped(WordDocument? document = null)
    {
        var model = document ?? Chains();
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        layout.LayOutThrough(1);
        Assert.False(layout.IsComplete);
        return (model, layout, (Paragraph)model.Body.Blocks[^1]);
    }

    // The fill that resumes at a page a long paragraph runs over, and stops on that page, has looked at no block at all: only the block table says that the paragraph is on a page.
    [Fact]
    public void AnEditOfAParagraphThatRunsOverThePageTheFillStoppedOnEqualsAFullLayout()
    {
        var split = PageTestKit.Repeat("long paragraph text ", 75);
        var body = ChromeTestKit.Para(ChromeTestKit.Text(split) + ChromeTestKit.FootnoteRef(2) + ChromeTestKit.Text(PageTestKit.Repeat("and more of it ", 150)))
            + PageTestKit.P("after") + PageTestKit.TallFor(6);
        var model = ChromeTestKit.Document(body, footnotes: ChromeTestKit.FootnotesPart(ChromeTestKit.Footnote(2, "a note")));
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        layout.LayOutThrough(3);

        // The note on page 2 grows: the refill resumes a page before it, at the carried piece of the paragraph, which fills that page alone.
        var note = model.Footnotes!.Notes.Single(n => n.Kind == NoteKind.Normal);
        var text = (Paragraph)note.Content.Blocks[0];
        var before = text.Clone();
        var more = new Run();
        more.Content.Add(new TextContent(PageTestKit.Repeat(" and the note grows", 8)));
        text.Inlines.Add(more);
        layout.ApplyEdit(new BlockChange(new StoryRef(StoryKind.Note, "2"), note.Content.Blocks, 0, 1, 1, [before]), 1);
        Assert.Equal((PageStartKind.Carry, 1), (layout.LastResume!.Kind, layout.LastResume.PageIndex));
        Assert.Equal(2, layout.LaidOutPages);

        layout.ApplyEdit(TestEdit.InsertText(model, (Paragraph)model.Body.Blocks[0], 0, "changed at its start "), 1);

        Assert.True(layout.PagesLaidOut > 0, "the paragraph is on the pages: its edit must be laid out");
        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // A page made by an earlier fill can depend on a block the current one has not looked at: a paragraph that kept with it moved to the next page. Only the walk back over keep with next finds that page's paragraph.
    [Fact]
    public void AnEditOfTheParagraphAnotherMovedOnToKeepWithEqualsAFullLayout()
    {
        var body = PageTestKit.P("a", "<w:pageBreakBefore/>") + PageTestKit.P("b" + PageTestKit.Repeat(" words in b", 36), "<w:keepNext/>")
            + "<w:p><w:pPr><w:keepNext/></w:pPr><w:r><w:t>k one</w:t><w:br w:type=\"column\"/><w:t>k two</w:t></w:r></w:p>"
            + PageTestKit.P("x", "<w:keepNext/>") + PageTestKit.P("z words in z", "<w:keepLines/>") + PageTestKit.Numbered("after {0}", 30) + PageTestKit.TallFor(4);
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        layout.LayOutThrough(2);

        // A paragraph inserted far down: the refill starts on page 2, at the paragraph that moved there, and never looks at the one behind it.
        var added = (Paragraph)LayoutModel.Document(PageTestKit.P("added")).Body.Blocks[0];
        layout.ApplyEdit(TestEdit.InsertBlock(model.Body.Blocks, 20, added), 2);
        Assert.False(layout.IsComplete);

        var x = (Paragraph)model.Body.Blocks[3];
        var before = x.Clone();
        x.Properties.SetFlag(XName.Get("pageBreakBefore", LayoutModel.W), true);
        layout.ApplyEdit(new BlockChange(StoryRef.Body, model.Body.Blocks, 3, 1, 1, [before]), 0);

        Assert.True(layout.PagesLaidOut > 0, "the pages depend on the paragraph: its edit must be laid out");
        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // The fill holds the block objects it was made with: an unreached paragraph replaced by another object is not the one it would read.
    [Fact]
    public void AnUnreachedParagraphReplacedByANewObjectEqualsAFullLayout()
    {
        var (model, layout, far) = Stopped();

        layout.ApplyEdit(TestEdit.InsertText(model, far, 0, Long, replace: true), 1);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // Two blocks changed by one change, the second of them replaced: only a change of one block for one is left to the fill.
    [Fact]
    public void AChangeOfTwoUnreachedBlocksEqualsAFullLayout()
    {
        var (model, layout, _) = Stopped();
        var first = model.Body.Blocks.Count - 2;
        var old = new[] { model.Body.Blocks[first].Clone(), model.Body.Blocks[first + 1].Clone() };
        model.Body.Blocks[first + 1] = LayoutModel.Document(PageTestKit.P("another paragraph " + Long)).Body.Blocks[0];

        layout.ApplyEdit(new BlockChange(StoryRef.Body, model.Body.Blocks, first, 2, 2, old), 1);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    [Fact]
    public void ThePagesAskedForAreThereAfterAnEditFarBeyondThem()
    {
        var (model, layout, far) = Stopped();

        layout.ApplyEdit(TestEdit.InsertText(model, far, 0, Long), 5);

        Assert.True(layout.LaidOutPages > 5, "pages laid out: " + layout.LaidOutPages);
        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // The section a paragraph ends is read when the layout is made: new properties on an unreached break start the layout over.
    [Fact]
    public void NewPropertiesOfAnUnreachedSectionBreakEqualAFullLayout()
    {
        var body = PageTestKit.Numbered("paragraph {0}", 40) + PageTestKit.PEnd("the end of the first section", PageTestKit.TallFor(6)) + PageTestKit.P("the second section") + PageTestKit.TallFor(6);
        var (model, layout, _) = Stopped(LayoutModel.Document(body));
        var index = model.Body.Blocks.ToList().FindIndex(b => b is Paragraph { SectionBreak: not null });
        var ends = (Paragraph)model.Body.Blocks[index];
        var before = ends.Clone();
        ends.SectionBreak = ((Paragraph)LayoutModel.Document(PageTestKit.PEnd("x", PageTestKit.TallFor(3))).Body.Blocks[0]).SectionBreak;

        layout.ApplyEdit(new BlockChange(StoryRef.Body, model.Body.Blocks, index, 1, 1, [before]), 1);

        LayoutOracle.AssertEqualToFull(layout, model);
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

    // The corpus cases in which edits are left to the fill. In the others the layout is complete after its first page, or every edited place is already within its reach.
    private static readonly HashSet<(string, LayoutMode)> s_reachTheFill =
    [
        ("poi-60316", LayoutMode.Pages), ("poi-60329", LayoutMode.Pages), ("poi-60329", LayoutMode.Flow), ("poi-bug54849", LayoutMode.Pages), ("poi-bug54849", LayoutMode.Flow),
        ("poi-complex-numbered-lists", LayoutMode.Pages), ("poi-endnotes", LayoutMode.Pages), ("poi-page-specific-head-foot", LayoutMode.Pages), ("poi-table-columns", LayoutMode.Pages),
        ("thesis", LayoutMode.Pages), ("thesis", LayoutMode.Flow),
        ("generated-revisions", LayoutMode.Pages), ("generated-revisions", LayoutMode.Flow), ("poi-58067", LayoutMode.Pages),
    ];

    // Over the compatibility corpus: a layout stopped after its first page, then edits in place in up to some forty paragraphs spread over the body (table cells and content controls included).
    [Theory]
    [MemberData(nameof(CorpusFiles))]
    public void EditsOnAStoppedLayoutOfACorpusFileEqualAFullLayout(string id, LayoutMode mode)
    {
        using var file = DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", id, id + ".docx"));
        var model = file.Model;
        var options = new LayoutOptions(mode);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        layout.LayOutThrough(0);
        var count = TestEdit.Paragraphs(model).Count;
        var left = 0;
        for (var i = 0; i < count; i += Math.Max(1, count / 40))
        {
            var paragraph = TestEdit.Paragraphs(model)[i].Paragraph;
            layout.ApplyEdit(TestEdit.InsertText(model, paragraph, 0, Long), 0);
            left += layout.PagesLaidOut == 0 ? 1 : 0;
        }

        Assert.True(s_reachTheFill.Contains((id, mode)) == (left > 0), $"{id} {mode}: {left} edits left to the fill");
        LayoutOracle.AssertEqualToFull(layout, model, options, $"{id} {mode}");
    }

    [Fact]
    public async Task ATableOfContentsLaysOutNoPageForTheBookmarksBeyondThePagesInView()
    {
        using var file = DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx"));
        var model = file.Model;
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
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
