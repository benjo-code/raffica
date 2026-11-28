using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>
/// A page record keeps the piece that goes first on its page, and a record behind the pages an edit laid out is kept while blocks are inserted or removed before it. The piece must name the block where it is now,
/// also when no cached plan makes it (the rest of a paragraph after a manual break) or when it was made before the block moved (a placeholder): a later edit lays out again from that record.
/// </summary>
public sealed class CarriedPieceIndexTests
{
    // Two paragraphs on a first page with room to spare; "second" starts the second page, so that a paragraph inserted before it moves no later page.
    private static string FirstPages(string second) => PageTestKit.P("first") + PageTestKit.P("second to last on the page") + PageTestKit.P(second, "<w:pageBreakBefore/>");

    private static string After => PageTestKit.P("after one") + PageTestKit.P("after two") + PageTestKit.P("after three") + PageTestKit.TallFor(6);

    private static void InsertBeforeThenEditAfter(string body, int carryingPage, string edited)
    {
        var model = LayoutModel.Document(body);
        var layout = DocumentLayout.Create(model, PageTestKit.Fonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        Assert.True(layout.LaidOutPages > carryingPage);

        var inserted = (Paragraph)LayoutModel.Document(PageTestKit.P("inserted")).Body.Blocks[0];
        layout.ApplyEdit(TestEdit.InsertBlock(model.Body.Blocks, 1, inserted), 0);
        Assert.True(layout.IsComplete, "the pages after the first were put back, with the records that begin them");
        Assert.Equal(1, layout.PagesLaidOut);

        var paragraph = TestEdit.Paragraphs(model).Single(p => TestEdit.TextOf(p.Paragraph) == edited).Paragraph;
        layout.ApplyEdit(TestEdit.InsertText(model, paragraph, 0, "x "), carryingPage);
        Assert.Equal(carryingPage, layout.LastResume?.PageIndex);
        Assert.Equal(PageStartKind.Carry, layout.LastResume?.Kind);

        LayoutOracle.AssertEqualToFull(layout, model);
    }

    private const string Broken = "<w:p><w:r><w:t>before the break</w:t><w:br w:type=\"page\"/><w:t>after the break</w:t></w:r></w:p>";

    [Fact]
    public void TheRestOfAParagraphAfterAManualBreakNamesItsBlockAfterBlocksMovedBeforeIt() =>
        InsertBeforeThenEditAfter(FirstPages("on the second page") + Broken + After, 2, "after two");

    // The same through the editor, as a user meets it in a document with a manual page break: Enter on the first page, then typing on a page behind the break.
    [Fact]
    public void EnterBeforeAManualBreakAndTypingBehindItEqualAFullLayout()
    {
        var model = LayoutModel.Document(FirstPages("on the second page") + Broken + After);
        var layout = DocumentLayout.Create(model, PageTestKit.Fonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        var editor = new TextEditor(model, (story, paragraph) => layout.ProjectionHost(story, paragraph));

        Type(editor, layout, "first", 5, "\n", 0);
        Type(editor, layout, "after two", 0, "x", 2);

        Assert.Equal(PageStartKind.Carry, layout.LastResume?.Kind);
        LayoutOracle.AssertEqualToFull(layout, model);

        void Type(TextEditor with, DocumentLayout pages, string text, int offset, string typed, int through)
        {
            var at = new TextPosition(StoryRef.Body, TestEdit.Paragraphs(model).Single(p => TestEdit.TextOf(p.Paragraph) == text).Paragraph, offset);
            foreach (var change in with.InsertText(new TextRange(at, at), typed).ChangesInApplyOrder())
            {
                pages.ApplyEdit(change, through);
            }
        }
    }

    [Fact]
    public void APlaceholderThatMovedToTheNextPageNamesItsBlockAfterBlocksMovedBeforeIt()
    {
        // An element the layout cannot draw, taller than the one line left on the second page: it goes to the third.
        var unknown = "<w:customThing/>";
        var filling = PageTestKit.P("filling one") + PageTestKit.P("filling two") + PageTestKit.P("filling three") + PageTestKit.P("filling four");
        InsertBeforeThenEditAfter(FirstPages("on the second page") + filling + unknown + After, 2, "after two");
    }
}
