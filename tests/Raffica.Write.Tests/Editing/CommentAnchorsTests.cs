using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The anchors and threads of comments (milestone 4.6b, <c>Docs/write-word-check.md</c>, "Comments"): where a comment's range lies in the projection offsets of the layout, which shapes of a file are odd and why, and
/// that the markers survive an edit. The shapes of Word's own files come from <c>TestData/Word46b</c>; the odd ones are made by hand after the rows of that section.
/// </summary>
public sealed class CommentAnchorsTests
{
    private static readonly XNamespace W = XmlSnippets.W;
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";

    private const string Namespaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" xmlns:w15=\"http://schemas.microsoft.com/office/word/2012/wordml\"";

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Start(int id) => $"<w:commentRangeStart w:id=\"{id}\"/>";

    private static string End(int id) => $"<w:commentRangeEnd w:id=\"{id}\"/>";

    private static string Reference(int id) => $"<w:r><w:rPr><w:rStyle w:val=\"CommentReference\"/></w:rPr><w:commentReference w:id=\"{id}\"/></w:r>";

    private static string Closed(int id) => End(id) + Reference(id);

    private static string CommentXml(int id, string text, string? paraId = null) =>
        $"<w:comment w:id=\"{id}\" w:author=\"Ann\" w:initials=\"A\" w:date=\"2026-12-04T10:00:00Z\"><w:p{(paraId is null ? string.Empty : $" w14:paraId=\"{paraId}\"")}>{R(text)}</w:p></w:comment>";

    private static CommentCollection CommentsOf(string comments, string? extended = null)
    {
        using var part = new MemoryStream(Encoding.UTF8.GetBytes($"<w:comments {Namespaces}>{comments}</w:comments>"));
        using var ext = extended is null ? null : new MemoryStream(Encoding.UTF8.GetBytes($"<w15:commentsEx {Namespaces}>{extended}</w15:commentsEx>"));
        return CommentsXml.Read(part, ext);
    }

    private static WordDocument Doc(string body, string comments, string? extended = null)
    {
        var document = LayoutModel.Document(body, LayoutModel.StylesPart(string.Empty));
        document.Comments = CommentsOf(comments, extended);
        return document;
    }

    private static Paragraph Para(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    // The host of the editor and of the reader in these tests: a comment reference takes no room (as the layout's host says), a PAGE field shows "123", a footnote reference "[1]".
    private sealed class Host : IProjectionHost
    {
        public string? FieldValue(string instruction) => instruction.Contains("PAGE", StringComparison.Ordinal) ? "123" : null;

        public string? NoteMarkText(RunContent reference) => reference is FootnoteReference ? "[1]" : null;

        public bool IsHidden(Run run) => run.Properties.Children.Any(c => c.Name.LocalName == "vanish");

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    private static readonly Host s_host = new();

    private static IProjectionHost HostOf(StoryRef story, Paragraph paragraph) => s_host;

    private static TextEditor EditorOf(WordDocument document) => new(document, HostOf, format: new LayoutEffectiveFormat(document));

    private static (WordDocument Document, string Name) FromWord(string file, string step)
    {
        var xml = XDocument.Load(Path.Combine(TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word46b", file + ".xml"));
        var found = xml.Root!.Elements("step").Single(e => (string?)e.Attribute("name") == step);
        var body = string.Concat(found.Element(W + "body")!.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting)));
        var document = LayoutModel.Document(body, LayoutModel.StylesPart(string.Empty));
        using var comments = new MemoryStream(Encoding.UTF8.GetBytes(found.Element("comments")!.Elements().Single().ToString(SaveOptions.DisableFormatting)));
        using var extended = found.Element("commentsExtended")?.Elements().SingleOrDefault() is { } ext ? new MemoryStream(Encoding.UTF8.GetBytes(ext.ToString(SaveOptions.DisableFormatting))) : null;
        document.Comments = CommentsXml.Read(comments, extended);
        return (document, file);
    }

    private static int IndexOf(WordDocument document, Paragraph paragraph) => document.Body.Blocks.IndexOf(paragraph);

    // The anchors as text, the paragraph named by its index in the body (a paragraph object changes with an undo): "id:problem:para@start-para@end".
    private static string Describe(WordDocument document, IEnumerable<CommentAnchor> anchors) => string.Join(
        "; ",
        anchors.Select(a => string.Create(CultureInfo.InvariantCulture, $"{a.Id}:{a.Problem}:{IndexOf(document, a.Start.Paragraph)}@{a.Start.Offset}-{IndexOf(document, a.End.Paragraph)}@{a.End.Offset}")));

    [Fact]
    public void TheAnchorOfAWordCommentIsItsRange()
    {
        var (document, _) = FromWord("comment-on-word", "saved");

        var anchor = Assert.Single(CommentAnchors.Read(document));

        Assert.Equal(0, anchor.Id);
        Assert.Equal(CommentProblem.None, anchor.Problem);
        Assert.Equal(StoryRef.Body, anchor.Story);
        Assert.Same(Para(document, 0), anchor.Start.Paragraph);
        Assert.Equal(10, anchor.Start.Offset);
        Assert.Equal(13, anchor.End.Offset);
        Assert.Equal("two", ParagraphProjection.Build(Para(document, 0), ProjectionHost.Plain).Text[anchor.Start.Offset..anchor.End.Offset]);
        var thread = Assert.Single(CommentAnchors.Threads(document));
        Assert.Equal(0, thread.Root.Id);
    }

    [Fact]
    public void TheCommentOfTheCorpusFileHasOnlyItsReferenceRun()
    {
        using var file = Raffica.Write.Docx.DocxFile.Open(Path.Combine(TestData.Root, "testdata", "write-corpus", "poi-comment", "poi-comment.docx"));

        var anchor = Assert.Single(CommentAnchors.Read(file.Model));

        Assert.Equal(CommentProblem.NoMarkers, anchor.Problem);
        Assert.Equal(anchor.Start, anchor.End);
        Assert.Same(file.Model.Body.Blocks[0], anchor.Start.Paragraph);
        Assert.Single(CommentAnchors.Threads(file.Model));
    }

    [Fact]
    public void ARangeAcrossParagraphsHasTwoPositions()
    {
        var (document, _) = FromWord("comment-two-paragraphs", "saved");

        var anchor = Assert.Single(CommentAnchors.Read(document));

        Assert.Equal(CommentProblem.None, anchor.Problem);
        Assert.Same(Para(document, 0), anchor.Start.Paragraph);
        Assert.Equal(14, anchor.Start.Offset);
        Assert.Same(Para(document, 1), anchor.End.Paragraph);
        Assert.Equal(9, anchor.End.Offset);
    }

    [Fact]
    public void ACommentInATableCellIsReadInItsCellParagraph()
    {
        var (document, _) = FromWord("comment-table-cell", "plus-part-of-cell");

        var anchors = CommentAnchors.Read(document);

        Assert.Equal(2, anchors.Count);
        Assert.All(anchors, a => Assert.Equal(CommentProblem.None, a.Problem));
        Assert.Equal((0, 10), (anchors[0].Start.Offset, anchors[0].End.Offset));
        Assert.Equal((0, 1), (anchors[1].Start.Offset, anchors[1].End.Offset));
        Assert.NotSame(anchors[0].Start.Paragraph, anchors[1].Start.Paragraph);
        Assert.Equal("alpha beta", ParagraphProjection.Build(anchors[0].Start.Paragraph, ProjectionHost.Plain).Text.TrimEnd(ParagraphProjection.ObjectChar));
    }

    [Fact]
    public void CommentsInAHeaderANoteAndAControlHaveTheirOwnStory()
    {
        var document = Doc(
            P(R("Body") + Start(0) + R(" text") + Closed(0)) + $"<w:sdt><w:sdtPr/><w:sdtContent>{P(Start(2) + R("In a control") + Closed(2))}</w:sdtContent></w:sdt>",
            CommentXml(0, "a") + CommentXml(1, "b") + CommentXml(2, "c"));
        var header = new Story(new OoxmlRoot(W + "hdr", [new XAttribute(XNamespace.Xmlns + "w", XmlSnippets.W)]));
        var headerParagraph = new Paragraph();
        headerParagraph.Inlines.Add(new CommentRangeStart(1));
        var headerRun = new Run();
        headerRun.Content.Add(new TextContent("Header"));
        headerParagraph.Inlines.Add(headerRun);
        headerParagraph.Inlines.Add(new CommentRangeEnd(1));
        var reference = new Run();
        reference.Content.Add(new CommentReference(1));
        headerParagraph.Inlines.Add(reference);
        header.Blocks.Add(headerParagraph);
        document.HeadersFooters["rId9"] = new HeaderFooterPart(header);

        var anchors = CommentAnchors.Read(document);

        Assert.Equal([0, 2, 1], anchors.Select(a => a.Id));
        Assert.Equal(StoryRef.Body, anchors[0].Story);
        Assert.Equal(StoryRef.Body, anchors[1].Story);
        Assert.Equal(new StoryRef(StoryKind.HeaderFooter, "rId9"), anchors[2].Story);
        Assert.All(anchors, a => Assert.Equal(CommentProblem.None, a.Problem));
        Assert.Equal((0, 6), (anchors[2].Start.Offset, anchors[2].End.Offset));
        Assert.Equal(["a", "c", "b"], CommentAnchors.Threads(document).Select(t => CommentText.PlainText(t.Root)));
    }

    [Fact]
    public void OddCommentsAreListedWithAReasonNoMarkers()
    {
        // A reference run and no range markers: Word keeps the comment with an empty scope at the reference run.
        var document = Doc(P(R("Alpha ") + Reference(0) + R("beta")), CommentXml(0, "x"));

        var anchor = Assert.Single(CommentAnchors.Read(document));

        Assert.Equal(CommentProblem.NoMarkers, anchor.Problem);
        Assert.Equal(anchor.Start, anchor.End);
        Assert.Equal(6, anchor.Start.Offset);
        Assert.Single(CommentAnchors.Threads(document));
    }

    [Fact]
    public void OddCommentsAreListedWithAReasonOnlyAStartMarker()
    {
        var document = Doc(P(R("Alpha ") + Start(0) + R("beta")), CommentXml(0, "x"));

        var anchor = Assert.Single(CommentAnchors.Read(document));

        Assert.Equal(CommentProblem.NoMarkers, anchor.Problem);
        Assert.Equal(anchor.Start, anchor.End);
        Assert.Equal(6, anchor.Start.Offset);
    }

    [Fact]
    public void OddCommentsAreListedWithAReasonMarkersWithoutComment()
    {
        var document = Doc(P(R("Alpha ") + Start(7) + R("beta") + End(7) + R(" gamma")) + P(R("A ") + Reference(9)), CommentXml(0, "x"));

        var anchors = CommentAnchors.Read(document);

        Assert.Equal([7, 9], anchors.Select(a => a.Id));
        Assert.All(anchors, a => Assert.Equal(CommentProblem.MarkersWithoutComment, a.Problem));
        Assert.Equal((6, 10), (anchors[0].Start.Offset, anchors[0].End.Offset));
        Assert.Equal(anchors[1].Start, anchors[1].End);
        Assert.Equal(2, anchors[1].Start.Offset);

        // The one comment of the file has no place at all: no anchor, but the thread is listed.
        Assert.Equal([0], CommentAnchors.Threads(document).Select(t => t.Root.Id));
    }

    [Fact]
    public void OddCommentsAreListedWithAReasonEndBeforeStart()
    {
        // Word reads an empty scope at the place of the end marker.
        var document = Doc(P(R("Alpha ") + Closed(0) + R("beta ") + Start(0) + R("gamma")), CommentXml(0, "x"));

        var anchor = Assert.Single(CommentAnchors.Read(document));

        Assert.Equal(CommentProblem.EndBeforeStart, anchor.Problem);
        Assert.Equal(anchor.Start, anchor.End);
        Assert.Equal(6, anchor.Start.Offset);
    }

    [Fact]
    public void OddCommentsAreListedWithAReasonDuplicateId()
    {
        // Two comments with id 0 and two sets of markers: matched in document order, as Word does.
        var document = Doc(P(R("one ") + Start(0) + R("first") + Closed(0) + R(" two ") + Start(0) + R("second") + Closed(0)), CommentXml(0, "A") + CommentXml(0, "B"));

        var anchors = CommentAnchors.Read(document);

        Assert.Equal(2, anchors.Count);
        Assert.All(anchors, a => Assert.Equal(CommentProblem.DuplicateId, a.Problem));
        Assert.Equal((4, 9), (anchors[0].Start.Offset, anchors[0].End.Offset));
        Assert.Equal((14, 20), (anchors[1].Start.Offset, anchors[1].End.Offset));

        // The k-th anchor of an id belongs to the k-th comment of that id in the part.
        var comments = document.Comments!.Comments.Where(c => c.Id == 0).ToList();
        Assert.Equal(["A", "B"], comments.Select(CommentText.PlainText));
    }

    [Fact]
    public void OddCommentsAreListedWithAReasonMissingParent()
    {
        var document = Doc(
            P(R("Alpha ") + Start(0) + R("beta") + Closed(0)),
            CommentXml(0, "x", "10000001"),
            "<w15:commentEx w15:paraId=\"10000001\" w15:paraIdParent=\"99999999\" w15:done=\"0\"/>");

        var anchor = Assert.Single(CommentAnchors.Read(document));
        var thread = Assert.Single(CommentAnchors.Threads(document));

        Assert.Equal(CommentProblem.MissingParent, anchor.Problem);
        Assert.Equal(0, thread.Root.Id);
        Assert.Empty(thread.Replies);
        Assert.Equal((6, 10), (anchor.Start.Offset, anchor.End.Offset));
    }

    [Fact]
    public void OddCommentsAreListedWithAReasonMarkersButNoReferenceRun()
    {
        // Word drops such a comment on save (it is not found without its reference run), so the pane says why.
        var document = Doc(P(R("Alpha ") + Start(0) + R("beta") + End(0) + R(" gamma")), CommentXml(0, "x"));

        var anchor = Assert.Single(CommentAnchors.Read(document));

        Assert.Equal(CommentProblem.NoReferenceRun, anchor.Problem);
        Assert.Equal((6, 10), (anchor.Start.Offset, anchor.End.Offset));
    }

    [Fact]
    public void EachAnchorIsPairedWithItsOwnCommentAlsoWithADuplicateId()
    {
        var document = Doc(P(R("one ") + Start(0) + R("first") + Closed(0) + R(" two ") + Start(0) + R("second") + Closed(0) + Start(5) + Closed(5)), CommentXml(0, "A") + CommentXml(0, "B") + CommentXml(7, "no place"));
        var comments = document.Comments!.Comments;

        var view = CommentAnchors.View(document, HostOf);

        Assert.Equal(3, view.Anchors.Count);
        Assert.Same(comments[0], view.Anchors[0].Comment);
        Assert.Same(comments[1], view.Anchors[1].Comment);
        Assert.Null(view.Anchors[2].Comment);
        Assert.Equal(CommentProblem.MarkersWithoutComment, view.Anchors[2].Problem);
        Assert.Same(view.Anchors[0], view.AnchorOf(comments[0]));
        Assert.Same(view.Anchors[1], view.AnchorOf(comments[1]));
        Assert.Equal((4, 9), (view.AnchorOf(comments[0])!.Start.Offset, view.AnchorOf(comments[0])!.End.Offset));
        Assert.Equal((14, 20), (view.AnchorOf(comments[1])!.Start.Offset, view.AnchorOf(comments[1])!.End.Offset));
        Assert.Null(view.AnchorOf(comments[2]));
    }

    [Fact]
    public void TheViewGivesEveryThreadItsAnchorsInOnePass()
    {
        var document = Doc(
            P(Start(1) + R("b") + Closed(1) + Start(3) + Closed(3)) + P(Start(0) + R("a") + Closed(0)),
            CommentXml(0, "A", "10000000") + CommentXml(1, "B", "10000001") + CommentXml(3, "reply to B", "10000003") + CommentXml(5, "C", "10000005"),
            "<w15:commentEx w15:paraId=\"10000003\" w15:paraIdParent=\"10000001\" w15:done=\"0\"/>");

        var view = CommentAnchors.View(document, HostOf);

        Assert.Equal(["B", "A", "C"], view.Threads.Select(t => CommentText.PlainText(t.Root)));
        var first = view.Threads[0];
        Assert.Equal(1, view.AnchorOf(first.Root)!.Id);
        Assert.Equal(3, view.AnchorOf(Assert.Single(first.Replies))!.Id);
        Assert.All(view.Threads.Take(2), t => Assert.NotNull(view.AnchorOf(t.Root)));

        // A thread with no place keeps its comment and has no anchor.
        var noPlace = view.Threads[2];
        Assert.Equal("C", CommentText.PlainText(noPlace.Root));
        Assert.Null(view.AnchorOf(noPlace.Root));
        Assert.Equal(CommentAnchors.Threads(document).Select(t => t.Root), view.Threads.Select(t => t.Root));
    }

    [Fact]
    public void TheOffsetsAreThoseOfTheProjectionOfTheHostGiven()
    {
        // A field with a value, a footnote mark and hidden text before the range: the offsets count what the host shows.
        var field = "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> PAGE </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>" + R("1") + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        var document = Doc(
            P(R("A ") + field + R(" B") + "<w:r><w:footnoteReference w:id=\"1\"/></w:r><w:r><w:rPr><w:vanish/></w:rPr><w:t>hidden</w:t></w:r>" + Start(0) + R("text") + Closed(0) + R(" after")),
            CommentXml(0, "x"));
        var paragraph = Para(document, 0);
        var projection = ParagraphProjection.Build(paragraph, s_host);
        var textPiece = projection.Pieces.Single(p => p.Content is TextContent { Text: "text" });

        var anchor = Assert.Single(CommentAnchors.Read(document, HostOf));

        Assert.Equal(textPiece.Start, anchor.Start.Offset);
        Assert.Equal(textPiece.End, anchor.End.Offset);
        Assert.Equal("text", projection.Text[anchor.Start.Offset..anchor.End.Offset]);
        Assert.Equal("A 123 B[1]text after", projection.Text);

        // The same paragraph read with the host of another view (nothing shown but the model) gives other offsets: the host decides.
        var plain = Assert.Single(CommentAnchors.Read(document, (_, _) => ProjectionHost.Plain));
        Assert.NotEqual(anchor.Start.Offset, plain.Start.Offset);
    }

    [Fact]
    public void AReferenceRunInsideATrackedInsertionOrDeletionIsInPlace()
    {
        var document = Doc(
            P(R("Alpha ") + Start(0) + R("beta") + End(0) + "<w:ins w:id=\"1\" w:author=\"A\">" + Reference(0) + "</w:ins>" + R(" gamma")) + P(R("One ") + Start(1) + R("two") + "<w:del w:id=\"2\" w:author=\"A\"><w:r><w:delText>gone</w:delText></w:r>" + End(1) + Reference(1) + "</w:del>" + R(" three")),
            CommentXml(0, "x") + CommentXml(1, "y"));

        var anchors = CommentAnchors.Read(document, HostOf);

        Assert.Equal(2, anchors.Count);
        Assert.All(anchors, a => Assert.Equal(CommentProblem.None, a.Problem));
        Assert.Equal((6, 10), (anchors[0].Start.Offset, anchors[0].End.Offset));
        Assert.Equal((4, 7), (anchors[1].Start.Offset, anchors[1].End.Offset));
        Assert.Equal(["x", "y"], CommentAnchors.Threads(document).Select(t => CommentText.PlainText(t.Root)));
    }

    [Fact]
    public void ACommentInAFootnoteAndAnEndnoteHasTheStoryKeyOfTheNote()
    {
        var document = Doc(P(R("Body")), CommentXml(0, "a") + CommentXml(1, "b"));

        static Story NoteStory(string name, int id)
        {
            var story = new Story(new OoxmlRoot(W + name, [new XAttribute(XNamespace.Xmlns + "w", XmlSnippets.W)]));
            var paragraph = new Paragraph();
            paragraph.Inlines.Add(new CommentRangeStart(id));
            var run = new Run();
            run.Content.Add(new TextContent("Note text"));
            paragraph.Inlines.Add(run);
            paragraph.Inlines.Add(new CommentRangeEnd(id));
            var reference = new Run();
            reference.Content.Add(new CommentReference(id));
            paragraph.Inlines.Add(reference);
            story.Blocks.Add(paragraph);
            return story;
        }

        NotesParts.Ensure(document, NoteType.Footnote).Notes.Add(new Note(4, NoteKind.Normal, NoteStory("footnote", 0)));
        NotesParts.Ensure(document, NoteType.Endnote).Notes.Add(new Note(4, NoteKind.Normal, NoteStory("endnote", 1)));

        var anchors = CommentAnchors.Read(document, HostOf);

        Assert.Equal([0, 1], anchors.Select(a => a.Id));
        Assert.Equal(new StoryRef(StoryKind.Note, "4"), anchors[0].Story);
        Assert.Equal(new StoryRef(StoryKind.Note, "endnote:4"), anchors[1].Story);
        Assert.All(anchors, a => Assert.Equal(CommentProblem.None, a.Problem));
        Assert.All(anchors, a => Assert.Equal((0, 9), (a.Start.Offset, a.End.Offset)));
    }

    [Fact]
    public void ADocumentWithoutCommentsHasNoAnchorsAndNoThreads()
    {
        var document = LayoutModel.Document(P(R("Alpha")), LayoutModel.StylesPart(string.Empty));

        Assert.Empty(CommentAnchors.Read(document));
        Assert.Empty(CommentAnchors.Threads(document));
    }

    [Fact]
    public void AnchorsSurviveTextEditsAndUndo()
    {
        const string Body = "<w:p><w:r><w:t xml:space=\"preserve\">Alpha one </w:t></w:r><w:commentRangeStart w:id=\"0\"/><w:r><w:t>two</w:t></w:r><w:commentRangeEnd w:id=\"0\"/><w:r><w:commentReference w:id=\"0\"/></w:r><w:r><w:t xml:space=\"preserve\"> three four</w:t></w:r></w:p>";

        TextEditor Fresh(out WordDocument document)
        {
            document = Doc(Body, CommentXml(0, "x"));
            return EditorOf(document);
        }

        TextRange Range(WordDocument document, int start, int end) => new(new TextPosition(StoryRef.Body, Para(document, 0), start), new TextPosition(StoryRef.Body, Para(document, 0), end));

        void AssertFound(WordDocument document, string step)
        {
            var anchor = Assert.Single(CommentAnchors.Read(document, HostOf));
            Assert.True(CommentProblem.None == anchor.Problem, step + ": " + anchor.Problem);
            Assert.Same(Para(document, 0), anchor.Start.Paragraph);
            Assert.Same(Para(document, 0), anchor.End.Paragraph);
            Assert.True(anchor.Start.Offset <= anchor.End.Offset, step);
            var thread = Assert.Single(CommentAnchors.Threads(document));
            Assert.Equal(0, thread.Root.Id);
        }

        _ = Fresh(out var untouched);
        var original = Describe(untouched, CommentAnchors.Read(untouched, HostOf));
        Assert.Equal("0:None:0@10-0@13", original);

        // Typing inside the range.
        {
            var editor = Fresh(out var document);
            Assert.NotNull(editor.InsertText(Range(document, 11, 11), "X"));
            AssertFound(document, "type");
            Assert.Equal("0:None:0@10-0@14", Describe(document, CommentAnchors.Read(document, HostOf)));
            editor.History.Undo();
            AssertFound(document, "type, undo");
            Assert.Equal(original, Describe(document, CommentAnchors.Read(document, HostOf)));
        }

        // Text typed after the range and its reference run stays out of it. At the two edges the typed text joins the run in front of the caret: at the end of the range it lands INSIDE the range (the end marker moves behind it),
        // at the start of the range it lands OUTSIDE (the start marker keeps its place in front of the next run and the offsets move on). The reference run takes no room, so offset 13 is both the end of the range and the start of the text behind it.
        foreach (var (at, expected) in new[] { (13, "0:None:0@10-0@14"), (14, "0:None:0@10-0@13"), (23, "0:None:0@10-0@13"), (10, "0:None:0@11-0@14"), (9, "0:None:0@11-0@14") })
        {
            var editor = Fresh(out var document);
            Assert.NotNull(editor.InsertText(Range(document, at, at), "X"));
            AssertFound(document, $"typed at {at}");
            Assert.Equal(expected, Describe(document, CommentAnchors.Read(document, HostOf)));
            editor.History.Undo();
            Assert.Equal(original, Describe(document, CommentAnchors.Read(document, HostOf)));
        }

        // A delete over the whole commented text, and wider.
        foreach (var (start, end) in new[] { (10, 13), (8, 15) })
        {
            var editor = Fresh(out var document);
            Assert.NotNull(editor.Delete(Range(document, start, end)));
            AssertFound(document, $"delete {start}-{end}");
            var anchor = Assert.Single(CommentAnchors.Read(document, HostOf));
            Assert.Equal(anchor.Start.Offset, anchor.End.Offset);
            editor.History.Undo();
            AssertFound(document, "delete, undo");
            Assert.Equal(original, Describe(document, CommentAnchors.Read(document, HostOf)));
            editor.History.Redo();
            AssertFound(document, "delete, redo");
        }

        // A paste over the commented text.
        {
            var editor = Fresh(out var document);
            Assert.NotNull(editor.Paste(Range(document, 10, 13), new ClipboardContent("pasted text", null), _ => true));
            AssertFound(document, "paste");
            editor.History.Undo();
            AssertFound(document, "paste, undo");
            Assert.Equal(original, Describe(document, CommentAnchors.Read(document, HostOf)));
        }

        // Replace all over the commented text.
        {
            var editor = Fresh(out var document);
            var run = editor.Search(new SearchQuery("two"), SearchScope.BodyAndNotes);
            while (!run.IsDone)
            {
                run.Step(50);
            }

            var replaced = editor.ReplaceAll(run.Hits, "2");
            Assert.Equal(1, replaced.Replaced);
            AssertFound(document, "replace all");
            editor.History.Undo();
            AssertFound(document, "replace all, undo");
            Assert.Equal(original, Describe(document, CommentAnchors.Read(document, HostOf)));
        }
    }

    [Fact]
    public void ThreadsGroupRepliesUnderTheirParentAndOrphansLast()
    {
        // B (id 1) comes first in the text with a reply and a reply to the reply; A (id 0) second; D has a parent that is gone; C has no place at all.
        var document = Doc(
            P(Start(1) + R("b") + Closed(1) + Start(3) + Closed(3) + Start(4) + Closed(4)) + P(Start(0) + R("a") + Closed(0)) + P(Start(2) + R("d") + Closed(2)),
            CommentXml(0, "A", "10000000") + CommentXml(1, "B", "10000001") + CommentXml(3, "reply to B", "10000003") + CommentXml(4, "reply to the reply", "10000004") + CommentXml(5, "C", "10000005") + CommentXml(2, "D", "10000002"),
            "<w15:commentEx w15:paraId=\"10000003\" w15:paraIdParent=\"10000001\" w15:done=\"0\"/><w15:commentEx w15:paraId=\"10000004\" w15:paraIdParent=\"10000003\" w15:done=\"0\"/><w15:commentEx w15:paraId=\"10000002\" w15:paraIdParent=\"77777777\" w15:done=\"0\"/>");

        var threads = CommentAnchors.Threads(document);

        Assert.Equal(["B", "A", "D", "C"], threads.Select(t => CommentText.PlainText(t.Root)));
        Assert.Equal(["reply to B", "reply to the reply"], threads[0].Replies.Select(CommentText.PlainText));
        Assert.All(threads.Skip(1), t => Assert.Empty(t.Replies));
    }

    [Fact]
    public void AReplyToAReplyIsAReplyOfTheRootInAWordFile()
    {
        var (document, _) = FromWord("reply-to-reply", "after");

        var thread = Assert.Single(CommentAnchors.Threads(document));
        var anchors = CommentAnchors.Read(document);

        Assert.Equal("Root comment", CommentText.PlainText(thread.Root));
        Assert.Equal(["First reply", "Reply to the reply"], thread.Replies.Select(CommentText.PlainText));
        Assert.Equal(3, anchors.Count);
        Assert.All(anchors, a => Assert.Equal((10, 13), (a.Start.Offset, a.End.Offset)));
    }

    [Fact]
    public void ACycleOfParentsLosesNoComment()
    {
        var document = Doc(
            P(Start(0) + R("a") + Closed(0) + Start(1) + Closed(1)),
            CommentXml(0, "A", "10000000") + CommentXml(1, "B", "10000001"),
            "<w15:commentEx w15:paraId=\"10000000\" w15:paraIdParent=\"10000001\" w15:done=\"0\"/><w15:commentEx w15:paraId=\"10000001\" w15:paraIdParent=\"10000000\" w15:done=\"0\"/>");

        var threads = CommentAnchors.Threads(document);

        Assert.Equal(2, threads.Count + threads.Sum(t => t.Replies.Count));
        Assert.Equal(2, threads.Select(t => t.Root).Concat(threads.SelectMany(t => t.Replies)).Distinct().Count());
    }

    [Fact]
    public void IsPlainIsFalseForALinkAFieldAPictureOrFormattedRuns()
    {
        static Comment Of(string paragraphs)
        {
            using var part = new MemoryStream(Encoding.UTF8.GetBytes($"<w:comments {Namespaces}><w:comment w:id=\"0\" w:author=\"Ann\" w:initials=\"A\">{paragraphs}</w:comment></w:comments>"));
            return CommentsXml.Read(part, null).Comments.Single();
        }

        static string Ru(string inner, string properties = "") => $"<w:r>{(properties.Length == 0 ? string.Empty : $"<w:rPr>{properties}</w:rPr>")}{inner}</w:r>";

        static string Tx(string text, string properties = "") => Ru($"<w:t xml:space=\"preserve\">{text}</w:t>", properties);

        static string Pa(string inner, string properties = "") => $"<w:p>{(properties.Length == 0 ? string.Empty : $"<w:pPr>{properties}</w:pPr>")}{inner}</w:p>";

        var plain = new[]
        {
            Pa(Tx("Plain")),
            Pa(Ru("<w:annotationRef/>", "<w:rStyle w:val=\"CommentReference\"/>") + Tx("After the reference")),
            Pa(Tx("a") + Ru("<w:tab/>") + Tx("b")),
            Pa(Tx("One")) + Pa(Tx("Two")),
            Pa(Tx("Explicitly off", "<w:b w:val=\"false\"/><w:i w:val=\"0\"/><w:u w:val=\"none\"/><w:kern w:val=\"2\"/><w:rFonts w:ascii=\"Liberation Serif\"/><w:sz w:val=\"20\"/>")),
            Pa(Tx("Styled paragraph"), "<w:pStyle w:val=\"CommentText\"/>"),
            Pa(string.Empty),
        };
        var readOnly = new Dictionary<string, string>
        {
            ["bold"] = Pa(Tx("a") + Tx("bold", "<w:b/>")),
            ["noProof"] = Pa(Tx("text", "<w:noProof/>")),
            ["language"] = Pa(Tx("text", "<w:lang w:val=\"de-AT\"/>")),
            ["line break"] = Pa(Tx("a") + Ru("<w:br/>") + Tx("c")),
            ["line break with clear"] = Pa(Tx("a") + Ru("<w:br w:clear=\"all\"/>") + Tx("c")),
            ["column break"] = Pa(Ru("<w:br w:type=\"column\"/>")),
            ["italic"] = Pa(Tx("italic", "<w:i w:val=\"true\"/>")),
            ["colour"] = Pa(Tx("red", "<w:color w:val=\"FF0000\"/>")),
            ["highlight"] = Pa(Tx("marked", "<w:highlight w:val=\"yellow\"/>")),
            ["character style"] = Pa(Tx("styled", "<w:rStyle w:val=\"Strong\"/>")),
            ["link"] = Pa("<w:hyperlink w:anchor=\"x\">" + Tx("link") + "</w:hyperlink>"),
            ["field"] = Pa(Ru("<w:fldChar w:fldCharType=\"begin\"/>") + Ru("<w:instrText> PAGE </w:instrText>") + Ru("<w:fldChar w:fldCharType=\"separate\"/>") + Tx("1") + Ru("<w:fldChar w:fldCharType=\"end\"/>")),
            ["simple field"] = Pa("<w:fldSimple w:instr=\" PAGE \">" + Tx("1") + "</w:fldSimple>"),
            ["picture"] = Pa(Ru("<w:pict/>")),
            ["page break"] = Pa(Ru("<w:br w:type=\"page\"/>")),
            ["tracked insertion"] = Pa("<w:ins w:id=\"1\" w:author=\"A\">" + Tx("new") + "</w:ins>"),
            ["tracked deletion"] = Pa("<w:del w:id=\"1\" w:author=\"A\"><w:r><w:delText>old</w:delText></w:r></w:del>"),
            ["bookmark"] = Pa("<w:bookmarkStart w:id=\"3\" w:name=\"b\"/>" + Tx("x") + "<w:bookmarkEnd w:id=\"3\"/>"),
            ["alignment"] = Pa(Tx("centred"), "<w:jc w:val=\"center\"/>"),
            ["numbering"] = Pa(Tx("item"), "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr>"),
            ["table"] = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"1000\"/></w:tblGrid><w:tr><w:tc>" + Pa(Tx("cell")) + "</w:tc></w:tr></w:tbl>",
            ["symbol"] = Pa(Ru("<w:sym w:font=\"Symbol\" w:char=\"F0B7\"/>")),
            ["note reference"] = Pa(Ru("<w:footnoteReference w:id=\"1\"/>")),
        };

        foreach (var paragraphs in plain)
        {
            Assert.True(CommentText.IsPlain(Of(paragraphs)), paragraphs);
        }

        foreach (var (name, paragraphs) in readOnly)
        {
            Assert.False(CommentText.IsPlain(Of(paragraphs)), name);
        }
    }

    [Fact]
    public void TheTextOfACommentIsItsParagraphsJoinedByNewlines()
    {
        var comment = CommentsOf(
            "<w:comment w:id=\"0\" w:author=\"Ann\"><w:p><w:r><w:annotationRef/></w:r><w:r><w:t>First</w:t></w:r><w:r><w:tab/></w:r><w:r><w:t>tab</w:t></w:r></w:p><w:p><w:r><w:t>Second</w:t></w:r><w:r><w:br/></w:r><w:r><w:t>line</w:t></w:r></w:p><w:p/></w:comment>").Comments.Single();

        Assert.Equal(["First\ttab", "Second\nline", string.Empty], CommentText.Paragraphs(comment));
        Assert.Equal("First\ttab\nSecond\nline\n", CommentText.PlainText(comment));

        // The line break shows as a newline, but a rewrite would make it a paragraph break and change the paragraph the thread is keyed by: read-only.
        Assert.False(CommentText.IsPlain(comment));
    }

    [Theory]
    [InlineData("comment-on-word", "saved", true)]
    [InlineData("reply", "two-replies", true)]
    [InlineData("comment-text-paragraphs-and-format", "two-paragraphs", true)]
    [InlineData("comment-text-paragraphs-and-format", "bold-word", false)]
    public void ACommentWordWroteIsPlainUnlessItIsFormatted(string file, string step, bool plain)
    {
        var (document, _) = FromWord(file, step);

        Assert.NotEmpty(document.Comments!.Comments);
        Assert.All(document.Comments.Comments, c => Assert.Equal(plain, CommentText.IsPlain(c)));
    }

    [Fact]
    public void TheTextOfAReadOnlyCommentIsStillReadable()
    {
        var comment = CommentsOf(
            "<w:comment w:id=\"0\"><w:p><w:r><w:t>Before </w:t></w:r><w:hyperlink w:anchor=\"x\"><w:r><w:t>link</w:t></w:r></w:hyperlink><w:r><w:pict/></w:r><w:r><w:t> after</w:t></w:r></w:p></w:comment>").Comments.Single();

        Assert.False(CommentText.IsPlain(comment));
        Assert.Equal("Before link after", CommentText.PlainText(comment));
    }

    private static string Many(int comments, bool oneParagraph)
    {
        var body = new StringBuilder();
        for (var i = 0; i < comments; i++)
        {
            var inner = R("word ") + Start(i) + R("range") + Closed(i);
            body.Append(oneParagraph ? inner : P(inner));
        }

        return oneParagraph ? P(body.ToString()) : body.ToString();
    }

    private static string ManyComments(int comments)
    {
        var xml = new StringBuilder();
        for (var i = 0; i < comments; i++)
        {
            xml.Append(CommentXml(i, "comment " + i.ToString(CultureInfo.InvariantCulture), (0x10000000 + i).ToString("X8", CultureInfo.InvariantCulture)));
        }

        return xml.ToString();
    }

    private static string ManyReplies(int comments)
    {
        // Every tenth comment is a reply to the one before it.
        var xml = new StringBuilder();
        for (var i = 1; i < comments; i += 10)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<w15:commentEx w15:paraId=\"{0x10000000 + i:X8}\" w15:paraIdParent=\"{0x10000000 + i - 1:X8}\" w15:done=\"0\"/>");
        }

        return xml.ToString();
    }

    /// <summary>The time bounds of the anchor view; each class that asserts a time runs alone (<see cref="WallClockGroup"/>).</summary>
    [Collection(WallClockGroup.Name)]
    public sealed class Cost
    {
        private const int Count = 5_000;

        private static readonly TimeSpan Bound = TimeSpan.FromSeconds(2);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AThousandAnchorsAreReadInOnePass(bool oneParagraph)
        {
            var document = Doc(Many(Count, oneParagraph), ManyComments(Count), ManyReplies(Count));

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var anchors = CommentAnchors.Read(document);
            var threads = CommentAnchors.Threads(document);
            watch.Stop();

            Assert.True(watch.Elapsed < Bound, string.Create(CultureInfo.InvariantCulture, $"{watch.Elapsed.TotalSeconds:0.00} s"));
            Assert.Equal(Count, anchors.Count);
            Assert.All(anchors, a => Assert.Equal(CommentProblem.None, a.Problem));
            Assert.Equal(Count - (Count / 10), threads.Count);
            Assert.Equal(Count / 10, threads.Sum(t => t.Replies.Count));
            Assert.Equal(Enumerable.Range(0, Count), anchors.Select(a => a.Id));
        }
    }
}
