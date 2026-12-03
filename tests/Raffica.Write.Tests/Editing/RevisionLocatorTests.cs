using System.Text;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;

namespace Raffica.Write.Tests.Editing;

public sealed class RevisionLocatorTests
{
    private const string W = LayoutModel.W;

    private static string Stamped(string tag, string inner, int id) => $"<w:{tag} w:id=\"{id}\" w:author=\"Ann\" w:date=\"2026-01-01T00:00:00Z\">{inner}</w:{tag}>";

    private static string Run(string text) => $"<w:r><w:t>{text}</w:t></w:r>";

    private static WordDocument WithNotes(string body)
    {
        var document = LayoutModel.Document(body);
        using var notes = new MemoryStream(Encoding.UTF8.GetBytes($"<w:footnotes xmlns:w=\"{W}\"><w:footnote w:id=\"1\"><w:p>{Stamped("ins", Run("fn"), 4)}</w:p></w:footnote></w:footnotes>"));
        document.Footnotes = NotesXml.Read(notes, "footnotes");
        using var ends = new MemoryStream(Encoding.UTF8.GetBytes($"<w:endnotes xmlns:w=\"{W}\"><w:endnote w:id=\"2\"><w:p>{Stamped("del", "<w:r><w:delText>en</w:delText></w:r>", 5)}</w:p></w:endnote></w:endnotes>"));
        document.Endnotes = NotesXml.Read(ends, "endnotes");
        return document;
    }

    private static TextPosition Start(WordDocument document, int block) => new(StoryRef.Body, (Paragraph)document.Body.Blocks[block], 0);

    [Fact]
    public void NextAndPreviousGoThroughTheBodyThenTheNotesInDocumentOrderAndGoRound()
    {
        var document = WithNotes("<w:p>" + Run("aa ") + Stamped("ins", Run("one"), 1) + "</w:p><w:p>" + Run("bb") + "</w:p><w:p>" + Stamped("del", "<w:r><w:delText>x</w:delText></w:r>", 2) + Run("cc") + "</w:p>");
        var scan = RevisionScanner.Scan(document);
        var order = new List<(StoryRef Story, int Offset)>();
        var caret = (TextPosition?)Start(document, 0);
        for (var i = 0; i < 5; i++)
        {
            var item = RevisionLocator.Step(document, scan, caret, forward: true)!;
            order.Add((item.Story, item.Position.Offset));
            caret = item.Position;
        }

        Assert.Equal(
            [(StoryRef.Body, 3), (StoryRef.Body, 0), (new StoryRef(StoryKind.Note, "1"), 0), (new StoryRef(StoryKind.Note, "endnote:2"), 0), (StoryRef.Body, 3)],
            order);

        // Backwards from the start of the body goes round to the last one (the endnote), then back through the others.
        var back = (TextPosition?)Start(document, 0);
        var seen = new List<StoryRef>();
        for (var i = 0; i < 3; i++)
        {
            var item = RevisionLocator.Step(document, scan, back, forward: false)!;
            seen.Add(item.Story);
            back = item.Position;
        }

        Assert.Equal([new StoryRef(StoryKind.Note, "endnote:2"), new StoryRef(StoryKind.Note, "1"), StoryRef.Body], seen);
        Assert.Equal(4, RevisionLocator.Navigable(document, scan));
    }

    [Fact]
    public void AnItemInAHeaderOrACommentIsNotOffered()
    {
        var document = LayoutModel.Document("<w:p>" + Run("aa") + "</w:p>");
        using var comments = new MemoryStream(Encoding.UTF8.GetBytes($"<w:comments xmlns:w=\"{W}\"><w:comment w:id=\"7\" w:author=\"X\"><w:p>{Stamped("ins", Run("cm"), 6)}</w:p></w:comment></w:comments>"));
        document.Comments = CommentsXml.Read(comments, null);
        var scan = RevisionScanner.Scan(document);
        Assert.Equal(1, scan.Count);
        Assert.Equal(0, RevisionLocator.Navigable(document, scan));
        Assert.Null(RevisionLocator.Step(document, scan, Start(document, 0), forward: true));
    }

