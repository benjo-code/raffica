using System.Globalization;
using System.Text;
using System.Text.Json;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Layout.PageTestKit;
using ExternalLink = Raffica.Core.Text.ExternalLink;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// Makes the files of the Word check for milestone 4.5c (<c>Docs/write-word-check.md</c>, section "Links, replace and breaks (milestone 4.5c)"): every link, replace and break command goes through the editor as the app calls
/// it, and <c>thesis-from-scratch.docx</c> is made with editor commands only on a blank document. Every file has a <c>&lt;name&gt;.expected.json</c> with what the saved file holds as Write reads it back: the pages of Write's
/// layout, the text of every paragraph of the body and of the notes (empty ones too, the breaks written as <c>{line}</c>, <c>{page}</c> and <c>{column}</c>, spaces and tabs at the ends trimmed, no note marks or pictures; a section break is not written), the distinct texts of the headers and footers with every number as <c>#</c>, and every link with its story, address, anchor and text as Word reports them. <c>pwsh tools/word-open-check.ps1 &lt;files&gt;</c> asks Word whether it
/// opens them without repair, <c>pwsh tools/word-links.ps1 &lt;files&gt;</c> whether Word reads the same links, text and page count and <c>pwsh tools/word-field-results.ps1</c> whether Word's own field update gives the same
/// results. The tests write nothing and skip unless the folder is named by <c>RAFFICA_WORD_CHECK_DIR</c>.
/// </summary>
public sealed class WordCheckLinkFilesTests
{
    private const string FolderVariable = "RAFFICA_WORD_CHECK_DIR";
    private const string Web = "https://example.org/page";
    private const string Hash = "https://example.org/page#section";
    private const string Mail = "mailto:someone@example.org?subject=A%20question";

