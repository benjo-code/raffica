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
        return (document, Finish(DocumentLayout.Create(document, ShippedFonts, options)));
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
        var layout = DocumentLayout.Create(model, ShippedFonts, options);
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
    public void AuthorColorsHashAtMostTheFirstTwoHundredFiftySixCharacters()
    {
        // A name of at most 256 characters keeps the colour of its whole hash; a longer one has the colour of its first 256 characters, so a hostile name of 100,000 characters costs no more than any other.
        var exact = new string('q', 256);
        Assert.Equal(AuthorColors.Palette[(int)(GeneratedRevisions.Fnv1a(exact) % 8)], AuthorColors.For(exact));

        var huge = exact + new string('z', 100_000);
        Assert.Equal(AuthorColors.For(exact), AuthorColors.For(huge));
        Assert.Equal(AuthorColors.For(huge), AuthorColors.For(huge));
        Assert.Contains(AuthorColors.For(huge), AuthorColors.Palette);
    }

    private static string GoldenLine(DocumentLayout layout)
    {
        var lines = new List<string> { layout.LaidOutPages.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        for (var i = 0; i < layout.LaidOutPages; i++)
        {
            var page = layout.Page(i);
            lines.Add(System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(page.Text)))[..16] + ":" + page.Items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return string.Join(' ', lines);
    }

    private static string Words(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // The pages of the files with revisions with the markup off are the recorded ones (layout-golden.json, made before the markup existed), in both views; with it on the words of every page
    // are the words of the accepted text and the layout differs (ghost text, bars).
    [Theory]
    [InlineData("generated-revisions", LayoutMode.Pages)]
    [InlineData("generated-revisions", LayoutMode.Flow)]
    [InlineData("poi-tika-792", LayoutMode.Pages)]
    [InlineData("poi-tika-792", LayoutMode.Flow)]
    public void WithMarkupOffTheFilesWithRevisionsAreUnchanged(string id, LayoutMode mode)
    {
        var root = Path.Combine(Raffica.TestSupport.TestData.Root, "testdata", "write-corpus", id, id + ".docx");
        using var file = DocxFile.Open(root);
        var golden = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Raffica.TestSupport.TestData.Root, "tests", "Raffica.Write.Tests", "Layout", "Golden", "layout-golden.json")))!;
        var off = GeneratedLayout(file.Model, new LayoutOptions(mode, Markup: false));
        var on = GeneratedLayout(file.Model, new LayoutOptions(mode, Markup: true));

        Assert.Equal(golden[id + "/" + mode], GoldenLine(off));
        LayoutOracle.AssertEqualToFull(off, file.Model, new LayoutOptions(mode), "markup off");
        var offWords = string.Join(' ', Enumerable.Range(0, off.LaidOutPages).Select(i => Words(off.Page(i).Text)));
        var onWords = string.Join(' ', Enumerable.Range(0, on.LaidOutPages).Select(i => Words(on.Page(i).Text)));
        Assert.Equal(offWords, onWords);
        Assert.NotEqual(GoldenLine(off), GoldenLine(on));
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
        Assert.Equal(line.Height + 0.5, bar.Height, 0.01);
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

    [Fact]
    public void InTheWritingViewTheChangeBarStandsInAGutterLeftOfTheText()
    {
        var body = Para(Run("plain first line")) + Para(Run("alpha "), Ins(2, "inserted "), Del(3, "removed "), Run("omega"));
        var document = LayoutModel.Document(body + Sect());
        var off = Finish(DocumentLayout.Create(document, ShippedFonts, new LayoutOptions(LayoutMode.Flow)));
        var on = Finish(DocumentLayout.Create(document, ShippedFonts, new LayoutOptions(LayoutMode.Flow, Markup: true)));

        // Off: the strip is as wide as the text (no gutter, no bar); on: a gutter of its own, in which the bar stands.
        Assert.Equal(520f, off.Page(0).Width);
        Assert.Empty(Rules(off.Page(0)));
        Assert.True(on.Page(0).Width > 520f);
        var bar = Assert.Single(Rules(on.Page(0)), r => r.Width < 3f && r.Height > 5f);
        Assert.True(bar.X >= 0f, "the bar is on the strip: " + bar.X);
        var line = on.Page(0).TextLines[1];
        var leftmost = line.Runs.Where(r => !r.IsLabel && r.Width > 0f).Min(r => line.X + r.X);
        Assert.True(bar.X + bar.Width <= leftmost, $"the bar ends at {bar.X + bar.Width}, the text begins at {leftmost}");
        foreach (var glyphs in on.Page(0).Items.OfType<GlyphRunItem>().Where(g => g.Baseline > bar.Y && g.Baseline < bar.Y + bar.Height))
        {
            Assert.True(glyphs.X >= bar.X + bar.Width, "no glyph run lies under the bar");
        }

        LayoutOracle.AssertEqualToFull(on, document, new LayoutOptions(LayoutMode.Flow, Markup: true), "flow markup");
    }

    [Fact]
    public void ABarInATableCellEndsBeforeTheText()
    {
        var cell = "<w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/></w:tcPr>" + Para(Run("alpha "), Ins(2, "inserted "), Run("omega")) + "</w:tc>";
        var body = "<w:tbl><w:tblPr><w:tblW w:w=\"4000\" w:type=\"dxa\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr>" + cell + "</w:tr></w:tbl>" + Para(Run("after"));
        var (_, on) = Lay(body, On);

        var bar = Assert.Single(Rules(on.Page(0)), r => r.Width < 3f && r.Height > 5f);
        var line = on.Page(0).TextLines[0];
        var leftmost = line.Runs.Where(r => !r.IsLabel && r.Width > 0f).Min(r => line.X + r.X);
        Assert.True(bar.X + bar.Width <= leftmost);
        Assert.True(bar.X > 0f);
    }

    [Fact]
    public void AGhostBeforeARunWithoutTextWaitsForTheNextPieceOrTheEnd()
    {
        var empty = "<w:r><w:rPr><w:b/></w:rPr></w:r>";
        var middle = Para(Run("a "), Del(1, "gone "), empty, Run("b"));
        var (document, on) = Lay(middle, On);

        // The ghost is drawn between the two texts, though the run after it has nothing the projection holds.
        var runs = on.Page(0).Items.OfType<GlyphRunItem>().ToList();
        Assert.Equal(3, runs.Count);
        Assert.Equal(AuthorColors.For("Ada Reviewer"), runs[1].Color);
        Assert.True(runs[0].X < runs[1].X && runs[1].X < runs[2].X);
        var caretB = on.Caret(At(First(document), 2), 0)!.Value.X;
        Assert.True(caretB > runs[1].X);

        // At the end of the paragraph the ghost stands after the text.
        var end = Para(Run("a "), Del(1, "gone "), empty);
        var (_, atEnd) = Lay(end, On);
        var endRuns = atEnd.Page(0).Items.OfType<GlyphRunItem>().ToList();
        var ghost = endRuns.Where(g => g.Color == AuthorColors.For("Ada Reviewer")).ToList();
        Assert.NotEmpty(ghost);
        Assert.True(ghost.Min(g => g.X) > endRuns.Where(g => g.Color != AuthorColors.For("Ada Reviewer")).Max(g => g.X));
    }

    [Theory]
    [InlineData(LayoutMode.Pages)]
    [InlineData(LayoutMode.Flow)]
    public void EditsNextToGhostsInCellsAndNotesEqualAFullLayoutWithMarkup(LayoutMode mode)
    {
        var options = new LayoutOptions(mode, Markup: true);
        var cell = "<w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/></w:tcPr>" + Para(Run("cell "), Del(5, "removed words in a cell "), Run("tail")) + "</w:tc>";
        var body = Para(Run("head "), Del(1, "ghost words that wrap on the line "), Run("tail of the first paragraph")) +
            "<w:tbl><w:tblPr><w:tblW w:w=\"4000\" w:type=\"dxa\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr>" + cell + "</w:tr></w:tbl>" + Para(Run("after ") + Ins(2, "new "), Del(3, "old "));
        var document = LayoutModel.Document(body + Sect());
        var layout = Finish(DocumentLayout.Create(document, ShippedFonts, options));
        var edits = TestEdit.Paragraphs(document);
        foreach (var (paragraph, offset) in new[] { (edits[0].Paragraph, 5), (edits[0].Paragraph, 4), (edits[0].Paragraph, 6), (edits[1].Paragraph, 5), (edits[1].Paragraph, 0), (edits[2].Paragraph, 6) })
        {
            var change = TestEdit.InsertText(document, paragraph, offset, "XYZ");
            layout.ApplyEdit(change, 1);
            LayoutOracle.AssertEqualToFull(layout, document, options, $"{mode} edit at {offset}");
            var undone = TestEdit.DeleteText(document, paragraph, offset, 3);
            layout.ApplyEdit(undone, 1);
            LayoutOracle.AssertEqualToFull(layout, document, options, $"{mode} undo at {offset}");
        }
    }

    [Fact]
    public void AClickAnywhereOnAGhostIsAtTheOffsetItStandsAt()
    {
        var (document, layout) = Lay(Para(Run("alpha "), Del(1, "gone gone gone "), Run("beta")), On);
        var color = AuthorColors.For("Ada Reviewer");
        var ghost = Assert.Single(layout.Page(0).Items.OfType<GlyphRunItem>(), g => g.Color == color);
        var width = ghost.Xs.Span[^1];
        var y = ghost.Baseline - 3f;
        Assert.True(width > 30f);
        foreach (var fraction in new[] { 0.02f, 0.25f, 0.5f, 0.75f, 0.98f })
        {
            var hit = layout.HitTest(0, ghost.X + (width * fraction), y)!.Value;
            Assert.Equal(6, hit.Position.Offset);
            Assert.Same(First(document), hit.Position.Paragraph);
            Assert.False(hit.Trailing);
        }

        // Next to it (on the letters of the text) the nearest stop decides as before.
        Assert.InRange(layout.HitTest(0, ghost.X + width + 40f, y)!.Value.Position.Offset, 7, 10);
        Assert.InRange(layout.HitTest(0, ghost.X - 10f, y)!.Value.Position.Offset, 1, 6);
    }

    [Fact]
    public void AClickOnTheGhostPilcrowOfADeletedParagraphMarkIsAtTheEndOfTheText()
    {
        var body = "<w:p><w:pPr><w:rPr><w:del w:id=\"3\" w:author=\"Ada Reviewer\" w:date=\"2026-03-02T09:00:00Z\"/></w:rPr></w:pPr>" + Run("alpha") + "</w:p>" + Para(Run("beta"));
        var (document, layout) = Lay(body, On);
        var color = AuthorColors.For("Ada Reviewer");
        var pilcrow = layout.Page(0).Items.OfType<GlyphRunItem>().Where(g => g.Color == color).OrderBy(g => g.X).Last();
        var hit = layout.HitTest(0, pilcrow.X + 1f, pilcrow.Baseline - 3f)!.Value;
        Assert.Same(First(document), hit.Position.Paragraph);
        Assert.Equal(5, hit.Position.Offset);
    }

    [Fact]
    public void MarkupPresenceSeesOnlyWhatTheMarkupDraws()
    {
        const string Sdt = "<w:sdt><w:sdtPr><w:alias w:val=\"c\"/></w:sdtPr><w:sdtContent>";
        Assert.False(Holds(Para(Run("plain")) + Para(Run("text"))));
        Assert.True(Holds(Para(Run("a"), Ins(1, "b"))));
        Assert.True(Holds(Para(Run("a")) + Para(Run("b"), Del(2, "c"))));
        Assert.True(Holds(Para(Run("a")) + "<w:tbl><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:tc>" + Para(Run("x"), Del(3, "y")) + "</w:tc></w:tr></w:tbl>"));
        Assert.True(Holds(Sdt + Para(Run("x"), Ins(4, "y")) + "</w:sdtContent></w:sdt>"));
        Assert.True(Holds("<w:p><w:pPr><w:rPr><w:del w:id=\"5\" w:author=\"Ada Reviewer\" w:date=\"2026-03-02T09:00:00Z\"/></w:rPr></w:pPr>" + Run("a") + "</w:p>"));

        // A property change is drawn by nothing, so it does not count.
        Assert.False(Holds("<w:p><w:r><w:rPr><w:b/><w:rPrChange w:id=\"6\" w:author=\"Ada Reviewer\" w:date=\"2026-03-02T09:00:00Z\"><w:rPr/></w:rPrChange></w:rPr><w:t>a</w:t></w:r></w:p>"));

        // Notes and headers hold revisions too.
        var note = "<w:footnote w:id=\"1\"><w:p>" + FootnoteRef(1) + Ins(7, "n") + "</w:p></w:footnote>";
        var withNote = ChromeTestKit.Document(Para(Run("a"), FootnoteRef(1)) + Sect(), footnotes: FootnotesPart(note));
        Assert.True(MarkupPresence.Holds(withNote));
        var header = new Dictionary<string, string> { ["rId9"] = $"<w:hdr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:p>{Del(8, "h")}</w:p></w:hdr>" };
        Assert.True(MarkupPresence.Holds(ChromeTestKit.Document(Para(Run("a")) + Sect(), header)));
    }

    private static bool Holds(string body) => MarkupPresence.Holds(LayoutModel.Document(body + Sect()));
}
