using System.Xml.Linq;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Editing;

public sealed class LanguageFormattingTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static (WordDocument Document, TextEditor Editor, LayoutEffectiveFormat Format) Setup(string body, string defaults = "")
    {
        var part = LayoutModel.StylesPart(
            defaults
            + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>"
            + "<w:style w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"><w:tblPr/></w:style>");
        var document = LayoutModel.Document(body, part);
        var format = new LayoutEffectiveFormat(document);
        return (document, new TextEditor(document, (_, _) => ProjectionHost.Plain, format: format), format);
    }

    private static string Run(string text, string props = "") =>
        $"<w:r>{(props.Length == 0 ? string.Empty : $"<w:rPr>{props}</w:rPr>")}<w:t>{text}</w:t></w:r>";

    private static Paragraph P(WordDocument document, int index = 0) => (Paragraph)document.Body.Blocks[index];

    private static TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);

    private static TextRange Sel(Paragraph paragraph, int start, int end) => new(At(paragraph, start), At(paragraph, end));

    private static string Dump(Paragraph paragraph) => string.Concat(paragraph.Inlines.OfType<Run>().Select(r =>
        "[" + string.Join(",", r.Properties.Children.Select(c => c.Name.LocalName + (c.HasAttributes ? "(" + string.Join(" ", c.Attributes().Select(a => a.Name.LocalName + "=" + a.Value)) + ")" : string.Empty)))
        + "|" + string.Concat(r.Content.OfType<TextContent>().Select(t => t.Text)) + "]"));

    private static XElement Lang(Run run) => run.Properties.Get(W + "lang")!;

    [Fact]
    public void SetLanguageWritesOnlyTheValAttribute()
    {
        var (doc, editor, _) = Setup("<w:p>" + Run("abcd", "<w:b/><w:lang w:val=\"en-US\" w:eastAsia=\"ja-JP\" w:bidi=\"ar-SA\"/>") + "</w:p><w:p>" + Run("plain") + "</w:p>");
        Assert.NotNull(editor.SetLanguage(Sel(P(doc), 0, 4), "de-DE"));
        var lang = Lang((Run)P(doc).Inlines[0]);
        Assert.Equal("de-DE", (string?)lang.Attribute(W + "val"));
        Assert.Equal("ja-JP", (string?)lang.Attribute(W + "eastAsia"));
        Assert.Equal("ar-SA", (string?)lang.Attribute(W + "bidi"));
        Assert.Equal("[b,lang(val=de-DE eastAsia=ja-JP bidi=ar-SA)|abcd]", Dump(P(doc)));

        // A run with no w:lang gets one with the value alone.
        Assert.NotNull(editor.SetLanguage(Sel(P(doc, 1), 0, 5), "en-GB"));
        Assert.Equal("[lang(val=en-GB)|plain]", Dump(P(doc, 1)));
    }

    [Fact]
    public void SetLanguageOnAWordAtTheCaret()
    {
        var (doc, editor, _) = Setup("<w:p>" + Run("hello world today") + "</w:p>");
        Assert.NotNull(editor.SetLanguage(Sel(P(doc), 8, 8), "de-DE"));
        Assert.Equal("[|hello ][lang(val=de-DE)|world][| today]", Dump(P(doc)));

        // A caret at the end of a word still touches it; one in a blank touches none and changes nothing.
        var (doc2, editor2, _) = Setup("<w:p>" + Run("ab  cd") + "</w:p>");
        Assert.NotNull(editor2.SetLanguage(Sel(P(doc2), 2, 2), "fr-FR"));
        Assert.Equal("[lang(val=fr-FR)|ab][|  cd]", Dump(P(doc2)));
        var before = Dump(P(doc2));
        var result = editor2.SetLanguage(Sel(P(doc2), 3, 3), "de-DE");
        Assert.Equal(before, Dump(P(doc2)));
        Assert.True(result is null || result.Changes.Count == 0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("x")]
    [InlineData("en_GB")]
    [InlineData("en-<>")]
    [InlineData("en-GB\n")]
    [InlineData("1234")]
    [InlineData("en-abcdefghij")]
    [InlineData("en-GB-a-b-c-d-e")]
    public void AnInvalidTagIsRefusedWithoutAChangeOrAStep(string tag)
    {
        var (doc, editor, _) = Setup("<w:p>" + Run("abcd") + "</w:p>");
        var revision = doc.Edits.Revision;
        Assert.Null(editor.SetLanguage(Sel(P(doc), 0, 4), tag));
        Assert.Equal("[|abcd]", Dump(P(doc)));
        Assert.Equal(revision, doc.Edits.Revision);
        Assert.False(editor.History.CanUndo);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("en-GB")]
    [InlineData("de-DE")]
    [InlineData("zh-Hans-CN")]
    [InlineData("es-419")]
    public void AUsualTagIsAccepted(string tag)
    {
        var (doc, editor, _) = Setup("<w:p>" + Run("abcd") + "</w:p>");
        Assert.NotNull(editor.SetLanguage(Sel(P(doc), 0, 4), tag));
        Assert.Equal(tag, (string?)Lang((Run)P(doc).Inlines[0]).Attribute(W + "val"));
    }

    [Fact]
    public void TheEffectiveLanguageComesFromTheCascade()
    {
        var (doc, _, format) = Setup(
            "<w:p><w:pPr><w:pStyle w:val=\"Fr\"/></w:pPr>" + Run("a") + Run("b", "<w:lang w:val=\"de-DE\"/>") + "</w:p><w:p>" + Run("c") + "</w:p><w:p><w:pPr><w:rPr><w:lang w:val=\"it-IT\"/></w:rPr></w:pPr></w:p>",
            "<w:docDefaults><w:rPrDefault><w:rPr><w:lang w:val=\"en-GB\" w:eastAsia=\"ja-JP\"/></w:rPr></w:rPrDefault></w:docDefaults>"
            + "<w:style w:type=\"paragraph\" w:styleId=\"Fr\"><w:rPr><w:lang w:val=\"fr-FR\"/></w:rPr></w:style>");
        Assert.Equal("fr-FR", format.ForRun(StoryRef.Body, P(doc), (Run)P(doc).Inlines[0]).Language);
        Assert.Equal("de-DE", format.ForRun(StoryRef.Body, P(doc), (Run)P(doc).Inlines[1]).Language);
        Assert.Equal("en-GB", format.ForRun(StoryRef.Body, P(doc, 1), (Run)P(doc, 1).Inlines[0]).Language);
        Assert.Equal("it-IT", format.ForMark(StoryRef.Body, P(doc, 2)).Language);
    }

    [Fact]
    public void ASelectionThatNamesNoLanguageTellsTheOneAtItsStart()
    {
        var (doc, editor, _) = Setup(
            "<w:p>" + Run("ab cd", "<w:lang w:val=\"de-DE\"/>") + "</w:p><w:p>" + Run("ef", "<w:lang w:val=\"en-GB\"/>") + "</w:p><w:p>" + Run("gh", "<w:lang w:val=\"fr-FR\"/>") + Run("ij", "<w:lang w:val=\"it-IT\"/>")
            + "</w:p><w:p>" + Run("kl") + "</w:p><w:p>" + Run("mn") + "</w:p>");
        FormatFacts Read(TextPosition start, TextPosition end) => editor.ReadFormatFacts(new TextRange(start, end));

        // From the end of a paragraph to the start of the next there is no character, whichever way the selection was made.
        var over = Read(At(P(doc), 5), At(P(doc, 1), 0));
        Assert.Equal((null, false, "de-DE"), (over.Language, over.LanguageMixed, over.StartLanguage));
        Assert.Equal("de-DE", Read(At(P(doc, 1), 0), At(P(doc), 5)).StartLanguage);

        // At the end of a word of two languages it is the one typed text takes.
        Assert.Equal("it-IT", Read(At(P(doc, 2), 4), At(P(doc, 3), 0)).StartLanguage);

        // Text without a language has none at its start either; a selection that names one and a caret need none.
        Assert.Equal((null, null), (Read(At(P(doc, 3), 0), At(P(doc, 4), 2)).Language, Read(At(P(doc, 3), 0), At(P(doc, 4), 2)).StartLanguage));
        Assert.Equal(("de-DE", null), (Read(At(P(doc), 0), At(P(doc), 2)).Language, Read(At(P(doc), 0), At(P(doc), 2)).StartLanguage));
        Assert.Null(Read(At(P(doc, 3), 1), At(P(doc, 3), 1)).StartLanguage);
        Assert.Null(Read(At(P(doc), 0), At(P(doc, 1), 2)).StartLanguage);
    }

    [Fact]
    public void ASelectionThatIsNotReadTellsTheLanguageAtItsStart()
    {
        var german = "<w:p>" + Run("ab", "<w:lang w:val=\"de-DE\"/>") + "</w:p>";
        var (doc, editor, _) = Setup(german + string.Concat(Enumerable.Repeat("<w:p>" + Run("cd", "<w:lang w:val=\"en-GB\"/>") + "</w:p>", TextEditor.MaxFactBlocks)));
        var facts = editor.ReadFormatFacts(new TextRange(At(P(doc), 0), At(P(doc, TextEditor.MaxFactBlocks), 2)));
        Assert.Equal(FormatFacts.Unknown with { StartLanguage = "de-DE" }, facts);
    }

    [Fact]
    public void AMixedSelectionReportsMixed()
    {
        var (doc, editor, _) = Setup("<w:p>" + Run("ab", "<w:lang w:val=\"en-GB\"/>") + Run("cd", "<w:lang w:val=\"de-DE\"/>") + Run("ef", "<w:lang w:val=\"en-GB\"/>") + "</w:p>");
        var mixed = editor.ReadFormatFacts(Sel(P(doc), 0, 6));
        Assert.True(mixed.LanguageMixed);
        Assert.Null(mixed.Language);

        var one = editor.ReadFormatFacts(Sel(P(doc), 0, 2));
        Assert.False(one.LanguageMixed);
        Assert.Equal("en-GB", one.Language);

        // A caret reads the word it touches ("abcdef" is one word of three languages here, so it is mixed); a case difference of the same tag is no mixture.
        Assert.True(editor.ReadFormatFacts(Sel(P(doc), 3, 3)).LanguageMixed);
        var (doc2, editor2, _) = Setup("<w:p>" + Run("ab", "<w:lang w:val=\"en-gb\"/>") + Run("cd", "<w:lang w:val=\"en-GB\"/>") + "</w:p>");
        Assert.False(editor2.ReadFormatFacts(Sel(P(doc2), 0, 4)).LanguageMixed);
    }

    [Theory]
    [InlineData("EN-gb", "en-GB")]
    [InlineData("DE-de", "de-DE")]
    [InlineData("zh-hans-cn", "zh-Hans-CN")]
    [InlineData("ES-419", "es-419")]
    [InlineData("FR", "fr")]
    public void ATagIsWrittenInItsUsualCase(string tag, string written)
    {
        var (doc, editor, _) = Setup("<w:p>" + Run("abcd") + "</w:p>");
        Assert.NotNull(editor.SetLanguage(Sel(P(doc), 0, 4), tag));
        Assert.Equal(written, (string?)Lang((Run)P(doc).Inlines[0]).Attribute(W + "val"));
        Assert.Equal(written, FormatChanges.NormalizeLanguageTag(tag));
    }

    [Fact]
    public void SettingTheLanguageARunAlreadyHasStillWritesAnElementAndRecordsAStep()
    {
        // The limit of every character command (4.3b): a value equal to the effective one is written and counted as an edit.
        var (doc, editor, _) = Setup("<w:p>" + Run("abcd", "<w:lang w:val=\"en-GB\"/>") + "</w:p>");
        var revision = doc.Edits.Revision;
        Assert.NotNull(editor.SetLanguage(Sel(P(doc), 0, 4), "en-GB"));
        Assert.Equal("en-GB", (string?)Lang((Run)P(doc).Inlines[0]).Attribute(W + "val"));
        Assert.NotEqual(revision, doc.Edits.Revision);
        Assert.True(editor.History.CanUndo);
    }

    [Fact]
    public void TheFactsOfACaretReadTheWordTheCommandWouldSet()
    {
        // "ab" is en-GB, the space is neutral (no own language, the default is en-US), "cd" is de-DE: ab[0,2) space[2,3) cd[3,5).
        var (doc, editor, _) = Setup(
            "<w:p>" + Run("ab", "<w:lang w:val=\"en-GB\"/>") + Run(" ", "<w:lang w:val=\"fr-FR\"/>") + Run("cd", "<w:lang w:val=\"de-DE\"/>") + "</w:p>");
        string? At(int offset) => editor.ReadFormatFacts(Sel(P(doc), offset, offset)).Language;
        Assert.Equal("en-GB", At(0));
        Assert.Equal("en-GB", At(1));
        Assert.Equal("en-GB", At(2));

        // At the start of "cd" the command sets "cd" (it is the word the caret touches), not the blank before it: the facts say de-DE, the language of the word, never fr-FR of the blank.
        Assert.Equal("de-DE", At(3));
        Assert.Equal("de-DE", At(4));
        Assert.Equal("de-DE", At(5));

        // The command and the facts agree: after the command the facts read what was set.
        Assert.NotNull(editor.SetLanguage(Sel(P(doc), 3, 3), "es-ES"));
        Assert.Equal("es-ES", At(3));
        Assert.Equal("en-GB", At(2));

        // A caret in a blank between words touches no word: the command does nothing and the facts read the character before the caret.
        var (doc2, editor2, _) = Setup("<w:p>" + Run("ab", "<w:lang w:val=\"en-GB\"/>") + Run("  ", "<w:lang w:val=\"fr-FR\"/>") + Run("cd", "<w:lang w:val=\"de-DE\"/>") + "</w:p>");
        Assert.Equal("fr-FR", editor2.ReadFormatFacts(Sel(P(doc2), 3, 3)).Language);
    }

    private static string AllText(DocumentLayout layout) =>
        string.Join("\n--page--\n", Enumerable.Range(0, layout.LaidOutPages).Select(i => layout.Page(i).Text));

    [Fact]
    public async Task SetLanguageIsOneUndoStepAndTheLayoutEqualsAFullOne()
    {
        // Automatic hyphenation is on and the column is narrow, so the hyphenation patterns of the language decide where a long word breaks: the English and the German
        // patterns break these words in different places, which makes the lines of the page differ when only the language changes.
        var text = string.Join(' ', Enumerable.Repeat("Donaudampfschifffahrtsgesellschaft internationalization Informationsverarbeitung characteristically Wasserstoffverbindungen", 12));
        var doc = LayoutModel.Document("<w:p>" + Run(text, "<w:lang w:val=\"en-US\"/>") + "</w:p><w:p>" + Run("tail") + "</w:p>", LayoutModel.StylesPart(string.Empty));
        using (var settings = new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"<w:settings xmlns:w=\"{LayoutModel.W}\"><w:autoHyphenation/></w:settings>")))
        {
            doc.Settings = Raffica.Write.Docx.Xml.SettingsXml.Read(settings);
        }

        var options = new LayoutOptions(LayoutMode.Flow, 120f);
        var layout = DocumentLayout.Create(doc, PageTestKit.ShippedFonts, options);
        await layout.LayOutRestAsync(null, CancellationToken.None);
        var editor = new TextEditor(doc, (s, p) => layout.ProjectionHost(s, p), format: new FormattingSteps.RefreshableFormat(doc));
        var before = Dump(P(doc));
        var pagesBefore = AllText(layout);
        LayoutOracle.AssertEqualToFull(layout, doc, options, "before");

        async Task Apply(EditResult? result, string label)
        {
            Assert.NotNull(result);
            foreach (var change in result.Changes)
            {
                layout.ApplyEdit(change, 2);
            }

            await layout.LayOutRestAsync(null, CancellationToken.None);
            LayoutOracle.AssertEqualToFull(layout, doc, options, label);
        }

        var result = editor.SetLanguage(Sel(P(doc), 0, text.Length), "de-DE");
        Assert.NotNull(result);
        Assert.Single(result.Changes);
        await Apply(result, "set language");
        var pagesAfter = AllText(layout);
        Assert.NotEqual(before, Dump(P(doc)));

        // The language really changed the layout: the same text breaks into other lines.
        Assert.NotEqual(pagesBefore, pagesAfter);
        Assert.Equal(pagesBefore.Replace("\n", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal), pagesAfter.Replace("\n", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal));

        // One undo brings the paragraph and the lines back as they were; the redo brings the German lines back.
        await Apply(editor.History.Undo(), "undo");
        Assert.Equal(before, Dump(P(doc)));
        Assert.Equal(pagesBefore, AllText(layout));
        Assert.False(editor.History.CanUndo);
        await Apply(editor.History.Redo(), "redo");
        Assert.Equal(pagesAfter, AllText(layout));
    }
}
