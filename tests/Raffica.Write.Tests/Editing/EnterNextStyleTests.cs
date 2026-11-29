using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// Enter at the end of a paragraph starts the next one in the style the paragraph's style names (<c>w:next</c>), without direct formatting, as Word does it (probed with Word: end of a heading, an empty heading and a selection that
/// reaches the end give the next style; Enter in the middle or at the start of a heading keeps the heading style).
/// </summary>
public sealed class EnterNextStyleTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static string P(string text, string? style = null, string pPr = "", string rPr = "") =>
        $"<w:p><w:pPr>{(style is null ? string.Empty : $"<w:pStyle w:val=\"{style}\"/>")}{pPr}{(rPr.Length > 0 ? $"<w:rPr>{rPr}</w:rPr>" : string.Empty)}</w:pPr>"
        + (text.Length > 0 ? $"<w:r>{(rPr.Length > 0 ? $"<w:rPr>{rPr}</w:rPr>" : string.Empty)}<w:t xml:space=\"preserve\">{text}</w:t></w:r>" : string.Empty)
        + "</w:p>";

    private static (DocxFile File, TextEditor Editor) Open(string body)
    {
        var file = TocEdgeTests.File(body);
        return (file, new TextEditor(file.Model, (_, _) => ProjectionHost.Plain));
    }

    private static Paragraph At(DocxFile file, int index) => (Paragraph)file.Model.Body.Blocks[index];

    private static string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    private static TextRange Range(Paragraph paragraph, int from, int? to = null) => new(new TextPosition(StoryRef.Body, paragraph, from), new TextPosition(StoryRef.Body, paragraph, to ?? from));

    private static string?[] Styles(DocxFile file) => [.. file.Model.Body.Blocks.OfType<Paragraph>().Select(p => p.Properties.StyleId)];

    private static string[] Texts(DocxFile file) => [.. file.Model.Body.Blocks.OfType<Paragraph>().Select(TextOf)];

    private static string Bytes(WordDocument document) => string.Concat(ModelSnapshot.Of(document).Elements().Where(p => (string?)p.Attribute("name") == "document").Select(p => p.ToString(SaveOptions.DisableFormatting)));

    [Fact]
    public void EnterAtTheEndOfAHeadingStartsABodyParagraph()
    {
        var (file, editor) = Open(P("Introduction", "Heading1"));

        var result = editor.SplitParagraph(Range(At(file, 0), 12));

        Assert.Equal(["Heading1", null], Styles(file));
        Assert.Equal(["Introduction", string.Empty], Texts(file));
        Assert.Same(At(file, 1), result.Caret.Paragraph);
        Assert.Equal(0, result.Caret.Offset);
        Assert.Empty(At(file, 1).Properties.Children);
    }

    [Theory]
    [InlineData(0, "", "Introduction")]
    [InlineData(5, "Intro", "duction")]
    public void EnterAtTheStartOrInTheMiddleOfAHeadingKeepsTheHeadingStyle(int offset, string first, string second)
    {
        var (file, editor) = Open(P("Introduction", "Heading1"));

        editor.SplitParagraph(Range(At(file, 0), offset));

        Assert.Equal(["Heading1", "Heading1"], Styles(file));
        Assert.Equal([first, second], Texts(file));
    }

    [Fact]
    public void EnterInAnEmptyHeadingStartsABodyParagraphBelowIt()
    {
        var (file, editor) = Open(P(string.Empty, "Heading2"));

        editor.SplitParagraph(Range(At(file, 0), 0));

        Assert.Equal(["Heading2", null], Styles(file));
    }

    [Theory]
    [InlineData(5, 12, "Intro")]
    [InlineData(0, 12, "")]
    public void EnterOverASelectionThatReachesTheEndStartsABodyParagraph(int from, int to, string kept)
    {
        var (file, editor) = Open(P("Introduction", "Heading1"));

        editor.SplitParagraph(Range(At(file, 0), from, to));

        Assert.Equal(["Heading1", null], Styles(file));
        Assert.Equal([kept, string.Empty], Texts(file));
    }

    [Fact]
    public void TheNewParagraphTakesNoDirectFormatting()
    {
        var (file, editor) = Open(P("Title", "Heading1", "<w:pageBreakBefore/><w:jc w:val=\"center\"/>", "<w:i/>"));

        var split = editor.SplitParagraph(Range(At(file, 0), 5));
        editor.InsertText(new TextRange(split.Caret, split.Caret), "body");

        Assert.Empty(At(file, 1).Properties.Children);
        var run = Assert.IsType<Run>(Assert.Single(At(file, 1).Inlines));
        Assert.Empty(run.Properties.Children);
        Assert.NotNull(At(file, 0).Properties.Get(W + "jc"));
        Assert.NotNull(At(file, 0).Properties.Get(W + "pageBreakBefore"));
    }

    [Fact]
    public void AStyleThatNamesAnotherStyleStartsThatStyle()
    {
        var (file, editor) = Open(P("Figure", "Heading1"));
        file.Model.Styles!.Find("Heading1")!.Next = "Caption";

        editor.SplitParagraph(Range(At(file, 0), 6));

        Assert.Equal(["Heading1", "Caption"], Styles(file));
        Assert.Single(At(file, 1).Properties.Children);
    }

    [Theory]
    [InlineData("NoSuchStyle")]
    [InlineData("Heading1")]
    [InlineData(null)]
    public void WithoutAnotherNextStyleTheNewParagraphKeepsTheFormatting(string? next)
    {
        var (file, editor) = Open(P("Title", "Heading1", "<w:jc w:val=\"center\"/>"));
        file.Model.Styles!.Find("Heading1")!.Next = next;

        editor.SplitParagraph(Range(At(file, 0), 5));

        Assert.Equal(["Heading1", "Heading1"], Styles(file));
        Assert.NotNull(At(file, 1).Properties.Get(W + "jc"));
    }

    [Fact]
    public void ABodyParagraphKeepsItsDirectFormattingOnEnter()
    {
        var (file, editor) = Open(P("Centred", pPr: "<w:jc w:val=\"center\"/>"));

        editor.SplitParagraph(Range(At(file, 0), 7));

        Assert.NotNull(At(file, 1).Properties.Get(W + "jc"));
    }

    [Fact]
    public void PastedLinesKeepTheHeadingStyle()
    {
        var (file, editor) = Open(P("Title", "Heading1"));

        editor.InsertText(Range(At(file, 0), 5), "\nmore");

        Assert.Equal(["Heading1", "Heading1"], Styles(file));
    }

    [Fact]
    public void EnterInAHeadingInATableCellStartsABodyParagraphInTheCell()
    {
        var (file, editor) = Open(TocEdgeTests.Cell(P("Cell", "Heading1")) + P("After"));
        var heading = ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().First(p => TextOf(p) == "Cell");

        var result = editor.SplitParagraph(Range(heading, 4));

        Assert.Null(result.Caret.Paragraph.Properties.StyleId);
        Assert.Equal("Heading1", heading.Properties.StyleId);
    }

    // The layout gives no room to a comment reference or a floating picture, and it knows the paragraph on its pages only: the new paragraph has the plain host, which counts them. The end is where the caret is, before the split.
    [Fact]
    public void EnterBehindTheTextOfACommentedHeadingStartsABodyParagraph()
    {
        var file = TocEdgeTests.File("<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t>Title</w:t></w:r><w:r><w:commentReference w:id=\"0\"/></w:r></w:p>");
        var heading = At(file, 0);
        var editor = new TextEditor(file.Model, (_, paragraph) => ReferenceEquals(paragraph, heading) ? new NoRoomForCommentReferences() : ProjectionHost.Plain);

        editor.SplitParagraph(Range(heading, 5));

        Assert.Equal(["Heading1", null], Styles(file));
    }

    // The mark of the split paragraph goes with the second one (it keeps the section break too): its tracked changes stay on it, and nothing else of its formatting does.
    [Fact]
    public void TheNewParagraphKeepsTheRevisionRecordsOfTheOldParagraphMark()
    {
        var (file, editor) = Open("<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/><w:jc w:val=\"center\"/><w:rPr><w:ins w:id=\"5\" w:author=\"a\"/><w:i/></w:rPr><w:pPrChange w:id=\"6\" w:author=\"a\"><w:pPr/></w:pPrChange></w:pPr><w:r><w:t>Title</w:t></w:r></w:p>");

        editor.SplitParagraph(Range(At(file, 0), 5));

        var properties = At(file, 1).Properties;
        Assert.Equal(["rPr", "pPrChange"], properties.Children.Select(c => c.Name.LocalName));
        Assert.Equal(["ins"], properties.Get(W + "rPr")!.Elements().Select(c => c.Name.LocalName));
        Assert.NotNull(At(file, 0).Properties.Get(W + "jc"));
    }

    private sealed class NoRoomForCommentReferences : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    [Fact]
    public void OneUndoTakesTheNewParagraphBackAndRedoBringsItAgain()
    {
        var (file, editor) = Open(P("Introduction", "Heading1", "<w:jc w:val=\"center\"/>"));
        var before = Bytes(file.Model);
        editor.SplitParagraph(Range(At(file, 0), 12));
        var after = Bytes(file.Model);

        editor.History.Undo();
        Assert.Equal(before, Bytes(file.Model));

        editor.History.Redo();
        Assert.Equal(after, Bytes(file.Model));
    }
}
