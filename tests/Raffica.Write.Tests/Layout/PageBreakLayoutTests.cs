using System.Globalization;
using System.Text;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Tests.Support;
using Xunit;

namespace Raffica.Write.Tests.Layout;

/// <summary>
/// Where Word puts the pages around a manual page break (milestone 4.5c): a break at the end of a paragraph leaves no empty line on the next page, the break at the end of the document makes no page, and an empty
/// paragraph that only ends a section stays with the break it follows. The numbers are Word's (<c>tools/word-break-pages.ps1</c>, rows in <c>Docs/write-word-check.md</c>).
/// </summary>
public sealed class PageBreakLayoutTests
{
    private const string Break = "<w:r><w:br w:type=\"page\"/></w:r>";

    private static string P(string text, string pPr = "") => PageTestKit.P(text, pPr);

    private static string Trailing(string text, string pPr = "") => $"<w:p><w:pPr>{pPr}</w:pPr><w:r><w:t>{text}</w:t></w:r>{Break}</w:p>";

    private static string Alone(string pPr = "") => $"<w:p><w:pPr>{pPr}</w:pPr>{Break}</w:p>";

    private static string Mark(string pPr = "") => $"<w:p><w:pPr>{pPr}{PageTestKit.Sect()}</w:pPr></w:p>";

    // The last section of the body is of the continuous kind.
    private static string End(bool continuous) => PageTestKit.Sect(continuous ? "<w:type w:val=\"continuous\"/>" : string.Empty);

    // The page (from 1) on which each top-level paragraph's first line is.
    private static int[] ParagraphPages(DocumentLayout layout, WordDocument model)
    {
        var pages = PageTestKit.Pages(layout);
        return ModelWalk.Blocks(model.Body.Blocks).OfType<Paragraph>()
            .Select(p => pages.FindIndex(page => page.TextLines.Any(l => ReferenceEquals(l.Paragraph, p))) + 1)
            .ToArray();
    }

    public static TheoryData<string, string, bool, int, string> Word() => new()
    {
        { "trail-next", P("a") + Trailing("b") + P("c"), false, 2, "1 1 2" },
        { "alone-next", P("a") + Alone() + P("c"), false, 2, "1 1 2" },
        { "trail-last", P("a") + Trailing("b"), false, 1, "1 1" },
        { "alone-last", P("a") + Alone(), false, 1, "1 1" },
        { "alone-only", Alone(), false, 1, "1" },
        { "alone-empty", P("a") + Alone() + "<w:p/>", false, 2, "1 1 2" },
        { "two-alone", P("a") + Alone() + Alone() + P("c"), false, 3, "1 1 2 3" },
        { "trail-twice", P("a") + $"<w:p><w:r><w:t>b</w:t></w:r>{Break}{Break}</w:p>" + P("c"), false, 3, "1 1 3" },
        { "trail-pbb", P("a") + Trailing("b") + P("c", "<w:pageBreakBefore/>"), false, 2, "1 1 2" },
        { "alone-pbb", P("a") + Alone() + P("c", "<w:pageBreakBefore/>"), false, 2, "1 1 2" },
        { "trail-sectnext", P("a") + Trailing("b", PageTestKit.Sect()) + P("c"), false, 2, "1 1 2" },
        { "alone-sectnext", P("a") + Alone(PageTestKit.Sect()) + P("c"), false, 2, "1 1 2" },
        { "trail-sectcont", P("a") + Trailing("b", PageTestKit.Sect()) + P("c"), true, 2, "1 1 2" },
        { "alone-sectcont", P("a") + Alone(PageTestKit.Sect()) + P("c"), true, 2, "1 1 2" },
        { "trail-then-sectmark", P("a") + Trailing("b") + Mark() + P("c"), false, 2, "1 1 1 2" },
        { "ab-sectmark", P("a") + P("b") + Alone() + Mark() + P("c"), false, 2, "1 1 1 1 2" },
        { "ab-sectmarkcont", P("a") + P("b") + Alone() + Mark() + P("c"), true, 2, "1 1 1 1 2" },
        { "ab-empty-sectmark", P("a") + Alone() + "<w:p/>" + Mark() + P("c"), false, 3, "1 1 2 2 3" },
        { "ab-sectmarktext", P("a") + Alone() + P("m", PageTestKit.Sect()) + P("c"), false, 3, "1 1 2 3" },
        { "ab-sectmarkcont-c", P("a") + Alone() + P("m", PageTestKit.Sect()) + P("c"), true, 2, "1 1 2 2" },
        { "first-sectmark", Alone() + Mark() + P("c"), false, 2, "1 1 2" },
        { "after-sect-alone", P("a", PageTestKit.Sect()) + Alone() + P("c"), false, 3, "1 2 3" },
        { "trail-trail-sectmark", P("a") + Alone() + Alone() + Mark() + P("c"), false, 3, "1 1 2 2 3" },
        { "middle", P("a") + $"<w:p><w:r><w:t>b</w:t></w:r>{Break}<w:r><w:t>d</w:t></w:r></w:p>" + P("c"), false, 2, "1 1 2" },
        { "lead", P("a") + $"<w:p>{Break}<w:r><w:t>d</w:t></w:r></w:p>" + P("c"), false, 2, "1 1 2" },
    };

