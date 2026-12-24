using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>Edits after which an incremental layout once went on from, or stopped at, a page that no longer was right: old pages stayed.</summary>
public sealed class StaleResumeTests
{
    // Bookmark marks between two paragraphs: they take no room and the filler does not count them when it looks ahead.
    private static string Marks(int count)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            builder.Append(CultureInfo.InvariantCulture, $"<w:bookmarkStart w:id=\"{i}\" w:name=\"m{i}\"/><w:bookmarkEnd w:id=\"{i}\"/>");
        }

        return builder.ToString();
    }

    // A page of six lines with three taken: the head keeps with the next paragraph, which keeps with a last one of two lines held together, so all three go to the next page.
    // Once the last one is one line they fit, and the head belongs to the first page again, however many marks stand between it and the edit.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 1)]
    [InlineData(10, 0)]
    [InlineData(10, 100)]
    [InlineData(40, 1)]
    public void AnEditBehindMarksBringsTheParagraphThatKeepsWithItBack(int marks, int through)
    {
        var body = PageTestKit.Numbered("before {0}", 3) + PageTestKit.P("head", "<w:keepNext/>") + Marks(marks) + PageTestKit.P("middle", "<w:keepNext/>")
            + "<w:p><w:pPr><w:keepLines/></w:pPr><w:r><w:t>last</w:t><w:br/><w:t>and its second line</w:t></w:r></w:p>"
            + PageTestKit.Numbered("after {0}", 12) + PageTestKit.TallFor(6);
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        Assert.StartsWith("head", layout.Page(1).Text, StringComparison.Ordinal);

        var last = TestEdit.Paragraphs(model).Select(p => p.Paragraph).Single(p => TestEdit.TextOf(p).StartsWith("last", StringComparison.Ordinal));
        var index = TestEdit.TopLevelIndex(model, last);
        var replacement = (Paragraph)LayoutModel.Document(PageTestKit.P("last", "<w:keepLines/>")).Body.Blocks[0];
        model.Body.Blocks[index] = replacement;
        layout.ApplyEdit(new BlockChange(StoryRef.Body, model.Body.Blocks, index, 1, 1, [last]), through);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // The same marks in a layout that has stopped: the paragraph that moved on stands behind what the fill has looked at, so only the walk back over keep with next finds it.
    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    public void AnEditBehindMarksOfTheParagraphAnotherMovedOnToKeepWithEqualsAFullLayout(int marks)
    {
        var body = PageTestKit.P("a", "<w:pageBreakBefore/>") + PageTestKit.P("b" + PageTestKit.Repeat(" words in b", 36), "<w:keepNext/>")
            + "<w:p><w:pPr><w:keepNext/></w:pPr><w:r><w:t>k one</w:t><w:br w:type=\"column\"/><w:t>k two</w:t></w:r></w:p>"
            + Marks(marks) + PageTestKit.P("x", "<w:keepNext/>") + PageTestKit.P("z words in z", "<w:keepLines/>") + PageTestKit.Numbered("after {0}", 30) + PageTestKit.TallFor(4);
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        layout.LayOutThrough(2);

        var added = (Paragraph)LayoutModel.Document(PageTestKit.P("added")).Body.Blocks[0];
        layout.ApplyEdit(TestEdit.InsertBlock(model.Body.Blocks, model.Body.Blocks.Count - 12, added), 2);
        Assert.False(layout.IsComplete);

        var x = TestEdit.Paragraphs(model).Select(p => p.Paragraph).Single(p => TestEdit.TextOf(p) == "x");
        var index = TestEdit.TopLevelIndex(model, x);
        var before = x.Clone();
        x.Properties.SetFlag(XName.Get("pageBreakBefore", LayoutModel.W), true);
        layout.ApplyEdit(new BlockChange(StoryRef.Body, model.Body.Blocks, index, 1, 1, [before]), 0);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // A section that begins behind a blank page records no block for its first page: removing the paragraphs it began with must not let the refill stop there and put the old pages back.
    [Theory]
    [InlineData("oddPage", 1, 0)]
    [InlineData("oddPage", 1, 1)]
    [InlineData("oddPage", 1, 100)]
    [InlineData("oddPage", 2, 0)]
    [InlineData("evenPage", 1, 0)]
    [InlineData("evenPage", 2, 100)]
    public void RemovingTheFirstBlocksOfASectionBehindABlankPageEqualsAFullLayout(string type, int removed, int through)
    {
        // The first section is one page before an odd-page break and two before an even-page one, so a blank page follows it either way.
        var first = type == "oddPage" ? PageTestKit.P("one") : PageTestKit.Numbered("one {0}", 8);
        var body = first + PageTestKit.PEnd("end of section one", PageTestKit.TallFor(6))
            + PageTestKit.P("gone first") + PageTestKit.P("gone second") + PageTestKit.Numbered("stays {0}", 10) + PageTestKit.TallFor(6, $"<w:type w:val=\"{type}\"/>");
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        var at = type == "oddPage" ? 2 : 9;

        for (var i = 0; i < removed; i++)
        {
            layout.ApplyEdit(TestEdit.RemoveBlock(model.Body.Blocks, at), through);
        }

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // The same removal while the rest of the layout is still to be made.
    [Fact]
    public void RemovingTheFirstBlockOfSuchASectionInAStoppedLayoutEqualsAFullLayout()
    {
        var body = PageTestKit.P("one") + PageTestKit.PEnd("end of section one", PageTestKit.TallFor(6))
            + PageTestKit.P("gone") + PageTestKit.Numbered("stays {0}", 60) + PageTestKit.TallFor(6, "<w:type w:val=\"oddPage\"/>");
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        layout.LayOutThrough(4);
        Assert.False(layout.IsComplete);

        layout.ApplyEdit(TestEdit.RemoveBlock(model.Body.Blocks, 2), 0);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // An edit far before such a section still stops at it: the blank page is no reason to lay out the rest of the document again.
    [Fact]
    public void AnEditBeforeASectionBehindABlankPageStillStopsThere()
    {
        var body = PageTestKit.P("one") + PageTestKit.P("two") + PageTestKit.PEnd("end of section one", PageTestKit.TallFor(6))
            + PageTestKit.Numbered("stays {0}", 60) + PageTestKit.TallFor(6, "<w:type w:val=\"oddPage\"/>");
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);

        layout.ApplyEdit(TestEdit.RemoveBlock(model.Body.Blocks, 1), 0);

        Assert.True(layout.IsComplete, "the old pages from the section on were put back");
        Assert.Equal(1, layout.PagesLaidOut);
        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // A paragraph of three lines held together.
    private static string ThreeLines(string first) => $"<w:p><w:pPr><w:keepLines/></w:pPr><w:r><w:t>{first}</w:t><w:br/><w:t>two</w:t><w:br/><w:t>three</w:t></w:r></w:p>";

    // Puts a new first paragraph into a note and gives the change that says so.
    private static BlockChange ReplaceNoteText(StoryRef story, IList<Block> blocks, Block with)
    {
        var before = blocks[0];
        blocks[0] = with;
        return new BlockChange(story, blocks, 0, 1, 1, [before]);
    }

    private static Block Parsed(string xml) => LayoutModel.Document(xml).Body.Blocks[0];

    private static string CitingBody() => PageTestKit.Numbered("before {0}", 3) + "<w:p><w:r><w:t>cites</w:t></w:r>" + ChromeTestKit.FootnoteRef(2) + "</w:p>"
        + PageTestKit.Numbered("after {0}", 12) + PageTestKit.TallFor(6);

    // The line that cites a tall footnote moved to the next page. Once the note is short the line fits the page it left, which shows nothing of the note.
    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void AShrunkFootnoteBringsTheLineThatCitesItBack(int through)
    {
        var note = "<w:footnote w:id=\"2\">" + ThreeLines("note") + "</w:footnote>";
        var model = ChromeTestKit.Document(CitingBody(), footnotes: ChromeTestKit.FootnotesPart(note));
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        Assert.StartsWith("cites", layout.Page(1).Text, StringComparison.Ordinal);

        layout.ApplyEdit(ReplaceNoteText(new StoryRef(StoryKind.Note, "2"), model.Footnotes!.Find(2)!.Content.Blocks, Parsed(PageTestKit.P("short"))), through);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // What a user does: write in a footnote until the line that cites it leaves the page, then take the text out again; also while an input method is composing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFootnoteGrownAndShrunkAgainEqualsAFullLayout(bool preedit)
    {
        var model = ChromeTestKit.Document(CitingBody(), footnotes: ChromeTestKit.FootnotesPart(ChromeTestKit.Footnote(2, "note")));
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        Assert.Contains("cites", layout.Page(0).Text, StringComparison.Ordinal);
        var blocks = model.Footnotes!.Find(2)!.Content.Blocks;
        var paragraph = (Paragraph)blocks[0];
        var story = new StoryRef(StoryKind.Note, "2");
        var longer = PageTestKit.Repeat(" a note that wraps over many lines", 12);

        if (preedit)
        {
            Assert.True(layout.SetPreedit(new TextPosition(story, paragraph, 2), longer, 100));
            Assert.DoesNotContain("cites", layout.Page(0).Text, StringComparison.Ordinal);
            layout.SetPreedit(new TextPosition(story, paragraph, 2), string.Empty, 100);
        }
        else
        {
            var grown = ReplaceNoteText(story, blocks, Parsed(PageTestKit.P("note" + longer)));
            layout.ApplyEdit(grown, 100);
            PageTestKit.Finish(layout);
            Assert.DoesNotContain("cites", layout.Page(0).Text, StringComparison.Ordinal);
            layout.ApplyEdit(ReplaceNoteText(story, blocks, paragraph), 100);
        }

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // The endnotes follow the body, so the paragraphs at its end that keep with the next one look at them: with a shorter endnote they fit the page they left.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 100)]
    [InlineData(10, 100)]
    public void AShrunkEndnoteBringsTheLastParagraphThatKeepsWithItBack(int marks, int through)
    {
        var body = "<w:p><w:r><w:t>cites</w:t></w:r>" + ChromeTestKit.EndnoteRef(2) + "</w:p>" + PageTestKit.Numbered("before {0}", 2)
            + PageTestKit.P("head", "<w:keepNext/>") + Marks(marks) + PageTestKit.TallFor(6);
        var note = "<w:endnote w:id=\"2\">" + ThreeLines("note") + "</w:endnote>";
        var model = ChromeTestKit.Document(body, endnotes: ChromeTestKit.EndnotesPart(note));
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        Assert.StartsWith("head", layout.Page(1).Text, StringComparison.Ordinal);

        layout.ApplyEdit(ReplaceNoteText(new StoryRef(StoryKind.Note, "endnote:2"), model.Endnotes!.Find(2)!.Content.Blocks, Parsed(PageTestKit.P("short"))), through);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // A mark is never placed, so one at the start of a content control must not count as the control placed: a refill that stops where the control begins a page keeps where the control is.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void AControlThatBeginsWithMarksKeepsItsPlaceAfterAStop(int marks)
    {
        var body = PageTestKit.Numbered("before {0}", 6) + "<w:sdt><w:sdtContent>" + Marks(marks) + PageTestKit.P("in the control") + "</w:sdtContent></w:sdt>"
            + PageTestKit.Numbered("after {0}", 12) + PageTestKit.TallFor(6);
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        Assert.StartsWith("in the control", layout.Page(1).Text, StringComparison.Ordinal);

        layout.ApplyEdit(TestEdit.InsertText(model, (Paragraph)model.Body.Blocks[0], 0, "x"), 0);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    // Only the marks of the same control are walked back over: past a mark of the body lies the control the edit emptied, whose old place must not come back.
    [Fact]
    public void AnEmptiedControlBeforeAMarkHasNoPlaceAfterAStop()
    {
        var body = PageTestKit.Numbered("before {0}", 3) + "<w:sdt><w:sdtContent>" + PageTestKit.P("in the control") + "</w:sdtContent></w:sdt>" + Marks(1)
            + PageTestKit.P("next page", "<w:pageBreakBefore/>") + PageTestKit.Numbered("after {0}", 12) + PageTestKit.TallFor(6);
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);

        layout.ApplyEdit(TestEdit.RemoveBlock(((ContentControlBlock)model.Body.Blocks[3]).Content, 0), 0);

        LayoutOracle.AssertEqualToFull(layout, model);
    }
}
