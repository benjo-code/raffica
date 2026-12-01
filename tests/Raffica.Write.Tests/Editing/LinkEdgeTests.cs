using System.Xml.Linq;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>Typing and Enter at the edges of a link (milestone 4.5c): where Word puts the text (<c>Docs/write-word-check.md</c>, "Typing and Enter at a link"). Run splits are not compared.</summary>
public sealed class LinkEdgeTests
{
    private static readonly XNamespace W = XmlSnippets.W;

    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain);

    private static TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);

    private static TextRange Range(Paragraph paragraph, int start, int end) => new(At(paragraph, start), At(paragraph, end));

    private static Paragraph Para(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    // The document of the "caret" step of a typing case, and the body Word saved after typing.
    private static (DocxFile File, string Expected) Typing(string name, string step = "caret", string after = "typed")
    {
        var file = WordBreakFixtures.Open(WordBreakFixtures.Load(name, step));
        return (file, WordBreakFixtures.Canonical(WordBreakFixtures.Load(name, after).Body));
    }

    private static string Canonical(DocxFile file) => WordBreakFixtures.Canonical(file.SerialiseMainForTest(cached: false));

    [Theory]
    [InlineData("type-link-start-set", 0, 10)]
    [InlineData("type-link-end-set", 0, 22)]
    [InlineData("type-link-paragraph-start-set", 0, 0)]
    [InlineData("type-link-paragraph-end-set", 0, 22)]
    public void TypingAtTheStartAndEndStaysOutsideAndPlain(string name, int paragraph, int offset)
    {
        var (file, expected) = Typing(name);
        using var opened = file;
        var editor = EditorOf(file.Model);
        var target = Para(file.Model, paragraph);

        var first = editor.InsertText(Range(target, offset, offset), "X");
        editor.InsertText(new TextRange(first.Caret, first.Caret), "Y");

        Assert.Equal(expected, Canonical(file));
    }

    [Theory]
    [InlineData("type-link-inside", 18, 18)]
    [InlineData("type-link-inside-first", 11, 11)]
    [InlineData("type-link-delete-last", 18, 22)]
    [InlineData("type-link-select-first", 10, 17)]
    [InlineData("type-link-select-all", 10, 22)]
    public void TypingInsideStaysInside(string name, int start, int end)
    {
        var (file, expected) = Typing(name);
        using var opened = file;
        var editor = EditorOf(file.Model);
        var target = Para(file.Model, 0);

        var result = editor.InsertText(Range(target, start, end), "XY");

        Assert.Equal(expected, Canonical(file));
        Assert.Equal(start + 2, result.Caret.Offset);
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(WordBreakFixtures.Canonical(WordBreakFixtures.Load(name, "caret").Body), Canonical(file));
    }

    [Theory]
    [InlineData("enter-link-end", 22)]
    [InlineData("enter-link-paragraph-end", 22)]
    [InlineData("enter-link-paragraph-start", 0)]
    public void EnterAfterALinkStartsPlainText(string name, int offset)
    {
        var before = name switch
        {
            "enter-link-end" => WordBreakFixtures.Load("type-link-end-set", "caret"),
            "enter-link-paragraph-end" => WordBreakFixtures.Load("type-link-paragraph-end-set", "caret"),
            _ => WordBreakFixtures.Load("type-link-paragraph-start-set", "caret"),
        };
        using var file = WordBreakFixtures.Open(before);
        var editor = EditorOf(file.Model);

        var split = editor.SplitParagraph(Range(Para(file.Model, 0), offset, offset));
        Assert.Equal(WordBreakFixtures.Canonical(WordBreakFixtures.Load(name, "enter").Body), Canonical(file));
        editor.InsertText(new TextRange(split.Caret, split.Caret), "XY");

        Assert.Equal(WordBreakFixtures.Canonical(WordBreakFixtures.Load(name, "typed").Body), Canonical(file));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnImeCommitAtTheEndStaysOutside(bool bold)
    {
        var (file, _) = Typing("type-link-end-set");
        using var opened = file;
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        // The commit of a composition is one insert of the whole text, with the pending format of the session.
        editor.InsertText(Range(paragraph, 22, 22), "にほん", bold ? [new PropertyChange(W + "b", new XElement(W + "b"))] : []);

        var link = Assert.Single(paragraph.Inlines.OfType<Hyperlink>());
        Assert.Equal("example page", Text(link.Inlines));
        var typed = Assert.IsType<Run>(paragraph.Inlines[paragraph.Inlines.IndexOf(link) + 1]);
        Assert.StartsWith("にほん", Text([typed]), StringComparison.Ordinal);
        Assert.Null(typed.Properties.StyleId);
        Assert.Equal(bold, typed.Properties.Bold);
    }

    // The new text has the direct formatting of the link's text beside it, never the link style; between two links it stands between them; at the outer edge it stays in the content control that holds the link.
    public static TheoryData<string, string, int, string> Edges() => new()
    {
        { "bold link end", R("go ") + Link(R("here", Styled + "<w:b/>")), 7, "go ;LINK(~*here;)*typed;" },
        { "bold link at the paragraph start", Link(R("here", Styled + "<w:b/>")) + R(" now"), 0, "*typed;LINK(~*here;) now;" },
        { "between two links", Link(R("one", Styled)) + Link(R("two", Styled)), 3, "LINK(~one;)typed;LINK(~two;)" },
        { "after a link in front of a link", R("a ") + Link(R("one", Styled)), 2, "a typed;LINK(~one;)" },
        { "in a control", Sdt(Link(R("one", Styled))), 3, "SDT(LINK(~one;)typed;)" },
        { "a tab at the end", Link(R("one", Styled)), 3, "LINK(~one;)typed;" },
        { "end of a link with a field last", Link(R("a ", Styled) + Mark("begin") + "<w:r><w:instrText> DATE </w:instrText></w:r>" + Mark("separate") + R("today", Styled) + Mark("end")), 7, "LINK(~a ;^;i;^;~today;^;)typed;" },
        { "end of a link with a simple field last", Link("<w:fldSimple w:instr=\" DATE \">" + R("today", Styled) + "</w:fldSimple>"), 5, "LINK(FLD(~today;))typed;" },
        { "end of a link with a line break", Link(R("one", Styled) + "<w:r><w:br/></w:r>"), 4, "LINK(~one;|typed;)" },
        { "inside a link", Link(R("one", Styled)), 2, "LINK(~ontypede;)" },
    };

    [Theory]
    [MemberData(nameof(Edges))]
    public void TextAtAnOuterEdgeLeavesTheLinkAndItsStyle(string name, string body, int offset, string expected)
    {
        var document = LayoutModel.Document($"<w:p>{body}</w:p>", Sheet);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        var typed = editor.InsertText(Range(paragraph, offset, offset), "typed");

        Assert.True(expected == Shape(paragraph.Inlines), $"{name}: {Shape(paragraph.Inlines)}, expected {expected}");
        Assert.Equal(offset + 5, typed.Caret.Offset);
    }

    // Shift+Enter is typing: at an outer edge of a link the break goes outside it, and so does every keystroke behind the break. A selection that is deleted first and leaves the caret at an edge does the same.
    public static TheoryData<string, string, int, int, string> BreaksAtAnEdge() => new()
    {
        { "behind a link, text behind", Link(R("link", Styled)) + R(" end."), 4, 4, "LINK(~link;)|;ab end.;" },
        { "behind a link at the paragraph end", Link(R("link", Styled)), 4, 4, "LINK(~link;)|;ab;" },
        { "in front of a link at the paragraph start", Link(R("link", Styled)), 0, 0, "|ab;LINK(~link;)" },
        { "in front of a link behind text", R("go ") + Link(R("link", Styled)), 3, 3, "go |ab;LINK(~link;)" },
        { "over the last word of a link", Link(R("two words", Styled)), 4, 9, "LINK(~two ;)|;ab;" },
        { "over the first word of a link", Link(R("two words", Styled)), 0, 3, "|ab;LINK(~ words;)" },
        { "over a selection across the end of a link", Link(R("two words", Styled)) + R(" end"), 4, 11, "LINK(~two ;)|;abnd;" },
        { "inside a link", Link(R("two words", Styled)), 4, 4, "LINK(~two |abwords;)" },
        { "over a word inside a link", Link(R("one two six", Styled)), 4, 7, "LINK(~one |ab six;)" },
    };

    [Theory]
    [MemberData(nameof(BreaksAtAnEdge))]
    public void ALineBreakAtAnOuterEdgeLandsOutsideTheLink(string name, string body, int start, int end, string expected)
    {
        var document = LayoutModel.Document($"<w:p>{body}</w:p>", Sheet);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);
        var broken = editor.InsertLineBreak(Range(paragraph, start, end))!;

        var first = editor.InsertText(new TextRange(broken.Caret, broken.Caret), "a");
        editor.InsertText(new TextRange(first.Caret, first.Caret), "b");

        Assert.True(expected == Shape(paragraph.Inlines), $"{name}: {Shape(paragraph.Inlines)}, expected {expected}");
    }

    // A break somewhere inside a link of a file changes nothing about its end: what is typed there goes outside.
    [Fact]
    public void TypingAtTheEndOfALinkThatHoldsALineBreakStaysOutside()
    {
        var document = LayoutModel.Document($"<w:p>{Link(R("first", Styled) + "<w:r><w:br/></w:r>" + R("second", Styled))}{R(" end")}</w:p>", Sheet);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        var first = editor.InsertText(Range(paragraph, 12, 12), "X");
        editor.InsertText(new TextRange(first.Caret, first.Caret), "Y");

        Assert.Equal("LINK(~first;|;~second;)XY; end;", Shape(paragraph.Inlines));
    }

    // A link of a file that ends in a line break: text right behind the break never leaves the break's container (the rule of the breaks), so the one insert directly behind it stays in the link; the next one is behind
    // text again, at the end of the link, and goes outside. A further line break there goes outside at once.
    [Fact]
    public void RightBehindALineBreakThatEndsALinkTextStaysAndABreakLeaves()
    {
        var document = LayoutModel.Document($"<w:p>{Link(R("one", Styled) + "<w:r><w:br/></w:r>")}</w:p>", Sheet);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        var first = editor.InsertText(Range(paragraph, 4, 4), "a");
        editor.InsertText(new TextRange(first.Caret, first.Caret), "b");
        Assert.Equal("LINK(~one;|a;)b;", Shape(paragraph.Inlines));
        document = LayoutModel.Document($"<w:p>{Link(R("one", Styled) + "<w:r><w:br/></w:r>")}</w:p>", Sheet);
        editor = EditorOf(document);
        paragraph = Para(document, 0);
        editor.InsertLineBreak(Range(paragraph, 4, 4));

        Assert.Equal("LINK(~one;|;)|;", Shape(paragraph.Inlines));
    }

    // A selection that crosses an edge of a link is typed over as before: the text joins what stands before the caret.
    [Theory]
    [InlineData(1, 5, "oX;LINK(~wo;) end;")]
    [InlineData(5, 9, "one ;LINK(~tX;)nd;")]
    public void TypingOverASelectionThatCrossesAnEdgeIsUnchanged(int start, int end, string expected)
    {
        var document = LayoutModel.Document($"<w:p>{R("one ")}{Link(R("two", Styled))}{R(" end")}</w:p>", Sheet);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        editor.InsertText(Range(paragraph, start, end), "X");

        Assert.Equal(expected, Shape(paragraph.Inlines));
    }

    // A selection that begins where a link ends does not take the typed text into the link.
    [Fact]
    public void TypingOverASelectionBehindALinkStaysOutside()
    {
        var document = LayoutModel.Document($"<w:p>{Link(R("two", Styled))}{R(" end")}</w:p>", Sheet);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        editor.InsertText(Range(paragraph, 3, 7), "X");

        Assert.Equal("LINK(~two;)X;", Shape(paragraph.Inlines));
    }

    // Lines pasted as plain text at an outer edge stay outside the link; Enter inside a link still cuts it.
    [Fact]
    public void LinesTypedAtAnEdgeStayOutsideAndEnterInsideCutsTheLink()
    {
        var document = LayoutModel.Document($"<w:p>{R("a ")}{Link(R("two", Styled))}</w:p>", Sheet);
        var editor = EditorOf(document);

        editor.InsertText(Range(Para(document, 0), 5, 5), "x\ny\nz");
        Assert.Equal(["a ;LINK(~two;)x;", "y;", "z;"], document.Body.Blocks.Cast<Paragraph>().Select(p => Shape(p.Inlines)));
        Assert.NotNull(editor.History.Undo());
        editor.InsertText(Range(Para(document, 0), 2, 2), "x\ny");
        Assert.Equal(["a x;", "y;LINK(~two;)"], document.Body.Blocks.Cast<Paragraph>().Select(p => Shape(p.Inlines)));
        Assert.NotNull(editor.History.Undo());
        editor.SplitParagraph(Range(Para(document, 0), 3, 3));
        Assert.Equal(["a ;LINK(~t;)", "LINK(~wo;)"], document.Body.Blocks.Cast<Paragraph>().Select(p => Shape(p.Inlines)));
    }

    private const string Styled = "<w:rStyle w:val=\"Hyperlink\"/>";

    private static string Sheet => LayoutModel.StylesPart("<w:style w:type=\"character\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/></w:style>");

    private static string R(string text, string rPr = "") => $"<w:r>{(rPr.Length == 0 ? string.Empty : "<w:rPr>" + rPr + "</w:rPr>")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string Link(string inner) => $"<w:hyperlink w:anchor=\"x\">{inner}</w:hyperlink>";

    private static string Sdt(string inner) => $"<w:sdt><w:sdtPr/><w:sdtContent>{inner}</w:sdtContent></w:sdt>";

    private static string Mark(string kind) => $"<w:r><w:fldChar w:fldCharType=\"{kind}\"/></w:r>";

    private static string Text(IEnumerable<Inline> inlines) =>
        string.Concat(ModelWalk.Inlines(inlines).OfType<Run>().SelectMany(r => r.Content).OfType<TextContent>().Select(t => t.Text));

    // The inlines as text: a run with a character style is marked "~", a bold one "*", a line break is "|", a field mark "^"; containers are named around their content.
    private static string Shape(IEnumerable<Inline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        Run run => (run.Properties.StyleId is null ? string.Empty : "~") + (run.Properties.Bold ? "*" : string.Empty)
            + string.Concat(run.Content.Select(c => c switch { TextContent t => t.Text, BreakContent => "|", TabContent => ">", FieldChar => "^", InstructionText => "i", _ => "?" })) + ";",
        Hyperlink link => "LINK(" + Shape(link.Inlines) + ")",
        ContentControlInline control => "SDT(" + Shape(control.Inlines) + ")",
        SimpleField field => "FLD(" + Shape(field.Inlines) + ")",
        _ => "?",
    }));
}
