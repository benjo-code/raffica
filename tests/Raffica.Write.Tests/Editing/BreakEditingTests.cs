using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Support.TocDocument;

namespace Raffica.Write.Tests.Editing;

/// <summary>Line breaks and page breaks (milestone 4.5c): the shapes, the caret and what typing takes afterwards are the ones Word made (<c>Docs/write-word-check.md</c>, "Links, replace and breaks").</summary>
public sealed class BreakEditingTests
{
    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain);

    private static TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);

    private static TextRange Caret(Paragraph paragraph, int offset) => new(At(paragraph, offset), At(paragraph, offset));

    private static TextRange Caret(TextPosition at) => new(at, at);

    private static string Text(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    private static byte[] Bytes(DocxFile file) => file.SerialiseMainForTest(cached: false);

    private static void AssertShape(DocxFile file, string name, string step, EditResult result)
    {
        var expected = WordBreakFixtures.Load(name, step);
        Assert.Equal(WordBreakFixtures.Canonical(expected.Body), WordBreakFixtures.Canonical(Bytes(file)));
        var caret = WordBreakFixtures.At(file.Model, expected.CaretParagraph, expected.CaretOffset);
        Assert.Same(caret.Paragraph, result.Caret.Paragraph);
        Assert.Equal(caret.Offset, result.Caret.Offset);
    }

    // The document before the break, and the selection the case breaks at: the caret of the "before" step of the case that has one.
    private static (DocxFile File, TextRange At) Before(string name)
    {
        var source = name is "page-break-selection" or "page-break-ribbon" ? "page-break-middle" : name;
        var before = WordBreakFixtures.Load(source, "before");
        var file = WordBreakFixtures.Open(before);
        if (name == "page-break-selection")
        {
            return (file, new TextRange(WordBreakFixtures.At(file.Model, 2, 6), WordBreakFixtures.At(file.Model, 2, 12)));
        }

        return (file, Caret(WordBreakFixtures.At(file.Model, before.CaretParagraph, before.CaretOffset)));
    }

    [Theory]
    [InlineData("page-break-middle")]
    [InlineData("page-break-start")]
    [InlineData("page-break-end")]
    [InlineData("page-break-document-end")]
    [InlineData("page-break-heading-end")]
    [InlineData("page-break-heading-middle")]
    [InlineData("page-break-heading-start")]
    [InlineData("page-break-empty")]
    [InlineData("page-break-list-end")]
    [InlineData("page-break-list-middle")]
    [InlineData("page-break-list-start")]
    [InlineData("page-break-selection")]
    [InlineData("page-break-ribbon")]
    public void ThePageBreakHasWordsShape(string name)
    {
        var (file, selection) = Before(name);
        using var opened = file;
        var editor = EditorOf(file.Model);

        var result = editor.InsertPageBreak(selection);

        Assert.NotNull(result);
        Assert.Null(editor.LastBreakRefusal);
        AssertShape(file, name, "break", result);
    }

    // Enter after the break, then typing. Two cases are left out, both for what Enter itself does (not the break): at the end of a list item Word's automation added another item, while Enter on an empty item ends the list in Write, as
    // it does at a keyboard (4.4a); in front of bold text Word gives the empty paragraph a bold mark, which Enter in Write does not do (Docs/write-word-check.md).
    [Theory]
    [InlineData("page-break-start")]
    [InlineData("page-break-end")]
    [InlineData("page-break-document-end")]
    [InlineData("page-break-heading-end")]
    [InlineData("page-break-heading-middle")]
    [InlineData("page-break-heading-start")]
    [InlineData("page-break-empty")]
    [InlineData("page-break-list-middle")]
    [InlineData("page-break-list-start")]
    public void EnterAndTypingAfterThePageBreakGiveWhatWordGives(string name)
    {
        var (file, selection) = Before(name);
        using var opened = file;
        var editor = EditorOf(file.Model);
        var broken = editor.InsertPageBreak(selection)!;

        var split = editor.SplitParagraph(Caret(broken.Caret));
        AssertShape(file, name, "enter", split);

        var typed = editor.InsertText(Caret(split.Caret), "typed");
        AssertShape(file, name, "typed", typed);
    }

    [Theory]
    [InlineData("page-break-middle")]
    [InlineData("page-break-start")]
    [InlineData("page-break-end")]
    [InlineData("page-break-document-end")]
    [InlineData("page-break-heading-end")]
    [InlineData("page-break-heading-middle")]
    [InlineData("page-break-heading-start")]
    [InlineData("page-break-empty")]
    [InlineData("page-break-list-end")]
    [InlineData("page-break-list-middle")]
    [InlineData("page-break-list-start")]
    public void TypingRightAfterThePageBreakTakesTheStyleAndFormatWordGives(string name)
    {
        var (file, selection) = Before(name);
        using var opened = file;
        var editor = EditorOf(file.Model);
        var broken = editor.InsertPageBreak(selection)!;

        var typed = editor.InsertText(Caret(broken.Caret), "typed");

        AssertShape(file, name + "-type", "break-typed", typed);
    }

    [Theory]
    [InlineData("line-break-start", 0, 0)]
    [InlineData("line-break-middle", 12, 12)]
    [InlineData("line-break-end", 26, 26)]
    [InlineData("line-break-selection", 6, 12)]
    public void ShiftEnterPutsOneTextWrappingBreakAndReplacesTheSelection(string name, int from, int to)
    {
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load("page-break-middle", "before"));
        var editor = EditorOf(file.Model);
        var selection = new TextRange(WordBreakFixtures.At(file.Model, 2, from), WordBreakFixtures.At(file.Model, 2, to));

        var result = editor.InsertLineBreak(selection);

        Assert.NotNull(result);
        AssertShape(file, name, "break", result);
        var paragraph = result.Caret.Paragraph;
        Assert.Single(paragraph.Inlines.OfType<Run>().SelectMany(r => r.Content).OfType<BreakContent>(), b => b.Kind == BreakKind.TextWrapping);

        // Text typed after the break takes the format of what follows it (at the end of the paragraph that of the paragraph mark), as Word types it. Word was not asked after the selection.
        if (name != "line-break-selection")
        {
            var typed = editor.InsertText(Caret(result.Caret), "typed");
            AssertShape(file, name, "typed", typed);
        }
    }

    [Theory]
    [InlineData("<w:text/>", false)]
    [InlineData("<w:text w:multiLine=\"1\"/>", true)]
    [InlineData("<w:comboBox/>", false)]
    [InlineData("<w:dropDownList/>", false)]
    [InlineData("<w:date/>", false)]
    [InlineData("", true)]
    public void ALineBreakInAPlainTextControlWithoutMultiLineIsRefused(string kind, bool allowed)
    {
        var block = $"<w:sdt><w:sdtPr>{kind}</w:sdtPr><w:sdtContent><w:p><w:r><w:t>inside words</w:t></w:r></w:p></w:sdtContent></w:sdt>";
        var inline = $"<w:p><w:r><w:t xml:space=\"preserve\">Start </w:t></w:r><w:sdt><w:sdtPr>{kind}</w:sdtPr><w:sdtContent><w:r><w:t>inside words</w:t></w:r></w:sdtContent></w:sdt><w:r><w:t xml:space=\"preserve\"> end.</w:t></w:r></w:p>";
        foreach (var (body, offset) in new[] { (block, 6), (inline, 12) })
        {
            var document = LayoutModel.Document(body);
            var editor = EditorOf(document);
            var paragraph = ModelWalk.Blocks(document.Body.Blocks).OfType<Paragraph>().Single();
            var before = Dump(document);

            var result = editor.InsertLineBreak(Caret(paragraph, offset));

            if (allowed)
            {
                Assert.NotNull(result);
                Assert.Null(editor.LastBreakRefusal);
                Assert.Equal(offset + 1, result.Caret.Offset);
                Assert.Contains('\n', Text(paragraph));
            }
            else
            {
                Assert.Null(result);
                Assert.Equal(BreakRefusal.NoLineBreakHere, editor.LastBreakRefusal);
                Assert.Equal(before, Dump(document));
                Assert.False(editor.History.CanUndo);
            }
        }
    }

    [Fact]
    public void ALineBreakGoesIntoACellAHeaderAndAFieldOverSeveralParagraphsButNotIntoATableOfContents()
    {
        var document = LayoutModel.Document(
            "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl>"
            + Field("BIBLIOGRAPHY"));
        var editor = EditorOf(document);
        var paragraphs = ModelWalk.Blocks(document.Body.Blocks).OfType<Paragraph>().ToList();

        Assert.NotNull(editor.InsertLineBreak(Caret(paragraphs[0], 2)));
        Assert.NotNull(editor.InsertLineBreak(Caret(paragraphs[2], 2)));

        var toc = LayoutModel.Document(Field("TOC \\o \"1-3\""));
        var tocEditor = EditorOf(toc);
        var entry = (Paragraph)toc.Body.Blocks[1];
        var dump = Dump(toc);
        Assert.Null(tocEditor.InsertLineBreak(Caret(entry, 1)));
        Assert.Equal(BreakRefusal.InsideField, tocEditor.LastBreakRefusal);
        Assert.Equal(dump, Dump(toc));
    }

    [Fact]
    public void ABreakOverASelectionThatEndsASectionOrLeavesACellIsRefused()
    {
        var document = LayoutModel.Document(
            "<w:p><w:pPr><w:sectPr/></w:pPr><w:r><w:t>one</w:t></w:r></w:p><w:p><w:r><w:t>two</w:t></w:r></w:p>"
            + "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl>");
        var editor = EditorOf(document);
        var paragraphs = ModelWalk.Blocks(document.Body.Blocks).OfType<Paragraph>().ToList();
        var dump = Dump(document);

        foreach (var selection in new[] { new TextRange(At(paragraphs[0], 1), At(paragraphs[1], 1)), new TextRange(At(paragraphs[1], 1), At(paragraphs[2], 1)) })
        {
            Assert.Null(editor.InsertLineBreak(selection));
            Assert.Equal(BreakRefusal.Selection, editor.LastBreakRefusal);
            Assert.Null(editor.InsertPageBreak(selection));
            Assert.NotNull(editor.LastBreakRefusal);
        }

        Assert.Equal(BreakRefusal.Selection, editor.RefusalForPageBreak(new TextRange(At(paragraphs[0], 1), At(paragraphs[1], 1))));
        Assert.Equal(dump, Dump(document));
        Assert.False(editor.History.CanUndo);
    }

    private const string MultiLine = "<w:text w:multiLine=\"1\"/>";

    private static string R(string text, string rPr = "") => $"<w:r>{(rPr.Length == 0 ? string.Empty : "<w:rPr>" + rPr + "</w:rPr>")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string Sdt(string kind, string inner) => $"<w:sdt><w:sdtPr>{kind}</w:sdtPr><w:sdtContent>{inner}</w:sdtContent></w:sdt>";

    private static string Link(string inner) => $"<w:hyperlink w:anchor=\"x\">{inner}</w:hyperlink>";

    private static string Ins(string inner) => $"<w:ins w:id=\"1\" w:author=\"A\">{inner}</w:ins>";

    private static string Mark(string kind) => $"<w:r><w:fldChar w:fldCharType=\"{kind}\"/></w:r>";

    private static string ComplexField(string result) => Mark("begin") + "<w:r><w:instrText> DATE </w:instrText></w:r>" + Mark("separate") + R(result) + Mark("end");

    // The inlines as text: a line break is "|", a bold run is marked with "*", a note reference is "#", a field mark "^", and every container is named around its content.
    private static string Shape(IEnumerable<Inline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        Run run => (run.Properties.Get(W + "rStyle") is null ? string.Empty : "~") + (run.Properties.Bold ? "*" : string.Empty)
            + string.Concat(run.Content.Select(c => c switch { TextContent t => t.Text, BreakContent => "|", FootnoteReference => "#", FieldChar => "^", InstructionText => "i", _ => "?" })) + ";",
        Hyperlink link => "LINK(" + Shape(link.Inlines) + ")",
        ContentControlInline control => "SDT(" + Shape(control.Inlines) + ")",
        TrackedChange change => "INS(" + Shape(change.Inlines) + ")",
        SimpleField field => "FLD(" + Shape(field.Inlines) + ")",
        BookmarkStart => "<",
        BookmarkEnd => ">",
        _ => "?",
    }));

    private static readonly System.Xml.Linq.XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // Shift+Enter, then typing: the text lands where the user is. It joins what follows the break only when that stands right behind it in the same container; it never enters a link, a control, a tracked change,
    // a field or a reference run the caret was not in, and never leaves the one that holds the break.
    public static TheoryData<string, string, int, string> TypingBehindABreak() => new()
    {
        { "multi-line control end, text behind", R("Start ") + Sdt(MultiLine, R("abc")) + R(" end."), 9, "Start ;SDT(abc|TYPED;) end.;" },
        { "multi-line control end at the paragraph end", R("Start ") + Sdt(MultiLine, R("abc")), 9, "Start ;SDT(abc|TYPED;)" },
        { "rich control end, text behind", R("Start ") + Sdt(string.Empty, R("abc")) + R(" end."), 9, "Start ;SDT(abc|TYPED;) end.;" },
        { "rich control end at the paragraph end", R("Start ") + Sdt(string.Empty, R("abc")), 9, "Start ;SDT(abc|TYPED;)" },
        { "in front of a single-line control", R("Start ") + Sdt("<w:text/>", R("abc")), 6, "Start |TYPED;SDT(abc;)" },
        { "in front of a rich control", R("Start ") + Sdt(string.Empty, R("abc", "<w:b/>")), 6, "Start |TYPED;SDT(*abc;)" },
        { "inside a control", Sdt(string.Empty, R("one") + R("two", "<w:b/>")), 3, "SDT(one|;*TYPEDtwo;)" },
        { "in front of a link", R("one") + Link(R("link")), 3, "one|TYPED;LINK(link;)" },
        { "link end, text behind", Link(R("link")) + R(" end."), 4, "LINK(link;)|;TYPED end.;" },
        { "inside a link", Link(R("one") + R("two", "<w:b/>")), 3, "LINK(one|;*TYPEDtwo;)" },
        { "in front of an insertion", R("one") + Ins(R("added")), 3, "one|TYPED;INS(added;)" },
        { "insertion end, text behind", Ins(R("added")) + R(" end."), 5, "INS(added|TYPED;) end.;" },
        { "in front of a note reference", R("one") + "<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteReference w:id=\"1\"/></w:r>", 3, "one|TYPED;~#;" },
        { "in front of a field", R("one") + ComplexField("today") + R(" end."), 3, "one|TYPED;^;i;^;today;^; end.;" },
        { "in front of a simple field", R("one") + "<w:fldSimple w:instr=\" DATE \">" + R("today") + "</w:fldSimple>", 3, "one|TYPED;FLD(today;)" },
        { "in front of a bookmark", R("one") + "<w:bookmarkStart w:id=\"0\" w:name=\"m\"/>" + R("two", "<w:b/>") + "<w:bookmarkEnd w:id=\"0\"/>", 3, "one|TYPED;<*two;>" },
        { "at the end of a bookmark and the paragraph", "<w:bookmarkStart w:id=\"0\" w:name=\"m\"/>" + R("one", "<w:b/>") + "<w:bookmarkEnd w:id=\"0\"/>", 3, "<*one|;TYPED;>" },
        { "in front of another break", R("one") + "<w:r><w:rPr><w:b/></w:rPr><w:br/></w:r>", 3, "one|;*TYPED|;" },
    };

    [Theory]
    [MemberData(nameof(TypingBehindABreak))]
    public void TextTypedBehindALineBreakStaysWhereTheCaretIs(string name, string body, int offset, string expected)
    {
        foreach (var host in new IProjectionHost[] { ProjectionHost.Plain, new NumberedNotes() })
        {
            var document = LayoutModel.Document($"<w:p>{body}</w:p>");
            var editor = new TextEditor(document, (_, _) => host);
            var paragraph = (Paragraph)document.Body.Blocks[0];
            var broken = editor.InsertLineBreak(Caret(paragraph, offset));
            Assert.True(broken is not null, name);

            var typed = editor.InsertText(Caret(broken!.Caret), "TYPED");

            Assert.True(expected == Shape(paragraph.Inlines), $"{name}: {Shape(paragraph.Inlines)}, expected {expected}");
            Assert.Equal(offset + 1 + "TYPED".Length, typed.Caret.Offset);
        }
    }

    private sealed class NumberedNotes : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => "1";

        public bool IsHidden(Run run) => false;
    }

    // A field over three paragraphs, with a plain paragraph before and after it.
    private static string Field(string instruction) =>
        "<w:p><w:r><w:t>Before.</w:t></w:r></w:p>"
        + $"<w:p><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> {instruction} </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>first line</w:t></w:r></w:p>"
        + "<w:p><w:r><w:t>middle line</w:t></w:r></w:p>"
        + "<w:p><w:r><w:t>last line</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p>"
        + "<w:p><w:r><w:t>After.</w:t></w:r></w:p>";

    [Fact]
    public void PageBreakIsRefusedInACellHeaderNoteControlAndField()
    {
        const string cell = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl>";
        const string textControl = "<w:sdt><w:sdtPr><w:text/></w:sdtPr><w:sdtContent><w:p><w:r><w:t>plain</w:t></w:r></w:p></w:sdtContent></w:sdt>";
        const string richInline = "<w:p><w:r><w:t xml:space=\"preserve\">Start </w:t></w:r><w:sdt><w:sdtPr/><w:sdtContent><w:r><w:t>inside</w:t></w:r></w:sdtContent></w:sdt><w:r><w:t xml:space=\"preserve\"> end.</w:t></w:r></w:p>";

        Refused(cell, d => Para(d, "cell"), 2, BreakRefusal.InTableCell);
        Refused(textControl, d => Para(d, "plain"), 2, BreakRefusal.SingleParagraphControl);
        Refused(richInline, d => Para(d, "Start inside end."), 8, BreakRefusal.SingleParagraphControl);

        // A table of contents (its edges included) and any other field over several paragraphs, in each of its paragraphs.
        foreach (var instruction in new[] { "TOC \\o \"1-3\"", "BIBLIOGRAPHY", "INDEX" })
        {
            Refused(Field(instruction), d => Para(d, "first line"), 0, BreakRefusal.InsideField);
            Refused(Field(instruction), d => Para(d, "middle line"), 3, BreakRefusal.InsideField);
            Refused(Field(instruction), d => Para(d, "last line"), 9, BreakRefusal.InsideField);

            // The paragraph's own list is no field, but the control that holds it lies in one of the body.
            var nested = Field(instruction).Replace("<w:p><w:r><w:t>middle line</w:t></w:r></w:p>", "<w:sdt><w:sdtPr/><w:sdtContent><w:p><w:r><w:t>nested</w:t></w:r></w:p></w:sdtContent></w:sdt>", StringComparison.Ordinal);
            Refused(nested, d => Para(d, "nested"), 2, BreakRefusal.InsideField);
        }

        using var file = DocxFile.Open(Path.Combine(Raffica.TestSupport.TestData.Root, "testdata", "write-corpus", "poi-table-footnotes", "poi-table-footnotes.docx"));
        var model = file.Model;
        var editor = EditorOf(model);
        var note = model.Footnotes!.Notes.First(n => n.Kind == NoteKind.Normal);
        var inNote = new TextPosition(new StoryRef(StoryKind.Note, note.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), note.Content.Blocks.OfType<Paragraph>().First(), 0);
        var revision = model.Edits.Revision;
        Assert.Equal(BreakRefusal.NotInBody, editor.RefusalForPageBreak(Caret(inNote)));
        Assert.Null(editor.InsertPageBreak(Caret(inNote)));
        Assert.Equal(BreakRefusal.NotInBody, editor.LastBreakRefusal);
        Assert.Equal(revision, model.Edits.Revision);

        using var headed = DocxFile.Open(Path.Combine(Raffica.TestSupport.TestData.Root, "testdata", "write-corpus", "poi-page-specific-head-foot", "poi-page-specific-head-foot.docx"));
        var (id, part) = headed.Model.HeadersFooters.First(h => h.Value.Content.Blocks.OfType<Paragraph>().Any());
        var inHeader = new TextPosition(new StoryRef(StoryKind.HeaderFooter, id), part.Content.Blocks.OfType<Paragraph>().First(), 0);
        var headerEditor = EditorOf(headed.Model);
        Assert.Null(headerEditor.InsertPageBreak(Caret(inHeader)));
        Assert.Equal(BreakRefusal.NotInBody, headerEditor.LastBreakRefusal);

        var plain = LayoutModel.Document("<w:p><w:r><w:t>one</w:t></w:r></w:p>");
        var prefix = EditorOf(plain);
        Assert.Equal(BreakRefusal.PrefixDocument, prefix.RefusalForPageBreak(Caret((Paragraph)plain.Body.Blocks[0], 1), prefixDocument: true));
        Assert.Null(prefix.InsertPageBreak(Caret((Paragraph)plain.Body.Blocks[0], 1), prefixDocument: true));
        Assert.Equal(BreakRefusal.PrefixDocument, prefix.LastBreakRefusal);
        Assert.False(prefix.History.CanUndo);
    }

    // A block-level rich text control, the edges of an inline control and the paragraphs next to a field take a page break.
    [Fact]
    public void ThePageBreakGoesIntoARichTextBlockControlAndAtTheEdgesOfAnInlineControl()
    {
        var rich = LayoutModel.Document("<w:sdt><w:sdtPr/><w:sdtContent><w:p><w:r><w:t>inside</w:t></w:r></w:p></w:sdtContent></w:sdt>");
        var inside = ModelWalk.Blocks(rich.Body.Blocks).OfType<Paragraph>().Single();
        Assert.NotNull(EditorOf(rich).InsertPageBreak(Caret(inside, 3)));
        Assert.Equal(3, Assert.IsType<ContentControlBlock>(rich.Body.Blocks[0]).Content.Count);

        foreach (var offset in new[] { 6, 12 })
        {
            var document = LayoutModel.Document("<w:p><w:r><w:t xml:space=\"preserve\">Start </w:t></w:r><w:sdt><w:sdtPr><w:id w:val=\"7\"/></w:sdtPr><w:sdtContent><w:r><w:t>inside</w:t></w:r></w:sdtContent></w:sdt><w:r><w:t xml:space=\"preserve\"> end.</w:t></w:r></w:p>");
            Assert.NotNull(EditorOf(document).InsertPageBreak(Caret((Paragraph)document.Body.Blocks[0], offset)));
            Assert.Single(document.Body.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<ContentControlInline>()));
        }

        var around = LayoutModel.Document(Field("BIBLIOGRAPHY"));
        var editor = EditorOf(around);
        Assert.NotNull(editor.InsertPageBreak(Caret((Paragraph)around.Body.Blocks[0], 3)));
        Assert.NotNull(editor.InsertPageBreak(Caret((Paragraph)around.Body.Blocks[^1], 3)));
    }

    // A hyperlink and a tracked insertion are cut as Enter cuts them, and the break stands in neither.
    [Theory]
    [InlineData("<w:hyperlink w:anchor=\"x\"><w:r><w:t>linked words</w:t></w:r></w:hyperlink>")]
    [InlineData("<w:ins w:id=\"1\" w:author=\"A\"><w:r><w:t>linked words</w:t></w:r></w:ins>")]
    public void APageBreakInsideALinkOrAnInsertionCutsItAndStandsOutsideBoth(string inline)
    {
        var document = LayoutModel.Document($"<w:p>{inline}</w:p>");
        var editor = EditorOf(document);

        Assert.NotNull(editor.InsertPageBreak(Caret((Paragraph)document.Body.Blocks[0], 7)));

        Assert.Equal(["linked ", "\n", "words"], document.Body.Blocks.Cast<Paragraph>().Select(Text));
        Assert.IsType<Run>(Assert.Single(((Paragraph)document.Body.Blocks[1]).Inlines));
    }

    [Fact]
    public void APageBreakAtASectionBreakParagraphLeavesTheSectionBreakAfterIt()
    {
        foreach (var offset in new[] { 0, 2, 3 })
        {
            var document = LayoutModel.Document("<w:p><w:pPr><w:sectPr/></w:pPr><w:r><w:t>one</w:t></w:r></w:p><w:p><w:r><w:t>two</w:t></w:r></w:p>");
            var editor = EditorOf(document);

            Assert.NotNull(editor.InsertPageBreak(Caret((Paragraph)document.Body.Blocks[0], offset)));

            var paragraphs = document.Body.Blocks.Cast<Paragraph>().ToList();
            var section = paragraphs.FindIndex(p => p.SectionBreak is not null);
            Assert.Equal(paragraphs.Count - 2, section);
            Assert.True(section > paragraphs.FindIndex(p => Text(p) == "\n"));
        }
    }

    [Fact]
    public void BackspaceAfterABreakRemovesIt()
    {
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load("page-break-middle", "before"));
        var editor = EditorOf(file.Model);
        var broken = editor.InsertPageBreak(Caret(WordBreakFixtures.At(file.Model, 2, 12)))!;

        var first = editor.Backspace(broken.Caret, DeleteUnit.Cluster)!;
        AssertShape(file, "page-break-backspace", "backspace-1", first);
        var second = editor.Backspace(first.Caret, DeleteUnit.Cluster)!;
        AssertShape(file, "page-break-backspace", "backspace-2", second);

        var line = LayoutModel.Document("<w:p><w:r><w:t>one two</w:t></w:r></w:p>");
        var lineEditor = EditorOf(line);
        var paragraph = (Paragraph)line.Body.Blocks[0];
        var result = lineEditor.InsertLineBreak(Caret(paragraph, 3))!;
        Assert.NotNull(lineEditor.Backspace(result.Caret, DeleteUnit.Cluster));
        Assert.Equal("one two", Text(paragraph));
    }

    public static TheoryData<string> Operations() => new() { "line", "line-selection", "page-start", "page-middle", "page-end", "page-selection" };

    private static EditResult Apply(TextEditor editor, WordDocument model, string operation)
    {
        TextPosition P(int offset) => WordBreakFixtures.At(model, 2, offset);
        return operation switch
        {
            "line" => editor.InsertLineBreak(Caret(P(12)))!,
            "line-selection" => editor.InsertLineBreak(new TextRange(P(2), WordBreakFixtures.At(model, 3, 4)))!,
            "page-start" => editor.InsertPageBreak(Caret(P(0)))!,
            "page-middle" => editor.InsertPageBreak(Caret(P(12)))!,
            "page-end" => editor.InsertPageBreak(Caret(P(26)))!,
            _ => editor.InsertPageBreak(new TextRange(P(2), WordBreakFixtures.At(model, 3, 4)))!,
        };
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void OneUndoPerBreak(string operation)
    {
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load("page-break-middle", "before"));
        var editor = EditorOf(file.Model);
        var original = Bytes(file);
        editor.InsertText(Caret(WordBreakFixtures.At(file.Model, 1, 0)), "A");
        var typed = Bytes(file);

        Apply(editor, file.Model, operation);
        editor.InsertText(Caret(WordBreakFixtures.At(file.Model, 1, 0)), "B");

        Assert.Equal(3, editor.History.UndoCount);
        Assert.NotNull(editor.History.Undo());
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(typed, Bytes(file));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Bytes(file));
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task RedoGivesTheSameBytes(string operation)
    {
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load("page-break-middle", "before"));
        var editor = EditorOf(file.Model);
        var original = Bytes(file);
        var result = Apply(editor, file.Model, operation);
        var made = Bytes(file);

        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Bytes(file));
        var redone = editor.History.Redo()!;
        Assert.Equal(made, Bytes(file));
        Assert.Equal(result.Caret.Offset, redone.Caret.Offset);

        // The saved file, read again, gives the same model.
        using var folder = new TempFolder();
        var path = folder.File("saved.docx");
        await file.SaveAsync(path, TestContext.Current.CancellationToken);
        using var reopened = DocxFile.Open(path);
        Assert.True(System.Xml.Linq.XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)));
    }

    [Fact]
    public void AStalePositionThrowsBeforeAnythingChanges()
    {
        var document = LayoutModel.Document("<w:p><w:r><w:t>one</w:t></w:r></w:p>");
        var editor = EditorOf(document);
        var stale = new Paragraph();

        Assert.Throws<StalePositionException>(() => editor.InsertPageBreak(Caret(stale, 0)));
        Assert.Throws<StalePositionException>(() => editor.InsertLineBreak(Caret(stale, 0)));
        Assert.False(editor.History.CanUndo);
    }

    private static Paragraph Para(WordDocument document, string text) => ModelWalk.Blocks(document.Body.Blocks).OfType<Paragraph>().Single(p => Text(p) == text);

    private static void Refused(string body, Func<WordDocument, Paragraph> pick, int offset, BreakRefusal expected)
    {
        var document = LayoutModel.Document(body);
        var editor = EditorOf(document);
        var paragraph = pick(document);
        var dump = Dump(document);
        var revision = document.Edits.Revision;

        Assert.Equal(expected, editor.RefusalForPageBreak(Caret(paragraph, offset)));
        Assert.Null(editor.InsertPageBreak(Caret(paragraph, offset)));

        Assert.Equal(expected, editor.LastBreakRefusal);
        Assert.Equal(dump, Dump(document));
        Assert.Equal(revision, document.Edits.Revision);
        Assert.False(editor.History.CanUndo);
    }
}
