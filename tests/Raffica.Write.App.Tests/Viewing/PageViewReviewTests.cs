using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Commands;
using Xunit;
using DocumentLayout = Raffica.Write.Layout.DocumentLayout;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>All markup and Final in the page view (milestone 4.6a, task 12): a document with revisions opens with markup, one without does not, the switch rebuilds the layouts and keeps the caret and the scroll, and a ghost is no text.</summary>
public sealed class PageViewReviewTests : IDisposable
{
    private const string Author = "Ann";
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-write-review-view-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // The system cleans the temp folder.
        }
    }

    private static string Ins(int id, string text) => $"<w:ins w:id=\"{id}\" w:author=\"{Author}\" w:date=\"2026-01-01T00:00:00Z\"><w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r></w:ins>";

    private static string Del(int id, string text) => $"<w:del w:id=\"{id}\" w:author=\"{Author}\" w:date=\"2026-01-01T00:00:00Z\"><w:r><w:delText xml:space=\"preserve\">{text}</w:delText></w:r></w:del>";

    private static string Run(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    private static string Filler(int i) => Run($"Paragraph {i} has enough words in it to take most of a line of the page and then some more words so that it wraps onto a second line.");

    // "before " + a deletion + " after": the deleted words stand at offset 7 of the text "before  after".
    private static readonly string[] s_ghostParagraph = [Run("before "), Del(1, "GHOSTWORDS"), Run(" after")];

    private string Write(string name, IEnumerable<string[]> paragraphs)
    {
        var xml = paragraphs.Select(p => string.Concat(p)).ToArray();
        return StyledDocx.Write(_folder, name, StyledDocx.Styles, xml);
    }

    private string WithRevisions(int paragraphs = 12) =>
        Write("with.docx", Enumerable.Range(0, paragraphs).Select(i => i == 0 ? s_ghostParagraph : new[] { Filler(i) }));

    private string WithoutRevisions(int paragraphs = 12) =>
        Write("without.docx", Enumerable.Range(0, paragraphs).Select(i => i == 0 ? new[] { Run("before "), Run(" after") } : new[] { Filler(i) }));

    // 3000 paragraphs: only a prefix is read for the first page. The revision is in paragraph 2 (or, for "late", in the last one).
    private string Long(string name, bool early, bool late) =>
        Write(name, Enumerable.Range(0, 3000).Select(i => early && i == 2 ? s_ghostParagraph : late && i == 2999 ? new[] { Filler(i), Ins(7, "late") } : new[] { Filler(i) }));

    private static async Task<ViewHarness> OpenWholeAsync(string path, WriteView mode = WriteView.Page)
    {
        var harness = new ViewHarness(path, 900, 600, mode);
        harness.View.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        harness.View.Runner.Start();
        await ViewHarness.WaitAsync(() => harness.View.Runner.FullModelReady || harness.View.Runner.IsFaulted, 30000);
        Assert.True(harness.View.Runner.FullModelReady);
        var layout = harness.View.Runner.PageLayout;
        await ViewHarness.WaitAsync(() => layout.IsComplete, 30000);
        return harness;
    }

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static double Scale(PageView view) => view.Zoom * 96 / 72;

    private static Point ViewPoint(PageView view, int page, double x, double y)
    {
        var rect = view.PageBounds(page)!.Value;
        return new Point(rect.X + (x * Scale(view)), rect.Y + (y * Scale(view)));
    }

    private static IEnumerable<GlyphRunItem> GhostRuns(DocumentLayout layout, int page)
    {
        var color = AuthorColors.For(Author);
        return layout.Page(page).Items.OfType<GlyphRunItem>().Where(g => g.Color == color);
    }

    private static string TextOf(DocumentLayout layout, Paragraph paragraph) => ParagraphProjection.Build(paragraph, layout.ProjectionHost(StoryRef.Body, paragraph)).Text;

    [AvaloniaFact]
    public async Task ADocumentWithRevisionsOpensWithMarkupAndOneWithoutDoesNot()
    {
        using var with = new ViewHarness(WithRevisions());
        Assert.True(with.Tab.Layout.Markup);
        Assert.True(with.View.Runner.PageLayout.Markup);
        Assert.NotEmpty(GhostRuns(with.Tab.Layout, 0));

        using var without = new ViewHarness(WithoutRevisions());
        Assert.False(without.Tab.Layout.Markup);

        // A revision beyond the prefix is found once the whole file is open: no scan of the whole file stands before the first page.
        using var late = new ViewHarness(Long("late.docx", early: false, late: true));
        Assert.True(late.Tab.Docx.IsPrefix);
        Assert.False(late.Tab.Layout.Markup);
        late.View.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        late.View.Runner.Start();
        await ViewHarness.WaitAsync(() => late.View.Runner.FullModelReady, 30000);
        await ViewHarness.WaitAsync(() => late.View.Runner.PageLayout.Markup, 30000);
        late.View.Mode = WriteView.Writing;
        await ViewHarness.WaitAsync(() => late.View.Runner.FlowLayout is not null, 30000);
        Assert.True(late.View.Runner.FlowLayout!.Markup);

        // A file with no revision shows no difference in either view: the strips keep their width.
        using var plain = await OpenWholeAsync(WithoutRevisions());
        Assert.False(plain.View.Runner.PageLayout.Markup);
        plain.View.Mode = WriteView.Writing;
        await ViewHarness.WaitAsync(() => plain.View.Runner.FlowLayout is not null, 30000);
        Assert.False(plain.View.Runner.FlowLayout!.Markup);
    }

    [AvaloniaFact]
    public async Task TogglingMarkupKeepsTheCaretAndTheScroll()
    {
        using var fixture = new WindowFixture();
        var path = Write("long.docx", Enumerable.Range(0, 200).Select(i => i % 4 == 0 ? new[] { Filler(i), Del(i + 1000, string.Join(" ", Enumerable.Repeat("deleted words that take room of their own in the markup view", 6))) } : new[] { Filler(i) }));
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        var view = window.ActiveView!;
        view.ScrollToAnchor(new ViewAnchor(100, 0));
        await WindowFixture.WaitAsync(() => !view.IsWaitingForAnchor);
        var session = tab.EnsureEditor();
        _ = session.Selection; // binds the editor
        var caret = new TextPosition(StoryRef.Body, (Paragraph)tab.Docx.Model.Body.Blocks[103], 5);
        session.SetSelection(new TextRange(caret, caret));
        WindowFixture.Pump();
        Assert.True(window.MarkupOn);
        Assert.True(tab.Runner.PageLayout.Markup);
        // Where the block that was scrolled to stands on the screen: it stays there while deleted text comes and goes above and below it.
        double Screen() => view.Scroller!.OffsetOf(new ViewAnchor(100, 0))!.Value - view.OffsetY;
        var stands = Screen();
        var anchor = view.CaretAnchor;
        Assert.NotNull(view.CaretBarBounds);
        var revision = tab.Runner.PageLayout.Revision;
        var pagesWith = tab.Runner.PageLayout.LaidOutPages;

        Command(window, WriteCommandIds.ShowMarkup).Run!();
        await WindowFixture.WaitAsync(() => !view.IsWaitingForAnchor);
        Assert.False(window.MarkupOn);
        Assert.False(tab.Runner.PageLayout.Markup);
        Assert.True(tab.Runner.PageLayout.Revision > revision);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsComplete);
        Assert.True(tab.Runner.PageLayout.LaidOutPages < pagesWith);
        Assert.Equal(stands, Screen(), 0.5);
        Assert.Equal(anchor, view.CaretAnchor);
        Assert.Same(caret.Paragraph, session.Caret!.Value.Paragraph);
        Assert.Equal(5, session.Caret.Value.Offset);
        Assert.NotNull(view.CaretBarBounds);

        Command(window, WriteCommandIds.ShowMarkup).Run!();
        await WindowFixture.WaitAsync(() => !view.IsWaitingForAnchor);
        Assert.True(window.MarkupOn);
        Assert.True(tab.Runner.PageLayout.Markup);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsComplete);
        Assert.Equal(pagesWith, tab.Runner.PageLayout.LaidOutPages);
        Assert.Equal(stands, Screen(), 0.5);
        Assert.Equal(anchor, view.CaretAnchor);
    }

    [AvaloniaFact]
    public async Task TypingNextToAGhostGoesIntoTheVisibleText()
    {
        using var h = await OpenWholeAsync(WithRevisions());
        var view = h.View;
        var paragraph = (Paragraph)h.Tab.Docx.Model.Body.Blocks[0];
        var layout = view.Runner.PageLayout;
        Assert.Equal("before  after", TextOf(layout, paragraph));
        Assert.NotEmpty(GhostRuns(layout, 0));

        var session = h.Tab.EnsureEditor();
        _ = session.Selection; // binds the editor
        var at = new TextPosition(StoryRef.Body, paragraph, 7);
        session.SetSelection(new TextRange(at, at));
        view.Focus();
        h.Window.KeyTextInput("X");
        ViewHarness.Pump();

        // The letter is in the visible text, at the offset the ghost stands at; the deleted words are still deleted and still drawn, and the caret is behind the letter.
        var edited = (Paragraph)h.Tab.Docx.Model.Body.Blocks[0];
        layout = view.Runner.PageLayout;
        Assert.Equal("before X after", TextOf(layout, edited));
        Assert.Equal(8, session.Caret!.Value.Offset);
        Assert.Single(TrackedChanges.List(h.Tab.Docx.Model.Body), r => r.Kind == RevisionKind.Delete);
        Assert.NotEmpty(GhostRuns(layout, 0));
    }

    [AvaloniaFact]
    public async Task ClickingOnAGhostPlacesTheCaretAtItsOffset()
    {
        using var h = await OpenWholeAsync(WithRevisions());
        var view = h.View;
        var layout = view.Runner.PageLayout;
        var ghost = GhostRuns(layout, 0).First();
        var glyphs = ghost.Xs.Span;
        var middle = ghost.X + (glyphs[^1] / 2);
        var point = ViewPoint(view, 0, middle, ghost.Baseline - 3);
        h.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        ViewHarness.Pump();

        var paragraph = (Paragraph)h.Tab.Docx.Model.Body.Blocks[0];
        Assert.NotNull(view.Caret);
        Assert.Same(paragraph, view.Caret!.Value.Paragraph);
        Assert.Equal(7, view.Caret.Value.Offset);
        Assert.True(view.Selection!.Value.IsEmpty);
    }

    [AvaloniaFact]
    public async Task TheFirstPageIsNotSlowerWithMarkup()
    {
        // The first page of a long file with a revision on it is made from the prefix alone: the layout has only page 1 and was made once, the whole file is not read and the whole body is not scanned.
        // The harness never starts the runner, so the rest of the file stays closed by itself; only the first-sharp-page event is asynchronous (the render thread draws page 1, then the event is posted at Background priority), so it is waited for like the siblings do.
        using var h = new ViewHarness(Long("long-early.docx", early: true, late: false));
        await ViewHarness.WaitAsync(() => h.FirstSharpCount > 0, 30000);
        Assert.True(h.Tab.Docx.IsPrefix);
        Assert.True(h.Tab.Layout.Markup);
        Assert.Equal(1, h.Tab.Layout.LaidOutPages);
        Assert.False(h.Tab.Layout.IsComplete);
        Assert.Equal(1, h.Work.LayoutsCreated);
        Assert.False(h.Tab.Runner.FullModelReady);
        Assert.True(h.FirstSharpCount > 0);
        Assert.NotEmpty(GhostRuns(h.Tab.Layout, 0));
    }

    [AvaloniaFact]
    public async Task TheSwitchReachesTheStripsAndAPagesLayoutMadeLater()
    {
        using var h = await OpenWholeAsync(WithRevisions(), WriteView.Writing);
        var view = h.View;
        await ViewHarness.WaitAsync(() => view.Runner.FlowLayout is { IsComplete: true }, 30000);
        Assert.True(view.Runner.FlowLayout!.Markup);
        Assert.NotEmpty(GhostRuns(view.Runner.FlowLayout, 0));
        var paragraph = (Paragraph)h.Tab.Docx.Model.Body.Blocks[0];

        // The deleted words are drawn in the strips too and the letter typed next to them goes into the visible text; the strips layout the edit leaves behind is made again with the markup.
        var session = h.Tab.EnsureEditor();
        _ = session.Selection;
        var at = new TextPosition(StoryRef.Body, paragraph, 7);
        session.SetSelection(new TextRange(at, at));
        view.Focus();
        h.Window.KeyTextInput("Y");
        ViewHarness.Pump();
        Assert.Equal("before Y after", TextOf(view.Runner.FlowLayout!, (Paragraph)h.Tab.Docx.Model.Body.Blocks[0]));
        Assert.NotEmpty(GhostRuns(view.Runner.FlowLayout, 0));

        // Back in the pages the stale layout is made again over the edited model with the markup on.
        view.Mode = WriteView.Page;
        await ViewHarness.WaitAsync(() => !view.Runner.PageLayoutIsStale && view.Runner.PageLayout is { LaidOutPages: > 0 }, 30000);
        Assert.True(view.Runner.PageLayout.Markup);
        Assert.NotEmpty(GhostRuns(view.Runner.PageLayout, 0));

        // Final in the strips: no ghost, and the strips are as wide as they are for a file with no revision.
        view.SetMarkup(false);
        view.Mode = WriteView.Writing;
        await ViewHarness.WaitAsync(() => view.Runner.FlowLayout is { LaidOutPages: > 0 }, 30000);
        Assert.False(view.Runner.FlowLayout!.Markup);
        Assert.Empty(GhostRuns(view.Runner.FlowLayout, 0));
        using var plain = await OpenWholeAsync(WithoutRevisions(), WriteView.Writing);
        await ViewHarness.WaitAsync(() => plain.View.Runner.FlowLayout is { LaidOutPages: > 0 }, 30000);
        Assert.Equal(plain.View.Runner.FlowLayout!.Page(0).Width, view.Runner.FlowLayout.Page(0).Width);
    }

    [AvaloniaFact]
    public async Task ADocumentWithNoRevisionIsNotLaidOutAgainWhenTheSwitchIsPressed()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WithoutRevisions())).Tab;
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        var layout = tab.Runner.PageLayout;
        var revision = layout.Revision;
        Assert.Equal(0, tab.Runner.MarkupScans);

        Command(window, WriteCommandIds.ShowMarkup).Run!();
        WindowFixture.Pump();
        Command(window, WriteCommandIds.ShowMarkup).Run!();
        WindowFixture.Pump();
        Assert.Same(layout, tab.Runner.PageLayout);
        Assert.Equal(revision, layout.Revision);
        Assert.False(layout.Markup);
    }

    [AvaloniaFact]
    public async Task AWindowThatShowsFinalOpensTheNextDocumentInFinalAndTheSwitchBringsTheMarkupBack()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var first = Assert.IsType<Opened>(await window.Flow.OpenAsync(WithRevisions())).Tab;
        first.Runner.Start();
        await WindowFixture.WaitAsync(() => first.Runner.FullModelReady);
        Command(window, WriteCommandIds.ShowMarkup).Run!();
        WindowFixture.Pump();
        Assert.False(window.MarkupOn);
        Assert.False(first.Runner.PageLayout.Markup);

        var second = Assert.IsType<Opened>(await window.Flow.OpenAsync(Write("second.docx", [s_ghostParagraph, [Filler(1)]]))).Tab;
        WindowFixture.Pump();
        Assert.False(second.Runner.PageLayout.Markup);
        Assert.Empty(GhostRuns(second.Runner.PageLayout, 0));

        // The tab that is not shown follows the switch as well, and so does the one that is.
        Command(window, WriteCommandIds.ShowMarkup).Run!();
        WindowFixture.Pump();
        Assert.True(window.MarkupOn);
        Assert.True(second.Runner.PageLayout.Markup);
        Assert.True(first.Runner.PageLayout.Markup);
        Assert.NotEmpty(GhostRuns(second.Runner.PageLayout, 0));
        Assert.NotEmpty(GhostRuns(first.Runner.PageLayout, 0));
    }

    [AvaloniaFact]
    public async Task ASwitchPressedWhileTheFileIsStillOpeningIsAppliedWhenItIsOpen()
    {
        using var h = new ViewHarness(Long("long-switch.docx", early: true, late: false));
        Assert.True(h.Tab.Docx.IsPrefix);
        Assert.True(h.Tab.Layout.Markup);
        var layout = h.Tab.Layout;

        // The whole file is not open: the choice is only remembered, page 1 is as it was, nothing waited for the file.
        h.View.SetMarkup(false);
        Assert.False(h.Tab.Runner.FullModelReady);
        Assert.Same(layout, h.Tab.Runner.PageLayout);
        Assert.True(layout.Markup);
        Assert.False(h.Tab.Runner.MarkupShown);

        h.View.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        h.View.Runner.Start();
        await ViewHarness.WaitAsync(() => h.View.Runner.FullModelReady, 30000);
        Assert.False(h.View.Runner.PageLayout.Markup);
        Assert.Empty(GhostRuns(h.View.Runner.PageLayout, 0));
        Assert.Equal(0, h.View.Runner.MarkupScans);
    }

    [AvaloniaFact]
    public async Task TheWholeFileIsWalkedOnceAndOnlyWhenTheFirstReadHeldNoRevision()
    {
        using var late = new ViewHarness(Long("late-scan.docx", early: false, late: true));
        late.View.Runner.Start();
        await ViewHarness.WaitAsync(() => late.View.Runner.FullModelReady, 30000);
        Assert.Equal(1, late.View.Runner.MarkupScans);

        using var none = new ViewHarness(Long("none-scan.docx", early: false, late: false));
        none.View.Runner.Start();
        await ViewHarness.WaitAsync(() => none.View.Runner.FullModelReady, 30000);
        Assert.Equal(1, none.View.Runner.MarkupScans);
        Assert.False(none.View.Runner.PageLayout.Markup);

        using var early = new ViewHarness(Long("early-scan.docx", early: true, late: false));
        early.View.Runner.Start();
        await ViewHarness.WaitAsync(() => early.View.Runner.FullModelReady, 30000);
        Assert.Equal(0, early.View.Runner.MarkupScans);
        Assert.True(early.View.Runner.PageLayout.Markup);
    }
}
