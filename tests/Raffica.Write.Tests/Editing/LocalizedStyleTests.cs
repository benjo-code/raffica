using System.Text.RegularExpressions;
using System.Xml.Linq;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Support.GermanDocuments;

namespace Raffica.Write.Tests.Editing;

/// <summary>
/// The editor finds Word's built-in styles by their name, never by their id (<see cref="FieldStyles"/>, the one definition): a German Word file calls Heading 1 <c>berschrift1</c> and names it <c>heading 1</c>, and the
/// numbering switch, promote and demote, the notes and a new table must work on it as they do on an English file. A style the file lacks is still made with the English id and the canonical name.
/// </summary>
public sealed class LocalizedStyleTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private const string GermanNoteStyles =
        "<w:style w:type=\"character\" w:styleId=\"Funotenzeichen\"><w:name w:val=\"footnote reference\"/><w:rPr><w:vertAlign w:val=\"superscript\"/></w:rPr></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Funotentext\"><w:name w:val=\"footnote text\"/><w:basedOn w:val=\"Standard\"/></w:style>";

    private const string GermanTableStyles =
        "<w:style w:type=\"table\" w:default=\"1\" w:styleId=\"NormaleTabelle\"><w:name w:val=\"Normal Table\"/><w:tblPr/></w:style>"
        + "<w:style w:type=\"table\" w:styleId=\"Tabellenraster\"><w:name w:val=\"Table Grid\"/><w:basedOn w:val=\"NormaleTabelle\"/><w:tblPr><w:tblBorders><w:top w:val=\"single\" w:sz=\"4\"/></w:tblBorders></w:tblPr></w:style>";

    private static string GermanStyles(bool notes = false, bool tables = false) =>
        Standard() + Headings(numbered: false) + (notes ? GermanNoteStyles : string.Empty) + (tables ? GermanTableStyles : string.Empty);

    private static string EnglishStyles(bool notes = false, bool tables = false)
    {
        var text = "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>";
        for (var i = 1; i <= 3; i++)
        {
            text += $"<w:style w:type=\"paragraph\" w:styleId=\"Heading{i}\"><w:name w:val=\"heading {i}\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:outlineLvl w:val=\"{i - 1}\"/></w:pPr></w:style>";
        }

        if (notes)
        {
            text += "<w:style w:type=\"character\" w:styleId=\"FootnoteReference\"><w:name w:val=\"footnote reference\"/><w:rPr><w:vertAlign w:val=\"superscript\"/></w:rPr></w:style>"
                + "<w:style w:type=\"paragraph\" w:styleId=\"FootnoteText\"><w:name w:val=\"footnote text\"/><w:basedOn w:val=\"Normal\"/></w:style>";
        }

        if (tables)
        {
            text += "<w:style w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"><w:name w:val=\"Normal Table\"/><w:tblPr/></w:style>"
                + "<w:style w:type=\"table\" w:styleId=\"TableGrid\"><w:name w:val=\"Table Grid\"/><w:basedOn w:val=\"TableNormal\"/><w:tblPr><w:tblBorders><w:top w:val=\"single\" w:sz=\"4\"/></w:tblBorders></w:tblPr></w:style>";
        }

        return text;
    }

    private static string Para(string text, string? style) => Text(text, style);

    private static string GermanBody(bool headingsOnly = false) =>
        Para("Alpha", "berschrift1") + Para("Beta", "berschrift2") + Para("Gamma", "berschrift3") + (headingsOnly ? string.Empty : Para("Text", null));

    private static string EnglishBody() =>
        Para("Alpha", "Heading1") + Para("Beta", "Heading2") + Para("Gamma", "Heading3") + Para("Text", null);

    private static WordDocument EnglishDocument(string body, string styles) =>
        LayoutModel.Document(body, LayoutModel.StylesPart(styles), LayoutModel.NumberingPart(Numbering()));

    private static TextEditor EditorOf(WordDocument document) => new(document, (_, _) => ProjectionHost.Plain, format: new LayoutEffectiveFormat(document));

    private static Paragraph P(WordDocument document, int index) => (Paragraph)document.Body.Blocks[index];

    private static TextPosition At(WordDocument document, int block, int offset) => new(StoryRef.Body, P(document, block), offset);

    private static string?[] Styled(WordDocument document) => [.. document.Body.Blocks.OfType<Paragraph>().Select(p => p.Properties.StyleId)];

    private static string? LevelLink(AbstractNumbering definition, int level) =>
        definition.Levels.First(l => l.Level == level).KeptChildren.Where(k => k.Content.Element.Name == W + "pStyle").Select(k => (string?)k.Content.Element.Attribute(W + "val")).FirstOrDefault();

    [Fact]
    public void TheNumberingSwitchIsAvailableOnAGermanWordFile()
    {
        var document = Document(GermanBody(), styles: GermanStyles());
        var editor = EditorOf(document);
        Assert.Equal(HeadingNumberingState.Off, HeadingNumbering.StateOf(document));

        var result = editor.SetHeadingNumbering(true, At(document, 0, 0));

        Assert.NotNull(result);
        Assert.Equal(HeadingNumberingState.On, HeadingNumbering.StateOf(document));
        Assert.Equal(2, result.Style!.Companions.Count);
        var numId = document.Styles!.Find("berschrift1")!.ParagraphProperties.NumberingId!.Value;
        Assert.True(numId > 0);
        Assert.Equal(numId, document.Styles.Find("berschrift2")!.ParagraphProperties.NumberingId);
        Assert.Equal(numId, document.Styles.Find("berschrift3")!.ParagraphProperties.NumberingId);
        Assert.Null(document.Styles.Find("Heading1"));

        // A definition Write makes links the levels of the styles the file has, by their own ids.
        var instance = document.Numbering!.FindInstance(numId)!;
        var definition = document.Numbering.FindAbstract(instance.AbstractNumId!.Value)!;
        Assert.Equal("berschrift1", LevelLink(definition, 0));
        Assert.Equal("berschrift2", LevelLink(definition, 1));
        Assert.Equal("berschrift3", LevelLink(definition, 2));
        for (var level = 3; level < 9; level++)
        {
            Assert.Null(LevelLink(definition, level));
        }

        Assert.NotNull(editor.SetHeadingNumbering(false, At(document, 0, 0)));
        Assert.Equal(HeadingNumberingState.Off, HeadingNumbering.StateOf(document));
    }

    [Fact]
    public void AGermanFileWithoutItsFirstHeadingStyleHasNoNumberingSwitch()
    {
        var styles = Standard() + Style("berschrift2", "heading 2", "Standard", Level(1));
        var document = Document(Para("Beta", "berschrift2"), styles: styles);

        Assert.Equal(HeadingNumberingState.Unavailable, HeadingNumbering.StateOf(document));
        Assert.Null(EditorOf(document).SetHeadingNumbering(true, At(document, 0, 0)));
    }

    [Fact]
    public void AnEnglishIdOnACustomStyleIsNotAHeadingStyle()
    {
        // The id says Heading1, but the style is custom and is called something else: by name it is not Word's Heading 1.
        var styles = Standard() + "<w:style w:type=\"paragraph\" w:customStyle=\"1\" w:styleId=\"Heading1\"><w:name w:val=\"My chapter\"/><w:pPr/></w:style>";
        var document = Document(Para("A", "Heading1"), styles: styles);

        Assert.Equal(HeadingNumberingState.Unavailable, HeadingNumbering.StateOf(document));
    }

    [Fact]
    public void PromoteAndDemoteWorkOnGermanHeadingStyles()
    {
        var document = Document(GermanBody(), styles: GermanStyles());
        var editor = EditorOf(document);

        Assert.NotNull(editor.ShiftOutlineLevels(1, 2, -1));
        Assert.Equal(["berschrift1", "berschrift1", "berschrift2", null], Styled(document));

        Assert.NotNull(editor.ShiftOutlineLevels(1, 2, 1));
        Assert.Equal(["berschrift1", "berschrift2", "berschrift3", null], Styled(document));

        // Heading 4 is not in the file: the demotion is refused and nothing changes.
        var before = document.Edits.Revision;
        Assert.Null(editor.ShiftOutlineLevels(2, 2, 1));
        Assert.Equal(before, document.Edits.Revision);
        Assert.Equal(new OutlineShiftFacts(false, OutlineShiftReason.NotAHeadingStyle), editor.ReadOutlineShift(2, 2, 1));
        Assert.Equal(new OutlineShiftFacts(true, OutlineShiftReason.None), editor.ReadOutlineShift(0, 1, 1));
    }

    [Fact]
    public void PromoteAndDemoteWorkWithoutAFormatResolverToo()
    {
        var document = Document(GermanBody(), styles: GermanStyles());
        var editor = new TextEditor(document, (_, _) => ProjectionHost.Plain);

        Assert.NotNull(editor.ShiftOutlineLevels(1, 1, -1));
        Assert.Equal("berschrift1", P(document, 1).Properties.StyleId);
    }

    [Fact]
    public void OutlineMovesFindGermanHeadings()
    {
        var document = Document(Para("One", "berschrift1") + Para("one text", null) + Para("Two", "berschrift1") + Para("two text", null), styles: GermanStyles());
        var editor = EditorOf(document);

        // The chapter "Two" moves in front of "One"; the heading paragraphs are the same objects and the facts read the German headings as headings.
        var two = P(document, 2);
        Assert.NotNull(editor.MoveBlocks(2, 2, 0));
        Assert.Same(two, P(document, 0));
        Assert.Equal(new OutlineShiftFacts(true, OutlineShiftReason.None), editor.ReadOutlineShift(0, 1, 1));
        Assert.NotNull(editor.ShiftOutlineLevels(0, 1, 1));
        Assert.Equal(["berschrift2", null, "berschrift1", null], Styled(document));
    }

    [Fact]
    public void AFootnoteInAGermanFileUsesItsOwnNoteStyles()
    {
        var document = Document(Para("Hello world", null), styles: GermanStyles(notes: true));
        var count = document.Styles!.Styles.Count;

        var result = EditorOf(document).InsertNote(At(document, 0, 5), NoteType.Footnote);

        Assert.NotNull(result);
        Assert.Null(result.Style);
        Assert.Equal(count, document.Styles.Styles.Count);
        Assert.Null(document.Styles.Find("FootnoteText"));
        Assert.Null(document.Styles.Find("FootnoteReference"));
        var reference = P(document, 0).Inlines.OfType<Run>().Single(r => r.Content.OfType<FootnoteReference>().Any());
        Assert.Equal("Funotenzeichen", reference.Properties.StyleId);
        var note = document.Footnotes!.Find(1)!;
        var paragraph = (Paragraph)note.Content.Blocks[0];
        Assert.Equal("Funotentext", paragraph.Properties.StyleId);
        Assert.Equal("Funotenzeichen", paragraph.Inlines.OfType<Run>().First().Properties.StyleId);
    }

    [Fact]
    public void AnEndnoteInAFileWithOnlyFootnoteStylesMakesTheEndnoteStylesWithEnglishIds()
    {
        var document = Document(Para("Hello world", null), styles: GermanStyles(notes: true));

        var result = EditorOf(document).InsertNote(At(document, 0, 5), NoteType.Endnote);

        Assert.NotNull(result);
        Assert.NotNull(result.Style);
        var text = document.Styles!.Find("EndnoteText")!;
        Assert.Equal("endnote text", text.Name);
        Assert.Equal("Standard", text.BasedOn);
        Assert.Equal("endnote reference", document.Styles.Find("EndnoteReference")!.Name);
    }

    [Fact]
    public void ANoteStyleIdTakenByAnotherStyleIsNotReused()
    {
        // A custom style that uses the English id of a note style is not the built-in one: Write makes its own under a free id and the custom style stays as it is.
        var styles = GermanStyles() + "<w:style w:type=\"paragraph\" w:customStyle=\"1\" w:styleId=\"FootnoteText\"><w:name w:val=\"My notes\"/><w:pPr/></w:style>";
        var document = Document(Para("Hello world", null), styles: styles);

        Assert.NotNull(EditorOf(document).InsertNote(At(document, 0, 5), NoteType.Footnote));

        Assert.Equal("My notes", document.Styles!.Find("FootnoteText")!.Name);
        var paragraph = (Paragraph)document.Footnotes!.Find(1)!.Content.Blocks[0];
        Assert.Equal("FootnoteText1", paragraph.Properties.StyleId);
        Assert.Equal("footnote text", document.Styles.Find("FootnoteText1")!.Name);
    }

    [Fact]
    public void InsertTableUsesTheFilesTableGridStyle()
    {
        var document = Document(Para("Text", null), styles: GermanStyles(tables: true));
        var count = document.Styles!.Styles.Count;

        var result = EditorOf(document).InsertTable(At(document, 0, 4), 2, 2);

        Assert.NotNull(result);
        Assert.Null(result.Style);
        Assert.Equal(count, document.Styles.Styles.Count);
        Assert.Null(document.Styles.Find("TableGrid"));
        Assert.Equal("Tabellenraster", document.Body.Blocks.OfType<Table>().Single().Properties.StyleId);
    }

    [Fact]
    public void InsertTableInAFileWithoutTableGridMakesItWithTheEnglishIdBasedOnTheDefaultTableStyle()
    {
        var document = Document(Para("Text", null), styles: Standard() + GermanTableStyles.Split("<w:style w:type=\"table\" w:styleId=\"Tabellenraster\">")[0]);

        var result = EditorOf(document).InsertTable(At(document, 0, 4), 2, 2);

        Assert.NotNull(result);
        Assert.NotNull(result.Style);
        var made = document.Styles!.Find("TableGrid")!;
        Assert.Equal("Table Grid", made.Name);
        Assert.Equal("NormaleTabelle", made.BasedOn);
        Assert.Equal("TableGrid", document.Body.Blocks.OfType<Table>().Single().Properties.StyleId);
    }

    [Fact]
    public void AnEnglishAndAGermanFileGiveTheSameResults()
    {
        var german = Document(GermanBody(), styles: GermanStyles(notes: true, tables: true));
        var english = EnglishDocument(EnglishBody(), EnglishStyles(notes: true, tables: true));

        foreach (var document in new[] { german, english })
        {
            var editor = EditorOf(document);
            Assert.NotNull(editor.SetHeadingNumbering(true, At(document, 0, 0)));
            Assert.NotNull(editor.ShiftOutlineLevels(1, 2, -1));
            Assert.NotNull(editor.InsertNote(At(document, 3, 2), NoteType.Footnote));
            Assert.NotNull(editor.InsertTable(At(document, 3, 4), 2, 2));
        }

        // The visible result: per paragraph the text and the style's name, the numbering state, the notes and the table style's name, the number of styles.
        string NameOf(WordDocument document, string? id) => id is null ? "-" : document.Styles!.Find(id)!.Name!;
        string[] Describe(WordDocument document) =>
        [
            .. document.Body.Blocks.Select(b => b switch
            {
                Paragraph p => ParagraphProjection.Build(p, ProjectionHost.Plain).Text + "=" + NameOf(document, p.Properties.StyleId),
                Table t => "table=" + NameOf(document, t.Properties.StyleId),
                _ => b.GetType().Name,
            }),
            HeadingNumbering.StateOf(document).ToString(),
            "styles=" + document.Styles!.Styles.Count,
            "notes=" + document.Footnotes!.Notes.Count(n => n.Kind == NoteKind.Normal),
            "reference=" + NameOf(document, P(document, 3).Inlines.OfType<Run>().Single(r => r.Content.OfType<FootnoteReference>().Any()).Properties.StyleId),
            "notetext=" + NameOf(document, ((Paragraph)document.Footnotes.Find(1)!.Content.Blocks[0]).Properties.StyleId),
        ];

        Assert.Equal(Describe(english), Describe(german));
    }

    [Fact]
    public void TheHelpersAnswerByNameAndSayNothingForACustomStyle()
    {
        var document = Document(GermanBody(), styles: GermanStyles(notes: true, tables: true) + "<w:style w:type=\"paragraph\" w:customStyle=\"1\" w:styleId=\"Mine\"><w:name w:val=\"heading 4\"/></w:style>");
        var sheet = document.Styles;

        Assert.Equal("berschrift2", FieldStyles.HeadingStyleId(sheet, 2));
        Assert.Null(FieldStyles.HeadingStyleId(sheet, 4));
        Assert.Null(FieldStyles.HeadingStyleId(sheet, 0));
        Assert.Null(FieldStyles.HeadingStyleId(sheet, 10));
        Assert.Equal(("Funotentext", "Funotenzeichen"), FieldStyles.NoteStyleIds(sheet, NoteType.Footnote));
        Assert.Equal((null, null), FieldStyles.NoteStyleIds(sheet, NoteType.Endnote));
        Assert.Equal("Tabellenraster", FieldStyles.TableGridId(sheet));
        Assert.Null(FieldStyles.HeadingStyleId(null, 1));
        Assert.Null(FieldStyles.TableGridId(null));
    }

    [Fact]
    public void NoEditorCodeComparesABuiltInStyleId()
    {
        // One line at a time, like NoSourceFileChoosesPathCaseByWindowsCheck: a string literal that is the id of a built-in style the editor asks for (the names of the headings, the notes and the table grid).
        var banned = new Regex("\"(Heading[1-9]?|FootnoteText|FootnoteReference|EndnoteText|EndnoteReference|TableGrid)\"|\"Heading\"\\s*\\+|StartsWith\\(\"Heading");
        var allowed = new (string File, string LineContains)[]
        {
            // The ids of the styles Write makes when the file has none of that name (the canonical English ids, as the blank document has them).
            ("NoteOperations.cs", "private static readonly (string Reference, string Text) s_footnoteIds"),
            ("NoteOperations.cs", "private static readonly (string Reference, string Text) s_endnoteIds"),
            ("TableOperations.cs", "const string DefaultGridStyleId"),
            // Write's own heading list links the English ids; ListCatalog rewrites them to the ids of the file's styles.
            ("WriteListDefinitions.cs", "\"Heading\" + I(level + 1)"),
        };
        var offenders = new List<string>();
        var root = Path.Combine(Raffica.TestSupport.TestData.Root, "src", "Raffica.Write.Editing");
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var name = Path.GetFileName(path);
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal) || !banned.IsMatch(lines[i]))
                {
                    continue;
                }

                if (!allowed.Any(a => a.File == name && lines[i].Contains(a.LineContains, StringComparison.Ordinal)))
                {
                    offenders.Add(name + ":" + (i + 1));
                }
            }
        }

        Assert.Empty(offenders);
    }
}
