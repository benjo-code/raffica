using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Docx.Xml;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// Add, reply, resolve, edit and delete comments (milestone 4.6b, <c>Docs/write-word-check.md</c>, "Comments"): the markers, the reference run, the comment and its extended entry as Word writes them (the fixtures of
/// <c>TestData/Word46b</c>), one history step for each operation, an undo that restores the model exactly, and a refusal that changes nothing.
/// </summary>
public sealed class CommentEditingTests
{
    private static readonly XNamespace W = XmlSnippets.W;
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";

    private const string Normal = "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>";

    private static readonly CommentAuthor s_ann = new("Ann", "A");
    private static readonly CommentAuthor s_probe = new("Probe Author", "PA");

    // The projection host of the editor in these tests: a comment reference takes no room (as the layout's host says), a PAGE field shows "123".
    private sealed class Host : IProjectionHost
    {
        public string? FieldValue(string instruction) => instruction.Contains("PAGE", StringComparison.Ordinal) ? "123" : null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    private static readonly Host s_host = new();

    private sealed class FixedTime(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private static FixedTime Utc(string utc) => new FixedTime(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), TimeZoneInfo.Utc);

    private static TextEditor Editor(WordDocument document, TimeProvider? time = null) => new(document, (_, _) => s_host, time);

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static WordDocument Doc(params string[] paragraphs) =>
        LayoutModel.Document(string.Concat(paragraphs.Select(t => P(t.Length == 0 ? string.Empty : R(t)))), LayoutModel.StylesPart(Normal));

    private static Paragraph Para(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    private static TextPosition At(WordDocument document, int block, int offset) => new(StoryRef.Body, Para(document, block), offset);

    private static TextRange Range(WordDocument document, int block, int from, int to) => new(At(document, block, from), At(document, block, to));

    private static TextRange Caret(WordDocument document, int block, int offset) => Range(document, block, offset, offset);

    private static (WordDocument Document, XElement Step) FromWord(string file, string step)
    {
        var xml = XDocument.Load(Path.Combine(TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word46b", file + ".xml"));
        var found = xml.Root!.Elements("step").Single(e => (string?)e.Attribute("name") == step);
        var body = string.Concat(found.Element(W + "body")!.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting)));
        var styles = LayoutModel.StylesPart(string.Concat(found.Element("styles")!.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting))));
        var document = LayoutModel.Document(body, styles);
        using var comments = new MemoryStream(Encoding.UTF8.GetBytes(found.Element("comments")!.Elements().Single().ToString(SaveOptions.DisableFormatting)));
        using var extended = found.Element("commentsExtended")?.Elements().SingleOrDefault() is { } ext ? new MemoryStream(Encoding.UTF8.GetBytes(ext.ToString(SaveOptions.DisableFormatting))) : null;
        document.Comments = CommentsXml.Read(comments, extended);
        return (document, found);
    }

    // What the model writes, every part, without the style sheet (a first comment adds styles that an undo leaves, as for a first note) and without namespace declarations. The second is deliberate: the first key
    // written into a comments part that does not declare w14 declares it on the root and an undo does not take that declaration away again. It is harmless: the part is written from the model on every save, the declaration
    // changes no meaning, and mc:Ignorable already lists the prefix (CommentPartsTests pins that), so the comparison leaves declarations out instead of weakening anything else.
    private static string Snap(WordDocument document)
    {
        var snapshot = ModelSnapshot.Of(document);
        snapshot.Elements("part").Where(p => (string?)p.Attribute("name") == "styles").Remove();
        foreach (var element in snapshot.DescendantsAndSelf())
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        return snapshot.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement PartOf(WordDocument document, string name) =>
        ModelSnapshot.Of(document).Elements("part").Single(p => (string?)p.Attribute("name") == name).Elements().Single();

    // One canonical text of an element: the attributes sorted, the namespace declarations and w14:textId left out, paragraph ids renamed in order of appearance (one map for all the parts of a comparison).
    private static string Canon(XElement element, Dictionary<string, string> ids)
    {
        var builder = new StringBuilder();
        Append(builder, element, ids);
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, XElement element, Dictionary<string, string> ids)
    {
        builder.Append('<').Append(element.Name.LocalName);
        foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name != W14 + "textId").OrderBy(a => a.Name.ToString(), StringComparer.Ordinal))
        {
            var value = attribute.Name == W14 + "paraId" || attribute.Name == W15 + "paraId" || attribute.Name == W15 + "paraIdParent"
                ? (ids.TryGetValue(attribute.Value, out var known) ? known : ids[attribute.Value] = "id" + ids.Count)
                : attribute.Value;
            builder.Append(' ').Append(attribute.Name.LocalName).Append("=\"").Append(value).Append('"');
        }

        builder.Append('>');
        foreach (var node in element.Nodes())
        {
            if (node is XElement child)
            {
                Append(builder, child, ids);
            }
            else if (node is XText text)
            {
                builder.Append(text.Value);
            }
        }

