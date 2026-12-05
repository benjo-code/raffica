using System.Text;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// What a comment command reads (the fix after the Linux laptop run of milestone 4.6b, <c>Docs/DECISIONS.md</c>, "Raffica Write: the comments limit (M4.6b)", amendment): the command acts on one thread, so it reads the
/// comments part for the thread and the sites of that thread's markers, projects the one paragraph its caret stands in and walks the document once for the id of a new comment. It never reads the anchors of every comment
/// (a projection of every paragraph that holds a marker, hundreds of them on a document with hundreds of comments). The two reads it uses instead are checked here against the full one, and the cost is pinned by counting.
/// </summary>
public sealed class CommentCommandCostTests
{
    private const string Namespaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" xmlns:w15=\"http://schemas.microsoft.com/office/word/2012/wordml\"";

    private const string Normal = "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>";

    private static readonly CommentAuthor s_author = new("Ann", "A");

    // A comment reference takes no room (as the layout's host says), a PAGE field shows "123", a footnote reference "[1]", hidden text takes none: the offsets then differ from a plain projection in the paragraphs that hold them.
    private sealed class Host : IProjectionHost
    {
        public string? FieldValue(string instruction) => instruction.Contains("PAGE", StringComparison.Ordinal) ? "123" : null;

        public string? NoteMarkText(RunContent reference) => reference is FootnoteReference ? "[1]" : null;

        public bool IsHidden(Run run) => run.Properties.Children.Any(c => c.Name.LocalName == "vanish");

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    private static readonly Host s_host = new();

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Start(int id) => $"<w:commentRangeStart w:id=\"{id}\"/>";

    private static string End(int id) => $"<w:commentRangeEnd w:id=\"{id}\"/>";

    private static string Reference(int id) => $"<w:r><w:rPr><w:rStyle w:val=\"CommentReference\"/></w:rPr><w:commentReference w:id=\"{id}\"/></w:r>";

    private static string Closed(int id) => End(id) + Reference(id);