    [Fact]
    public void TheRevisionAtTheCaretIsThatOfItsExtent()
    {
        var document = LayoutModel.Document("<w:p>" + Run("ab ") + Stamped("ins", Run("new"), 1) + Run(" cd") + "</w:p>");
        var scan = RevisionScanner.Scan(document);
        var paragraph = (Paragraph)document.Body.Blocks[0];
        TextPosition At(int offset) => new(StoryRef.Body, paragraph, offset);

        Assert.Null(RevisionLocator.At(scan, At(2)));
        Assert.NotNull(RevisionLocator.At(scan, At(3)));
        Assert.NotNull(RevisionLocator.At(scan, At(5)));
        Assert.NotNull(RevisionLocator.At(scan, At(6)));
        Assert.Null(RevisionLocator.At(scan, At(7)));
        Assert.Null(RevisionLocator.At(scan, new TextPosition(new StoryRef(StoryKind.Note, "9"), paragraph, 4)));
    }

    [Fact]
    public void WithoutNotesStepAndNavigableShareOneFilter()
    {
        var document = WithNotes("<w:p>" + Run("aa ") + Stamped("ins", Run("one"), 1) + "</w:p><w:p>" + Run("bb ") + Stamped("ins", Run("two"), 2) + "</w:p>");
        var scan = RevisionScanner.Scan(document);
        Assert.Equal(2, RevisionLocator.Navigable(document, scan, includeNotes: false));
        Assert.Equal(4, RevisionLocator.Navigable(document, scan));

        // From the last change of the body the walk goes round to the first, the notes left out; with them it goes on into the footnote.
        var last = scan.Items.Last(i => i.Story == StoryRef.Body).Position;
        Assert.Equal(StoryRef.Body, RevisionLocator.Step(document, scan, last, forward: true, includeNotes: false)!.Story);
        Assert.Equal(new StoryRef(StoryKind.Note, "1"), RevisionLocator.Step(document, scan, last, forward: true)!.Story);

        // A caret in a note counts as the start of the body when the notes are left out.
        var inNote = scan.Items.Single(i => i.Story == new StoryRef(StoryKind.Note, "1")).Position;
        Assert.Equal(3, RevisionLocator.Step(document, scan, inNote, forward: true, includeNotes: false)!.Position.Offset);

        // An item whose paragraph is not in the document (a stale scan of another model) is in neither.
        var other = WithNotes("<w:p>" + Run("zz") + "</w:p>");
        Assert.Equal(0, RevisionLocator.Navigable(other, scan, includeNotes: false));
        Assert.Null(RevisionLocator.Step(other, scan, null, forward: true, includeNotes: false));
    }

    [Fact]
    public void OffersAnItemExactlyWhenTheWalkCanGoToIt()
    {
        var document = WithNotes("<w:p>" + Run("aa ") + Stamped("ins", Run("one"), 1) + "</w:p><w:p>" + Run("bb") + "</w:p>");
        var scan = RevisionScanner.Scan(document);
        Assert.Equal(3, scan.Count);

        foreach (var notes in new[] { true, false })
        {
            var offered = scan.Items.Count(i => RevisionLocator.Offers(document, i, notes));
            Assert.Equal(RevisionLocator.Navigable(document, scan, notes), offered);
        }

        Assert.All(scan.Items.Where(i => i.Story.Kind == StoryKind.Note), i =>
        {
            Assert.True(RevisionLocator.Offers(document, i));
            Assert.False(RevisionLocator.Offers(document, i, includeNotes: false));
        });
        Assert.True(RevisionLocator.Offers(document, scan.Items.Single(i => i.Story.Kind == StoryKind.Body), includeNotes: false));

        // A change that has been taken out of the document (its paragraph is no longer in the story) is not offered.
        var other = LayoutModel.Document("<w:p>" + Run("zz") + "</w:p>");
        Assert.False(RevisionLocator.Offers(other, scan.Items.Single(i => i.Story.Kind == StoryKind.Body)));
        Assert.Throws<ArgumentNullException>(() => RevisionLocator.Offers(document, null!));
    }
}