        builder.Append("</").Append(element.Name.LocalName).Append('>');
    }

    // The markers and runs of a paragraph, as text: S0 start, E0 end, R0 reference run, t:text.
    private static string Sequence(Paragraph paragraph) => string.Join(
        ' ',
        paragraph.Inlines.Select(inline => inline switch
        {
            CommentRangeStart start => $"S{start.Id}",
            CommentRangeEnd end => $"E{end.Id}",
            Run run when run.Content.OfType<CommentReference>().FirstOrDefault() is { } reference => $"R{reference.Id}",
            Run run => "t:" + string.Concat(run.Content.OfType<TextContent>().Select(t => t.Text)),
            _ => inline.GetType().Name,
        }));

    private static string Sequence(XElement paragraph) => string.Join(
        ' ',
        paragraph.Elements().Where(e => e.Name != W + "pPr").Select(e =>
            e.Name == W + "commentRangeStart" ? $"S{(string?)e.Attribute(W + "id")}"
            : e.Name == W + "commentRangeEnd" ? $"E{(string?)e.Attribute(W + "id")}"
            : e.Elements(W + "commentReference").FirstOrDefault() is { } reference ? $"R{(string?)reference.Attribute(W + "id")}"
            : "t:" + string.Concat(e.Elements(W + "t").Select(t => t.Value))));

    private static Comment CommentOf(WordDocument document, int id) => document.Comments!.Find(id)!;

    private static IReadOnlyList<CommentAnchor> Anchors(WordDocument document) => CommentAnchors.Read(document, (_, _) => s_host);

    private static string AnchoredText(WordDocument document, CommentAnchor anchor)
    {
        var projection = ParagraphProjection.Build(anchor.Start.Paragraph, s_host).Text;
        if (ReferenceEquals(anchor.Start.Paragraph, anchor.End.Paragraph))
        {
            return projection[anchor.Start.Offset..anchor.End.Offset];
        }

        var end = ParagraphProjection.Build(anchor.End.Paragraph, s_host).Text;
        return projection[anchor.Start.Offset..] + "|" + end[..anchor.End.Offset];
    }

    [Fact]
    public void AddWritesTheMarkersTheReferenceAndTheComment()
    {
        var document = Doc("Alpha one two three");
        var editor = Editor(document, Utc("2026-12-04T10:07:42Z"));

        var result = editor.AddComment(Range(document, 0, 10, 13), "Hello", s_ann);

        Assert.NotNull(result);
        Assert.Equal(CommentRefusal.None, editor.LastCommentRefusal);
        Assert.Equal("t:Alpha one  S0 t:two E0 R0 t: three", Sequence(Para(document, 0)));
        var styles = document.Styles!;
        var referenceStyle = styles.Styles.Single(s => s.Name == "annotation reference");
        var textStyle = styles.Styles.Single(s => s.Name == "annotation text");
        Assert.Equal("character", referenceStyle.Type);
        Assert.Equal("paragraph", textStyle.Type);
        var referenceRun = Para(document, 0).Inlines.OfType<Run>().Single(r => r.Content.OfType<CommentReference>().Any());
        Assert.Equal(referenceStyle.Id, referenceRun.Properties.StyleId);

        var comment = CommentOf(document, 0);
        Assert.Equal("Ann", comment.Author);
        Assert.Equal("A", comment.Initials);
        Assert.Equal("2026-12-04T10:07:00Z", comment.DateText);
        var paragraph = Assert.IsType<Paragraph>(Assert.Single(comment.Content.Blocks));
        Assert.Equal(textStyle.Id, paragraph.Properties.StyleId);
        var runs = paragraph.Inlines.OfType<Run>().ToList();
        Assert.Equal(2, runs.Count);
        Assert.Equal(referenceStyle.Id, runs[0].Properties.StyleId);
        Assert.IsType<UnknownRunContent>(Assert.Single(runs[0].Content));
        Assert.Equal("Hello", CommentText.PlainText(comment));
        Assert.True(CommentText.IsPlain(comment));
        Assert.Null(comment.ParentParaId);
        Assert.Null(comment.DoneText);

        var added = Assert.Single(result.Objects!.CommentsAdded);
        Assert.Equal(0, added.Comment.Id);
        Assert.Empty(result.Objects.CommentsRemoved);
        var anchor = Assert.Single(Anchors(document));
        Assert.Equal(CommentProblem.None, anchor.Problem);
        Assert.Equal("two", AnchoredText(document, anchor));
        Assert.True(editor.History.CanUndo);
        Assert.Equal(1, editor.History.UndoCount);
    }

    [Fact]
    public void TheDateIsTheLocalWallClockTimeToTheMinuteWithAZ()
    {
        var document = Doc("Alpha one two three");
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus1", TimeSpan.FromHours(1), "plus1", "plus1");
        var editor = Editor(document, new FixedTime(DateTimeOffset.Parse("2026-12-04T02:55:27Z", System.Globalization.CultureInfo.InvariantCulture), zone));

        Assert.NotNull(editor.AddComment(Range(document, 0, 10, 13), "Hello", s_ann));

        Assert.Equal("2026-12-04T03:55:00Z", CommentOf(document, 0).DateText);
    }

    [Fact]
    public void AddMakesTheCommentsPartWhenTheFileHasNoneAndUndoTakesItBack()
    {
        var document = Doc("Alpha one two three");
        var editor = Editor(document);
        var before = Snap(document);
        Assert.Null(document.Comments);

        Assert.NotNull(editor.AddComment(Range(document, 0, 10, 13), "Hello", s_ann));
        var after = Snap(document);

        Assert.NotNull(document.Comments);
        Assert.Single(document.Comments!.Comments);
        Assert.NotNull(editor.History.Undo());
        Assert.Null(document.Comments);
        Assert.Equal(before, Snap(document));
        Assert.NotNull(editor.History.Redo());
        Assert.NotNull(document.Comments);
        Assert.Equal(after, Snap(document));
    }

    [Fact]
    public void UndoOfAddLeavesNoCommentNoMarkerNoReferenceRun()
    {
        var (document, _) = FromWord("two-threads-and-a-plain-comment", "saved");
        var editor = Editor(document);
        var before = Snap(document);
        var count = document.Comments!.Comments.Count;
        var paragraph = document.Body.Blocks.OfType<Paragraph>().Last(p => p.Inlines.OfType<Run>().Any(r => r.Content.OfType<TextContent>().Any(t => t.Text.Length >= 3)));
        var index = document.Body.Blocks.IndexOf(paragraph);
        var text = ParagraphProjection.Build(paragraph, s_host).Text;

        var result = editor.AddComment(Range(document, index, 0, 1), "extra", s_ann);

        Assert.NotNull(result);
        Assert.Equal(count + 1, document.Comments.Comments.Count);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(count, document.Comments.Comments.Count);
        Assert.Equal(before, Snap(document));
        Assert.Equal(text, ParagraphProjection.Build(Para(document, index), s_host).Text);
        Assert.NotNull(editor.History.Redo());
        Assert.Equal(count + 1, document.Comments.Comments.Count);
    }

    [Fact]
    public void ANewIdIsAboveEveryIdTheDocumentHoldsEvenOfAMarkerWithNoComment()
    {
        var document = LayoutModel.Document(P(R("Alpha ") + "<w:commentRangeStart w:id=\"7\"/>" + R("one") + "<w:commentRangeEnd w:id=\"7\"/>"), LayoutModel.StylesPart(Normal));
        var editor = Editor(document);

        Assert.NotNull(editor.AddComment(Range(document, 0, 0, 5), "x", s_ann));

        Assert.Equal(8, Assert.Single(document.Comments!.Comments).Id);
    }

    [Fact]
    public void ACollapsedSelectionCommentsTheWordAtTheCaret()
    {
        var document = Doc("Alpha one two three", "second line");
        var editor = Editor(document);

        Assert.NotNull(editor.AddComment(Caret(document, 0, 11), "inside", s_ann));
        Assert.Equal("two", AnchoredText(document, Assert.Single(Anchors(document))));
    }

    [Theory]
    [InlineData(10, "two")] // at the start of a word
    [InlineData(13, "two")] // at the end of a word before a space
    [InlineData(0, "Alpha")] // at the start of the paragraph
    [InlineData(9, "one")] // between two spaces the word before
    public void ACollapsedSelectionTakesTheWordWordTakes(int offset, string expected)
    {
        var document = Doc("Alpha one  two three");
        var editor = Editor(document);
        // The paragraph is "Alpha one  two three": the offsets name the places the rows of the Word check name.
        var text = ParagraphProjection.Build(Para(document, 0), s_host).Text;
        var caret = offset == 9 ? text.IndexOf("  ", StringComparison.Ordinal) + 1 : offset == 10 ? text.IndexOf("two", StringComparison.Ordinal) : offset == 13 ? text.IndexOf("two", StringComparison.Ordinal) + 3 : 0;

        Assert.NotNull(editor.AddComment(Caret(document, 0, caret), "c", s_ann));

        Assert.Equal(expected, AnchoredText(document, Assert.Single(Anchors(document))));
    }

    [Fact]
    public void ACollapsedSelectionInAnEmptyParagraphTakesTheWordOfTheParagraphAbove()
    {
        var document = Doc("Alpha one", string.Empty);
        var editor = Editor(document);

        Assert.NotNull(editor.AddComment(Caret(document, 1, 0), "c", s_ann));

        var anchor = Assert.Single(Anchors(document));
        Assert.Equal("one", AnchoredText(document, anchor));
        Assert.Same(Para(document, 0), anchor.Start.Paragraph);
    }

    [Fact]
    public void ACollapsedSelectionWithNoWordIsRefusedAndChangesNothing()
    {
        var document = Doc(string.Empty);
        var editor = Editor(document);
        var before = Snap(document);

        Assert.Null(editor.AddComment(Caret(document, 0, 0), "c", s_ann));

        Assert.Equal(CommentRefusal.NoRange, editor.LastCommentRefusal);
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void AddOverTwoParagraphsPutsTheStartInTheFirstAndTheEndAndTheReferenceInTheSecond()
    {
        var document = Doc("Alpha one two", "Beta four five");
        var editor = Editor(document);

        Assert.NotNull(editor.AddComment(new TextRange(At(document, 0, 6), At(document, 1, 4)), "across", s_ann));

        Assert.Equal("t:Alpha  S0 t:one two", Sequence(Para(document, 0)));
        Assert.Equal("t:Beta E0 R0 t: four five", Sequence(Para(document, 1)));
        var anchor = Assert.Single(Anchors(document));
        Assert.Equal(CommentProblem.None, anchor.Problem);
        Assert.Equal("one two|Beta", AnchoredText(document, anchor));
        Assert.Equal(1, editor.History.UndoCount);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal("t:Alpha one two", Sequence(Para(document, 0)));
        Assert.Equal("t:Beta four five", Sequence(Para(document, 1)));
    }

    [Fact]
    public void AddOverTheWholeTextOfAParagraphIsWellFormed()
    {
        var document = Doc("Alpha one");
        var editor = Editor(document);

        Assert.NotNull(editor.AddComment(Range(document, 0, 0, 9), "all", s_ann));

        Assert.Equal("S0 t:Alpha one E0 R0", Sequence(Para(document, 0)));
        Assert.Equal("Alpha one", AnchoredText(document, Assert.Single(Anchors(document))));
    }

    [Fact]
    public void AddInATableCellIsWellFormedAndOutOfTheTableIsRefused()
    {
        var table = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/>" + P(R("Cell text here")) + "</w:tc></w:tr></w:tbl>";
        var document = LayoutModel.Document(P(R("Before")) + table + P(R("After")), LayoutModel.StylesPart(Normal));
        var editor = Editor(document);
        var cell = BookmarkOperations.ParagraphsOf(document.Body.Blocks).Single(p => ParagraphProjection.Build(p, s_host).Text == "Cell text here");

        Assert.NotNull(editor.AddComment(new TextRange(new TextPosition(StoryRef.Body, cell, 5), new TextPosition(StoryRef.Body, cell, 9)), "in cell", s_ann));
        Assert.Equal("text", AnchoredText(document, Assert.Single(Anchors(document))));

        var before = Snap(document);
        var across = new TextRange(At(document, 0, 2), new TextPosition(StoryRef.Body, cell, 4));
        Assert.Null(editor.AddComment(across, "across", s_ann));
        Assert.Equal(CommentRefusal.CrossesControlEdge, editor.LastCommentRefusal);
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void ARangeThatStartsInsideAFieldResultIsRefused()
    {
        var document = LayoutModel.Document(P(R("Page ") + "<w:fldSimple w:instr=\" PAGE \"><w:r><w:t>5</w:t></w:r></w:fldSimple>" + R(" of it")), LayoutModel.StylesPart(Normal));
        var editor = Editor(document);
        var before = Snap(document);

        // The host shows "123" for the field: offset 6 is inside it.
        Assert.Null(editor.AddComment(Range(document, 0, 6, 12), "c", s_ann));

        Assert.Equal(CommentRefusal.CrossesField, editor.LastCommentRefusal);
        Assert.Equal(before, Snap(document));
        Assert.NotNull(editor.AddComment(Range(document, 0, 0, 8), "whole field", s_ann));
    }

    [Fact]
    public void ARangeThatEntersAnInlineContentControlIsRefused()
    {
        var document = LayoutModel.Document(P(R("Alpha ") + "<w:sdt><w:sdtPr/><w:sdtContent>" + R("inner") + "</w:sdtContent></w:sdt>" + R(" omega")), LayoutModel.StylesPart(Normal));
        var editor = Editor(document);
        var before = Snap(document);

        Assert.Null(editor.AddComment(Range(document, 0, 2, 8), "c", s_ann));

        Assert.Equal(CommentRefusal.CrossesControlEdge, editor.LastCommentRefusal);
        Assert.Equal(before, Snap(document));
        Assert.NotNull(editor.AddComment(Range(document, 0, 6, 9), "inside", s_ann));
    }

    [Fact]
    public void ARefusedAddChangesNothing()
    {
        var document = Doc("Alpha one two three");
        var editor = Editor(document);
        var before = Snap(document);
        var revision = document.Edits.Revision;

        Assert.Null(editor.AddComment(Range(document, 0, 10, 13), string.Empty, s_ann));
        Assert.Equal(CommentRefusal.EmptyText, editor.LastCommentRefusal);
        Assert.Null(editor.AddComment(Range(document, 0, 10, 13), "ok", s_ann, prefixDocument: true));
        Assert.Equal(CommentRefusal.PrefixDocument, editor.LastCommentRefusal);
        var inNote = new TextRange(new TextPosition(new StoryRef(StoryKind.Note, "1"), Para(document, 0), 0), new TextPosition(new StoryRef(StoryKind.Note, "1"), Para(document, 0), 3));
        Assert.Null(editor.AddComment(inNote, "ok", s_ann));
        Assert.Equal(CommentRefusal.InNote, editor.LastCommentRefusal);

        Assert.Equal(before, Snap(document));
        Assert.Null(document.Comments);
        Assert.Equal(revision, document.Edits.Revision);
        Assert.False(editor.History.CanUndo);
        Assert.Equal(0, editor.History.UndoCount);

        // No id was used up.
        Assert.NotNull(editor.AddComment(Range(document, 0, 10, 13), "ok", s_ann));
        Assert.Equal(0, Assert.Single(document.Comments!.Comments).Id);
    }

    [Fact]
    public void EveryRefusalHasAReason()
    {
        var (fixture, _) = FromWord("comment-on-word", "saved");
        var scenarios = new Dictionary<CommentRefusal, Func<CommentRefusal>>
        {
            [CommentRefusal.NoRange] = () => { var d = Doc(string.Empty); var e = Editor(d); e.AddComment(Caret(d, 0, 0), "c", s_ann); return e.LastCommentRefusal; },
            [CommentRefusal.InHeaderOrFooter] = () => { var d = Doc("Alpha"); return Editor(d).RefusalForComment(new TextRange(new TextPosition(new StoryRef(StoryKind.HeaderFooter, "rId1"), Para(d, 0), 0), new TextPosition(new StoryRef(StoryKind.HeaderFooter, "rId1"), Para(d, 0), 2))); },
            [CommentRefusal.InNote] = () => { var d = Doc("Alpha"); return Editor(d).RefusalForComment(new TextRange(new TextPosition(new StoryRef(StoryKind.Note, "1"), Para(d, 0), 0), new TextPosition(new StoryRef(StoryKind.Note, "1"), Para(d, 0), 2))); },
            [CommentRefusal.InComment] = () => { var d = Doc("Alpha"); return Editor(d).RefusalForComment(new TextRange(new TextPosition(new StoryRef(StoryKind.Comment, "0"), Para(d, 0), 0), new TextPosition(new StoryRef(StoryKind.Comment, "0"), Para(d, 0), 2))); },
            [CommentRefusal.CrossesField] = () => { var d = LayoutModel.Document(P(R("Page ") + "<w:fldSimple w:instr=\" PAGE \"><w:r><w:t>5</w:t></w:r></w:fldSimple>" + R(" of it")), LayoutModel.StylesPart(Normal)); return Editor(d).RefusalForComment(Range(d, 0, 6, 12)); },
            [CommentRefusal.CrossesControlEdge] = () => { var d = LayoutModel.Document(P(R("Alpha ") + "<w:sdt><w:sdtPr/><w:sdtContent>" + R("inner") + "</w:sdtContent></w:sdt>" + R(" omega")), LayoutModel.StylesPart(Normal)); return Editor(d).RefusalForComment(Range(d, 0, 2, 8)); },
            [CommentRefusal.PrefixDocument] = () => { var d = Doc("Alpha one"); return Editor(d).RefusalForComment(Range(d, 0, 0, 3), prefixDocument: true); },
            [CommentRefusal.NotPlain] = () => { var (d, _) = FromWord("comment-text-paragraphs-and-format", "bold-word"); var e = Editor(d); e.SetCommentText(0, "new", false); return e.LastCommentRefusal; },
            [CommentRefusal.UnknownComment] = () => { var d = Doc("Alpha"); var e = Editor(d); e.DeleteComment(99); return e.LastCommentRefusal; },
            [CommentRefusal.EmptyText] = () => { var e = Editor(fixture); e.SetCommentText(0, "  ", false); return e.LastCommentRefusal; },
            [CommentRefusal.CommentsPartUnreadable] = () => { var d = Doc("Alpha"); d.CommentsUnreadable = true; var e = Editor(d); e.DeleteComment(0); return e.LastCommentRefusal; },
        };

        foreach (var refusal in Enum.GetValues<CommentRefusal>().Where(r => r != CommentRefusal.None))
        {
            Assert.True(scenarios.ContainsKey(refusal), $"No scenario for {refusal}.");
            Assert.Equal(refusal, scenarios[refusal]());
        }

        var fine = Doc("Alpha one");
        Assert.Equal(CommentRefusal.None, Editor(fine).RefusalForComment(Range(fine, 0, 0, 3)));
    }

    [Fact]
    public void AReplyHasTheMarkersWordWritesForAReply()
    {
        var (document, _) = FromWord("reply", "root");
        var (_, expected) = FromWord("reply", "one-reply");
        var editor = Editor(document, new FixedTime(DateTimeOffset.Parse("2026-12-04T02:55:27Z", System.Globalization.CultureInfo.InvariantCulture), TimeZoneInfo.CreateCustomTimeZone("plus1", TimeSpan.FromHours(1), "plus1", "plus1")));

        var result = editor.ReplyToComment(0, "First reply", s_probe);

        Assert.NotNull(result);
        Assert.Equal(Sequence(expected.Element(W + "body")!.Elements(W + "p").First()), Sequence(Para(document, 0)));
        var ids = new Dictionary<string, string>();
        var expectedComments = Canon(expected.Element("comments")!.Elements().Single(), ids);
        var expectedExtended = Canon(expected.Element("commentsExtended")!.Elements().Single(), ids);
        ids.Clear();
        Assert.Equal(expectedComments, Canon(PartOf(document, "comments"), ids));
        Assert.Equal(expectedExtended, Canon(PartOf(document, "commentsExtended"), ids));
        var anchors = Anchors(document);
        Assert.Equal(2, anchors.Count);
        Assert.All(anchors, a => Assert.Equal("two", AnchoredText(document, a)));
        var thread = Assert.Single(CommentAnchors.Threads(document));
        Assert.Equal(0, thread.Root.Id);
        Assert.Equal(1, Assert.Single(thread.Replies).Id);
        Assert.Equal(1, editor.History.UndoCount);
    }

    [Fact]
    public void ASecondReplyIsWrittenTheWayWordWritesIt()
    {
        var (document, _) = FromWord("reply", "one-reply");
        var (_, expected) = FromWord("reply", "two-replies");
        var editor = Editor(document, new FixedTime(DateTimeOffset.Parse("2026-12-04T02:55:27Z", System.Globalization.CultureInfo.InvariantCulture), TimeZoneInfo.CreateCustomTimeZone("plus1", TimeSpan.FromHours(1), "plus1", "plus1")));

        Assert.NotNull(editor.ReplyToComment(0, "Second reply", s_probe));

        Assert.Equal(Sequence(expected.Element(W + "body")!.Elements(W + "p").First()), Sequence(Para(document, 0)));
        var ids = new Dictionary<string, string>();
        var expectedExtended = Canon(expected.Element("commentsExtended")!.Elements().Single(), ids);
        ids.Clear();
        _ = Canon(PartOf(document, "comments"), ids);
        Assert.Equal(expectedExtended, Canon(PartOf(document, "commentsExtended"), ids));
    }

    [Fact]
    public void AReplyToAReplyAttachesToTheRoot()
    {
        var (second, _) = FromWord("reply", "one-reply");
        var editor = Editor(second);

        Assert.NotNull(editor.ReplyToComment(1, "Reply to reply", s_probe));

        var thread = Assert.Single(CommentAnchors.Threads(second));
        Assert.Equal(0, thread.Root.Id);
        Assert.Equal(2, thread.Replies.Count);
        var rootKey = CommentOf(second, 0).ParaId;
        Assert.Equal(rootKey, CommentOf(second, 1).ParentParaId);
        Assert.Equal(rootKey, thread.Replies[1].ParentParaId);
        Assert.Equal("t:Alpha one  S0 S1 S2 t:two E0 R0 E1 R1 E2 R2 t: three", Sequence(Para(second, 0)));
    }

    [Fact]
    public void ARootWithNoExtendedEntryGetsOneWhenItGetsAReply()
    {
        var document = Doc("Alpha one two three");
        var editor = Editor(document);
        Assert.NotNull(editor.AddComment(Range(document, 0, 10, 13), "root", s_ann));
        Assert.False(CommentOf(document, 0).HasExtendedState);
        var before = Snap(document);

        Assert.NotNull(editor.ReplyToComment(0, "reply", s_ann));

        var root = CommentOf(document, 0);
        var reply = CommentOf(document, 1);
        Assert.NotNull(root.ParaId);
        Assert.Equal("0", root.DoneText);
        Assert.Equal(root.ParaId, reply.ParentParaId);
        Assert.Equal("0", reply.DoneText);
        Assert.Equal(2, PartOf(document, "commentsExtended").Elements(W15 + "commentEx").Count());
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
        Assert.False(CommentOf(document, 0).HasExtendedState);
    }

    [Fact]
    public void AReplyToAResolvedThreadIsWrittenResolved()
    {
        var (document, _) = FromWord("reply-to-resolved-thread", "resolved");
        var editor = Editor(document);

        Assert.NotNull(editor.ReplyToComment(0, "late", s_probe));

        Assert.All(document.Comments!.Comments, c => Assert.Equal("1", c.DoneText));
    }

    [Fact]
    public void AReplyNeedsAKnownCommentWithAPlace()
    {
        var document = Doc("Alpha one two three");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.Null(editor.ReplyToComment(5, "x", s_ann));
        Assert.Equal(CommentRefusal.UnknownComment, editor.LastCommentRefusal);
        Assert.Null(editor.ReplyToComment(0, "x", s_ann, prefixDocument: true));
        Assert.Equal(CommentRefusal.PrefixDocument, editor.LastCommentRefusal);
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void ResolveSetsDoneAsRecorded()
    {
        var (document, _) = FromWord("reply", "two-replies");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.NotNull(editor.SetCommentResolved(0, true));

        Assert.All(document.Comments!.Comments, c => Assert.Equal("1", c.DoneText));
        Assert.Equal(1, editor.History.UndoCount);
        var resolved = Snap(document);
        Assert.Null(editor.SetCommentResolved(0, true));
        Assert.Equal(1, editor.History.UndoCount);

        // Reopen writes 0 everywhere, never removes the value.
        Assert.NotNull(editor.SetCommentResolved(0, false));
        Assert.All(document.Comments.Comments, c => Assert.Equal("0", c.DoneText));
        Assert.Equal(3, PartOf(document, "commentsExtended").Elements(W15 + "commentEx").Count(e => (string?)e.Attribute(W15 + "done") == "0"));

        Assert.NotNull(editor.History.Undo());
        Assert.Equal(resolved, Snap(document));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
        Assert.NotNull(editor.History.Redo());
        Assert.Equal(resolved, Snap(document));
    }

    [Fact]
    public void ResolvingAReplyResolvesTheWholeThread()
    {
        var (document, _) = FromWord("reply", "two-replies");
        var editor = Editor(document);

        Assert.NotNull(editor.SetCommentResolved(2, true));

        Assert.All(document.Comments!.Comments, c => Assert.Equal("1", c.DoneText));
    }

    [Fact]
    public void AThreadResolvedByItsRootAloneIsResolvedAndAReplyWithADifferentValueIsMadeEqual()
    {
        var (document, _) = FromWord("crafted-done-root-only", "root-done-in-file");
        var editor = Editor(document);
        var root = document.Comments!.Comments.First(c => c.ParentParaId is null);
        Assert.True(root.Done);

        // The reply says 0 or nothing: resolving writes 1 on it, so the file agrees with itself (as Word writes after reading it).
        editor.SetCommentResolved(root.Id, true);

        Assert.All(document.Comments.Comments, c => Assert.True(c.Done));
    }

    [Fact]
    public void ResolvingAPlainCommentGivesItAKeyAndAnEntry()
    {
        var document = Doc("Alpha one two three");
        var editor = Editor(document);
        Assert.NotNull(editor.AddComment(Range(document, 0, 10, 13), "plain", s_ann));
        var before = Snap(document);

        Assert.NotNull(editor.SetCommentResolved(0, true));

        var comment = CommentOf(document, 0);
        Assert.True(comment.Done);
        Assert.NotNull(comment.ParaId);
        Assert.Equal("1", PartOf(document, "commentsExtended").Elements(W15 + "commentEx").Single().Attribute(W15 + "done")!.Value);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void ResolvingAnUnknownCommentIsRefused()
    {
        var (document, _) = FromWord("reply", "root");
        var editor = Editor(document);

        Assert.Null(editor.SetCommentResolved(42, true));

        Assert.Equal(CommentRefusal.UnknownComment, editor.LastCommentRefusal);
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void EditingTextIsOneStepAndKeepsTheParaId()
    {
        var (document, _) = FromWord("comment-text-paragraphs-and-format", "two-paragraphs");
        var editor = Editor(document);
        var comment = CommentOf(document, 0);
        var key = comment.ParaId;
        Assert.NotNull(key);
        var before = Snap(document);

        var result = editor.SetCommentText(0, "Changed text\nand a second line");

        Assert.NotNull(result);
        var edited = CommentOf(document, 0);
        Assert.Equal(key, edited.ParaId);
        Assert.Equal("Changed text\nand a second line", CommentText.PlainText(edited));
        Assert.Equal(2, edited.Content.Blocks.Count);
        var first = (Paragraph)edited.Content.Blocks[0];
        Assert.Contains(first.Inlines.OfType<Run>().First().Content, c => c is UnknownRunContent { Content.Element.Name.LocalName: "annotationRef" });
        var second = (Paragraph)edited.Content.Blocks[1];
        Assert.DoesNotContain(second.Inlines.OfType<Run>().SelectMany(r => r.Content), c => c is UnknownRunContent);
        Assert.Equal(first.Properties.StyleId, second.Properties.StyleId);

        Assert.Equal(comment.Author, edited.Author);
        Assert.Equal(comment.DateText, edited.DateText);
        Assert.Equal(1, editor.History.UndoCount);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
        Assert.NotNull(editor.History.Redo());
        Assert.Equal("Changed text\nand a second line", CommentText.PlainText(CommentOf(document, 0)));
    }

    [Fact]
    public void ANewTextIsRefusedForACommentThatHoldsMoreThanText()
    {
        var (document, _) = FromWord("comment-text-paragraphs-and-format", "bold-word");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.Null(editor.SetCommentText(0, "plain"));

        Assert.Equal(CommentRefusal.NotPlain, editor.LastCommentRefusal);
        Assert.Equal(before, Snap(document));
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void ANewTextKeepsTheRunPropertiesOfTheFirstTextRun()
    {
        var comments = "<w:comment w:id=\"0\" w:author=\"Ann\" w:initials=\"A\"><w:p w14:paraId=\"0000000A\"><w:r><w:rPr><w:rFonts w:ascii=\"Calibri\"/><w:sz w:val=\"20\"/></w:rPr><w:t>old</w:t></w:r></w:p></w:comment>";
        var document = LayoutModel.Document(P("<w:commentRangeStart w:id=\"0\"/>" + R("Alpha") + "<w:commentRangeEnd w:id=\"0\"/><w:r><w:commentReference w:id=\"0\"/></w:r>"), LayoutModel.StylesPart(Normal));
        using var part = new MemoryStream(Encoding.UTF8.GetBytes($"<w:comments xmlns:w=\"{W.NamespaceName}\" xmlns:w14=\"{W14.NamespaceName}\">{comments}</w:comments>"));
        document.Comments = CommentsXml.Read(part, null);
        var editor = Editor(document);

        Assert.NotNull(editor.SetCommentText(0, "new"));

        var run = Assert.Single(((Paragraph)CommentOf(document, 0).Content.Blocks[0]).Inlines.OfType<Run>(), r => r.Content.OfType<TextContent>().Any());
        Assert.Contains(run.Properties.Children, c => c.Name == W + "rFonts");
        Assert.Contains(run.Properties.Children, c => c.Name == W + "sz");
        Assert.Equal("0000000A", CommentOf(document, 0).ParaId);
    }

    [Fact]
    public void ATextDeleteNeverRemovesAComment()
    {
        var (document, _) = FromWord("comment-on-word", "saved");
        var editor = Editor(document);

        editor.Delete(Range(document, 0, 10, 13));

        Assert.Single(document.Comments!.Comments);
        Assert.Contains("S0", Sequence(Para(document, 0)));
        Assert.Contains("R0", Sequence(Para(document, 0)));
        var anchor = Assert.Single(Anchors(document));
        Assert.Equal(anchor.Start.Offset, anchor.End.Offset);

        editor.Delete(new TextRange(At(document, 0, 0), At(document, 2, ParagraphProjection.Build(Para(document, 2), s_host).Text.Length)));
        Assert.Single(document.Comments.Comments);
        Assert.Contains(document.Body.Blocks.OfType<Paragraph>(), p => Sequence(p).Contains("R0", StringComparison.Ordinal));
    }

    [Fact]
    public void DeletingAParentTakesItsRepliesAndUndoRestoresThemExactly()
    {
        var (document, _) = FromWord("reply", "two-replies");
        var (_, expected) = FromWord("delete-parent", "after-delete-recursively");
        var editor = Editor(document);
        var before = Snap(document);

        var result = editor.DeleteComment(0);

        Assert.NotNull(result);
        Assert.Empty(document.Comments!.Comments);
        Assert.Equal(3, result.Objects!.CommentsRemoved.Count);
        Assert.Equal("t:Alpha one  t:two t: three", Sequence(Para(document, 0)));
        Assert.Equal(
            string.Concat(expected.Element(W + "body")!.Elements(W + "p").First().Descendants(W + "t").Select(t => t.Value)),
            string.Concat(Para(document, 0).Inlines.OfType<Run>().SelectMany(r => r.Content).OfType<TextContent>().Select(t => t.Text)));
        Assert.Equal(1, editor.History.UndoCount);
        var deleted = Snap(document);

        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
        Assert.Equal(3, Anchors(document).Count);
        Assert.NotNull(editor.History.Redo());
        Assert.Equal(deleted, Snap(document));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void DeletingAReplyRemovesThatReplyOnly()
    {
        var (document, _) = FromWord("reply", "two-replies");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.NotNull(editor.DeleteComment(1));

        Assert.Equal([0, 2], document.Comments!.Comments.Select(c => c.Id).ToArray());
        Assert.Equal("t:Alpha one  S0 S2 t:two E0 R0 E2 R2 t: three", Sequence(Para(document, 0)));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void DeletingTheLastCommentLeavesAnEmptyPartThatStillWrites()
    {
        var (document, _) = FromWord("comment-on-word", "saved");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.NotNull(editor.DeleteComment(0));

        Assert.NotNull(document.Comments);
        Assert.Empty(document.Comments!.Comments);
        Assert.Empty(PartOf(document, "comments").Elements());
        Assert.Equal("t:Alpha one  t:two t: three", Sequence(Para(document, 0)));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void DeleteRemovesAnOrphanedReferenceRunToo()
    {
        var (document, _) = FromWord("crafted-orphan-reference-without-markers", "reference-run-without-range-markers");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.NotNull(editor.DeleteComment(document.Comments!.Comments[0].Id));

        Assert.DoesNotContain(BookmarkOperations.ParagraphsOf(document.Body.Blocks).SelectMany(p => p.Inlines.OfType<Run>()).SelectMany(r => r.Content), c => c is CommentReference);
        Assert.Empty(document.Comments.Comments);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void DeletingAnUnknownCommentIsRefusedAndChangesNothing()
    {
        var (document, _) = FromWord("comment-on-word", "saved");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.Null(editor.DeleteComment(17));
        Assert.Equal(CommentRefusal.UnknownComment, editor.LastCommentRefusal);
        Assert.Null(editor.DeleteComment(0, prefixDocument: true));
        Assert.Equal(CommentRefusal.PrefixDocument, editor.LastCommentRefusal);
        Assert.Equal(before, Snap(document));
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void ARepliesUndoAndRedoAreExact()
    {
        var (document, _) = FromWord("reply", "root");
        var editor = Editor(document);
        var before = Snap(document);

        Assert.NotNull(editor.ReplyToComment(0, "First reply", s_probe));
        var after = Snap(document);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
        Assert.NotNull(editor.History.Redo());
        Assert.Equal(after, Snap(document));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Snap(document));
    }

    [Fact]
    public void ARefusedOperationRecordsNoStepAndRaisesNoRevision()
    {
        var (document, _) = FromWord("comment-on-word", "saved");
        var editor = Editor(document);
        var revision = document.Edits.Revision;

        Assert.Null(editor.SetCommentText(0, " "));
        Assert.Null(editor.ReplyToComment(0, string.Empty, s_ann));
        Assert.Null(editor.SetCommentResolved(9, true));
        Assert.Null(editor.SetCommentText(0, CommentText.PlainText(CommentOf(document, 0))));

        Assert.Equal(revision, document.Edits.Revision);
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public async Task ACommentAReplyAndAResolvedThreadSurviveASaveAndAReopen()
    {
        using var folder = new TempFolder();
        var target = folder.File("comments.docx");
        string[] keys;
        using (var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4)))
        {
            var model = file.Model;
            var editor = new TextEditor(model, (_, _) => ProjectionHost.Plain);
            var paragraph = model.Body.Blocks.OfType<Paragraph>().First();
            var start = new TextPosition(StoryRef.Body, paragraph, 0);
            editor.InsertText(new TextRange(start, start), "Alpha one two three");
            var text = (Paragraph)model.Body.Blocks.First();
            Assert.NotNull(editor.AddComment(new TextRange(new TextPosition(StoryRef.Body, text, 6), new TextPosition(StoryRef.Body, text, 9)), "Root", s_ann));
            Assert.NotNull(editor.ReplyToComment(0, "Answer", s_ann));
            Assert.NotNull(editor.SetCommentResolved(0, true));
            keys = [.. model.Comments!.Comments.Select(c => c.ParaId!)];
            await file.SaveAsync(target, Cancel);
        }

        using var reopened = DocxFile.Open(target);
        var comments = reopened.Model.Comments!;
        Assert.Equal(2, comments.Comments.Count);
        Assert.Equal(keys, comments.Comments.Select(c => c.ParaId).ToArray());
        Assert.All(comments.Comments, c => Assert.True(c.Done));
        var thread = Assert.Single(CommentAnchors.Threads(reopened.Model));
        Assert.Equal("Root", CommentText.PlainText(thread.Root));
        Assert.Equal("Answer", CommentText.PlainText(Assert.Single(thread.Replies)));
        using var archive = ZipFile.OpenRead(target);
        Assert.NotNull(archive.GetEntry("word/comments.xml"));
        Assert.NotNull(archive.GetEntry("word/commentsExtended.xml"));
        var types = XDocument.Load(archive.GetEntry("[Content_Types].xml")!.Open()).Root!.Elements().Select(e => (string?)e.Attribute("PartName")).ToList();
        Assert.Contains("/word/comments.xml", types);
        Assert.Contains("/word/commentsExtended.xml", types);
    }

    [Fact]
    public async Task AFileWhoseLastCommentWasDeletedSavesAndOpensWithAnEmptyPart()
    {
        using var folder = new TempFolder();
        var target = folder.File("empty.docx");
        using (var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4)))
        {
            var model = file.Model;
            var editor = new TextEditor(model, (_, _) => ProjectionHost.Plain);
            var start = new TextPosition(StoryRef.Body, model.Body.Blocks.OfType<Paragraph>().First(), 0);
            editor.InsertText(new TextRange(start, start), "Alpha one two three");
            var text = (Paragraph)model.Body.Blocks.First();
            Assert.NotNull(editor.AddComment(new TextRange(new TextPosition(StoryRef.Body, text, 6), new TextPosition(StoryRef.Body, text, 9)), "Root", s_ann));
            Assert.NotNull(editor.ReplyToComment(0, "Answer", s_ann));
            Assert.NotNull(editor.DeleteComment(0));
            await file.SaveAsync(target, Cancel);
        }

        using var reopened = DocxFile.Open(target);
        Assert.Empty(reopened.Model.Comments?.Comments ?? []);
        Assert.DoesNotContain(BookmarkOperations.ParagraphsOf(reopened.Model.Body.Blocks).SelectMany(p => p.Inlines.OfType<Run>()).SelectMany(r => r.Content), c => c is CommentReference);
        Assert.DoesNotContain(BookmarkOperations.ParagraphsOf(reopened.Model.Body.Blocks).SelectMany(p => p.Inlines), i => i is CommentRangeStart or CommentRangeEnd);
    }

    // A document with the comments of `ids` (each with a paragraph of text) and the given body paragraphs.
    private static WordDocument WithComments(string body, params int[] ids)
    {
        var document = LayoutModel.Document(body, LayoutModel.StylesPart(Normal));
        var xml = "<w:comments xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
            + string.Concat(ids.Select(id => $"<w:comment w:id=\"{id}\" w:author=\"Ann\" w:initials=\"A\" w:date=\"2026-12-04T10:00:00Z\"><w:p><w:r><w:t>c{id}</w:t></w:r></w:p></w:comment>"))
            + "</w:comments>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        document.Comments = CommentsXml.Read(stream, null);
        return document;
    }

    private static string Markers(int id) => $"<w:commentRangeStart w:id=\"{id}\"/>{R("word")}<w:commentRangeEnd w:id=\"{id}\"/><w:r><w:commentReference w:id=\"{id}\"/></w:r>";

    [Fact]
    public void TheNextIdIsOneAboveEveryCommentAndEveryMarkerTheDocumentHolds()
    {
        Assert.Equal(0, CommentOperations.NextId(Doc("one")));
        Assert.Equal(0, CommentOperations.NextId(WithComments(P(R("one")))));

        // Comments 1 and 3 and the markers of a comment that is gone (id 7, in another paragraph) and of a lone start marker (id 5): a new comment must not become the old one.
        var document = WithComments(P(Markers(1)) + P(Markers(3)) + P(Markers(7)) + P("<w:commentRangeStart w:id=\"5\"/>" + R("x")), 1, 3);
        Assert.Equal(8, CommentOperations.NextId(document));
        Assert.Equal(4, CommentOperations.NextId(WithComments(P(Markers(1)) + P(Markers(3)), 1, 3)));
        Assert.Equal(10, CommentOperations.NextId(WithComments(P(R("only comments")), 4, 9)));
    }

    [Theory]
    [InlineData("marker")]
    [InlineData("comment")]
    public void IdsUsedUpGiveNoIdAndRefuseAddAndReplyWithoutChangingAnything(string where)
    {
        var body = P(Markers(1)) + P(R("A second paragraph with words")) + (where == "marker" ? P($"<w:commentRangeStart w:id=\"{int.MaxValue}\"/>" + R("x")) : string.Empty);
        var document = where == "marker" ? WithComments(body, 1) : WithComments(body, 1, int.MaxValue);
        Assert.Null(CommentOperations.NextId(document));
        var editor = Editor(document);
        var before = Snap(document);

        Assert.Null(editor.AddComment(Range(document, 1, 2, 8), "Text", s_ann));
        Assert.Equal(CommentRefusal.NoRange, editor.LastCommentRefusal);
        Assert.Null(editor.ReplyToComment(1, "Reply", s_ann));
        Assert.Equal(CommentRefusal.NoRange, editor.LastCommentRefusal);

        Assert.Equal(before, Snap(document));
        Assert.False(editor.History.CanUndo);
    }
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
}