    private static string CommentXml(int id, string text, string? paraId = null) =>
        $"<w:comment w:id=\"{id}\" w:author=\"Ann\" w:initials=\"A\" w:date=\"2026-12-04T10:00:00Z\"><w:p{(paraId is null ? string.Empty : $" w14:paraId=\"{paraId}\"")}>{R(text)}</w:p></w:comment>";

    private static WordDocument Doc(string body, string comments, string? extended = null)
    {
        var document = LayoutModel.Document(body, LayoutModel.StylesPart(Normal));
        using var part = new MemoryStream(Encoding.UTF8.GetBytes($"<w:comments {Namespaces}>{comments}</w:comments>"));
        using var ext = extended is null ? null : new MemoryStream(Encoding.UTF8.GetBytes($"<w15:commentsEx {Namespaces}>{extended}</w15:commentsEx>"));
        document.Comments = CommentsXml.Read(part, ext);
        return document;
    }

    private static IProjectionHost HostOf(StoryRef story, Paragraph paragraph) => s_host;

    private static string Parent(string paraId, string parent) => $"<w15:commentEx w15:paraId=\"{paraId}\" w15:paraIdParent=\"{parent}\" w15:done=\"0\"/>";

    // Every shape the full read has a rule for: threads with replies and a reply to a reply, a parent that is gone, a cycle, a comment with no place, ids that repeat.
    private static IEnumerable<WordDocument> ThreadDocuments()
    {
        yield return Doc(
            P(Start(1) + R("b") + Closed(1) + Start(3) + Closed(3) + Start(4) + Closed(4)) + P(Start(0) + R("a") + Closed(0)) + P(Start(2) + R("d") + Closed(2)),
            CommentXml(0, "A", "10000000") + CommentXml(1, "B", "10000001") + CommentXml(3, "reply to B", "10000003") + CommentXml(4, "reply to the reply", "10000004") + CommentXml(5, "C", "10000005") + CommentXml(2, "D", "10000002"),
            Parent("10000003", "10000001") + Parent("10000004", "10000003") + Parent("10000002", "77777777"));
        yield return Doc(
            P(Start(0) + R("a") + Closed(0) + Start(1) + Closed(1)),
            CommentXml(0, "A", "10000000") + CommentXml(1, "B", "10000001"),
            Parent("10000000", "10000001") + Parent("10000001", "10000000"));
        yield return Doc(
            P(Start(0) + R("a") + Closed(0) + Start(1) + Closed(1) + Start(2) + Closed(2)),
            CommentXml(0, "A", "10000000") + CommentXml(1, "B", "10000001") + CommentXml(2, "C", "10000002"),
            Parent("10000001", "10000000") + Parent("10000002", "10000002"));
        yield return Doc(
            P(R("one ") + Start(0) + R("first") + Closed(0) + R(" two ") + Start(0) + R("second") + Closed(0)),
            CommentXml(0, "A", "10000000") + CommentXml(0, "B", "10000001") + CommentXml(0, "C", "10000002"),
            Parent("10000001", "10000000"));
        yield return Doc(P(R("none")), string.Empty);
    }

    [Fact]
    public void TheThreadOfACommentIsTheOneTheFullReadListsForEveryShape()
    {
        var compared = 0;
        foreach (var document in ThreadDocuments())
        {
            var threads = CommentAnchors.Threads(document);
            foreach (var comment in document.Comments!.Comments)
            {
                var expected = threads.Single(t => ReferenceEquals(t.Root, comment) || t.Replies.Any(r => ReferenceEquals(r, comment)));

                var thread = CommentAnchors.ThreadOf(document, comment);

                Assert.NotNull(thread);
                Assert.Same(expected.Root, thread!.Root);
                Assert.Equal(expected.Replies, thread.Replies);
                compared++;
            }
        }

        Assert.True(compared >= 11, $"only {compared} comments were compared");
    }

    [Fact]
    public void ACommentThatIsNotInThePartIsInNoThread()
    {
        var document = Doc(P(Start(0) + R("a") + Closed(0)), CommentXml(0, "A"));
        var stranger = new Comment(9, new Story(new OoxmlRoot(XNamespace.Get("http://schemas.openxmlformats.org/wordprocessingml/2006/main") + "comment", [])));

        Assert.Null(CommentAnchors.ThreadOf(document, stranger));
        Assert.Null(CommentAnchors.ThreadOf(LayoutModel.Document(P(R("x")), LayoutModel.StylesPart(Normal)), stranger));
    }

    private static IEnumerable<WordDocument> AnchorDocuments()
    {
        // A plain range, a range with a PAGE field and a hidden run before it, a range across two paragraphs, a note mark before the range.
        yield return Doc(
            P(R("Alpha ") + Start(0) + R("beta") + Closed(0) + R(" gamma")) + P("<w:r><w:rPr><w:vanish/></w:rPr><w:t>hidden</w:t></w:r>" + R("plain ") + Start(1) + R("two") + R(" lines")) + P(R("tail") + Closed(1)),
            CommentXml(0, "A") + CommentXml(1, "B"));
        // A reference and no range, only a start, only an end, an end before its start, no place, a reference in a hidden run.
        yield return Doc(
            P(R("Alpha ") + Reference(0) + R("beta")) + P(R("Alpha ") + Start(1) + R("beta")) + P(R("Alpha ") + End(2) + R("beta")) + P(R("Alpha ") + Closed(3) + R("beta ") + Start(3) + R("gamma"))
            + P(R("x") + "<w:r><w:rPr><w:vanish/></w:rPr><w:commentReference w:id=\"5\"/></w:r>" + R("y")),
            CommentXml(0, "r") + CommentXml(1, "s") + CommentXml(2, "e") + CommentXml(3, "eb") + CommentXml(4, "none") + CommentXml(5, "hidden reference"));
        // Ids that repeat and markers no comment has.
        yield return Doc(
            P(R("one ") + Start(0) + R("first") + Closed(0) + R(" two ") + Start(0) + R("second") + Closed(0)) + P(Start(7) + R("stray") + Closed(7)),
            CommentXml(0, "A") + CommentXml(0, "B"));
        // Ranges inside a table cell and a content control.
        yield return Doc(
            "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc>" + P(R("cell ") + Start(0) + R("text") + Closed(0)) + "</w:tc></w:tr></w:tbl>"
            + $"<w:sdt><w:sdtPr/><w:sdtContent>{P(Start(1) + R("In a control") + Closed(1))}</w:sdtContent></w:sdt>",
            CommentXml(0, "A") + CommentXml(1, "B"));
    }

    [Fact]
    public void TheStartOfACommentIsTheStartOfTheAnchorTheFullReadGivesForEveryShape()
    {
        var compared = 0;
        var withPlace = 0;
        foreach (var document in AnchorDocuments())
        {
            var view = CommentAnchors.View(document, HostOf);
            foreach (var comment in document.Comments!.Comments)
            {
                var expected = view.AnchorOf(comment);
                var sites = CommentOperations.Sites.Read(document, new HashSet<int> { comment.Id });

                var found = CommentAnchors.StartOf(document, HostOf, comment, sites);

                if (expected is null)
                {
                    Assert.Null(found);
                }
                else
                {
                    Assert.NotNull(found);
                    Assert.Equal(expected.Story, found!.Value.Story);
                    Assert.Equal(expected.Start, found.Value.Start);
                    withPlace++;
                }

                // Every id read at once gives the same answer as the one id (the order of the sites does not depend on the filter).
                Assert.Equal(found, CommentAnchors.StartOf(document, HostOf, comment, CommentOperations.Sites.Read(document)));
                compared++;
            }
        }

        Assert.True(compared == 12 && withPlace == 11, $"{compared} compared, {withPlace} with a place");
    }

    [Fact]
    public void TheListingGivesTheThreadsAndTheProblemsOfTheFullReadForEveryShape()
    {
        var compared = 0;
        var documents = ThreadDocuments().Concat(AnchorDocuments()).Append(Many(30).Document);
        foreach (var document in documents)
        {
            var view = CommentAnchors.View(document, HostOf);

            var listing = CommentAnchors.Listing(document);

            Assert.Equal(view.Threads.Select(t => t.Root), listing.Threads.Select(t => t.Root));
            Assert.Equal(view.Threads.Select(t => t.Replies.Count), listing.Threads.Select(t => t.Replies.Count));
            foreach (var comment in document.Comments!.Comments)
            {
                Assert.Equal(view.AnchorOf(comment)?.Problem ?? CommentProblem.NoMarkers, listing.ProblemOf(comment));
                compared++;
            }
        }

        Assert.True(compared > 80, $"only {compared} comments were compared");
    }

    [Fact]
    public void TheListingOfEveryCorpusFileEqualsTheFullRead()
    {
        var root = Path.Combine(TestData.Root, "testdata", "write-corpus");
        var comments = 0;
        foreach (var entry in CorpusManifest.Load(root).Files)
        {
            using var docx = Raffica.Write.Docx.DocxFile.Open(Path.Combine(root, entry.Id, entry.Id + ".docx"));
            var view = CommentAnchors.View(docx.Model, HostOf);
            var listing = CommentAnchors.Listing(docx.Model);

            Assert.Equal(view.Threads.Select(t => t.Root), listing.Threads.Select(t => t.Root));
            Assert.Equal(view.Threads.Select(t => t.Replies.Count), listing.Threads.Select(t => t.Replies.Count));
            foreach (var comment in docx.Model.Comments?.Comments ?? [])
            {
                Assert.Equal(view.AnchorOf(comment)?.Problem ?? CommentProblem.NoMarkers, listing.ProblemOf(comment));
                comments++;
            }
        }

        Assert.True(comments > 0, "no corpus file has a comment");
    }
    // The editor's hosts, counted: a read of the anchors of every comment projects every paragraph that holds a marker.
    private sealed class Counting
    {
        public int Projections { get; private set; }

        public Host Host(StoryRef story, Paragraph paragraph)
        {
            Projections++;
            return s_host;
        }
    }

    private static (WordDocument Document, TextEditor Editor, Counting Counting) Many(int threads)
    {
        var body = new StringBuilder();
        var comments = new StringBuilder();
        var extended = new StringBuilder();
        for (var i = 0; i < threads; i++)
        {
            body.Append(P(R("Some words in paragraph ") + Start(i * 2) + R("with a range") + Closed(i * 2) + Start((i * 2) + 1) + Closed((i * 2) + 1) + R(" and a tail")));
            comments.Append(CommentXml(i * 2, "Root " + i, "1" + (i * 2).ToString("D7", System.Globalization.CultureInfo.InvariantCulture)));
            comments.Append(CommentXml((i * 2) + 1, "Reply " + i, "1" + ((i * 2) + 1).ToString("D7", System.Globalization.CultureInfo.InvariantCulture)));
            extended.Append(Parent("1" + ((i * 2) + 1).ToString("D7", System.Globalization.CultureInfo.InvariantCulture), "1" + (i * 2).ToString("D7", System.Globalization.CultureInfo.InvariantCulture)));
        }

        body.Append(P(R("A plain paragraph for a new comment on it.")));
        var document = Doc(body.ToString(), comments.ToString(), extended.ToString());
        var counting = new Counting();
        return (document, new TextEditor(document, counting.Host), counting);
    }

    [Fact]
    public void ACommandProjectsOnlyTheParagraphItsCaretStandsInNotOneForEveryComment()
    {
        const int threads = 150;
        var (document, editor, counting) = Many(threads);
        var middle = document.Comments!.Comments[(threads / 2) * 2];
        var last = document.Body.Blocks.Count - 1;

        // One editor, one command after the other, as a user gives them.
        Assert.NotNull(editor.SetCommentResolved(middle.Id, true));
        var afterResolve = counting.Projections;
        Assert.NotNull(editor.ReplyToComment(middle.Id, "A reply.", s_author));
        var afterReply = counting.Projections - afterResolve;
        Assert.NotNull(editor.SetCommentText(middle.Id, "A new text."));
        var afterText = counting.Projections - afterResolve - afterReply;
        var plain = (Paragraph)document.Body.Blocks[last];
        var before = counting.Projections;
        Assert.NotNull(editor.AddComment(new TextRange(new TextPosition(StoryRef.Body, plain, 2), new TextPosition(StoryRef.Body, plain, 9)), "A comment.", s_author));
        var afterAdd = counting.Projections - before;
        before = counting.Projections;
        Assert.NotNull(editor.DeleteComment(document.Comments.Comments[(threads / 3) * 2].Id));
        var afterDelete = counting.Projections - before;

        // A thread command projects the one paragraph its caret stands in (a new comment a few more, for the markers it places); none comes near the 150 paragraphs with markers the full read projected.
        Assert.All([afterResolve, afterReply, afterText, afterDelete], count => Assert.InRange(count, 0, 2));
        Assert.InRange(afterAdd, 0, 8);
    }

    [Fact]
    public void AnOperationWalksTheDocumentOnceForTheIdOfANewComment()
    {
        var (document, editor, _) = Many(40);
        var plain = (Paragraph)document.Body.Blocks[^1];
        var range = new TextRange(new TextPosition(StoryRef.Body, plain, 2), new TextPosition(StoryRef.Body, plain, 9));

        Assert.NotNull(editor.AddComment(range, "A comment.", s_author));
        Assert.Equal(1, editor.CommentIdWalks);

        Assert.NotNull(editor.ReplyToComment(document.Comments!.Comments[0].Id, "A reply.", s_author));
        Assert.Equal(2, editor.CommentIdWalks);

        // A command that makes no comment walks for no id.
        Assert.NotNull(editor.SetCommentResolved(document.Comments.Comments[0].Id, true));
        Assert.NotNull(editor.DeleteComment(document.Comments.Comments[2].Id));
        Assert.Equal(2, editor.CommentIdWalks);
    }

    [Fact]
    public void TheCaretOfACommentCommandIsTheStartOfItsAnchor()
    {
        var (document, editor, _) = Many(12);
        var root = document.Comments!.Comments[8];
        var anchor = CommentAnchors.View(document, HostOf).AnchorOf(root)!;

        var resolved = editor.SetCommentResolved(root.Id, true);

        Assert.NotNull(resolved);
        Assert.Equal(anchor.Start, resolved!.Caret);
        var reply = editor.ReplyToComment(root.Id, "A reply.", s_author);
        Assert.NotNull(reply);
        Assert.Equal(anchor.Start, reply!.Caret);
    }
}