    private const string Sentence = "The river runs past the old mill, and the water of the river is clear until the evening falls on the valley.";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Folder()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(folder), "Set RAFFICA_WORD_CHECK_DIR to a folder to make the Word-check files.");

        Directory.CreateDirectory(folder!);
        return folder!;
    }

    private static TextEditor EditorOf(DocxFile file) =>
        new(file.Model, (_, _) => ProjectionHost.Plain, format: new LayoutEffectiveFormat(file.Model))
        {
            AcceptsAddress = a => ExternalLink.TryParse(a, out _),
            FragmentCodec = new DocxFragmentCodec(),
        };

    private static TextRange Caret(TextPosition at) => new(at, at);

    private static string TextOf(Paragraph paragraph) => ParagraphProjection.Build(paragraph, ProjectionHost.Plain).Text;

    private static Paragraph Para(DocxFile file, string text) => ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().First(p => TextOf(p) == text);

    private static Paragraph Starting(DocxFile file, string text) => ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().First(p => TextOf(p).StartsWith(text, StringComparison.Ordinal));

    // A header made as the app makes one (Insert page number), with a line of text in front of the number.
    private static (StoryRef Story, Paragraph Line) Header(DocxFile file, TextEditor editor)
    {
        Did(editor.InsertPageNumber(new TextPosition(StoryRef.Body, file.Model.Body.Blocks.OfType<Paragraph>().First(), 0), PageNumberLook.Plain, HeaderFooterKind.Header, PageNumberAlign.Left, new PageNumberWords("Page", "of"), "1", "1"), "a header");
        var (id, part) = file.Model.HeadersFooters.Single();
        return (new StoryRef(StoryKind.HeaderFooter, id), part.Content.Blocks.OfType<Paragraph>().First());
    }

    private static TextPosition Start(DocxFile file, string text) => new(StoryRef.Body, Para(file, text), 0);

    private static TextPosition End(Paragraph paragraph) => new(StoryRef.Body, paragraph, TextOf(paragraph).Length);

    // The range of the first occurrence of a text in a paragraph.
    private static TextRange Words(StoryRef story, Paragraph paragraph, string words)
    {
        var at = TextOf(paragraph).IndexOf(words, StringComparison.Ordinal);
        Assert.True(at >= 0, "no such words");
        return new TextRange(new TextPosition(story, paragraph, at), new TextPosition(story, paragraph, at + words.Length));
    }

    private static TextRange Words(DocxFile file, string paragraph, string words) => Words(StoryRef.Body, Para(file, paragraph), words);

    private static EditResult Did(EditResult? result, string what)
    {
        Assert.True(result is not null, "the editor refused: " + what);
        return result!;
    }

    private static LinkDestination To(string address) => new(address, null);

    // A blank A4 document with one paragraph per line, a line of a style given that style.
    private static (DocxFile File, TextEditor Editor) Build(params (string? Style, string Text)[] lines)
    {
        var file = DocxFile.Open(BlankDocument.Create(PaperSize.A4));
        var editor = EditorOf(file);
        var first = file.Model.Body.Blocks.OfType<Paragraph>().First();
        Did(editor.InsertText(Caret(new TextPosition(StoryRef.Body, first, 0)), string.Join("\n", lines.Select(l => l.Text))), "typing the lines");
        Assert.Equal(lines.Length, file.Model.Body.Blocks.Count);
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Style is { } style)
            {
                var paragraph = (Paragraph)file.Model.Body.Blocks[i];
                editor.ApplyParagraphStyle(Caret(new TextPosition(StoryRef.Body, paragraph, 0)), style);
            }
        }

        return (file, editor);
    }

    private static IReadOnlyList<SearchHit> Find(TextEditor editor, string text, bool matchCase = true)
    {
        var run = editor.Search(new SearchQuery(text, matchCase), SearchScope.BodyAndNotes);
        while (!run.IsDone)
        {
            run.Step(50);
        }

        return run.Hits;
    }

    // The footnote of a new reference behind a paragraph, with a line typed into it.
    private static Paragraph Footnote(TextEditor editor, TextPosition at, string text)
    {
        var note = Did(editor.InsertNote(at, NoteType.Footnote), "a footnote").Caret;
        return Did(editor.InsertText(Caret(note), text), "typing into the footnote").Caret.Paragraph;
    }

    // The note story and the paragraph of the first footnote whose text holds the words.
    private static (StoryRef Story, Paragraph Paragraph) NoteWith(DocxFile file, string words)
    {
        var note = file.Model.Footnotes!.Notes.First(n => n.Kind == NoteKind.Normal && ModelWalk.Blocks(n.Content.Blocks).OfType<Paragraph>().Any(p => TextOf(p).Contains(words, StringComparison.Ordinal)));
        var paragraph = ModelWalk.Blocks(note.Content.Blocks).OfType<Paragraph>().First(p => TextOf(p).Contains(words, StringComparison.Ordinal));
        return (new StoryRef(StoryKind.Note, note.Id.ToString(CultureInfo.InvariantCulture)), paragraph);
    }

    // ---- what a saved file holds ----------------------------------------------------------------------------------------------------

    private static async Task SaveAsync(DocxFile file, string folder, string name, params string[] expectedFieldDifferences)
    {
        var path = Path.Combine(folder, name);
        await file.SaveAsync(path, Cancel);
        using var reopened = DocxFile.Open(path);
        var layout = Finish(DocumentLayout.Create(reopened.Model, ShippedFonts, new LayoutOptions()));
        var expected = ExpectedOf(reopened.Model, layout.LaidOutPages);
        await File.WriteAllTextAsync(Path.ChangeExtension(path, ".expected.json"), JsonSerializer.Serialize(expected, WordCheckLinkJson.Default.WordCheckExpected), new UTF8Encoding(false), Cancel);
        var skip = Path.ChangeExtension(path, ".skip.json");
        if (expectedFieldDifferences.Length > 0)
        {
            await File.WriteAllTextAsync(skip, JsonSerializer.Serialize(expectedFieldDifferences, WordCheckLinkJson.Default.StringArray), new UTF8Encoding(false), Cancel);
        }
        else if (File.Exists(skip))
        {
            File.Delete(skip);
        }
    }

    private static WordCheckExpected ExpectedOf(WordDocument document, int pages)
    {
        var links = new List<WordCheckLink>();
        var body = Texts(document, StoryRef.Body, document.Body.Blocks, "body", links);
        var notes = new List<string>();
        foreach (var (collection, story, prefix) in new[] { (document.Footnotes, "footnote", string.Empty), (document.Endnotes, "endnote", "endnote:") })
        {
            foreach (var note in collection?.Notes.Where(n => n.Kind == NoteKind.Normal) ?? [])
            {
                notes.AddRange(Texts(document, new StoryRef(StoryKind.Note, prefix + note.Id.ToString(CultureInfo.InvariantCulture)), note.Content.Blocks, story, links));
            }
        }

        var headers = new List<string>();
        foreach (var (id, part) in document.HeadersFooters)
        {
            headers.AddRange(Texts(document, new StoryRef(StoryKind.HeaderFooter, id), part.Content.Blocks, "headerfooter", links));
        }

        // A page number reads differently on every page, so the numbers of headers and footers are not compared; Word shows a part in every section that uses it, so each text counts once.
        var distinct = headers.Select(h => System.Text.RegularExpressions.Regex.Replace(h, "[0-9]+", "#")).Where(h => h.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return new WordCheckExpected(pages, [.. body], [.. notes], [.. distinct], [.. links]);
    }

    // The text of every paragraph as a reader sees it (stored field results, no instructions, no note marks or pictures), the breaks written out, and the links on the way.
    private static List<string> Texts(WordDocument document, StoryRef story, IEnumerable<Block> blocks, string name, List<WordCheckLink> links)
    {
        var texts = new List<string>();
        foreach (var paragraph in ModelWalk.Blocks(blocks).OfType<Paragraph>())
        {
            texts.Add(Shown(paragraph.Inlines));

            foreach (var link in ModelWalk.Inlines(paragraph.Inlines).OfType<Hyperlink>())
            {
                var target = link.RelationshipId is { } id ? document.Links.TargetOf(story, id) ?? string.Empty : string.Empty;
                var hash = target.IndexOf('#', StringComparison.Ordinal);
                var address = hash < 0 ? target : target[..hash];
                var anchor = hash < 0 ? link.Anchor ?? string.Empty : target[(hash + 1)..];
                links.Add(new WordCheckLink(name, address, anchor, Shown(link.Inlines)));
            }
        }

        return texts;
    }

    private static string Shown(IEnumerable<Inline> inlines)
    {
        var text = new StringBuilder();
        foreach (var run in ModelWalk.Inlines(inlines).OfType<Run>())
        {
            foreach (var content in run.Content)
            {
                text.Append(content switch
                {
                    TextContent t => t.Text,
                    TabContent => "\t",
                    BreakContent { Kind: Raffica.Write.Model.BreakKind.Page } => "{page}",
                    BreakContent { Kind: Raffica.Write.Model.BreakKind.Column } => "{column}",
                    BreakContent => "{line}",
                    _ => string.Empty,
                });
            }
        }

        return text.ToString().Trim(' ', '\t');
    }

    // ---- links ------------------------------------------------------------------------------------------------------------------

    private static (DocxFile File, TextEditor Editor) BodyLinks()
    {
        var (file, editor) = Build(
            ("Heading1", "Introduction"),
            (null, "Go to the example page now."),
            (null, "Read the section here."),
            (null, "Write to someone."),
            (null, "Bold and italic words are linked."),
            (null, "A marked phrase stands here."),
            (null, "See the heading and the phrase."),
            (null, "Type a link here: "),
            (null, "This link is edited."),
            (null, "This link is removed."),
            (null, "The end."));
        var bold = Para(file, "Bold and italic words are linked.");
        editor.ApplyCharacterChanges(Words(StoryRef.Body, bold, "Bold"), [new PropertyChange(System.Xml.Linq.XName.Get("b", XmlSnippets.W), new System.Xml.Linq.XElement(System.Xml.Linq.XName.Get("b", XmlSnippets.W)))]);
        editor.ApplyCharacterChanges(Words(StoryRef.Body, bold, "italic"), [new PropertyChange(System.Xml.Linq.XName.Get("i", XmlSnippets.W), new System.Xml.Linq.XElement(System.Xml.Linq.XName.Get("i", XmlSnippets.W)))]);
        var phrase = Para(file, "A marked phrase stands here.");
        Did(editor.AddBookmark(Words(StoryRef.Body, phrase, "marked phrase"), "Phrase"), "a bookmark");

        Did(editor.InsertLink(Words(file, "Go to the example page now.", "example page"), "example page", To(Web)), "a web link");
        Did(editor.InsertLink(Words(file, "Read the section here.", "the section"), "the section", To(Hash)), "a # link");
        Did(editor.InsertLink(Words(file, "Write to someone.", "someone"), "someone", To(Mail)), "a mail link");
        Did(editor.InsertLink(Words(file, "Bold and italic words are linked.", "Bold and italic words"), "Bold and italic words", To(Web)), "a link over formatted words");
        var places = editor.LinkPlaces(AppFieldHost.Of(file.Model));
        var heading = places.First(p => p.Kind == LinkPlaceKind.Heading);
        Did(editor.InsertLink(Words(file, "See the heading and the phrase.", "heading"), "heading", new LinkDestination(null, heading)), "a heading link");
        var bookmark = editor.LinkPlaces(AppFieldHost.Of(file.Model)).First(p => p.Kind == LinkPlaceKind.Bookmark);
        Did(editor.InsertLink(Words(file, "See the heading and the phrase.", "the phrase"), "the phrase", new LinkDestination(null, bookmark)), "a bookmark link");
        Did(editor.InsertLink(Caret(End(Para(file, "Type a link here: "))), "typed link text", To(Web)), "a link at a caret");
        var edited = Did(editor.InsertLink(Words(file, "This link is edited.", "link"), "link", To(Web)), "a link to edit");
        Did(editor.EditLink(edited.Caret, "changed link", To("https://example.org/other#part")), "editing a link");
        var removed = Did(editor.InsertLink(Words(file, "This link is removed.", "link"), "link", To("https://example.org/gone")), "a link to remove");
        Did(editor.RemoveLink(removed.Caret), "removing a link");
        return (file, editor);
    }

    [Fact]
    public async Task LinksInTheBodyAreSavedForWord()
    {
        var folder = Folder();
        var (file, _) = BodyLinks();
        using var opened = file;
        await SaveAsync(file, folder, "links-body.docx");
    }

    [Fact]
    public async Task LinksUndoneAndRedoneAreSavedForWord()
    {
        var folder = Folder();
        var (file, editor) = BodyLinks();
        using var opened = file;
        var steps = editor.History.UndoCount;
        for (var i = 0; i < steps; i++)
        {
            Assert.NotNull(editor.History.Undo());
        }

        for (var i = 0; i < steps; i++)
        {
            Assert.NotNull(editor.History.Redo());
        }

        await SaveAsync(file, folder, "links-undone-redone.docx");
    }

    [Fact]
    public async Task LinksUndoneAreSavedForWord()
    {
        var folder = Folder();
        var (file, editor) = BodyLinks();
        using var opened = file;

        // The last two operations (the removed link) and the edit are taken back: the file holds both links again as before.
        for (var i = 0; i < 3; i++)
        {
            Assert.NotNull(editor.History.Undo());
        }

        await SaveAsync(file, folder, "links-undone.docx");
    }

    [Fact]
    public async Task LinksInACellANoteAndAHeaderAreSavedForWord()
    {
        var folder = Folder();
        var (file, editor) = Build((null, "A sentence with a footnote."), (null, "Cell text goes here."), (null, "The end."));
        using var opened = file;
        Did(editor.InsertTable(Start(file, "Cell text goes here."), 2, 1), "a table");
        var cell = ModelWalk.Blocks(file.Model.Body.Blocks.OfType<Table>().First() is { } t ? [t] : []).OfType<Paragraph>().First();
        var typed = Did(editor.InsertText(Caret(new TextPosition(StoryRef.Body, cell, 0)), "A cell link."), "typing into the cell");
        Did(editor.InsertLink(Words(StoryRef.Body, typed.Caret.Paragraph, "cell link"), "cell link", To(Web)), "a link in a cell");

        Footnote(editor, End(Para(file, "A sentence with a footnote.")), "Source: the archive.");
        var (note, paragraph) = NoteWith(file, "the archive");
        Did(editor.InsertLink(Words(note, paragraph, "the archive"), "the archive", To(Hash)), "a link in a footnote");

        var (header, line) = Header(file, editor);
        var written = Did(editor.InsertText(Caret(new TextPosition(header, line, 0)), "Visit the site now "), "typing into the header");
        Did(editor.InsertLink(Words(header, written.Caret.Paragraph, "the site"), "the site", To("https://example.org/header")), "a link in a header");

        await SaveAsync(file, folder, "links-cell-note-header.docx");
    }

    [Fact]
    public async Task LinksPastedIntoOtherStoriesAreSavedForWord()
    {
        var folder = Folder();
        var (file, editor) = Build((null, "Go to the example page now."), (null, "A sentence with a footnote."), (null, "The end."));
        using var opened = file;
        Did(editor.InsertLink(Words(file, "Go to the example page now.", "example page"), "example page", To(Web)), "a web link");
        Footnote(editor, End(Para(file, "A sentence with a footnote.")), "Pasted here: ");
        var copied = editor.Copy(Words(file, "Go to the example page now.", "the example page now"));
        var (note, paragraph) = NoteWith(file, "Pasted here");
        editor.Paste(Caret(new TextPosition(note, paragraph, TextOf(paragraph).Length)), copied, _ => true);
        Assert.Equal(0, editor.LastPasteDroppedLinks);

        var (header, line) = Header(file, editor);
        editor.Paste(Caret(new TextPosition(header, line, 0)), copied, _ => true);
        Assert.Equal(0, editor.LastPasteDroppedLinks);

        await SaveAsync(file, folder, "links-pasted.docx");
    }

    // Controls of every kind a link can be pasted into, and the paragraphs to copy from: one with a link in the body, one in a footnote.
    private const string TextControl = "<w:text/>";
    private const string DateControl = "<w:date w:fullDate=\"2026-11-30T00:00:00Z\"><w:dateFormat w:val=\"dd.MM.yyyy\"/><w:lid w:val=\"de-DE\"/></w:date>";
    private const string DropDownControl = "<w:dropDownList><w:listItem w:displayText=\"inside words\" w:value=\"inside words\"/></w:dropDownList>";
    private const string ComboControl = "<w:comboBox><w:listItem w:displayText=\"inside words\" w:value=\"inside words\"/></w:comboBox>";

    private static DocxFile WithControls(string sdtPr, bool block)
    {
        const string source = "<w:p><w:r><w:t>Copy from here.</w:t></w:r></w:p>";
        var control = block
            ? $"<w:sdt><w:sdtPr>{sdtPr}</w:sdtPr><w:sdtContent><w:p><w:r><w:t>inside words</w:t></w:r></w:p></w:sdtContent></w:sdt>"
            : $"<w:p><w:r><w:t xml:space=\"preserve\">Start </w:t></w:r><w:sdt><w:sdtPr>{sdtPr}</w:sdtPr><w:sdtContent><w:r><w:t>inside words</w:t></w:r></w:sdtContent></w:sdt><w:r><w:t xml:space=\"preserve\"> end.</w:t></w:r></w:p>";
        using var folder = new TempFolder();
        var path = folder.File("controls.docx");
        DocxBuilder.WithStylesAndNumbering(
            path,
            source + control + "<w:p><w:r><w:t>The end.</w:t></w:r></w:p>",
            "<w:styles xmlns:w=\"" + XmlSnippets.W + "\"><w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style></w:styles>",
            "<w:numbering xmlns:w=\"" + XmlSnippets.W + "\"/>");
        return DocxFile.Open(File.ReadAllBytes(path));
    }

    public static TheoryData<string, string, bool, bool> PastesIntoControls()
    {
        var data = new TheoryData<string, string, bool, bool>();
        foreach (var (name, sdtPr) in new[] { ("text", TextControl), ("date", DateControl), ("dropdown", DropDownControl), ("combo", ComboControl), ("rich", string.Empty) })
        {
            foreach (var otherStory in new[] { false, true })
            {
                data.Add(name, sdtPr, false, otherStory);
                data.Add(name, sdtPr, true, otherStory);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PastesIntoControls))]
    public async Task ALinkPastedIntoAContentControlIsSavedForWord(string name, string sdtPr, bool block, bool otherStory)
    {
        var folder = Folder();
        using var file = WithControls(sdtPr, block);
        var editor = EditorOf(file);
        Did(editor.InsertLink(Words(file, "Copy from here.", "here"), "here", To(Web)), "a web link");
        ClipboardContent copied;
        if (otherStory)
        {
            Footnote(editor, End(Para(file, "The end.")), "A footnote link.");
            var (note, paragraph) = NoteWith(file, "footnote link");
            Did(editor.InsertLink(Words(note, paragraph, "footnote link"), "footnote link", To(Hash)), "a link in the footnote");
            (note, paragraph) = NoteWith(file, "footnote link");
            copied = editor.Copy(Words(note, paragraph, "footnote link"));
        }
        else
        {
            copied = editor.Copy(Words(file, "Copy from here.", "here"));
        }

        var inside = ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().First(p => TextOf(p).Contains("inside words", StringComparison.Ordinal));
        var at = TextOf(inside).IndexOf("words", StringComparison.Ordinal);
        editor.Paste(Caret(new TextPosition(StoryRef.Body, inside, at)), copied, _ => true);

        await SaveAsync(file, folder, $"paste-link-{name}-{(block ? "block" : "inline")}-{(otherStory ? "note" : "body")}.docx");
    }

    // ---- replace ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ReplaceAllOverStoriesIsSavedForWord()
    {
        var folder = Folder();
        var (file, editor) = Build(
            ("Heading1", "The river"),
            (null, "A sentence about the river with a footnote."),
            (null, "A linked river report."),
            (null, "A marked river bank."),
            (null, "Values of the river:"),
            (null, "The end of the river."));
        using var opened = file;
        Footnote(editor, End(Para(file, "A sentence about the river with a footnote.")), "A note about the river.");
        Did(editor.InsertNote(End(Para(file, "The end of the river.")), NoteType.Endnote), "an endnote");
        var end = file.Model.Endnotes!.Notes.First(n => n.Kind == NoteKind.Normal);
        var endStory = new StoryRef(StoryKind.Note, "endnote:" + end.Id.ToString(CultureInfo.InvariantCulture));
        var endParagraph = end.Content.Blocks.OfType<Paragraph>().First();
        Did(editor.InsertText(Caret(End(endParagraph) with { Story = endStory }), "An endnote about the river."), "typing into the endnote");
        Did(editor.InsertLink(Words(file, "A linked river report.", "river report"), "river report", To(Web)), "a link around the hit");
        Did(editor.AddBookmark(Words(file, "A marked river bank.", "river"), "Bank"), "a bookmark on the hit");
        Did(editor.InsertTable(new TextPosition(StoryRef.Body, Starting(file, "The end of the river."), 0), 1, 1), "a table");
        var cell = ModelWalk.Blocks(file.Model.Body.Blocks.OfType<Table>().ToList()).OfType<Paragraph>().First();
        Did(editor.InsertText(Caret(new TextPosition(StoryRef.Body, cell, 0)), "The river in a cell."), "typing into the cell");

        var result = editor.ReplaceAll(Find(editor, "river"), "wide\tstream");
        Assert.Equal(0, result.Skipped);
        Assert.NotNull(editor.History.Undo());
        Assert.NotNull(editor.History.Redo());

        await SaveAsync(file, folder, "replace-all.docx");
    }

    public static TheoryData<string> Emptied() => new() { "link", "bookmark", "text-inline", "date-inline", "dropdown-inline", "combo-inline", "rich-inline", "text-block", "date-block", "dropdown-block", "combo-block", "rich-block" };

    [Theory]
    [MemberData(nameof(Emptied))]
    public async Task AnEmptyReplacementIsSavedForWord(string name)
    {
        var folder = Folder();
        DocxFile file;
        TextEditor editor;
        string find;
        if (name is "link" or "bookmark")
        {
            (file, editor) = Build((null, "Go to the example page now."), (null, "The end."));
            find = "example page";
            if (name == "link")
            {
                Did(editor.InsertLink(Words(file, "Go to the example page now.", find), find, To(Web)), "a web link");
            }
            else
            {
                Did(editor.AddBookmark(Words(file, "Go to the example page now.", find), "Page"), "a bookmark");
            }
        }
        else
        {
            var kind = name[..name.IndexOf('-', StringComparison.Ordinal)] switch { "text" => TextControl, "date" => DateControl, "dropdown" => DropDownControl, "combo" => ComboControl, _ => string.Empty };
            file = WithControls(kind, name.EndsWith("-block", StringComparison.Ordinal));
            editor = EditorOf(file);
            find = "inside words";
        }

        using var opened = file;
        var result = editor.ReplaceAll(Find(editor, find), string.Empty);
        Assert.Equal((1, 0), (result.Replaced, result.Skipped));

        // Word reads an empty hyperlink (the shape it leaves itself) as a field whose update writes the address as its text, in a file it made too.
        await SaveAsync(file, folder, $"replace-empty-{name}.docx", name == "link" ? ["HYPERLINK \"" + Web + "\""] : []);
    }

    // ---- breaks -------------------------------------------------------------------------------------------------------------------

    public static TheoryData<string> PageBreaks() => new()
    {
        "page-break-middle", "page-break-start", "page-break-end", "page-break-document-end", "page-break-heading-end", "page-break-heading-middle", "page-break-heading-start",
        "page-break-empty", "page-break-list-end", "page-break-list-middle", "page-break-list-start", "page-break-selection", "page-break-ribbon",
    };

    // The case's document before the break, with Word's compatibility setting (the fixtures' package has none, which Word reads as an older mode).
    private static (DocxFile File, TextRange At) Before(string name)
    {
        var source = name is "page-break-selection" or "page-break-ribbon" ? "page-break-middle" : name;
        var before = WordBreakFixtures.Load(source, "before");
        var file = WordBreakFixtures.Open(before);
        var at = name == "page-break-selection"
            ? new TextRange(WordBreakFixtures.At(file.Model, 2, 6), WordBreakFixtures.At(file.Model, 2, 12))
            : Caret(WordBreakFixtures.At(file.Model, before.CaretParagraph, before.CaretOffset));
        return (file, at);
    }

    [Theory]
    [MemberData(nameof(PageBreaks))]
    public async Task APageBreakIsSavedForWord(string name)
    {
        var folder = Folder();
        var (file, selection) = Before(name);
        using var opened = file;
        var editor = EditorOf(file);
        Did(editor.InsertPageBreak(selection), "a page break");
        await SaveAsync(file, folder, $"break-{name}.docx");

        // The same with typing right behind the break.
        var (typedFile, third) = Before(name);
        using var typedOpen = typedFile;
        var typist = EditorOf(typedFile);
        var made = Did(typist.InsertPageBreak(third), "a page break");
        Did(typist.InsertText(Caret(made.Caret), "typed"), "typing");
        await SaveAsync(typedFile, folder, $"break-{name}-type.docx");

        // The same with Enter and typing behind the break.
        var (second, again) = Before(name);
        using var reopened = second;
        var other = EditorOf(second);
        var broken = Did(other.InsertPageBreak(again), "a page break");
        var split = other.SplitParagraph(Caret(broken.Caret));
        Did(other.InsertText(Caret(split.Caret), "typed"), "typing");
        Assert.NotNull(other.History.Undo());
        Assert.NotNull(other.History.Redo());
        await SaveAsync(second, folder, $"break-{name}-enter.docx");
    }

    [Fact]
    public async Task BackspaceBehindAPageBreakIsSavedForWord()
    {
        var folder = Folder();
        var (file, selection) = Before("page-break-middle");
        using var opened = file;
        var editor = EditorOf(file);
        var broken = Did(editor.InsertPageBreak(selection), "a page break");
        var first = Did(editor.Backspace(broken.Caret, DeleteUnit.Cluster), "Backspace");
        await SaveAsync(file, folder, "break-page-break-backspace-1.docx");
        Did(editor.Backspace(first.Caret, DeleteUnit.Cluster), "the second Backspace");
        await SaveAsync(file, folder, "break-page-break-backspace-2.docx");
    }

    // A paragraph that ends in a break of its own (Word's inline break), then Enter behind it, in front of it and at the start of the next paragraph.
    [Theory]
    [InlineData("trailing-break-enter-after")]
    [InlineData("trailing-break-enter-before")]
    [InlineData("trailing-break-enter-next")]
    public async Task EnterAroundATrailingBreakIsSavedForWord(string name)
    {
        var folder = Folder();
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load(name, "inline-break"));
        var editor = EditorOf(file);
        var caret = WordBreakFixtures.Load(name, "caret");
        Assert.NotEmpty(editor.SplitParagraph(Caret(WordBreakFixtures.At(file.Model, caret.CaretParagraph, caret.CaretOffset))).Changes);
        await SaveAsync(file, folder, $"break-{name}.docx");
    }

    // The file the check of 4.4b found with a blank page in Write: a paragraph that ends in a page break, then a section split behind it.
    [Fact]
    public async Task ASplitBehindAParagraphThatEndsInAPageBreakIsSavedForWord()
    {
        var folder = Folder();
        using var source = new TempFolder();
        var path = source.File("source.docx");
        static string Line(string text) => $"<w:p><w:r><w:t>{text}</w:t></w:r></w:p>";
        DocxBuilder.WithBody(
            path,
            string.Concat(Enumerable.Range(1, 8).Select(i => Line(string.Create(CultureInfo.InvariantCulture, $"Before the break {i}."))))
            + "<w:p><w:r><w:t>Last line of the page.</w:t></w:r><w:r><w:br w:type=\"page\"/></w:r></w:p>"
            + string.Concat(Enumerable.Range(1, 8).Select(i => Line(string.Create(CultureInfo.InvariantCulture, $"After the break {i}.")))));
        using var file = DocxFile.Open(path);
        var editor = EditorOf(file);
        Did(editor.NumberPagesFrom(new TextPosition(StoryRef.Body, (Paragraph)file.Model.Body.Blocks[9], 0), new PageNumbering(1, PageNumberFormat.Arabic, string.Empty)), "a new section behind the break");
        await SaveAsync(file, folder, "break-trailing-page-break-split.docx");
    }

    [Theory]
    [InlineData("line-break-start", 0, 0)]
    [InlineData("line-break-middle", 12, 12)]
    [InlineData("line-break-end", 26, 26)]
    [InlineData("line-break-selection", 6, 12)]
    public async Task ALineBreakIsSavedForWord(string name, int from, int to)
    {
        var folder = Folder();
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load("page-break-middle", "before"));
        var editor = EditorOf(file);
        var selection = new TextRange(WordBreakFixtures.At(file.Model, 2, from), WordBreakFixtures.At(file.Model, 2, to));
        var result = Did(editor.InsertLineBreak(selection), "a line break");
        await SaveAsync(file, folder, $"break-{name}.docx");
        var typed = Did(editor.InsertText(Caret(result.Caret), "typed"), "typing");
        await SaveAsync(file, folder, $"break-{name}-type.docx");

        // Enter behind the typed text, and typing in the new paragraph.
        var split = editor.SplitParagraph(Caret(typed.Caret));
        Did(editor.InsertText(Caret(split.Caret), "more"), "typing behind Enter");
        await SaveAsync(file, folder, $"break-{name}-enter.docx");
    }

    [Theory]
    [InlineData("rich-inline", "", false, false)]
    [InlineData("multiline-inline", "<w:text w:multiLine=\"1\"/>", false, false)]
    [InlineData("multiline-block", "<w:text w:multiLine=\"1\"/>", true, false)]
    [InlineData("rich-block", "", true, false)]
    [InlineData("rich-block-page", "", true, true)]
    public async Task ABreakInAContentControlIsSavedForWord(string name, string sdtPr, bool block, bool page)
    {
        var folder = Folder();
        using var file = WithControls(sdtPr, block);
        var editor = EditorOf(file);
        var inside = ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().First(p => TextOf(p).Contains("inside words", StringComparison.Ordinal));
        var at = Caret(new TextPosition(StoryRef.Body, inside, TextOf(inside).IndexOf("words", StringComparison.Ordinal)));
        Did(page ? editor.InsertPageBreak(at) : editor.InsertLineBreak(at), "a break in a control");
        await SaveAsync(file, folder, $"break-control-{name}.docx");
    }

    [Fact]
    public async Task APageBreakBeforeANewSectionIsSavedForWord()
    {
        var folder = Folder();
        var (file, editor) = Build((null, "Last line of the page."), (null, "The next section starts here."), (null, "The end."));
        using var opened = file;
        var broken = Did(editor.InsertPageBreak(Caret(End(Para(file, "Last line of the page.")))), "a page break");
        Assert.NotNull(broken.Caret.Paragraph);
        Did(editor.NumberPagesFrom(Start(file, "The next section starts here."), new PageNumbering(1, PageNumberFormat.Arabic, string.Empty)), "a new section");
        await SaveAsync(file, folder, "break-then-section.docx");
    }

    // ---- the thesis ---------------------------------------------------------------------------------------------------------------

    private static IEnumerable<(string? Style, string Text)> Filler(string name, int count) =>
        Enumerable.Range(1, count).Select(n => ((string?)null, string.Create(CultureInfo.InvariantCulture, $"{name} {n}. {Sentence}")));

    [Fact]
    public async Task AThesisFromScratchIsSavedForWord()
    {
        var folder = Folder();
        var lines = new List<(string? Style, string Text)>
        {
            ("Title", "The Quiet Rivers"),
            (null, "A thesis written from scratch"),
            (null, "Sam Example, winter term"),
            (null, "Contents"),
            ("Heading1", "Introduction"),
        };
        lines.AddRange(Filler("Opening", 4));
        lines.Add((null, "The river authority publishes the data."));
        lines.Add(("Heading2", "Why the river matters"));
        lines.AddRange(Filler("Reason", 4));
        lines.Add((null, "A claim that carries a footnote."));
        lines.Add(("Heading1", "Method"));
        lines.AddRange(Filler("Method", 3));
        lines.Add((null, "A picture of the river."));
        lines.Add((null, "The site of the river:"));
        lines.Add((null, "The values are listed above."));
        lines.Add(("Heading2", "Measurements"));
        lines.AddRange(Filler("Measurement", 3));
        lines.Add(("Heading1", "Results"));
        lines.Add((null, "The figure is "));
        lines.Add((null, "The table is "));
        lines.Add((null, "The reason stands in section "));
        lines.Add((null, "More about the data is in the introduction."));
        lines.AddRange(Filler("Result", 3));
        lines.Add((null, "The end."));

        var (file, editor) = Build([.. lines]);
        using var opened = file;
        var heading = file.Model.Body.Blocks.OfType<Paragraph>().First(p => p.Properties.StyleId == "Heading1");
        Did(editor.SetHeadingNumbering(true, new TextPosition(StoryRef.Body, heading, 0)), "numbering the headings");

        // A picture with a caption and a table with a caption.
        var picture = Para(file, "A picture of the river.");
        Did(editor.InsertPicture(End(picture), TestPictures.Png(240, 140), "A river bend"), "a picture");
        var host = AppFieldHost.Of(file.Model);
        var pictureEnd = End(ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().First(p => TextOf(p).StartsWith("A picture of the river.", StringComparison.Ordinal)));
        Did(editor.InsertCaption(pictureEnd, "Figure", ": The bend of the river", CaptionPlace.Below, false, "Figure", host), "a figure caption");
        Did(editor.InsertTable(Start(file, "The values are listed above."), 3, 3), "a table");
        var tableAt = Enumerable.Range(0, file.Model.Body.Blocks.Count).First(i => file.Model.Body.Blocks[i] is Table);
        var table = new TableRef(StoryRef.Body, tableAt);
        string[] cells = ["Station", "Depth", "Flow", "Mill", "2 m", "slow", "Bridge", "3 m", "fast"];
        for (var r = 0; r < 3; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                var cell = TableGridMap.Of((Table)table.Find(file.Model.Body.Blocks)!).At(r, c)!.Cell.Blocks.OfType<Paragraph>().First();
                Did(editor.InsertText(Caret(new TextPosition(StoryRef.Body, cell, 0)), cells[(r * 3) + c]), "typing into the table");
            }
        }

        Did(editor.InsertCaption(table, "Table", ": Values of the river", CaptionPlace.Above, false, "Table", AppFieldHost.Of(file.Model)), "a table caption");

        // Footnotes.
        Footnote(editor, End(Para(file, "A claim that carries a footnote.")), "The claim follows an older study of the river.");
        Footnote(editor, End(Para(file, "The site of the river:")), "The site is described in the appendix of the study.");

        // Links: the web and a heading.
        Did(editor.InsertLink(Words(file, "The river authority publishes the data.", "river authority"), "river authority", To("https://example.org/rivers")), "a web link");
        var introduction = editor.LinkPlaces(AppFieldHost.Of(file.Model)).First(p => p.Kind == LinkPlaceKind.Heading);
        Did(editor.InsertLink(Words(file, "More about the data is in the introduction.", "the introduction"), "the introduction", new LinkDestination(null, introduction)), "a heading link");

        // The table of contents and the cross-references.
        Did(editor.InsertToc(End(Para(file, "Contents")), new TocOptions(1, 2, true, true, TocLeader.Dots, null), AppFieldHost.Of(file.Model)), "a table of contents");
        foreach (var (text, kind, refKind, pick) in new[]
        {
            ("The figure is ", CrossRefTargetKind.Caption, CrossRefKind.LabelAndNumber, "Figure"),
            ("The table is ", CrossRefTargetKind.Caption, CrossRefKind.LabelAndNumber, "Table"),
            ("The reason stands in section ", CrossRefTargetKind.Heading, CrossRefKind.NumberOnly, "Why the river matters"),
        })
        {
            var current = AppFieldHost.Of(file.Model);
            var target = CrossReferences.Targets(file.Model, current, kind).First(t => t.Display.Contains(pick, StringComparison.Ordinal));
            Did(editor.InsertCrossReference(End(Para(file, text)), target, refKind, current), "a cross-reference");
        }

        // Page breaks: after the title page and in front of every chapter.
        Did(editor.InsertPageBreak(Caret(End(Para(file, "Sam Example, winter term")))), "a page break after the title page");
        foreach (var chapter in new[] { "Introduction", "Method", "Results" })
        {
            var at = ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().Last(p => p.Properties.StyleId == "Heading1" && TextOf(p).Contains(chapter, StringComparison.Ordinal));
            Did(editor.InsertPageBreak(Caret(new TextPosition(StoryRef.Body, at, 0))), "a page break before " + chapter);
        }

        // Page numbers in the footer, counted from the first chapter.
        Did(editor.InsertPageNumber(Start(file, "A thesis written from scratch"), PageNumberLook.Plain, HeaderFooterKind.Footer, PageNumberAlign.Center, new PageNumberWords("Page", "of"), "1", "1"), "page numbers");
        var first = ModelWalk.Blocks(file.Model.Body.Blocks).OfType<Paragraph>().Last(p => p.Properties.StyleId == "Heading1" && TextOf(p).Contains("Introduction", StringComparison.Ordinal));
        Did(editor.NumberPagesFrom(new TextPosition(StoryRef.Body, first, 0), new PageNumbering(1, PageNumberFormat.Arabic, string.Empty)), "page numbers from the first chapter");
        Settle(file, editor);

        // One replace all, over the body, a heading, the captions, the link and the footnotes; the entries and references stay for the refresh.
        var result = editor.ReplaceAll(Find(editor, "river"), "stream");
        Assert.True(result.Replaced > 20, "too few hits replaced");
        Assert.True(result.Skipped > 0, "the table of contents should have been skipped");
        Settle(file, editor);

        await SaveAsync(file, folder, "thesis-from-scratch.docx");
    }

    // The refresh as the app runs it before a save: passes over a fresh complete layout until the results are settled, a structural change attached to the history.
    private static void Settle(DocxFile file, TextEditor editor)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            var result = editor.RefreshFields(AppFieldHost.Of(file.Model), RefreshScope.WithPages);
            if (result.Structural is { } record)
            {
                editor.History.AttachDerived(record);
            }

            if (result.Settled)
            {
                return;
            }
        }

        Assert.Fail("the field results did not settle in three passes");
    }
}

/// <summary>What Word should read in a file of the 4.5c check (<c>tools/word-links.ps1</c>).</summary>
internal sealed record WordCheckExpected(int Pages, string[] Body, string[] Notes, string[] Headers, WordCheckLink[] Links);

/// <summary>A link as Word reports it: the story ("body", "footnote", "endnote" or "headerfooter"), the address, the sub-address and the text.</summary>
internal sealed record WordCheckLink(string Story, string Address, string Anchor, string Text);

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(WordCheckExpected))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
internal sealed partial class WordCheckLinkJson : System.Text.Json.Serialization.JsonSerializerContext;
