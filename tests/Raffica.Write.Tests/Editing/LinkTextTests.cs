using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// Another text for a link replaces its content (milestone 4.5c), so it is refused over everything the one-line box of the Link card cannot show or the replace would take or flatten; the text as it is still wraps and relinks that
/// content, and a changed destination keeps working.
/// </summary>
public sealed class LinkTextTests
{
    private const string Web = "https://example.org/page";
    private const string Other = "https://example.org/other";
    private const string Styles = "<w:style w:type=\"character\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/></w:style><w:style w:type=\"character\" w:styleId=\"Secret\"><w:name w:val=\"Secret\"/><w:rPr><w:vanish/></w:rPr></w:style>";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static TextEditor EditorOf(WordDocument document, IProjectionHost? host = null, bool format = true) =>
        new(document, (_, _) => host ?? ProjectionHost.Plain, format: format ? new FormattingSteps.RefreshableFormat(document) : null) { AcceptsAddress = a => a.StartsWith("https://", StringComparison.Ordinal) };

    private static LinkDestination To(string address) => new(address, null);

    private static TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);

    private static TextRange Range(Paragraph paragraph, int start, int end) => new(At(paragraph, start), At(paragraph, end));

    private static Paragraph Para(WordDocument document, int index = 0) => (Paragraph)document.Body.Blocks[index];

    private static int Length(Paragraph paragraph, IProjectionHost? host = null) => ParagraphProjection.Build(paragraph, host ?? ProjectionHost.Plain).Text.Length;

    private static string R(string text, string rPr = "") => $"<w:r>{(rPr.Length == 0 ? string.Empty : "<w:rPr>" + rPr + "</w:rPr>")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string In(string content) => $"<w:r>{content}</w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Mark(string kind) => In($"<w:fldChar w:fldCharType=\"{kind}\"/>");

    private static string Picture(string kind) =>
        In($"<w:drawing><wp:{kind} xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\"><wp:extent cx=\"100\" cy=\"100\"/></wp:{kind}></w:drawing>");

    private static WordDocument Doc(string body) => LayoutModel.Document(body, LayoutModel.StylesPart(Styles));

    // The text of the link at the place as it is: what the card gives back for an unchanged box.
    private static string LinkText(TextEditor editor, TextPosition at)
    {
        var link = editor.LinkAt(at)!;
        return ParagraphProjection.Build(link.Paragraph, ProjectionHost.Plain).Text[link.Start..link.End];
    }

    private static string Dump(WordDocument document) => ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);

    // Every run content of the paragraph in document order: the objects themselves, so that "nothing was taken" is proved and not only "something alike is there".
    private static List<RunContent> ContentsOf(Paragraph paragraph) => [.. ModelWalk.Inlines(paragraph.Inlines).OfType<Run>().SelectMany(r => r.Content)];

    private static List<Inline> InlinesOf(Paragraph paragraph) => [.. ModelWalk.Inlines(paragraph.Inlines).Where(i => i is not (Run or Hyperlink))];

    /// <summary>Content between two words that another text would take or flatten.</summary>
    public static TheoryData<string, string> Held() => new()
    {
        { "footnote", In("<w:footnoteReference w:id=\"1\"/>") },
        { "endnote", In("<w:endnoteReference w:id=\"1\"/>") },
        { "a note's own mark", In("<w:footnoteRef/>") },
        { "comment reference", "<w:commentRangeStart w:id=\"1\"/>" + R("c") + "<w:commentRangeEnd w:id=\"1\"/>" + In("<w:commentReference w:id=\"1\"/>") },
        { "picture", Picture("inline") },
        { "floating picture", Picture("anchor") },
        { "object", In("<w:object/>") },
        { "complex field", Mark("begin") + In("<w:instrText> DATE </w:instrText>") + Mark("separate") + R("today") + Mark("end") },
        { "field without a result", Mark("begin") + In("<w:instrText> XE \"entry\" </w:instrText>") + Mark("end") },
        { "simple field", "<w:fldSimple w:instr=\" DATE \">" + R("today") + "</w:fldSimple>" },
        { "empty simple field", "<w:fldSimple w:instr=\" XE entry \"/>" },
        { "line break", In("<w:br/>") },
        { "page break", In("<w:br w:type=\"page\"/>") },
        { "carriage return", In("<w:cr/>") },
        { "hidden text", R("secret", "<w:vanish/>") },
        { "hidden tab", "<w:r><w:rPr><w:vanish/></w:rPr><w:tab/></w:r>" },
        { "tracked insertion", "<w:ins w:id=\"5\" w:author=\"A\">" + R("added") + "</w:ins>" },
        { "moved here", "<w:moveTo w:id=\"5\" w:author=\"A\">" + R("moved") + "</w:moveTo>" },
        { "content control", "<w:sdt><w:sdtPr/><w:sdtContent>" + R("rich") + "</w:sdtContent></w:sdt>" },
        { "symbol", In("<w:sym w:font=\"Symbol\" w:char=\"F0B7\"/>") },
        { "soft hyphen", In("<w:softHyphen/>") },
        { "non-breaking hyphen", In("<w:noBreakHyphen/>") },
        { "positional tab", In("<w:ptab w:relativeTo=\"margin\" w:alignment=\"right\" w:leader=\"none\"/>") },
        { "equation", "<m:oMath xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><m:r><m:t>x</m:t></m:r></m:oMath>" },
        { "smart tag", "<w:smartTag w:element=\"place\">" + R("tagged") + "</w:smartTag>" },
        { "line separator character", R("x&#x2028;y") },
        { "object character in text", R("x&#xFFFC;y") },
        { "symbol in a tracked deletion", "<w:del w:id=\"6\" w:author=\"A\">" + In("<w:sym w:font=\"Symbol\" w:char=\"F0B7\"/>") + "</w:del>" },
    };

    [Theory]
    [MemberData(nameof(Held))]
    public void AnotherTextIsRefusedAndTheSameTextKeepsTheContent(string what, string content)
    {
        var document = Doc(P(R("go ") + content + R(" on")));
        var editor = EditorOf(document);
        var paragraph = Para(document);
        var range = Range(paragraph, 0, Length(paragraph));
        var original = Dump(document);
        var contents = ContentsOf(paragraph);
        var others = InlinesOf(paragraph);

        // A new link: another text changes nothing at all.
        Assert.True(editor.LinkTextIsFixed(range), what);
        Assert.Null(editor.InsertLink(range, "GO ON", To(Web)));
        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(original, Dump(document));
        Assert.False(editor.History.CanUndo);
        Assert.Empty(document.Links.Added);

        // The same text wraps everything.
        Assert.NotNull(editor.InsertLink(range, editor.LinkSiteText(range)!, To(Web)));
        Assert.Equal(contents, ContentsOf(paragraph));
        Assert.Equal(others, InlinesOf(paragraph));
        var linked = Dump(document);

        // The link that holds it: another text changes nothing, another address keeps the content.
        var at = At(paragraph, 1);
        Assert.True(editor.ExistingLinkTextIsFixed(at), what);
        Assert.Null(editor.EditLink(at, "GO ON", To(Other)));
        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(linked, Dump(document));
        Assert.Equal(1, editor.History.UndoCount);
        Assert.Single(document.Links.Added);

        Assert.NotNull(editor.EditLink(at, LinkText(editor, at), To(Other)));
        Assert.Equal(Other, editor.LinkAt(at)!.Address);
        Assert.Equal(contents, ContentsOf(paragraph));
        Assert.Equal(others, InlinesOf(paragraph));

        Assert.NotNull(editor.History.Undo());
        Assert.Equal(linked, Dump(document));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(document));
    }

    // The host of a paragraph that is laid out gives hidden text, comment references and floating pictures no room: the text of the box does not hold them, and another text is refused all the same.
    [Theory]
    [InlineData("hidden")]
    [InlineData("comment")]
    [InlineData("floating")]
    public void ContentWithoutRoomInTheTextIsHeldToo(string what)
    {
        var content = what switch
        {
            "hidden" => R("secret", "<w:vanish/>"),
            "comment" => In("<w:commentReference w:id=\"1\"/>"),
            _ => Picture("anchor"),
        };
        var document = Doc(P(R("go ") + content + R(" on")));
        var host = new NoRoom();
        var editor = EditorOf(document, host);
        var paragraph = Para(document);
        var range = Range(paragraph, 0, Length(paragraph, host));
        var original = Dump(document);
        Assert.Equal("go  on", editor.LinkSiteText(range));

        Assert.True(editor.LinkTextIsFixed(range));
        Assert.Null(editor.InsertLink(range, "go on", To(Web)));
        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(original, Dump(document));
        Assert.NotNull(editor.InsertLink(range, "go  on", To(Web)));
        Assert.True(editor.ExistingLinkTextIsFixed(At(paragraph, 1)));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(document));
    }

    // Text a style hides, in a paragraph that is not laid out (the host hides nothing). Wrapping gives the runs of a new link the link style in place of theirs, so a link that holds such text is one from a file.
    [Fact]
    public void TextHiddenByItsStyleIsHeldAlsoWhenTheHostHidesNothing()
    {
        var hidden = R("secret", "<w:rStyle w:val=\"Secret\"/>");
        var document = Doc(P(R("go ") + hidden + R(" on")) + P("<w:hyperlink w:anchor=\"there\">" + R("go ") + hidden + "</w:hyperlink>"));
        var editor = EditorOf(document);
        var plain = Para(document);
        var linked = Para(document, 1);
        var original = Dump(document);

        Assert.True(editor.LinkTextIsFixed(Range(plain, 0, Length(plain))));
        Assert.Null(editor.InsertLink(Range(plain, 0, Length(plain)), "go on", To(Web)));
        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.True(editor.ExistingLinkTextIsFixed(At(linked, 1)));
        Assert.Null(editor.EditLink(At(linked, 1), "go", To(Web)));
        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(original, Dump(document));

        Assert.NotNull(editor.EditLink(At(linked, 1), LinkText(editor, At(linked, 1)), To(Web)));
        Assert.Contains(linked.Inlines.OfType<Hyperlink>().Single().Inlines.OfType<Run>(), r => r.Properties.StyleId == "Secret");
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(document));
    }

    // An editor without an effective format (no editor of the app) knows hidden text through its host and the run's own switch.
    [Fact]
    public void DirectlyHiddenTextIsHeldAlsoWithoutAnEffectiveFormat()
    {
        var document = Doc(P(R("go ") + R("secret", "<w:vanish/>") + R(" on")));
        var editor = EditorOf(document, format: false);
        var paragraph = Para(document);
        var original = Dump(document);

        Assert.Null(editor.InsertLink(Range(paragraph, 0, Length(paragraph)), "go on", To(Web)));

        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(original, Dump(document));
    }

    /// <summary>Content between two words that a replace keeps as it is.</summary>
    public static TheoryData<string, string> Kept() => new()
    {
        { "bookmark", "<w:bookmarkStart w:id=\"0\" w:name=\"mark\"/>" + R("old") + "<w:bookmarkEnd w:id=\"0\"/>" },
        { "comment range", "<w:commentRangeStart w:id=\"1\"/>" + R("old") + "<w:commentRangeEnd w:id=\"1\"/>" },
        { "tracked deletion", "<w:del w:id=\"2\" w:author=\"A\"><w:r><w:delText>gone</w:delText></w:r></w:del>" },
        { "proofing mark", "<w:proofErr w:type=\"spellStart\"/>" + R("old") + "<w:proofErr w:type=\"spellEnd\"/>" },
        { "noted page break", "<w:r><w:lastRenderedPageBreak/><w:t>old</w:t></w:r>" },
        { "tab", In("<w:tab/>") },
        { "other formatting", R("bold", "<w:b/>") },
        { "no-break space", R("a&#xA0;b") },
    };

    [Theory]
    [MemberData(nameof(Kept))]
    public void AnotherTextIsTakenOverWhatTheReplaceKeeps(string what, string content)
    {
        var document = Doc(P(R("go ") + content + R(" on")));
        var editor = EditorOf(document);
        var paragraph = Para(document);
        var range = Range(paragraph, 0, Length(paragraph));
        var original = Dump(document);
        var marks = ModelWalk.Inlines(paragraph.Inlines).Count(i => i is BookmarkStart or BookmarkEnd or CommentRangeStart or CommentRangeEnd or TrackedChange);

        Assert.False(editor.LinkTextIsFixed(range), what);
        Assert.NotNull(editor.InsertLink(range, "new", To(Web)));
        Assert.Equal("new", ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text);
        Assert.Equal(marks, ModelWalk.Inlines(paragraph.Inlines).Count(i => i is BookmarkStart or BookmarkEnd or CommentRangeStart or CommentRangeEnd or TrackedChange));
        Assert.False(editor.ExistingLinkTextIsFixed(At(paragraph, 1)), what);
        Assert.NotNull(editor.EditLink(At(paragraph, 1), "newer", To(Web)));
        Assert.Equal("newer", ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text);

        Assert.NotNull(editor.History.Undo());
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, Dump(document));
    }

    // Only what the link takes counts: what stands beside the selection, in the same run too, and a caret, which replaces nothing.
    [Fact]
    public void OnlyTheContentOfTheLinkCounts()
    {
        var document = Doc(P("<w:r><w:br/><w:t>abc</w:t><w:footnoteReference w:id=\"1\"/></w:r>" + R("def") + Picture("inline")));
        var editor = EditorOf(document);
        var paragraph = Para(document);

        Assert.False(editor.LinkTextIsFixed(Range(paragraph, 1, 4)));
        Assert.False(editor.LinkTextIsFixed(Range(paragraph, 5, 8)));
        Assert.False(editor.LinkTextIsFixed(Range(paragraph, 5, 5)));
        Assert.True(editor.LinkTextIsFixed(Range(paragraph, 1, 5)));
        Assert.True(editor.LinkTextIsFixed(Range(paragraph, 0, 4)));
        Assert.True(editor.LinkTextIsFixed(Range(paragraph, 5, 9)));
        Assert.False(editor.ExistingLinkTextIsFixed(At(paragraph, 2)));
        Assert.Null(editor.LastLinkRefusal);
        Assert.False(editor.History.CanUndo);

        Assert.NotNull(editor.InsertLink(Range(paragraph, 1, 4), "ABC", To(Web)));
        Assert.Equal(1, ContentsOf(paragraph).Count(c => c is FootnoteReference));
        Assert.Equal(1, ContentsOf(paragraph).Count(c => c is BreakContent));
    }

    // The case of the review: a footnote mark in the middle of a word, and another capitalisation typed into the box, which does not show the mark.
    [Fact]
    public async Task TheFootnoteInAWordSurvivesAnotherTextInTheSavedFile()
    {
        using var folder = new TempFolder();
        var path = folder.File("source.docx");
        DocxBuilder.WithStyles(path, P(R("Reference")), LayoutModel.StylesPart(Styles));
        using (var made = DocxFile.Open(path))
        {
            Assert.NotNull(EditorOf(made.Model).InsertNote(At(Para(made.Model), 8), NoteType.Footnote));
            await made.SaveAsync(folder.File("noted.docx"), Cancel);
        }

        using var file = DocxFile.Open(folder.File("noted.docx"));
        var model = file.Model;
        var editor = EditorOf(model);
        var paragraph = Para(model);
        var range = Range(paragraph, 0, Length(paragraph));
        var original = Dump(model);
        var notes = model.Footnotes!.Notes.Count(n => n.Kind == NoteKind.Normal);
        Assert.Equal(1, notes);

        Assert.Null(editor.InsertLink(range, "REFERENCE", To(Web)));
        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(original, await Saved(file, folder, "refused.docx", notes));

        Assert.NotNull(editor.InsertLink(range, editor.LinkSiteText(range)!, To(Web)));
        var linked = await Saved(file, folder, "linked.docx", notes);
        Assert.Single(paragraph.Inlines.OfType<Hyperlink>().Single().Inlines.OfType<Run>().SelectMany(r => r.Content).OfType<FootnoteReference>());

        Assert.Null(editor.EditLink(At(paragraph, 1), "REFERENCE", To(Web)));
        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(linked, await Saved(file, folder, "edit-refused.docx", notes));

        Assert.NotNull(editor.EditLink(At(paragraph, 1), LinkText(editor, At(paragraph, 1)), To(Other)));
        await Saved(file, folder, "relinked.docx", notes);
        Assert.Equal(Other, editor.LinkAt(At(paragraph, 1))!.Address);

        Assert.NotNull(editor.History.Undo());
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(original, await Saved(file, folder, "undone.docx", notes));
    }

    // Saves the document, reads it again and proves it is the model; the dump of the model.
    private static async Task<string> Saved(DocxFile file, TempFolder folder, string name, int notes)
    {
        var path = folder.File(name);
        await file.SaveAsync(path, Cancel);
        using var reopened = DocxFile.Open(path);
        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)), name + ": the file read again gives another model");
        Assert.Equal(notes, reopened.Model.Footnotes!.Notes.Count(n => n.Kind == NoteKind.Normal));
        return Dump(file.Model);
    }

    private sealed class NoRoom : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => run.Properties.GetFlag(XName.Get("vanish", XmlSnippets.W));

        public bool HasText(RunContent content) => content is not (CommentReference or Raffica.Write.Model.Picture { Inline: false });
    }
}
