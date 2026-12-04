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
    public void AMixedSelectionReportsMixed()
    {
        var (doc, editor, _) = Setup("<w:p>" + Run("ab", "<w:lang w:val=\"en-GB\"/>") + Run("cd", "<w:lang w:val=\"de-DE\"/>") + Run("ef", "<w:lang w:val=\"en-GB\"/>") + "</w:p>");
        var mixed = editor.ReadFormatFacts(Sel(P(doc), 0, 6));
        Assert.True(mixed.LanguageMixed);
        Assert.Null(mixed.Language);

        var one = editor.ReadFormatFacts(Sel(P(doc), 0, 2));
        Assert.False(one.LanguageMixed);
        Assert.Equal("en-GB", one.Language);

        // A caret reads the character before it; a case difference of the same tag is no mixture.
        Assert.Equal("de-DE", editor.ReadFormatFacts(Sel(P(doc), 3, 3)).Language);
        var (doc2, editor2, _) = Setup("<w:p>" + Run("ab", "<w:lang w:val=\"en-gb\"/>") + Run("cd", "<w:lang w:val=\"en-GB\"/>") + "</w:p>");
        Assert.False(editor2.ReadFormatFacts(Sel(P(doc2), 0, 4)).LanguageMixed);
    }

    [Fact]
    public async Task SetLanguageIsOneUndoStepAndTheLayoutEqualsAFullOne()
    {
        var text = string.Join(' ', Enumerable.Repeat("internationalization characteristically uncomplicated hyphenation possibilities", 40));
        var (doc, _, _) = Setup("<w:p>" + Run(text) + "</w:p><w:p>" + Run("tail") + "</w:p>");
        var options = new LayoutOptions(LayoutMode.Pages);
        var layout = DocumentLayout.Create(doc, PageTestKit.Fonts, options);
        await layout.LayOutRestAsync(null, CancellationToken.None);
        var editor = new TextEditor(doc, (s, p) => layout.ProjectionHost(s, p), format: new FormattingSteps.RefreshableFormat(doc));
        var before = Dump(P(doc));
        var range = Sel(P(doc), 100, 900);

        var result = editor.SetLanguage(range, "de-DE");
        Assert.NotNull(result);
        Assert.Single(result.Changes);
        foreach (var change in result.Changes)
        {
            layout.ApplyEdit(change, 2);
        }

        await layout.LayOutRestAsync(null, CancellationToken.None);
        LayoutOracle.AssertEqualToFull(layout, doc, options, "set language");
        Assert.NotEqual(before, Dump(P(doc)));

        // One undo brings the paragraph back as it was.
        var undone = editor.History.Undo();
        Assert.NotNull(undone);
        Assert.Equal(before, Dump(P(doc)));
        Assert.False(editor.History.CanUndo);
    }
}
