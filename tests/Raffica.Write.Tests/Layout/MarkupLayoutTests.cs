using Raffica.Write.Docx;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Layout.ChromeTestKit;
using static Raffica.Write.Tests.Layout.PageTestKit;

namespace Raffica.Write.Tests.Layout;

/// <summary>Tracked changes shown in the layout (milestone 4.6a, task 4): ghost text for deletions, author colours, underlines and change bars. Layout only, the model and the projection stay as they are.</summary>
public sealed class MarkupLayoutTests
{
    private const string Who = "w:author=\"Ada Reviewer\" w:date=\"2026-03-02T09:00:00Z\"";

    private static readonly LayoutOptions On = new(Markup: true);

    private static string Ins(int id, string text) =>
        $"<w:ins w:id=\"{id}\" {Who}><w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r></w:ins>";

    private static string Del(int id, string text) =>
        $"<w:del w:id=\"{id}\" {Who}><w:r><w:delText xml:space=\"preserve\">{text}</w:delText></w:r></w:del>";

    private static string Run(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string Para(params string[] inner) => "<w:p>" + string.Concat(inner) + "</w:p>";

    private static (WordDocument Document, DocumentLayout Layout) Lay(string body, LayoutOptions options)
    {
        var document = LayoutModel.Document(body + Sect());
        return (document, Finish(DocumentLayout.Create(document, Fonts, options)));
    }

    private static Paragraph First(WordDocument document) => (Paragraph)document.Body.Blocks[0];

    private static TextPosition At(Paragraph paragraph, int offset) => new(StoryRef.Body, paragraph, offset);

    private static double Luminance(uint color)
    {
        static double Channel(uint c)
        {
            var v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel((color >> 16) & 0xFF)) + (0.7152 * Channel((color >> 8) & 0xFF)) + (0.0722 * Channel(color & 0xFF));
    }

    private static DocumentLayout GeneratedLayout(WordDocument model, LayoutOptions options)
    {
        var layout = DocumentLayout.Create(model, Fonts, options);
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        return layout;
    }

    [Fact]
    public void AuthorColorsPassContrastAndAreStable()
    {
        Assert.Equal(8, AuthorColors.Palette.Count);
        foreach (var color in AuthorColors.Palette.Append(AuthorColors.For(null)))
        {
            Assert.Equal(0xFF000000u, color & 0xFF000000u);
            Assert.True(1.05 / (Luminance(color) + 0.05) >= 4.5, $"{color:X8} has too little contrast against white");
        }

        Assert.Equal(AuthorColors.For("Ada Reviewer"), AuthorColors.For("Ada Reviewer"));
        Assert.Equal(AuthorColors.For(null), AuthorColors.For(string.Empty));
        Assert.DoesNotContain(AuthorColors.For(null), AuthorColors.Palette);

        // The colour is the palette entry at the FNV-1a hash of the name over its UTF-16 units, modulo eight.
        foreach (var name in new[] { "Ada Reviewer", "Ben Editor", "Cleo Author", "x" })
        {
            Assert.Equal(AuthorColors.Palette[(int)(GeneratedRevisions.Fnv1a(name) % 8)], AuthorColors.For(name));
        }

        Assert.Equal(6, (int)(GeneratedRevisions.Fnv1a("Ada Reviewer") % 8));
        Assert.Equal(7, (int)(GeneratedRevisions.Fnv1a("Ben Editor") % 8));
        Assert.Equal(5, (int)(GeneratedRevisions.Fnv1a("Cleo Author") % 8));
    }

    [Fact]
    public void WithMarkupOffTheThesisWithRevisionsIsUnchanged()
    {
        using var file = DocxFile.Open(GeneratedRevisions.Build());
        var plain = GeneratedLayout(file.Model, new LayoutOptions());
        var off = GeneratedLayout(file.Model, new LayoutOptions(Markup: false));
        var on = GeneratedLayout(file.Model, On);

        LayoutOracle.AssertEqualToFull(plain, file.Model, new LayoutOptions(Markup: false), "markup off");
        Assert.Equal(plain.LaidOutPages, off.LaidOutPages);
        for (var i = 0; i < plain.LaidOutPages; i++)
        {
            Assert.Equal(plain.Page(i).Text, off.Page(i).Text);
            Assert.Equal(plain.Page(i).Items.Count, off.Page(i).Items.Count);
            Assert.Equal(plain.Page(i).Text, on.Page(i).Text);
        }

        Assert.NotEqual(plain.Page(0).Items.Count, on.Page(0).Items.Count);
    }

    [Fact]
    public void AGhostTakesRoomAndHasNoOffset()
    {
        var body = Para(Run("alpha "), Del(1, "gone gone gone "), Run("beta gamma"));
        var (offDocument, off) = Lay(body, new LayoutOptions());
        var (onDocument, on) = Lay(body, On);
        var offParagraph = First(offDocument);
        var onParagraph = First(onDocument);

        Assert.Equal(off.Page(0).Text, on.Page(0).Text);
        Assert.Equal("alpha beta gamma", ParagraphProjection.Build(onParagraph, on.ProjectionHost(StoryRef.Body, onParagraph)).Text);

        var plain = off.Caret(At(offParagraph, 10), 0)!.Value;
        var shown = on.Caret(At(onParagraph, 10), 0)!.Value;
        Assert.True(shown.X > plain.X + 20f, "the ghost takes room: " + (shown.X - plain.X));
        Assert.Equal(plain.Top, shown.Top);
        var before = on.Caret(At(onParagraph, 3), 0)!.Value;
        Assert.Equal(off.Caret(At(offParagraph, 3), 0)!.Value.X, before.X);

        var hit = on.HitTest(0, shown.X + 0.5f, shown.Top + (shown.Height / 2f))!.Value;
        Assert.Equal(10, hit.Position.Offset);
        var inside = on.HitTest(0, (before.X + on.Caret(At(onParagraph, 6), 0)!.Value.X) / 2f, shown.Top + (shown.Height / 2f))!.Value;
        Assert.InRange(inside.Position.Offset, 5, 6);
    }

    [Fact]
    public void AGhostBreaksLinesLikeText()
    {
        var long_ = string.Join(' ', Enumerable.Repeat("deleted", 60));
        var body = Para(Run("start "), Del(1, long_), Run(" finish"));
        var (offDocument, off) = Lay(body, new LayoutOptions());
        var (onDocument, on) = Lay(body, On);

        Assert.True(on.Page(0).TextLines.Length > off.Page(0).TextLines.Length + 3);
        // The ghost moves the end of the paragraph to another line, so the rows differ; the words are the accepted ones.
        Assert.Equal(string.Join(" ", off.Page(0).Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), string.Join(" ", on.Page(0).Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        var first = on.Page(0).TextLines[0];
        var last = on.Page(0).TextLines[^1];
        Assert.Equal(0, first.Start);
        Assert.Equal(ParagraphProjection.Build(First(onDocument), on.ProjectionHost(StoryRef.Body, First(onDocument))).Text.Length, last.End);
        Assert.NotNull(offDocument);
    }

    [Fact]
    public void CaretMovesSkipGhostText()
    {
        var (document, layout) = Lay(Para(Run("alpha "), Del(1, "gone gone "), Run("beta")), On);
        var paragraph = First(document);

        var right = layout.Move(At(paragraph, 5), CaretMove.Right, null, 0)!.Value;
        Assert.Equal(6, right.Offset);
        right = layout.Move(right, CaretMove.Right, null, 0)!.Value;
        Assert.Equal(7, right.Offset);
        var left = layout.Move(At(paragraph, 7), CaretMove.Left, null, 0)!.Value;
        Assert.Equal(6, left.Offset);
        left = layout.Move(left, CaretMove.Left, null, 0)!.Value;
        Assert.Equal(5, left.Offset);
    }

    [Fact]
    public void InsertionsAreUnderlinedInTheAuthorColour()
    {
        var body = Para(Run("alpha "), Ins(2, "inserted "), Run("omega"));
        var color = AuthorColors.For("Ada Reviewer");
        var (_, off) = Lay(body, new LayoutOptions());
        var (_, on) = Lay(body, On);

        Assert.Empty(Rules(off.Page(0)));
        var underline = Assert.Single(Rules(on.Page(0)), r => r.Width > 8f && r.Height < 2f);
        Assert.Equal(color, underline.Color);
        Assert.Contains(on.Page(0).Items.OfType<GlyphRunItem>(), g => g.Color == color);
        Assert.Contains(off.Page(0).Items.OfType<GlyphRunItem>(), g => g.Color != color);
        Assert.Equal(off.Page(0).Text, on.Page(0).Text);
    }

    [Fact]
    public void DeletionsAreStruckThrough()
    {
        var body = Para(Run("alpha "), Del(1, "removed "), Run("omega"));
        var (_, on) = Lay(body, On);
        var color = AuthorColors.For("Ada Reviewer");

        Assert.Single(Rules(on.Page(0)), r => r.Width > 8f && r.Height < 2f && r.Color == color);
        Assert.Contains(on.Page(0).Items.OfType<GlyphRunItem>(), g => g.Color == color);
    }

    [Fact]
    public void ChangeBarsStandOnLinesWithRevisions()
    {
        var body = Para(Run("plain first line")) + Para(Run("alpha "), Ins(2, "inserted "), Run("omega")) + Para(Run("plain last line"));
        var color = AuthorColors.For("Ada Reviewer");
        var (_, off) = Lay(body, new LayoutOptions());
        var (_, on) = Lay(body, On);

        Assert.Empty(Rules(off.Page(0)));
        var bar = Assert.Single(Rules(on.Page(0)), r => r.Width < 3f && r.Height > 5f);
        Assert.Equal(color, bar.Color);
        Assert.True(bar.X < 72f, "the bar stands in the left margin");
        var line = on.Page(0).TextLines[1];
        Assert.Equal(line.Top, bar.Y, 0.5);
        Assert.Equal(line.Height, bar.Height, 0.5);
    }

    [Fact]
    public void ADeletedParagraphMarkIsAGhostPilcrow()
    {
        var body = "<w:p><w:pPr><w:rPr><w:del w:id=\"3\" w:author=\"Ada Reviewer\" w:date=\"2026-03-02T09:00:00Z\"/></w:rPr></w:pPr>" + Run("alpha") + "</w:p>" + Para(Run("beta"));
        var (_, off) = Lay(body, new LayoutOptions());
        var (_, on) = Lay(body, On);

        Assert.Equal(off.Page(0).Text, on.Page(0).Text);
        Assert.True(on.Page(0).Items.OfType<GlyphRunItem>().Count() > off.Page(0).Items.OfType<GlyphRunItem>().Count());
        Assert.Single(Rules(on.Page(0)), r => r.Width < 3f && r.Height > 5f);
    }

    [Fact]
    public void SetMarkupTurnsTheMarkupOnAndOffAgain()
    {
        var body = Para(Run("alpha "), Del(1, "gone "), Run("beta"));
        var (document, layout) = Lay(body, new LayoutOptions());
        var plain = layout.Page(0).Items.Count;

        Assert.False(layout.Markup);
        Assert.True(layout.SetMarkup(true));
        Finish(layout);
        Assert.True(layout.Markup);
        Assert.True(layout.Page(0).Items.Count > plain);
        LayoutOracle.AssertEqualToFull(layout, document, On, "on");

        Assert.False(layout.SetMarkup(true));
        Assert.True(layout.SetMarkup(false));
        Finish(layout);
        Assert.Equal(plain, layout.Page(0).Items.Count);
        LayoutOracle.AssertEqualToFull(layout, document, new LayoutOptions(), "off");
    }

    [Fact]
    public void ADocumentWithoutRevisionsHasTheSamePagesWithMarkupOn()
    {
        var body = P("alpha beta gamma") + P("second paragraph with more words in it");
        var (_, off) = Lay(body, new LayoutOptions());
        var (_, on) = Lay(body, On);

        Assert.Equal(off.Page(0).Text, on.Page(0).Text);
        Assert.Equal(off.Page(0).Items.Count, on.Page(0).Items.Count);
        for (var i = 0; i < off.Page(0).Items.Count; i++)
        {
            Assert.Equal(off.Page(0).Items[i].GetType(), on.Page(0).Items[i].GetType());
        }
    }

    [Fact]
    public void IncrementalEqualsFullWithMarkup()
    {
        using var file = DocxFile.Open(GeneratedRevisions.Build());
        var model = file.Model;
        var layout = GeneratedLayout(model, On);
        var random = new Random(4242);
        var candidates = TestEdit.Paragraphs(model).Where(p => model.Body.Blocks.Contains(p.Paragraph) && p.Paragraph.SectionBreak is null && TestEdit.TextOf(p.Paragraph).Length > 12).Select(p => p.Paragraph).ToList();
        Assert.NotEmpty(candidates);
        for (var i = 0; i < 12; i++)
        {
            var paragraph = candidates[random.Next(candidates.Count)];
            var offset = random.Next(TestEdit.TextOf(paragraph).Length + 1);
            var text = i % 2 == 0 ? "x" : string.Concat(Enumerable.Repeat("lorem ipsum ", 20));
            var page = layout.Locate(TestEdit.TopLevelIndex(model, paragraph))?.Page ?? 0;
            var change = TestEdit.InsertText(model, paragraph, offset, text);
            layout.ApplyEdit(change, page + 1);
            LayoutOracle.AssertEqualToFull(layout, model, On, "typing " + i);

            // The undo of the typing: the same text taken out again.
            var undone = TestEdit.DeleteText(model, paragraph, offset, text.Length);
            layout.ApplyEdit(undone, page + 1);
            LayoutOracle.AssertEqualToFull(layout, model, On, "undo " + i);
        }

        layout.Restyle(0);
        LayoutOracle.AssertEqualToFull(layout, model, On, "restyle");
    }

    [Fact]
    public void APreeditNextToAGhostStandsInItsOwnPlace()
    {
        var (document, layout) = Lay(Para(Run("alpha "), Del(1, "gone "), Run("beta gamma")), On);
        var paragraph = First(document);

        Assert.True(layout.SetPreedit(At(paragraph, 6), "XYZ"));
        Assert.Contains("alpha XYZbeta gamma", layout.Page(0).Text, StringComparison.Ordinal);
        Assert.NotNull(layout.PreeditCaret(3, 0));

        layout.SetPreedit(At(paragraph, 6), null);
        LayoutOracle.AssertEqualToFull(layout, document, On, "preedit cleared");
    }
}
