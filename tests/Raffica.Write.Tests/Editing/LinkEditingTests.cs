using System.IO.Compression;
using System.Xml.Linq;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

/// <summary>Inserting, editing and removing hyperlinks (milestone 4.5c), with the shapes Word makes (<c>Docs/write-word-check.md</c>, "Hyperlinks").</summary>
public sealed class LinkEditingTests
{
    private const string Web = "https://example.org/page";
    private const string Styled = "<w:rStyle w:val=\"Hyperlink\"/>";
    private const string LinkStyleXml = "<w:style w:type=\"character\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/></w:style>";
    private const string HeadingStyleXml = "<w:style w:type=\"paragraph\" w:styleId=\"berschrift1\"><w:name w:val=\"heading 1\"/></w:style>";

    private static readonly XNamespace W = XmlSnippets.W;
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static bool Accepts(string address) => address.StartsWith("https://", StringComparison.Ordinal) || address.StartsWith("mailto:", StringComparison.Ordinal);

    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain) { AcceptsAddress = Accepts };

    private static LinkDestination Address(string address) => new(address, null);

    private static TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);

    private static TextRange Range(Paragraph paragraph, int start, int end) => new(At(paragraph, start), At(paragraph, end));

    private static Paragraph Para(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    private static string Text(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    private static Hyperlink OnlyLink(Paragraph paragraph) => paragraph.Inlines.OfType<Hyperlink>().Single();

    private static string R(string text, string rPr = "") => $"<w:r>{(rPr.Length == 0 ? string.Empty : "<w:rPr>" + rPr + "</w:rPr>")}<w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string P(string inner) => $"<w:p>{inner}</w:p>";

    private static string Heading(string text) => "<w:p><w:pPr><w:pStyle w:val=\"berschrift1\"/></w:pPr>" + R(text) + "</w:p>";

    private static string Link(string inner, string anchor = "x") => $"<w:hyperlink w:anchor=\"{anchor}\">{inner}</w:hyperlink>";

    private static string Mark(string kind) => $"<w:r><w:fldChar w:fldCharType=\"{kind}\"/></w:r>";

    private static string ComplexField(string result) => Mark("begin") + "<w:r><w:instrText> DATE </w:instrText></w:r>" + Mark("separate") + R(result) + Mark("end");

    private static string SimpleDate(string result) => "<w:fldSimple w:instr=\" DATE \">" + R(result) + "</w:fldSimple>";

    private static string Ins(string inner) => $"<w:ins w:id=\"1\" w:author=\"A\">{inner}</w:ins>";

    private static string Sdt(string kind, string inner) => $"<w:sdt><w:sdtPr>{kind}</w:sdtPr><w:sdtContent>{inner}</w:sdtContent></w:sdt>";

    private static string Cell(string inner) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc>{inner}</w:tc></w:tr></w:tbl>";

    // A field over several paragraphs: "first line", what lies between, "last line" and a paragraph behind it.
    private static string FieldOver(string instruction, string middle) =>
        "<w:p>" + Mark("begin") + $"<w:r><w:instrText xml:space=\"preserve\"> {instruction} </w:instrText></w:r>" + Mark("separate") + R("first line") + "</w:p>"
        + middle
        + "<w:p>" + R("last line") + Mark("end") + "</w:p>" + P(R("After."));

    // The inlines as text: "~" a run with a character style, "*" a bold one, "|" a break, "^" a field mark, "#" a note reference, "&lt;" and "&gt;" the markers of a bookmark; containers are named around their content.
    private static string Shape(IEnumerable<Inline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        Run run => (run.Properties.StyleId is null ? string.Empty : "~") + (run.Properties.Bold ? "*" : string.Empty)
            + string.Concat(run.Content.Select(c => c switch { TextContent t => t.Text, BreakContent => "|", FootnoteReference => "#", FieldChar => "^", InstructionText => "i", _ => "?" })) + ";",
        Hyperlink link => "LINK(" + Shape(link.Inlines) + ")",
        ContentControlInline control => "SDT(" + Shape(control.Inlines) + ")",
        TrackedChange change => "TRK(" + Shape(change.Inlines) + ")",
        SimpleField field => "FLD(" + Shape(field.Inlines) + ")",
        BookmarkStart => "<",
        BookmarkEnd => ">",
        _ => "?",
    }));

    private static WordDocument Doc(string body, string styles = LinkStyleXml) => LayoutModel.Document(body, LayoutModel.StylesPart(styles));

    private static string Dump(WordDocument document) => ModelSnapshot.Of(document).ToString(SaveOptions.DisableFormatting);

    // A part Write made declares the namespace of a relationship id at the element; what is compared is the model, not where a namespace is declared.
    private static string WithoutDeclarations(WordDocument document)
    {
        var snapshot = ModelSnapshot.Of(document);
        snapshot.Descendants().Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        return snapshot.ToString(SaveOptions.DisableFormatting);
    }

    // The paragraphs a Word case starts with: the text the link is added to and a second paragraph.
    private static DocxFile WordBefore(string text = "Go to the example page now.") =>
        WordBreakFixtures.Open(WordBreakFixtures.Load("link-https", "added") with { Body = XElement.Parse($"<w:body xmlns:w=\"{XmlSnippets.W}\">{P(R(text))}{P(R("Second paragraph."))}</w:body>") });

    // A body in canonical form with every relationship id alike: ids are allocated differently.
    private static string Canonical(XElement body)
    {
        var copy = new XElement(body);
        foreach (var attribute in copy.Descendants(W + "hyperlink").Attributes(Rel + "id").ToList())
        {
            attribute.Value = "id";
        }

        return WordBreakFixtures.Canonical(copy);
    }

    private static string Canonical(DocxFile file)
    {
        using var stream = new MemoryStream(file.SerialiseMainForTest(cached: false));
        return Canonical(XDocument.Load(stream).Root!.Element(W + "body")!);
    }

    private static async Task<DocxFile> SaveAndReopen(DocxFile file, TempFolder folder)
    {
        var path = folder.File(Guid.NewGuid().ToString("N") + ".docx");
        await file.SaveAsync(path, Cancel);
        var reopened = DocxFile.Open(path);
        Assert.True(XNode.DeepEquals(ModelSnapshot.Of(file.Model), ModelSnapshot.Of(reopened.Model)), "the file read again gives another model");
        return reopened;
    }

    [Theory]
    [InlineData("link-https", "https://example.org/page", 10, 22)]
    [InlineData("link-mailto-subject", "mailto:someone@example.org?subject=A%20question", 10, 22)]
    public async Task LinkingASelectionWrapsItAndKeepsItsFormatting(string name, string address, int start, int end)
    {
        var expected = WordBreakFixtures.Load(name, "added");
        using var file = WordBefore();
        using var folder = new TempFolder();
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        var result = editor.InsertLink(Range(paragraph, start, end), Text(paragraph)[start..end], Address(address));

        Assert.NotNull(result);
        Assert.Null(editor.LastLinkRefusal);
        Assert.Equal(Canonical(expected.Body), Canonical(file));
        Assert.Equal(end, result.Caret.Offset);
        var info = editor.LinkAt(At(paragraph, start + 1))!;
        Assert.Equal((start, end, address, (string?)null, true), (info.Start, info.End, info.Address, info.Anchor, info.Openable));
        (await SaveAndReopen(file, folder)).Dispose();
    }

    [Fact]
    public void LinkingBoldAndItalicWordsKeepsThem()
    {
        var expected = WordBreakFixtures.Load("link-formatted-selection", "added");
        var body = new XElement(expected.Body);
        foreach (var link in body.Descendants(W + "hyperlink").ToList())
        {
            link.Descendants(W + "rStyle").Remove();
            link.ReplaceWith(link.Elements());
        }

        using var file = WordBreakFixtures.Open(expected with { Body = body });
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        Assert.NotNull(editor.InsertLink(Range(paragraph, 10, 28), Text(paragraph)[10..28], Address(Web)));

        Assert.Equal(Canonical(expected.Body), Canonical(file));
    }

    [Fact]
    public void AChangedTextTakesTheFormattingOfTheFirstCharacter()
    {
        var document = Doc(P(R("go ") + R("bold", "<w:b/>") + R(" and plain here")));
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        var result = editor.InsertLink(Range(paragraph, 3, 12), "other words", Address(Web))!;

        Assert.Equal("go ;LINK(~*other words;)plain here;", Shape(paragraph.Inlines));
        Assert.Equal(14, result.Caret.Offset);

        // Editing the text of the link: again the first character's formatting; the destination is unchanged and its relationship kept.
        var id = OnlyLink(paragraph).RelationshipId;
        var edited = editor.EditLink(At(paragraph, 5), "new", Address(Web))!;
        Assert.Equal("go ;LINK(~*new;)plain here;", Shape(paragraph.Inlines));
        Assert.Equal(id, OnlyLink(paragraph).RelationshipId);
        Assert.Equal(6, edited.Caret.Offset);
    }

    [Fact]
    public void ChangedTextKeepsBookmarksCommentsAndTrackedDeletions()
    {
        var document = Doc(P(
            R("go ") + "<w:bookmarkStart w:id=\"0\" w:name=\"mark\"/>" + R("old") + "<w:bookmarkEnd w:id=\"0\"/>"
            + "<w:del w:id=\"2\" w:author=\"A\"><w:r><w:delText>gone</w:delText></w:r></w:del>" + R(" text") + R(" end")));
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        Assert.NotNull(editor.InsertLink(Range(paragraph, 3, 11), "new", Address(Web)));

        Assert.Equal("go new end", Text(paragraph));
        Assert.Contains(ModelWalk.Inlines([OnlyLink(paragraph)]).OfType<TrackedChange>(), c => c.Kind == TrackedChangeKind.Delete);
        Assert.NotNull(editor.FindBookmark("mark"));
    }

    // Another text would take the reference and with it the whole note, which the box of the card does not show: it is refused (LinkTextTests covers the rest).
    [Fact]
    public void AChangedTextNeverRemovesANote()
    {
        var document = Doc(P(R("one two")));
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);
        var note = Assert.Single(editor.InsertNote(At(paragraph, 3), NoteType.Footnote)!.Objects!.NotesAdded);
        var dump = Dump(document);

        Assert.Null(editor.InsertLink(Range(paragraph, 0, 8), "new", Address(Web)));

        Assert.Equal(LinkRefusal.TextCannotBeChanged, editor.LastLinkRefusal);
        Assert.Equal(dump, Dump(document));
        Assert.Contains(note, document.Footnotes!.Notes);
        Assert.Equal(1, editor.History.UndoCount);
    }

    [Fact]
    public void ACollapsedCaretInsertsTheText()
    {
        using var file = WordBefore("Go to  now.");
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        var result = editor.InsertLink(Range(paragraph, 6, 6), "the example page", Address(Web));

        Assert.NotNull(result);
        Assert.Equal(Canonical(WordBreakFixtures.Load("link-caret-text", "added").Body), Canonical(file));
        Assert.Equal(22, result.Caret.Offset);

        // The text takes the formatting at the caret; in an empty paragraph that of its mark. Typed behind the link it stays outside.
        var document = Doc(P(R("bold", "<w:b/>")) + "<w:p><w:pPr><w:rPr><w:i/></w:rPr></w:pPr></w:p>");
        var other = EditorOf(document);
        var inserted = other.InsertLink(Range(Para(document, 0), 4, 4), "x", Address(Web))!;
        other.InsertText(new TextRange(inserted.Caret, inserted.Caret), "y");
        Assert.Equal("*bold;LINK(~*x;)*y;", Shape(Para(document, 0).Inlines));
        Assert.NotNull(other.InsertLink(Range(Para(document, 1), 0, 0), "z", Address(Web)));
        Assert.True(Assert.IsType<Run>(Assert.Single(OnlyLink(Para(document, 1)).Inlines)).Properties.GetFlag(W + "i"));
    }

    [Fact]
    public void ACaretAtTheEdgeOfAContainerInsertsOutsideIt()
    {
        foreach (var (inner, offset, expected) in new[]
        {
            (Ins(R("one")), 3, "TRK(one;)LINK(~x;)"),
            (Ins(R("one")), 0, "LINK(~x;)TRK(one;)"),
            (Link(R("one")), 3, "LINK(one;)LINK(~x;)"),
            (Link(R("one")), 0, "LINK(~x;)LINK(one;)"),
            (SimpleDate("one"), 3, "FLD(one;)LINK(~x;)"),
            (ComplexField("one"), 3, "^;i;^;one;^;LINK(~x;)"),
            (ComplexField("one"), 0, "LINK(~x;)^;i;^;one;^;"),
            (Sdt(string.Empty, R("one")), 3, "SDT(one;LINK(~x;))"),
            (R("one"), 1, "o;LINK(~x;)ne;"),
        })
        {
            var document = Doc(P(inner));
            var editor = EditorOf(document);

            Assert.NotNull(editor.InsertLink(Range(Para(document, 0), offset, offset), "x", Address(Web)));

            Assert.Equal(expected, Shape(Para(document, 0).Inlines));
        }
    }

    [Fact]
    public void AWholeInsertionFieldAndControlGoIntoOrAroundTheLink()
    {
        foreach (var (inner, start, end, expected) in new[]
        {
            (R("a ") + Ins(R("added")) + R(" b"), 0, 9, "LINK(~a ;TRK(~added;)~ b;)"),
            (R("a ") + Ins(R("added")) + R(" b"), 2, 7, "a ;LINK(TRK(~added;)) b;"),
            (R("a ") + ComplexField("today") + R(" b"), 2, 7, "a ;LINK(~^;~i;~^;~today;~^;) b;"),
            (R("a ") + SimpleDate("today") + R(" b"), 2, 7, "a ;LINK(FLD(~today;)) b;"),
            (R("a ") + Sdt(string.Empty, R("one two")) + R(" b"), 2, 5, "a ;SDT(LINK(~one;) two;) b;"),
            (R("a ") + Sdt(string.Empty, R("one")) + R(" b"), 0, 7, "LINK(~a ;SDT(~one;)~ b;)"),
        })
        {
            var document = Doc(P(inner));
            var editor = EditorOf(document);
            var paragraph = Para(document, 0);

            Assert.NotNull(editor.InsertLink(Range(paragraph, start, end), Text(paragraph)[start..end], Address(Web)));

            Assert.Equal(expected, Shape(paragraph.Inlines));
        }
    }

    [Theory]
    [InlineData("", "Hyperlink", true)]
    [InlineData("<w:style w:type=\"character\" w:styleId=\"Verweis\"><w:name w:val=\"hyperlink\"/></w:style>", "Verweis", false)]
    [InlineData("<w:style w:type=\"paragraph\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/></w:style>", "Hyperlink1", true)]
    [InlineData("<w:style w:type=\"character\" w:customStyle=\"1\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/></w:style>", "Hyperlink1", true)]
    public async Task ANewLinkTakesTheStyleNamedHyperlinkAndMakesItWhenMissing(string style, string expected, bool makes)
    {
        using var folder = new TempFolder();
        var path = folder.File("source.docx");
        DocxBuilder.WithStyles(path, P(R("Go there.")), LayoutModel.StylesPart(
            "<w:style w:type=\"character\" w:default=\"1\" w:styleId=\"Absatz-Standardschriftart\"><w:name w:val=\"Default Paragraph Font\"/></w:style>" + style));
        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);
        var count = file.Model.Styles!.Styles.Count;

        var result = editor.InsertLink(Range(paragraph, 3, 8), "there", Address(Web))!;

        Assert.Equal(expected, Assert.IsType<Run>(Assert.Single(OnlyLink(paragraph).Inlines)).Properties.StyleId);
        Assert.Equal(count + (makes ? 1 : 0), file.Model.Styles.Styles.Count);
        Assert.Equal(makes, result.Style is not null);
        if (makes)
        {
            var made = file.Model.Styles.Find(expected)!;
            Assert.Equal(("character", "Hyperlink", "Absatz-Standardschriftart"), (made.Type, made.Name, made.BasedOn));
            var wanted = WordBreakFixtures.Load("link-https", "added").Styles.Single().Element(W + "rPr")!.Element(W + "color")!;
            Assert.Equal((string?)wanted.Attribute(W + "val"), (string?)made.RunProperties.Get(W + "color")!.Attribute(W + "val"));
            Assert.Equal("hyperlink", (string?)made.RunProperties.Get(W + "color")!.Attribute(W + "themeColor"));
            Assert.Equal("single", (string?)made.RunProperties.Get(W + "u")!.Attribute(W + "val"));
            Assert.NotNull(editor.History.Undo()!.Style);
            Assert.NotNull(editor.History.Redo()!.Style);

            // A second link finds the style.
            Assert.Null(editor.InsertLink(Range(Para(file.Model, 0), 0, 2), "Go", Address(Web))!.Style);
        }

        (await SaveAndReopen(file, folder)).Dispose();
    }

    [Fact]
    public void ADocumentWithoutAStyleSheetGetsALinkWithoutAStyle()
    {
        var document = LayoutModel.Document(P(R("one")));

        var result = EditorOf(document).InsertLink(Range(Para(document, 0), 0, 3), "one", Address(Web))!;

        Assert.Null(result.Style);
        Assert.Equal("LINK(one;)", Shape(Para(document, 0).Inlines));
    }

    // Every refusal, with a place that causes it. A position is 1000 times the number of the paragraph (in document order) and the offset in it.
    public static TheoryData<LinkRefusal, string, int, int> Refusals() => new()
    {
        { LinkRefusal.SeveralParagraphs, P(R("one")) + P(R("two")), 1, 1001 },
        { LinkRefusal.SeveralParagraphs, P(R("one")) + P(R("two")) + P(R("three")), 1, 2000 },
        { LinkRefusal.SeveralParagraphs, P(R("one")) + Cell(P(R("two"))), 1, 1000 },
        { LinkRefusal.CutsField, P(R("a ") + ComplexField("today") + R(" b")), 0, 4 },
        { LinkRefusal.CutsField, P(R("a ") + ComplexField("today") + R(" b")), 4, 9 },
        { LinkRefusal.CutsField, P(R("a ") + ComplexField("today") + R(" b")), 4, 4 },
        { LinkRefusal.CutsField, P(SimpleDate("today")), 2, 5 },
        { LinkRefusal.CutsLink, P(R("a ") + Link(R("link")) + R(" b")), 0, 4 },
        { LinkRefusal.CutsLink, P(R("a ") + Link(R("link")) + R(" b")), 0, 8 },
        { LinkRefusal.CutsLink, P(R("a ") + Link(R("link")) + R(" b")), 2, 6 },
        { LinkRefusal.CutsLink, P(R("a ") + Link(R("link")) + R(" b")), 4, 4 },
        { LinkRefusal.CutsTrackedChange, P(R("a ") + Ins(R("added")) + R(" b")), 0, 4 },
        { LinkRefusal.CutsTrackedChange, P(R("a ") + Ins(R("added")) + R(" b")), 3, 5 },
        { LinkRefusal.CutsTrackedChange, P(R("a ") + Ins(R("added")) + R(" b")), 4, 4 },
        { LinkRefusal.InsideField, FieldOver("TOC \\o \"1-3\"", P(R("middle"))), 1000, 1003 },
        { LinkRefusal.InsideField, FieldOver("BIBLIOGRAPHY", P(R("middle"))), 1001, 1001 },
        { LinkRefusal.InsideField, FieldOver("BIBLIOGRAPHY", Cell(P(R("middle")))), 1000, 1003 },
        { LinkRefusal.InsideField, FieldOver("BIBLIOGRAPHY", Sdt(string.Empty, Cell(P(R("middle"))))), 1000, 1003 },
        { LinkRefusal.RestrictedControl, Sdt("<w:text/>", P(R("plain"))), 0, 3 },
        { LinkRefusal.RestrictedControl, P(R("a ") + Sdt("<w:date/>", R("today"))), 3, 5 },
        { LinkRefusal.RestrictedControl, P(R("a ") + Sdt("<w:text/>", R("today"))), 4, 4 },
        { LinkRefusal.RestrictedControl, P(R("a ") + Sdt(string.Empty, R("rich")) + R(" b")), 0, 4 },
        { LinkRefusal.NoText, P("<w:r><w:footnoteReference w:id=\"1\"/></w:r>" + R(" b")), 0, 1 },
        { LinkRefusal.AddressNotAccepted, P(R("one")), 0, 3 },
        { LinkRefusal.PrefixDocument, P(R("one")), 0, 3 },
        { LinkRefusal.TextCannotBeChanged, P(R("a") + "<w:r><w:footnoteReference w:id=\"1\"/></w:r>" + R("b")), 0, 3 },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void EveryRefusalIsReturnedBeforeAnythingChanges(LinkRefusal refusal, string body, int from, int to)
    {
        var document = Doc(body, string.Empty);
        var editor = EditorOf(document);
        var paragraphs = ModelWalk.Blocks(document.Body.Blocks).OfType<Paragraph>().ToList();
        TextPosition Place(int value) => At(paragraphs[value / 1000], value % 1000);
        var selection = new TextRange(Place(from), Place(to));
        var dump = Dump(document);
        var revision = document.Edits.Revision;
        var prefix = refusal == LinkRefusal.PrefixDocument;
        var address = refusal == LinkRefusal.AddressNotAccepted ? "file:///c:/secret.txt" : Web;

        // The address and the new text are no part of the place.
        Assert.Equal(refusal is LinkRefusal.AddressNotAccepted or LinkRefusal.TextCannotBeChanged ? null : refusal, editor.RefusalForLink(selection, prefix));
        Assert.Null(editor.InsertLink(selection, "text", Address(address), prefix));

        Assert.Equal(refusal, editor.LastLinkRefusal);
        Assert.Equal(dump, Dump(document));
        Assert.Equal(revision, document.Edits.Revision);
        Assert.False(editor.History.CanUndo);
        Assert.Empty(document.Links.Added);
    }

    [Fact]
    public void EveryRefusalHasACase()
    {
        var covered = Refusals().Select(row => ((ITheoryDataRow)row).GetData()[0]).Cast<LinkRefusal>().Distinct().Order();

        Assert.Equal(Enum.GetValues<LinkRefusal>().Order(), covered);
    }

    [Fact]
    public void AnEmptyTextAStaleTargetAndAnEditorWithoutAGateChangeNothing()
    {
        var document = Doc(P(R("one two")));
        var paragraph = Para(document, 0);
        var editor = EditorOf(document);
        Assert.Null(editor.InsertLink(Range(paragraph, 0, 0), string.Empty, Address(Web)));
        Assert.Equal(LinkRefusal.NoText, editor.LastLinkRefusal);
        Assert.Null(editor.InsertLink(Range(paragraph, 0, 3), "\u0001", Address(Web)));
        Assert.Equal(LinkRefusal.NoText, editor.LastLinkRefusal);

        var closed = new TextEditor(document, (_, _) => ProjectionHost.Plain);
        Assert.Null(closed.InsertLink(Range(paragraph, 0, 3), "one", Address(Web)));
        Assert.Equal(LinkRefusal.AddressNotAccepted, closed.LastLinkRefusal);
        Assert.Empty(document.Links.Added);
        Assert.Throws<ArgumentException>(() => editor.InsertLink(Range(paragraph, 0, 3), "one", new LinkDestination(null, null)));
        Assert.Throws<ArgumentException>(() => editor.InsertLink(Range(paragraph, 0, 3), "one", new LinkDestination(Web, new LinkPlace(LinkPlaceKind.Bookmark, null, "a", "a"))));
        Assert.Throws<StalePositionException>(() => editor.InsertLink(Range(new Paragraph(), 0, 0), "one", Address(Web)));
        Assert.Throws<StalePositionException>(() => editor.InsertLink(Range(paragraph, 0, 3), "one", new LinkDestination(null, new LinkPlace(LinkPlaceKind.Bookmark, null, "gone", "gone"))));
        Assert.Throws<StalePositionException>(() => editor.InsertLink(Range(paragraph, 0, 3), "one", new LinkDestination(null, new LinkPlace(LinkPlaceKind.Heading, At(paragraph, 0), null, "no heading"))));
        Assert.False(editor.History.CanUndo);

        // The address is judged and stored without the blanks around it.
        Assert.NotNull(editor.InsertLink(Range(paragraph, 0, 3), "one", Address("  " + Web + " ")));
        Assert.Equal(Web, Assert.Single(document.Links.Added).Target);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectionEndingAtTheNextParagraphStartIsOneParagraph(bool reversed)
    {
        var document = Doc(P(R("one two")) + P(R("next")));
        var editor = EditorOf(document);
        var first = Para(document, 0);
        var second = Para(document, 1);
        var selection = reversed ? new TextRange(At(second, 0), At(first, 4)) : new TextRange(At(first, 4), At(second, 0));

        Assert.Null(editor.RefusalForLink(selection));
        var result = editor.InsertLink(selection, "two", Address(Web))!;

        Assert.Equal("one ;LINK(~two;)", Shape(first.Inlines));
        Assert.Equal("next;", Shape(second.Inlines));
        Assert.Equal(7, result.Caret.Offset);
        Assert.Same(first, result.Caret.Paragraph);
    }

    [Fact]
    public async Task EditingTheDestinationReplacesRelationshipAndAnchor()
    {
        using var folder = new TempFolder();
        var path = folder.File("source.docx");
        DocxBuilder.WithStyles(path, P(R("Go ") + "<w:hyperlink w:anchor=\"part\" w:docLocation=\"there\" w:tooltip=\"tip\">" + R("there", "<w:b/>") + "</w:hyperlink>"), LayoutModel.StylesPart(LinkStyleXml));
        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        Assert.NotNull(editor.EditLink(At(paragraph, 5), "there", Address(Web)));
        Assert.Null(OnlyLink(paragraph).Anchor);
        var first = OnlyLink(paragraph).RelationshipId!;
        Assert.Equal(Web, file.Model.Links.TargetOf(StoryRef.Body, first));
        Assert.DoesNotContain(OnlyLink(paragraph).UnknownAttributes, a => a.Name.LocalName == "docLocation");
        Assert.Contains(OnlyLink(paragraph).UnknownAttributes, a => a.Name.LocalName == "tooltip");
        Assert.Equal("Go ;LINK(*there;)", Shape(paragraph.Inlines));

        Assert.NotNull(editor.EditLink(At(paragraph, 5), "there", Address("https://example.org/other")));
        Assert.NotEqual(first, OnlyLink(paragraph).RelationshipId);
        Assert.Equal(Web, file.Model.Links.TargetOf(StoryRef.Body, first));

        Assert.NotNull(editor.AddBookmark(Range(paragraph, 0, 2), "start"));
        var place = Assert.Single(editor.LinkPlaces(new FakeFieldHost(file.Model)), p => p.Kind == LinkPlaceKind.Bookmark);
        Assert.Equal("start", place.Bookmark);
        Assert.NotNull(editor.EditLink(At(paragraph, 5), "there", new LinkDestination(null, place)));
        Assert.Null(OnlyLink(paragraph).RelationshipId);
        Assert.Equal("start", OnlyLink(paragraph).Anchor);
        var info = editor.LinkAt(At(paragraph, 5))!;
        Assert.Equal(((string?)null, "start", true), (info.Address, info.Anchor, info.Openable));

        // Nothing changed: no step.
        var steps = editor.History.UndoCount;
        var same = editor.EditLink(At(paragraph, 5), "there", new LinkDestination(null, place))!;
        Assert.Empty(same.Changes);
        Assert.Equal(steps, editor.History.UndoCount);
        (await SaveAndReopen(file, folder)).Dispose();
    }

    [Theory]
    [InlineData("link-hash")]
    [InlineData("link-query-hash")]
    [InlineData("link-two-hashes")]
    [InlineData("link-trailing-hash")]
    public async Task AnAddressWithAHashIsWrittenAsWordWritesIt(string name)
    {
        var expected = WordBreakFixtures.Load(name, "added");
        var fixture = XDocument.Load(Path.Combine(TestData.Root, "tests", "Raffica.Write.Tests", "TestData", "Word45c", name + ".xml"));
        var target = (string)fixture.Descendants("Relationship").Single().Attribute("Target")!;
        Assert.Contains('#', target);
        using var file = WordBefore();
        using var folder = new TempFolder();
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        Assert.NotNull(editor.InsertLink(Range(paragraph, 10, 22), "example page", Address(target)));

        Assert.Equal(Canonical(expected.Body), Canonical(file));
        var link = OnlyLink(paragraph);
        Assert.Null(link.Anchor);
        Assert.Equal(target, file.Model.Links.TargetOf(StoryRef.Body, link.RelationshipId!));
        using var reopened = await SaveAndReopen(file, folder);
        Assert.Equal(target, EditorOf(reopened.Model).LinkAt(At(Para(reopened.Model, 0), 12))!.Address);
    }

    [Theory]
    [InlineData("https://example.org/page", "two", "https://example.org/page#two", true)]
    [InlineData("https://example.org/page#one", "two", "https://example.org/page#one", true)]
    [InlineData("https://example.org/page#one", null, "https://example.org/page#one", true)]
    [InlineData("https://example.org/page", null, "https://example.org/page", true)]
    [InlineData("file:///c:/a.docx", "two", "file:///c:/a.docx#two", false)]
    public void TheAddressOfAFilesLinkIsTargetAndAnchor(string target, string? anchor, string address, bool openable)
    {
        var document = Doc(P(R("link")));
        var paragraph = Para(document, 0);
        var link = new Hyperlink { RelationshipId = document.Links.Add(StoryRef.Body, target), Anchor = anchor };
        link.Inlines.Add(paragraph.Inlines[0]);
        paragraph.Inlines[0] = link;

        var info = EditorOf(document).LinkAt(At(paragraph, 2))!;

        Assert.Equal((address, (string?)null, openable), (info.Address, info.Anchor, info.Openable));
    }

    [Fact]
    public void LinkAtFindsTheLinkThatHoldsOrTouchesThePosition()
    {
        var document = Doc(P(R("a ") + Link(R("one"), "first") + Link(R("two"), "second") + R(" b")
            + $"<w:hyperlink r:id=\"rIdNone\" xmlns:r=\"{Rel.NamespaceName}\">" + R("gone") + "</w:hyperlink>"));
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);

        // Inside wins, then the link that starts at the place, then the one that ends there.
        Assert.Equal(
            [null, null, "first", "first", "first", "second", "second", "second", "second", null],
            Enumerable.Range(0, 10).Select(offset => editor.LinkAt(At(paragraph, offset))?.Anchor));
        var missing = editor.LinkAt(At(paragraph, 12))!;
        Assert.Equal(((string?)null, (string?)null, false, 10, 14), (missing.Address, missing.Anchor, missing.Openable, missing.Start, missing.End));
        Assert.Throws<StalePositionException>(() => editor.LinkAt(At(new Paragraph(), 0)));
    }

    [Fact]
    public async Task AHeadingPlaceMakesAHiddenRefBookmarkAndReusesIt()
    {
        using var folder = new TempFolder();
        var path = folder.File("source.docx");
        DocxBuilder.WithStyles(path, Heading("Target heading") + P(R("see here and there")), LayoutModel.StylesPart(HeadingStyleXml + LinkStyleXml));
        using var file = DocxFile.Open(path);
        var model = file.Model;
        var editor = EditorOf(model);
        var place = Assert.Single(editor.LinkPlaces(new FakeFieldHost(model)));
        Assert.Equal((LinkPlaceKind.Heading, "Target heading"), (place.Kind, place.Display));
        var original = Dump(model);

        var first = editor.InsertLink(Range(Para(model, 1), 4, 8), "here", new LinkDestination(null, place))!;

        var name = Assert.Single(BookmarkOperations.AllNames(model));
        Assert.StartsWith("_Ref", name, StringComparison.Ordinal);
        var link = OnlyLink(Para(model, 1));
        Assert.Equal((name, (string?)null), (link.Anchor, link.RelationshipId));
        Assert.Equal("<Target heading;>", Shape(Para(model, 0).Inlines));
        Assert.Empty(model.Links.Added);
        Assert.Single(first.Changes);
        Assert.NotNull(first.DerivedChanges);
        var linked = Dump(model);

        // A second link to the same heading reuses the bookmark; its step changes the one paragraph.
        var second = editor.InsertLink(Range(Para(model, 1), 13, 18), "there", new LinkDestination(null, place))!;
        Assert.Single(BookmarkOperations.AllNames(model));
        Assert.Null(second.DerivedChanges);
        Assert.Equal(2, Para(model, 1).Inlines.OfType<Hyperlink>().Count(l => l.Anchor == name));
        (await SaveAndReopen(file, folder)).Dispose();

        // Undo takes the bookmark away with the step that made it.
        Assert.NotNull(editor.History.Undo());
        Assert.Equal(linked, Dump(model));
        Assert.NotNull(editor.History.Undo()!.DerivedChanges);
        Assert.Equal(original, Dump(model));
        Assert.NotNull(editor.History.Redo());
        Assert.Equal(linked, Dump(model));
    }

    [Fact]
    public void ALinkInTheHeadingItPointsAtIsOneBlockChange()
    {
        var document = Doc(Heading("Target heading"), HeadingStyleXml + LinkStyleXml);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);
        var place = new LinkPlace(LinkPlaceKind.Heading, At(paragraph, 0), null, "Target heading");

        var result = editor.InsertLink(Range(paragraph, 0, 6), "Target", new LinkDestination(null, place))!;

        Assert.Null(result.DerivedChanges);
        Assert.Equal("<LINK(~Target;) heading;>", Shape(paragraph.Inlines));
        Assert.NotNull(editor.History.Undo());
        Assert.Equal("Target heading;", Shape(Para(document, 0).Inlines));
    }

    [Fact]
    public void EveryListedPlaceCanBeLinked()
    {
        // A heading paragraph that holds the begin mark of a table of contents is part of it: it is no place of a link, as the insert would refuse it.
        var body = "<w:p><w:pPr><w:pStyle w:val=\"berschrift1\"/></w:pPr>" + Mark("begin") + "<w:r><w:instrText xml:space=\"preserve\"> TOC \\o \"1-3\" </w:instrText></w:r>" + Mark("separate") + R("Contents") + "</w:p>"
            + P(R("last line") + Mark("end")) + Heading("Real heading") + P(R("see here"));
        var document = Doc(body, HeadingStyleXml + LinkStyleXml);
        var editor = EditorOf(document);

        var places = editor.LinkPlaces(new FakeFieldHost(document));

        Assert.Equal(["Real heading"], places.Select(p => p.Display).ToArray());
        foreach (var place in places)
        {
            Assert.NotNull(editor.InsertLink(Range(Para(document, 3), 4, 8), "here", new LinkDestination(null, place)));
            Assert.NotNull(editor.History.Undo());
        }
    }

    // A simple field whose value the host gives and that holds no text of its own: its piece of the projection stands for no run content. A header with "Page {PAGE}" can hold one.
    private sealed class FieldValues : IProjectionHost
    {
        public string? FieldValue(string instruction) => "12";

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;
    }

    private const string NoContent = "<w:fldSimple w:instr=\" PAGE \"/>";
    private const string EmptyRun = "<w:fldSimple w:instr=\" PAGE \"><w:r/></w:fldSimple>";
    private const string EmptyRunFirst = "<w:fldSimple w:instr=\" PAGE \"><w:r><w:rPr><w:b/></w:rPr></w:r><w:r><w:t>5</w:t></w:r></w:fldSimple>";
    private const string LinkInside = "<w:fldSimple w:instr=\" PAGE \"><w:hyperlink w:anchor=\"y\"><w:r><w:t>5</w:t></w:r></w:hyperlink></w:fldSimple>";

    public static TheoryData<string> ValueFields() => new() { NoContent, EmptyRun, EmptyRunFirst, LinkInside };

    private static TextEditor FieldEditor(WordDocument document) => new(document, (_, _) => new FieldValues()) { AcceptsAddress = Accepts, FragmentCodec = new DocxFragmentCodec() };

    [Theory]
    [MemberData(nameof(ValueFields))]
    public void ASelectionThatStartsOrEndsOnAFieldWithoutTextOfItsOwnIsRefused(string field)
    {
        // The whole field alone, and then the field as head, tail and middle of a longer selection. The shown value is "12".
        foreach (var (body, start, end) in new[]
        {
            (field, 0, 2),
            (field + R(" of"), 0, 5),
            (R("Page ") + field, 5, 7),
            (R("Page ") + field, 0, 7),
            (R("Page ") + field, 3, 6),
        })
        {
            var document = Doc(P(body));
            var editor = FieldEditor(document);
            var paragraph = Para(document, 0);
            var before = Dump(document);

            Assert.Equal(LinkRefusal.CutsField, editor.RefusalForLink(Range(paragraph, start, end)));
            Assert.Null(editor.LinkSiteText(Range(paragraph, start, end)));
            Assert.Null(editor.InsertLink(Range(paragraph, start, end), "new", Address(Web)));
            Assert.Equal(LinkRefusal.CutsField, editor.LastLinkRefusal);
            Assert.Equal(before, Dump(document));
            Assert.Equal(0, editor.History.UndoCount);
        }

        // The text beside the field takes a link, and so does a range that has the field in its middle (one that holds a link of its own cannot: no link goes around a link).
        foreach (var (start, end) in new[] { (0, 4), (0, 10) })
        {
            var document = Doc(P(R("Page ") + field + R(" of")));
            var editor = FieldEditor(document);
            var paragraph = Para(document, 0);
            if (field == LinkInside && end > 5)
            {
                Assert.Equal(LinkRefusal.CutsLink, editor.RefusalForLink(Range(paragraph, start, end)));
                continue;
            }

            var shown = editor.LinkSiteText(Range(paragraph, start, end))!;

            Assert.NotNull(editor.InsertLink(Range(paragraph, start, end), shown, Address(Web)));
            Assert.NotNull(editor.History.Undo());
        }
    }

    // A caret beside such a field names no run content either. Where that would put a new link at the end of the paragraph instead of at the caret, the link is refused; at the end of the paragraph it is made.
    [Theory]
    [MemberData(nameof(ValueFields))]
    public void ACaretBesideAFieldWithoutTextOfItsOwnTakesALinkOnlyWhereTheLinkStandsAtTheCaret(string field)
    {
        foreach (var (body, offset) in new[] { (field + R(" of"), 0), (R("Page ") + field + R(" of"), 7), (field + field, 2) })
        {
            var document = Doc(P(body));
            var editor = FieldEditor(document);
            var paragraph = Para(document, 0);
            var before = Dump(document);

            Assert.Equal(LinkRefusal.CutsField, editor.RefusalForLink(Range(paragraph, offset, offset)));
            Assert.Null(editor.InsertLink(Range(paragraph, offset, offset), "new", Address(Web)));
            Assert.Equal(before, Dump(document));
        }

        // In front of the field, behind the text, and behind the field at the end of the paragraph.
        foreach (var (offset, shown) in new[] { (5, "Page new12"), (7, "Page 12new") })
        {
            var document = Doc(P(R("Page ") + field));
            var editor = FieldEditor(document);
            var paragraph = Para(document, 0);

            var made = editor.InsertLink(Range(paragraph, offset, offset), "new", Address(Web))!;

            Assert.Equal(shown, ParagraphProjection.Build(paragraph, new FieldValues()).Text);
            Assert.Equal(offset + 3, made.Caret.Offset);
        }
    }

    // The end rule of a link: a selection that ends at the start of the following paragraph is the rest of the one paragraph, in either direction. A selection over more stays as it is.
    [Fact]
    public void ASelectionToTheStartOfTheNextParagraphIsOneParagraph()
    {
        var document = Doc(P(Link(R("whole"))) + P(R("next")) + P(R("last")));
        var editor = EditorOf(document);
        var (first, next, last) = (Para(document, 0), Para(document, 1), Para(document, 2));
        var whole = Range(first, 0, 5);

        Assert.Equal(whole, editor.InOneParagraph(new TextRange(At(first, 0), At(next, 0))));
        Assert.Equal(whole, editor.InOneParagraph(new TextRange(At(next, 0), At(first, 0))));
        Assert.Equal(Range(first, 2, 4), editor.InOneParagraph(Range(first, 4, 2)));
        foreach (var more in new[] { new TextRange(At(first, 0), At(next, 1)), new TextRange(At(first, 0), At(last, 0)), new TextRange(At(next, 1), At(first, 0)) })
        {
            Assert.Equal(more, editor.InOneParagraph(more));
        }
    }

    // Typing over the text of a link in front of such a field: the field is what is left at the start of the link.
    [Theory]
    [MemberData(nameof(ValueFields))]
    public void TypingOverTheTextInFrontOfAFieldWithoutTextInALinkWorks(string field)
    {
        var document = Doc(P(Link(R("abc") + field) + R(" end")));
        var editor = FieldEditor(document);
        var paragraph = Para(document, 0);

        var typed = editor.InsertText(Range(paragraph, 0, 3), "XY");

        var link = Assert.Single(paragraph.Inlines.OfType<Hyperlink>());
        Assert.Equal("XY12 end", ParagraphProjection.Build(paragraph, new FieldValues()).Text);
        Assert.Equal(2, typed.Caret.Offset);
        Assert.Equal(2, link.Inlines.Count);
        Assert.NotNull(editor.History.Undo());
    }

    // Every operation of the editor at every caret and over every selection of a paragraph with such a field: none may fail.
    [Theory]
    [MemberData(nameof(ValueFields))]
    public void NoOperationFailsAtAFieldWithoutTextOfItsOwn(string field)
    {
        var bodies = new[]
        {
            field, R("Page ") + field, field + R(" of"), R("Page ") + field + R(" of"), field + field, R("a") + field + field + R("b"),
            Link(R("abc") + field) + R(" end"), Link(field + R("abc")), Link(R("ab") + field + R("cd")), Link(field), R("go ") + Link(field) + R(" on"), R("go ") + field + Link(R("abc")) + field,
        };
        var clip = new ClipboardContent("pasted", null);
        var failures = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var number = 0; number < bodies.Length; number++)
        {
            var length = ParagraphProjection.Build(Para(Doc(P(bodies[number])), 0), new FieldValues()).Text.Length;
            for (var start = 0; start <= length; start++)
            {
                for (var end = start; end <= length; end++)
                {
                    var (s, e) = (start, end);
                    var operations = new (string Name, Action<TextEditor, Paragraph, TextRange> Run)[]
                    {
                        ("judge", (editor, p, range) => { _ = editor.RefusalForLink(range); _ = editor.LinkSiteText(range); }),
                        ("insert link", (editor, _, range) => editor.InsertLink(range, editor.LinkSiteText(range) ?? "new", Address(Web))),
                        ("insert link with a new text", (editor, _, range) => editor.InsertLink(range, "new", Address(Web))),
                        ("link at", (editor, p, range) => { _ = editor.LinkAt(At(p, s)); _ = editor.RefusalForExistingLink(At(p, s)); }),
                        ("edit link", (editor, p, _) => editor.EditLink(At(p, s), "new", Address("https://example.org/other"))),
                        ("remove link", (editor, p, _) => editor.RemoveLink(At(p, s))),
                        ("type", (editor, _, range) => editor.InsertText(range, "Z")),
                        ("type lines", (editor, _, range) => editor.InsertText(range, "Z\nY")),
                        ("line break", (editor, _, range) => editor.InsertLineBreak(range)),
                        ("enter", (editor, _, range) => editor.SplitParagraph(range)),
                        ("delete", (editor, _, range) => editor.Delete(range)),
                        ("backspace", (editor, p, _) => editor.Backspace(At(p, s), DeleteUnit.Word)),
                        ("delete forward", (editor, p, _) => editor.DeleteForward(At(p, s), DeleteUnit.Cluster)),
                        ("copy and paste", (editor, p, range) => editor.Paste(new TextRange(At(p, e), At(p, e)), editor.Copy(range), _ => true)),
                        ("cut", (editor, _, range) => editor.Cut(range)),
                        ("paste over", (editor, _, range) => editor.Paste(range, clip, _ => true)),
                    };
                    foreach (var (name, run) in operations)
                    {
                        var document = Doc(P(bodies[number]));
                        var editor = FieldEditor(document);
                        var paragraph = Para(document, 0);
                        try
                        {
                            run(editor, paragraph, Range(paragraph, s, e));
                            while (editor.History.UndoCount > 0)
                            {
                                editor.History.Undo();
                            }
                        }
                        catch (Exception failure) when (failure is not OutOfMemoryException)
                        {
                            var method = failure.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Raffica.Write.", StringComparison.Ordinal) && !l.Contains(".Tests.", StringComparison.Ordinal))?.Trim();
                            failures.TryAdd($"{name}: {failure.GetType().Name} {method}", $"body {number} [{s},{e}]");
                        }
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures.Select(f => f.Key + " first at " + f.Value)));
    }

    [Fact]
    public void TheCardAsksWhatALinkWouldHoldAndWhetherOneCanBeChangedWithoutChangingAnything()
    {
        var document = Doc(FieldOver("TOC \\o \"1-3\" \\h", P(Link(R("entry")))) + P(R("plain ") + Link(R("link")) + R(" text")) + P(Ins(Link(R("tracked")))));
        var editor = EditorOf(document);
        var plain = Para(document, 4);
        var before = Dump(document);

        // The text InsertLink compares with: widened to whole units, a selection to the start of the next paragraph being the rest of this one.
        Assert.Equal("plain", editor.LinkSiteText(Range(plain, 0, 5)));
        Assert.Equal(" text", editor.LinkSiteText(new TextRange(At(plain, 10), At(Para(document, 5), 0))));
        Assert.Equal(string.Empty, editor.LinkSiteText(Range(plain, 2, 2)));
        Assert.Null(editor.LinkSiteText(Range(plain, 0, 8)));

        Assert.Null(editor.RefusalForExistingLink(At(plain, 8)));
        Assert.Null(editor.RefusalForExistingLink(At(plain, 2)));
        Assert.Equal(LinkRefusal.PrefixDocument, editor.RefusalForExistingLink(At(plain, 8), prefixDocument: true));
        Assert.Equal(LinkRefusal.InsideField, editor.RefusalForExistingLink(At(Para(document, 1), 2)));
        Assert.Equal(LinkRefusal.CutsTrackedChange, editor.RefusalForExistingLink(At(Para(document, 5), 2)));

        Assert.Null(editor.LastLinkRefusal);
        Assert.Null(editor.LastFieldRefusal);
        Assert.Equal(before, Dump(document));
        Assert.Equal(0, editor.History.UndoCount);
    }

    [Fact]
    public async Task RemoveKeepsTheTextAndTakesTheLinkStyleOff()
    {
        using var folder = new TempFolder();
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load("link-remove", "added"));
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        var result = editor.RemoveLink(At(paragraph, 12))!;

        Assert.Empty(paragraph.Inlines.OfType<Hyperlink>());
        Assert.Equal(Canonical(WordBreakFixtures.Load("link-remove", "removed").Body), Canonical(file));
        Assert.True(result.KeepSelection);
        Assert.Equal(12, result.Caret.Offset);
        Assert.Null(editor.RemoveLink(At(paragraph, 2)));
        Assert.Null(editor.LastLinkRefusal);
        (await SaveAndReopen(file, folder)).Dispose();

        // Another character style stays; the style is also taken off inside a control of the link.
        var document = Doc(P(Link(R("a", "<w:rStyle w:val=\"Emphasis\"/>") + Sdt(string.Empty, R("b", Styled + "<w:b/>")))));
        Assert.NotNull(EditorOf(document).RemoveLink(At(Para(document, 0), 1)));
        Assert.Equal("~a;SDT(*b;)", Shape(Para(document, 0).Inlines));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditingOneOfTwoLinksOnOneRelationshipLeavesTheOther(bool remove)
    {
        using var folder = new TempFolder();
        var path = folder.File("source.docx");
        DocxBuilder.WithBody(path, P(R("a ")));
        using var source = DocxFile.Open(path);
        var id = source.Model.Links.Add(StoryRef.Body, Web);
        foreach (var text in new[] { "one", "two" })
        {
            var made = new Hyperlink { RelationshipId = id };
            var run = new Run();
            run.Content.Add(new TextContent(text));
            made.Inlines.Add(run);
            Para(source.Model, 0).Inlines.Add(made);
        }

        using var file = await SaveAndReopen(source, folder);
        var editor = EditorOf(file.Model);
        var paragraph = Para(file.Model, 0);

        Assert.NotNull(remove ? editor.RemoveLink(At(paragraph, 3)) : editor.EditLink(At(paragraph, 3), "one", Address("https://example.org/changed")));

        using var reopened = await SaveAndReopen(file, folder);
        var other = EditorOf(reopened.Model);
        Assert.Equal(Web, other.LinkAt(At(Para(reopened.Model, 0), 7))!.Address);
        Assert.Equal(remove ? null : "https://example.org/changed", other.LinkAt(At(Para(reopened.Model, 0), 3))?.Address);
    }

    [Fact]
    public async Task AForeignFileLinkWithAFileTargetIsNotOpenableAndStaysByteForByte()
    {
        const string Foreign = "file:///c:/papers/a.docx";
        using var folder = new TempFolder();
        var path = LinkFiles.Create(folder.File("foreign.docx"));
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string Name = "word/_rels/document.xml.rels";
            string xml;
            using (var reader = new StreamReader(archive.GetEntry(Name)!.Open()))
            {
                xml = reader.ReadToEnd();
            }

            Assert.Contains(LinkFiles.BodyTarget, xml, StringComparison.Ordinal);
            archive.GetEntry(Name)!.Delete();
            using var writer = new StreamWriter(archive.CreateEntry(Name).Open());
            writer.Write(xml.Replace(LinkFiles.BodyTarget, Foreign, StringComparison.Ordinal));
        }

        using var file = DocxFile.Open(path);
        var editor = EditorOf(file.Model);
        var paragraph = ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().First(p => p.Inlines.OfType<Hyperlink>().Any(l => l.RelationshipId == "rIdBody"));
        var run = paragraph.Inlines.OfType<Hyperlink>().First(l => l.RelationshipId == "rIdBody").Inlines.OfType<Run>().First();
        var offset = ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Pieces.First(p => ReferenceEquals(p.Run, run)).Start + 1;

        var info = editor.LinkAt(At(paragraph, offset))!;
        Assert.Equal((Foreign, false), (info.Address, info.Openable));

        // Changing the text keeps the relationship: the same address is no new destination and is not judged. Another address that is refused changes nothing.
        var shown = Text(paragraph)[info.Start..info.End];
        Assert.NotNull(editor.EditLink(At(paragraph, offset), shown + "!", Address(Foreign)));
        Assert.Contains(paragraph.Inlines.OfType<Hyperlink>(), l => l.RelationshipId == "rIdBody");
        Assert.Null(editor.EditLink(At(paragraph, offset), shown, Address("file:///c:/papers/b.docx")));
        Assert.Equal(LinkRefusal.AddressNotAccepted, editor.LastLinkRefusal);
        Assert.NotNull(editor.History.Undo());
        Assert.Empty(file.Model.Links.Added);

        var saved = folder.File("saved.docx");
        await file.SaveAsync(saved, Cancel);
        Assert.Equal(
            LinkFiles.Relationships(path, "word/document.xml").OrderBy(r => r.Id, StringComparer.Ordinal),
            LinkFiles.Relationships(saved, "word/document.xml").OrderBy(r => r.Id, StringComparer.Ordinal));
        using var reopened = DocxFile.Open(saved);
        Assert.Equal(Dump(file.Model), Dump(reopened.Model));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALinkThatIsPartOfAFieldOrATrackedChangeIsNotEdited(bool field)
    {
        var inner = Link(R("link"));
        var body = field ? P(Mark("begin") + "<w:r><w:instrText> QUOTE </w:instrText></w:r>" + Mark("separate") + inner + Mark("end")) : P(Ins(inner));
        var document = Doc(body);
        var editor = EditorOf(document);
        var paragraph = Para(document, 0);
        var dump = Dump(document);
        var expected = field ? LinkRefusal.CutsField : LinkRefusal.CutsTrackedChange;

        Assert.Null(editor.EditLink(At(paragraph, 2), "other", Address(Web)));
        Assert.Equal(expected, editor.LastLinkRefusal);
        Assert.Null(editor.RemoveLink(At(paragraph, 2)));
        Assert.Equal(expected, editor.LastLinkRefusal);
        Assert.Equal(dump, Dump(document));
        Assert.False(editor.History.CanUndo);
    }

    [Fact]
    public void ALinkOfATableOfContentsOrAPrefixDocumentIsNotEdited()
    {
        var document = Doc(FieldOver("TOC \\o \"1-3\" \\h", P(Link(R("entry")))));
        var editor = EditorOf(document);
        var entry = Para(document, 1);
        var dump = Dump(document);

        Assert.Equal("x", editor.LinkAt(At(entry, 2))!.Anchor);
        Assert.Null(editor.EditLink(At(entry, 2), "other", Address(Web)));
        Assert.Equal(LinkRefusal.InsideField, editor.LastLinkRefusal);
        Assert.Equal(FieldRefusalKind.InsideToc, editor.LastFieldRefusal!.Kind);
        Assert.Null(editor.RemoveLink(At(entry, 2)));
        Assert.Equal(LinkRefusal.InsideField, editor.LastLinkRefusal);

        var plain = Doc(P(Link(R("link"))));
        var prefix = EditorOf(plain);
        Assert.Null(prefix.EditLink(At(Para(plain, 0), 2), "other", Address(Web), prefixDocument: true));
        Assert.Equal(LinkRefusal.PrefixDocument, prefix.LastLinkRefusal);
        Assert.Null(prefix.RemoveLink(At(Para(plain, 0), 2), prefixDocument: true));
        Assert.Equal(LinkRefusal.PrefixDocument, prefix.LastLinkRefusal);
        Assert.Equal(dump, Dump(document));
        Assert.False(editor.History.CanUndo);
        Assert.False(prefix.History.CanUndo);
    }

    [Fact]
    public async Task LinksWorkInACellANoteAndAHeader()
    {
        using var folder = new TempFolder();
        using var file = DocxFile.Open(LinkFiles.Create(folder.File("notes.docx"), footnoteLink: true));
        var model = file.Model;
        var editor = EditorOf(model);
        var places = new List<(StoryRef Story, Paragraph Paragraph)>
        {
            LinkFiles.Place(model, "footnotes without rels"),
            LinkFiles.Place(model, "header"),
            LinkFiles.Place(model, "created endnotes"),
        };
        var cell = Doc(Cell(P(R("in a cell"))));
        var inCell = ModelWalk.Blocks(cell.Body.Blocks).OfType<Paragraph>().Single();
        Assert.NotNull(EditorOf(cell).InsertLink(Range(inCell, 0, 2), "in", Address(Web)));
        Assert.Equal("LINK(~in;) a cell;", Shape(inCell.Inlines));

        foreach (var (story, paragraph) in places)
        {
            var at = new TextPosition(story, paragraph, 0);
            var result = editor.InsertLink(new TextRange(at, at), "linked", Address(Web + "/" + story.Kind));
            Assert.NotNull(result);
            Assert.Equal(story, result.Changes.Single().Story);
            Assert.Equal(Web + "/" + story.Kind, editor.LinkAt(at with { Offset = 3 })!.Address);
        }

        var saved = folder.File("saved.docx");
        await file.SaveAsync(saved, Cancel);
        using var reopened = DocxFile.Open(saved);
        Assert.Equal(WithoutDeclarations(model), WithoutDeclarations(reopened.Model));
        foreach (var (story, _) in places)
        {
            Assert.Contains(LinkFiles.Relationships(saved, LinkFiles.PartOf(saved, story)), r => r.Target == Web + "/" + story.Kind);
        }
    }

    public static TheoryData<string> Operations() => new() { "wrap", "replace", "insert", "edit-text", "edit-address", "remove", "heading" };

    private static EditResult Apply(TextEditor editor, WordDocument model, string operation)
    {
        var linked = Para(model, 1);
        var plain = Para(model, 2);
        var heading = new LinkPlace(LinkPlaceKind.Heading, At(Para(model, 0), 0), null, "Chapter");
        return operation switch
        {
            "wrap" => editor.InsertLink(Range(plain, 0, 5), "plain", Address(Web))!,
            "replace" => editor.InsertLink(Range(plain, 2, 14), "other", Address(Web))!,
            "insert" => editor.InsertLink(Range(plain, 3, 3), "new", Address(Web))!,
            "edit-text" => editor.EditLink(At(linked, 3), "changed", new LinkDestination(null, new LinkPlace(LinkPlaceKind.Bookmark, null, "x", "x")))!,
            "edit-address" => editor.EditLink(At(linked, 3), "linked", Address(Web))!,
            "remove" => editor.RemoveLink(At(linked, 3))!,
            _ => editor.InsertLink(Range(plain, 0, 5), "plain", new LinkDestination(null, heading))!,
        };
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task OneUndoAndRedoPerOperation(string operation)
    {
        using var folder = new TempFolder();
        var path = folder.File("source.docx");
        DocxBuilder.WithStyles(
            path,
            Heading("Chapter") + P("<w:bookmarkStart w:id=\"0\" w:name=\"x\"/><w:bookmarkEnd w:id=\"0\"/>" + Link(R("linked", Styled), "x")) + P(R("plain words ") + R("and bold", "<w:b/>")) + P(R("last")),
            LayoutModel.StylesPart(HeadingStyleXml + LinkStyleXml));
        using var file = DocxFile.Open(path);
        var model = file.Model;
        var options = new LayoutOptions();
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, options);
        await layout.LayOutRestAsync(null, Cancel);
        var format = new FormattingSteps.RefreshableFormat(model);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p), format: format) { AcceptsAddress = Accepts };
        var original = Dump(model);
        await Bring(layout, editor.InsertText(Range(Para(model, 3), 0, 0), "A"), model, options, "typed");
        var typed = Dump(model);

        var result = Apply(editor, model, operation);
        await Bring(layout, result, model, options, operation);
        var made = Dump(model);
        Assert.NotEqual(typed, made);
        Assert.Equal(2, editor.History.UndoCount);
        (await SaveAndReopen(file, folder)).Dispose();

        await Bring(layout, editor.History.Undo()!, model, options, operation + " undo");
        Assert.Equal(typed, Dump(model));
        await Bring(layout, editor.History.Redo()!, model, options, operation + " redo");
        Assert.Equal(made, Dump(model));
        await Bring(layout, editor.History.Undo()!, model, options, operation + " undo again");
        await Bring(layout, editor.History.Undo()!, model, options, operation + " undo all");
        Assert.Equal(original, Dump(model));
    }

    // Brings a result into the layout as the session does and compares it with a full layout.
    private static async Task Bring(DocumentLayout layout, EditResult result, WordDocument model, LayoutOptions options, string label)
    {
        if (result.Style is not null)
        {
            layout.Restyle(2);
        }
        else
        {
            foreach (var change in result.ChangesInApplyOrder())
            {
                layout.ApplyEdit(change, 2);
            }
        }

        await layout.LayOutRestAsync(null, Cancel);
        LayoutOracle.AssertEqualToFull(layout, model, options, label);
    }
}