    [Theory]
    [MemberData(nameof(Word))]
    public void ThePagesAroundABreakAreWords(string name, string body, bool continuous, int pages, string paragraphPages)
    {
        var model = LayoutModel.Document(body + End(continuous));
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);

        Assert.True(pages == layout.LaidOutPages, $"{name}: {layout.LaidOutPages} pages, Word has {pages}");
        Assert.Equal(paragraphPages, string.Join(' ', ParagraphPages(layout, model)));
    }

    // The paragraph after a break starts at the top of the next page, with its space before (Word keeps it after a manual break), and without a line of the break paragraph above it.
    [Fact]
    public void TheNextPageStartsWithTheNextParagraphAndItsSpaceBefore()
    {
        var plain = PageTestKit.Complete(P("a") + Trailing("b", "<w:spacing w:after=\"720\"/>") + P("c") + End(false));
        var spaced = PageTestKit.Complete(P("a") + Alone() + P("c", "<w:spacing w:before=\"720\"/>") + End(false));
        var top = PageTestKit.Complete(P("c") + End(false));

        Assert.Equal("c", Assert.Single(PageTestKit.Lines(plain.Page(1))));
        Assert.Equal(PageTestKit.Baselines(top.Page(0))[0], PageTestKit.Baselines(plain.Page(1))[0], 3);
        Assert.Equal(PageTestKit.Baselines(top.Page(0))[0] + 36f, PageTestKit.Baselines(spaced.Page(1))[0], 3);
    }

    // The caret behind a trailing break and the one behind an absorbed section mark have a place.
    [Fact]
    public void TheCaretBehindATrailingBreakAndInTheSectionMarkBehindItHasAPlace()
    {
        var model = LayoutModel.Document(P("a") + Trailing("b") + Mark() + P("c") + End(false));
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        PageTestKit.Finish(layout);
        var broken = (Paragraph)model.Body.Blocks[1];
        var mark = (Paragraph)model.Body.Blocks[2];

        Assert.Equal(0, layout.Caret(new TextPosition(StoryRef.Body, broken, 2), 0)?.Page);
        Assert.Equal(0, layout.Caret(new TextPosition(StoryRef.Body, mark, 0), 0)?.Page);
    }

    // The writing view keeps showing a break as it did: the empty line behind a trailing break stays.
    [Fact]
    public void TheWritingViewKeepsTheLineBehindATrailingBreak()
    {
        var layout = PageTestKit.Complete(P("a") + Trailing("b") + P("c") + End(false), options: new LayoutOptions(Mode: LayoutMode.Flow, FlowTextWidth: 520f));

        Assert.Equal(4, PageTestKit.Pages(layout).Sum(p => p.TextLines.Length));
    }

    public static TheoryData<string> Cases() => new()
    {
        "page-break-middle", "page-break-start", "page-break-end", "page-break-document-end", "page-break-heading-end", "page-break-heading-middle", "page-break-heading-start",
        "page-break-empty", "page-break-list-end", "page-break-list-middle", "page-break-list-start",
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ABreakAndThenEnterGiveWordsPages(string name)
    {
        var before = WordBreakFixtures.Load(name, "before");
        using var file = WordBreakFixtures.Open(before);
        var model = file.Model;
        var layout = await CompleteAsync(model);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p), format: new LayoutEffectiveFormat(model));
        var at = WordBreakFixtures.At(model, before.CaretParagraph, before.CaretOffset);

        var broken = editor.InsertPageBreak(new TextRange(at, at))!;
        await CheckAsync(layout, model, broken, name + " break");
        var expected = WordBreakFixtures.Load(name, "break");
        Assert.Equal(expected.Pages, layout.LaidOutPages);
        Assert.Equal(expected.ParagraphPages, ParagraphPages(layout, model));

        var split = editor.SplitParagraph(new TextRange(broken.Caret, broken.Caret));
        await CheckAsync(layout, model, split, name + " enter");
        var entered = WordBreakFixtures.Load(name, "enter");
        Assert.Equal(entered.Pages, layout.LaidOutPages);

        // At the end of a list item Word's automation added another item where Enter ends the list in Write (4.4a), so the paragraphs differ there; the pages do not.
        if (name != "page-break-list-end")
        {
            Assert.Equal(entered.ParagraphPages, ParagraphPages(layout, model));
        }

        await CheckAsync(layout, model, editor.History.Undo()!, name + " undo enter");
        await CheckAsync(layout, model, editor.History.Undo()!, name + " undo break");
        Assert.Equal(before.Pages, layout.LaidOutPages);
        await CheckAsync(layout, model, editor.History.Redo()!, name + " redo break");
        Assert.Equal(expected.Pages, layout.LaidOutPages);
    }

    // A line break, the text typed behind it, and both taken back and made again: after every step the incremental layout equals a full one.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(12, 12)]
    [InlineData(26, 26)]
    [InlineData(6, 12)]
    public async Task ALineBreakAndItsUndoAndRedoEqualAFullLayout(int from, int to)
    {
        using var file = WordBreakFixtures.Open(WordBreakFixtures.Load("page-break-middle", "before"));
        var model = file.Model;
        var layout = await CompleteAsync(model);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p), format: new LayoutEffectiveFormat(model));
        var selection = new TextRange(WordBreakFixtures.At(model, 2, from), WordBreakFixtures.At(model, 2, to));
        string Text() => string.Join('\n', PageTestKit.Pages(layout).Select(p => p.Text));
        var original = Text();

        var broken = editor.InsertLineBreak(selection)!;
        await CheckAsync(layout, model, broken, "line break");
        var made = Text();
        Assert.NotEqual(original, made);
        await CheckAsync(layout, model, editor.History.Undo()!, "undo line break");
        Assert.Equal(original, Text());
        var redone = editor.History.Redo()!;
        await CheckAsync(layout, model, redone, "redo line break");
        Assert.Equal(made, Text());

        await CheckAsync(layout, model, editor.InsertText(new TextRange(redone.Caret, redone.Caret), "typed"), "typed");
        await CheckAsync(layout, model, editor.History.Undo()!, "undo typed");
        Assert.Equal(made, Text());
        await CheckAsync(layout, model, editor.History.Redo()!, "redo typed");
    }

    // The file the check of 4.4b found: a paragraph that ends in a page break, then a split (numbering from the next paragraph). Word shows 2 pages.
    [Fact]
    public async Task ASplitAfterATrailingPageBreakAddsNoBlankPage()
    {
        var body = new StringBuilder();
        for (var i = 1; i <= 8; i++)
        {
            body.Append(P("Before the break " + i.ToString(CultureInfo.InvariantCulture)));
        }

        body.Append(Trailing("Last line of the page."));
        for (var i = 1; i <= 8; i++)
        {
            body.Append(P("After the break " + i.ToString(CultureInfo.InvariantCulture)));
        }

        var model = LayoutModel.Document(body.Append(End(false)).ToString());
        var layout = await CompleteAsync(model);
        Assert.Equal(2, layout.LaidOutPages);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
        var at = new TextPosition(StoryRef.Body, (Paragraph)model.Body.Blocks[9], 0);

        var result = editor.NumberPagesFrom(at, new PageNumbering(1, PageNumberFormat.Arabic, string.Empty))!;
        layout.Resection(2);
        await layout.LayOutRestAsync(null, CancellationToken.None);

        Assert.Equal(2, layout.LaidOutPages);
        LayoutOracle.AssertEqualToFull(layout, model, new LayoutOptions(), "split");
    }

    // Seeded edits over a document full of breaks at every kind of place (the end of a paragraph, of a section, of the document, before section marks and continuous sections): each one, laid out
    // incrementally, equals a full layout.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task EditsAroundBreaksEqualAFullLayout(int seed)
    {
        var random = new Random(seed * 7919);
        var body = new StringBuilder();
        for (var i = 0; i < 70; i++)
        {
            var words = string.Join(' ', Enumerable.Repeat("word", 1 + random.Next(random.Next(6) == 0 ? 400 : 60)));
            body.Append(random.Next(10) switch
            {
                0 => Alone(),
                1 => Trailing(words),
                2 => Mark(),
                3 => P(words, PageTestKit.Sect(random.Next(2) == 0 ? "<w:type w:val=\"continuous\"/>" : string.Empty)),
                4 => P(words, "<w:keepNext/>"),
                5 => Trailing(words, "<w:keepNext/>"),
                _ => P(words),
            });
        }

        var model = LayoutModel.Document(body.Append(End(seed % 2 == 0)).ToString());
        var layout = await CompleteAsync(model);
        var editor = new TextEditor(model, (s, p) => layout.ProjectionHost(s, p));
        var compared = 0;
        for (var step = 0; step < 120; step++)
        {
            var paragraphs = model.Body.Blocks.OfType<Paragraph>().ToList();
            var paragraph = paragraphs[random.Next(paragraphs.Count)];
            var length = ParagraphProjection.Build(paragraph, layout.ProjectionHost(StoryRef.Body, paragraph)).Text.Length;
            var offset = random.Next(3) switch { 0 => 0, 1 => length, _ => random.Next(length + 1) };
            var at = new TextPosition(StoryRef.Body, paragraph, offset);
            var range = new TextRange(at, at);
            var result = random.Next(8) switch
            {
                0 => editor.InsertPageBreak(range),
                1 => editor.InsertLineBreak(range),
                2 => editor.SplitParagraph(range),
                3 => editor.InsertText(range, "typed words "),
                4 => editor.Backspace(at, DeleteUnit.Cluster),
                5 => editor.DeleteForward(at, DeleteUnit.Cluster),
                6 => editor.History.Undo(),
                _ => editor.History.Redo(),
            };
            if (result is null || result.Changes.Count == 0)
            {
                continue;
            }

            // A step in ten leaves the layout where the edit stopped, so the next edit meets a layout that is not complete.
            foreach (var change in result.Changes)
            {
                layout.ApplyEdit(change, Math.Max(0, (layout.Locate(Math.Min(change.First, model.Body.Blocks.Count - 1))?.Page ?? 0) + random.Next(2)));
            }

            if (random.Next(10) == 0)
            {
                continue;
            }

            await layout.LayOutRestAsync(null, CancellationToken.None);
            LayoutOracle.AssertEqualToFull(layout, model, new LayoutOptions(), $"seed {seed} step {step}");
            compared++;
        }

        Assert.True(compared > 60, $"only {compared} steps compared");
    }

    private static async Task<DocumentLayout> CompleteAsync(WordDocument model)
    {
        var layout = DocumentLayout.Create(model, PageTestKit.ShippedFonts, new LayoutOptions());
        await layout.LayOutRestAsync(null, CancellationToken.None);
        return layout;
    }

    private static async Task CheckAsync(DocumentLayout layout, WordDocument model, EditResult result, string label)
    {
        foreach (var change in result.Changes)
        {
            layout.ApplyEdit(change, Math.Max(1, (layout.Locate(Math.Min(change.First, model.Body.Blocks.Count - 1))?.Page ?? 0) + 1));
        }

        await layout.LayOutRestAsync(null, CancellationToken.None);
        LayoutOracle.AssertEqualToFull(layout, model, new LayoutOptions(), label);
    }
}
