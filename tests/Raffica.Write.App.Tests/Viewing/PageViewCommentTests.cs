using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Commands;
using Xunit;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>
/// The anchor marks of the comments (milestone 4.6b, Task 8): a thread that is not resolved is filled with the colour of its author over the pages in view, stronger for the selected one, resolved threads have no fill, a frame
/// and a pointer move read no model, and the fill never enters a laid out page (print and export lay out the same pages and see none of it).
/// </summary>
public sealed class PageViewCommentTests : IDisposable
{
    private static readonly CommentAuthor Ann = new("Ann Test", "AT");
    private static readonly CommentAuthor Bob = new(new[] { "Bob", "Bea Test", "Carl Test", "Dora Test", "Emil Test", "Fay Test", "Gus Test", "Hal Test", "Ivy Test" }.First(n => AuthorColors.For(n) != AuthorColors.For("Ann Test")), "B");
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-write-commentmarks-").FullName;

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

    private static string R(string text) => $"<w:r><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    // Three paragraphs, each on a page of its own.
    private ViewHarness Open(int paragraphs = 3)
    {
        var inner = Enumerable.Range(0, paragraphs).Select(i => (i > 0 ? "<w:pPr><w:pageBreakBefore/></w:pPr>" : string.Empty) + R($"Paragraph number {i} has some words to mark")).ToArray();
        var path = StyledDocx.Write(_folder, Guid.NewGuid().ToString("N") + ".docx", StyledDocx.Styles, inner);
        var h = new ViewHarness(path);
        h.Tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        return h;
    }

    private static Paragraph P(ViewHarness h, int index) => (Paragraph)h.Tab.Docx.Model.Body.Blocks[index];

    private static TextRange Range(ViewHarness h, int paragraph, int from, int to) => new(new TextPosition(StoryRef.Body, P(h, paragraph), from), new TextPosition(StoryRef.Body, P(h, paragraph), to));

    private static void Comment(ViewHarness h, int paragraph, int from, int to, string text, CommentAuthor? author = null)
    {
        var session = h.Tab.EnsureEditor();
        _ = session.Selection;
        var range = Range(h, paragraph, from, to);
        session.SetSelection(range);
        Assert.NotNull(h.View.ApplyOperation(ed => ed.AddComment(range, text, author ?? Ann)));
        ViewHarness.Pump();
    }

    private static void Show(ViewHarness h)
    {
        ViewHarness.Pump();
        h.View.FlushCommentMarks();
        ViewHarness.Pump();
    }

    private static uint Blend(uint paper, uint ink, double alpha)
    {
        static uint Channel(uint a, uint b, double t) => (uint)Math.Round((a * (1 - t)) + (b * t));
        return 0xFF000000 | (Channel((paper >> 16) & 0xFF, (ink >> 16) & 0xFF, alpha) << 16) | (Channel((paper >> 8) & 0xFF, (ink >> 8) & 0xFF, alpha) << 8) | Channel(paper & 0xFF, ink & 0xFF, alpha);
    }

    private static uint Paper(FrameShot shot)
    {
        var counts = new Dictionary<uint, int>();
        for (var y = 0; y < shot.Height; y += 3)
        {
            for (var x = 0; x < shot.Width; x += 3)
            {
                var c = shot.At(x, y);
                counts[c] = counts.GetValueOrDefault(c) + 1;
            }
        }

        return counts.Where(p => p.Key != ViewHarness.Desk.ToUInt32()).OrderByDescending(p => p.Value).First().Key;
    }

    // What a failed tint check needs to be understood from a CI log alone: the numbers of the frame and of the view, never a word of the document (the test's own text is invented).
    private static string Diagnosis(ViewHarness h, FrameShot shot, uint paper, uint tint)
    {
        var counts = new Dictionary<uint, int>();
        var nearest = int.MaxValue;
        for (var y = 0; y < shot.Height; y++)
        {
            for (var x = 0; x < shot.Width; x++)
            {
                var c = shot.At(x, y);
                counts[c] = counts.GetValueOrDefault(c) + 1;
                var distance = Math.Max(Math.Abs((int)((c >> 16) & 0xFF) - (int)((tint >> 16) & 0xFF)), Math.Max(Math.Abs((int)((c >> 8) & 0xFF) - (int)((tint >> 8) & 0xFF)), Math.Abs((int)(c & 0xFF) - (int)(tint & 0xFF))));
                nearest = Math.Min(nearest, distance);
            }
        }

        var top = string.Join(" ", counts.OrderByDescending(p => p.Value).Take(6).Select(p => $"{p.Key:X8}x{p.Value}"));
        var key = h.View.VisiblePagesKey();
        var within = (int tolerance) => counts.Where(p => Math.Max(Math.Abs((int)((p.Key >> 16) & 0xFF) - (int)((tint >> 16) & 0xFF)), Math.Max(Math.Abs((int)((p.Key >> 8) & 0xFF) - (int)((tint >> 8) & 0xFF)), Math.Abs((int)(p.Key & 0xFF) - (int)(tint & 0xFF)))) <= tolerance).Sum(p => p.Value);
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"tint {tint:X8} paper {paper:X8} ink {AuthorColors.For(Ann.Name):X8}; pixels within 2/6/12 of the tint {within(2)}/{within(6)}/{within(12)}, nearest colour distance {nearest}, most common colours {top}; "
            + $"frame {shot.Width}x{shot.Height} rgba={shot.IsRgba}; view {h.View.Bounds.Width:0.#}x{h.View.Bounds.Height:0.#} zoom {h.View.Zoom:0.###} mode {h.View.ZoomMode} offsetY {h.View.OffsetY:0.#} contentHeight {h.View.ContentHeight:0.#}; pages in view {key.First}-{key.Last}; "
            + $"marked threads {h.View.MarkedCommentThreads} builds {h.View.CommentMarkBuilds} box passes {h.View.CommentBoxPasses} boxes known for pages 0/1/2 {h.View.CommentBoxesKnownFor(0)}/{h.View.CommentBoxesKnownFor(1)}/{h.View.CommentBoxesKnownFor(2)}; scale {RenderScaling(h):0.##}");
    }

    private static double RenderScaling(ViewHarness h) => Avalonia.Controls.TopLevel.GetTopLevel(h.View)?.RenderScaling ?? 1.0;

    private static int Tinted(FrameShot shot, uint color)
    {
        var count = 0;
        for (var y = 0; y < shot.Height; y++)
        {
            for (var x = 0; x < shot.Width; x++)
            {
                var c = shot.At(x, y);
                if (Math.Abs((int)((c >> 16) & 0xFF) - (int)((color >> 16) & 0xFF)) <= 2 && Math.Abs((int)((c >> 8) & 0xFF) - (int)((color >> 8) & 0xFF)) <= 2 && Math.Abs((int)(c & 0xFF) - (int)(color & 0xFF)) <= 2)
                {
                    count++;
                }
            }
        }

        return count;
    }

    [AvaloniaFact]
    public async Task TheAnchorFillIsDrawnForThePagesInViewOnly()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        var paper = Paper(h.Capture());
        Comment(h, 0, 10, 20, "near");
        Comment(h, 2, 10, 20, "far");

        // The edit of the second comment puts the caret on page 2 and the view follows it there when the layout shows the caret already (it does or does not, depending on timing: the view stood at the last page
        // on macOS and on some runs elsewhere, with page 0 and its mark out of the frame). The test is about a view at the top, so it puts it there.
        h.View.ScrollToPage(0);
        Show(h);
        Assert.Equal(0, h.View.OffsetY);
        Assert.Equal(2, h.View.MarkedCommentThreads);

        var ink = AuthorColors.For(Ann.Name);

        // The marks are drawn in the first frame after the read, or in the next one when a dispatcher job of the page view comes between (a slow machine): wait for the frame that shows them.
        var tint = Blend(paper, ink, PageView.CommentMarkOpacity);
        var shot = h.Capture();
        for (var waited = 0; waited < 10000 && Tinted(shot, tint) <= 50; waited += 10)
        {
            await Task.Delay(10);
            shot = h.Capture();
        }

        Assert.True(Tinted(shot, tint) > 50, "the mark of the first thread is on the page in view: " + Diagnosis(h, shot, paper, tint));

        // Only the pages in view had their boxes worked out; the far page waits until it is scrolled to. The pages the draws touched count, not how many draws it took to get there.
        Assert.True(h.View.CommentBoxesKnownFor(0), "the page in view has its boxes");
        Assert.False(h.View.CommentBoxesKnownFor(2), "the far page waits");
        var passes = h.View.CommentBoxPasses;
        _ = h.Capture();
        Assert.Equal(passes, h.View.CommentBoxPasses);
        h.View.ScrollToPage(2);
        ViewHarness.Pump();
        _ = h.Capture();
        Assert.True(h.View.CommentBoxesKnownFor(2), "scrolled to, the far page has its boxes");
        Assert.True(h.View.CommentBoxPasses > passes);
    }

    [AvaloniaFact]
    public async Task TheSelectedThreadIsStrongerAndEachAuthorHasItsOwnColour()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        var paper = Paper(h.Capture());
        Comment(h, 0, 10, 20, "ann", Ann);
        Comment(h, 0, 25, 35, "bob", Bob);
        var session = h.Tab.EnsureEditor();
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(h, 1), 0), new TextPosition(StoryRef.Body, P(h, 1), 0)));
        Show(h);
        var annInk = AuthorColors.For(Ann.Name);
        var bobInk = AuthorColors.For(Bob.Name);
        Assert.NotEqual(annInk, bobInk);
        var weak = h.Capture();
        Assert.True(Tinted(weak, Blend(paper, annInk, PageView.CommentMarkOpacity)) > 20);
        Assert.True(Tinted(weak, Blend(paper, bobInk, PageView.CommentMarkOpacity)) > 20);
        Assert.Null(h.View.SelectedCommentMark);

        // The caret in the range of Ann's comment makes that one stronger, with no new read of the model.
        var builds = h.View.CommentMarkBuilds;
        var at = new TextPosition(StoryRef.Body, P(h, 0), 15);
        session.SetSelection(new TextRange(at, at));
        ViewHarness.Pump();
        Assert.Equal("ann", CommentText.PlainText(h.View.SelectedCommentMark!));
        var strong = h.Capture();
        Assert.True(Tinted(strong, Blend(paper, annInk, PageView.CommentSelectedMarkOpacity)) > 20);
        Assert.Equal(0, Tinted(strong, Blend(paper, annInk, PageView.CommentMarkOpacity)));
        Assert.True(Tinted(strong, Blend(paper, bobInk, PageView.CommentMarkOpacity)) > 20);
        Assert.Equal(builds, h.View.CommentMarkBuilds);
    }

    [AvaloniaFact]
    public async Task ResolvedThreadsDrawNoFill()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        var paper = Paper(h.Capture());
        Comment(h, 0, 10, 20, "open");
        Comment(h, 0, 25, 35, "closed", Bob);
        var session = h.Tab.EnsureEditor();
        var closed = h.Tab.Docx.Model.Comments!.Comments.Single(c => CommentText.PlainText(c) == "closed");
        Assert.True(h.View.RunCommentRow(new Raffica.Write.Panes.CommentRowAction(Raffica.Write.Panes.CommentRowCommand.Resolve, closed)));
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(h, 1), 0), new TextPosition(StoryRef.Body, P(h, 1), 0)));
        Show(h);

        Assert.Equal(1, h.View.MarkedCommentThreads);
        var shot = h.Capture();
        Assert.True(Tinted(shot, Blend(paper, AuthorColors.For(Ann.Name), PageView.CommentMarkOpacity)) > 20);
        Assert.Equal(0, Tinted(shot, Blend(paper, AuthorColors.For(Bob.Name), PageView.CommentMarkOpacity)));
        Assert.Equal(0, Tinted(shot, Blend(paper, AuthorColors.For(Bob.Name), PageView.CommentSelectedMarkOpacity)));
    }

    [AvaloniaFact]
    public async Task APointerMoveReadsNoModel()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        Comment(h, 0, 10, 20, "near");
        Show(h);
        _ = h.Capture();
        var editor = h.Tab.EnsureEditor().Editor;
        var (builds, passes, moves) = (h.View.CommentMarkBuilds, h.View.CommentBoxPasses, h.Tab.Docx.Model.Edits.Moves);
        var (walks, lookups) = (editor.CommentWalks, editor.CommentLookups);
        var rendered = h.View.OverlayRenderCount;

        for (var i = 0; i < 20; i++)
        {
            h.Window.MouseMove(new Point(100 + (i * 7), 150 + (i * 3)));
            ViewHarness.Pump();
        }

        _ = h.Capture();
        _ = h.Capture();
        Assert.Equal(builds, h.View.CommentMarkBuilds);
        Assert.Equal(passes, h.View.CommentBoxPasses);
        Assert.Equal(moves, h.Tab.Docx.Model.Edits.Moves);
        Assert.Equal(walks, editor.CommentWalks);
        Assert.Equal(lookups, editor.CommentLookups);
        Assert.True(h.View.OverlayRenderCount >= rendered);
    }

    [AvaloniaFact]
    public async Task CaretMovesAndScrollsWithCurrentMarksAskTheEditorNothing()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        Comment(h, 0, 10, 20, "near");
        Show(h);
        var session = h.Tab.EnsureEditor();
        var editor = session.Editor;
        _ = h.Capture();
        var (walks, lookups, builds) = (editor.CommentWalks, editor.CommentLookups, h.View.CommentMarkBuilds);

        // Caret moves in and out of the comment, scrolls and a zoom change: the stronger thread follows the caret and the editor is not asked.
        for (var i = 0; i < 30; i++)
        {
            var at = new TextPosition(StoryRef.Body, P(h, i % 3), 5 + (i % 20));
            session.SetSelection(new TextRange(at, at));
            ViewHarness.Pump();
        }

        var inside = new TextPosition(StoryRef.Body, P(h, 0), 15);
        session.SetSelection(new TextRange(inside, inside));
        ViewHarness.Pump();
        Assert.Equal("near", CommentText.PlainText(h.View.SelectedCommentMark!));
        var outside = new TextPosition(StoryRef.Body, P(h, 1), 3);
        session.SetSelection(new TextRange(outside, outside));
        ViewHarness.Pump();
        Assert.Null(h.View.SelectedCommentMark);
        h.View.ScrollToPage(1);
        ViewHarness.Pump();
        h.View.ScrollToPage(2);
        ViewHarness.Pump();
        h.View.ScrollToPage(0);
        ViewHarness.Pump();
        _ = h.Capture();
        Assert.Equal(walks, editor.CommentWalks);
        Assert.Equal(lookups, editor.CommentLookups);
        Assert.Equal(builds, h.View.CommentMarkBuilds);

        // After an edit the marks are read once on the pause, and with one walk of the document (the editor's), not two.
        Assert.NotNull(h.View.ApplyOperation(ed => ed.InsertText(new TextRange(outside, outside), "x")));
        ViewHarness.Pump();
        var walksBefore = editor.CommentWalks;
        h.View.FlushCommentMarks();
        ViewHarness.Pump();
        Assert.Equal(builds + 1, h.View.CommentMarkBuilds);
        Assert.True(editor.CommentWalks - walksBefore <= 1, "one walk of the comments per pause");
    }

    [AvaloniaFact]
    public async Task ExtendingTheSelectionInALongDocumentDoesNotLookTheCaretUpPerKey()
    {
        var inner = Enumerable.Range(0, 400).Select(i => R($"Paragraph number {i} has some words to mark")).ToArray();
        var path = StyledDocx.Write(_folder, Guid.NewGuid().ToString("N") + ".docx", StyledDocx.Styles, inner);
        using var h = new ViewHarness(path);
        h.Tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        await h.LayOutEverythingAsync();
        Comment(h, 350, 10, 20, "far away");
        Show(h);
        var session = h.Tab.EnsureEditor();
        var editor = session.Editor;
        var start = new TextPosition(StoryRef.Body, P(h, 2), 0);
        session.SetSelection(new TextRange(start, start));
        ViewHarness.Pump();
        _ = h.Capture();
        var (walks, lookups) = (editor.CommentWalks, editor.CommentLookups);

        // Shift and the arrow keys, as typed: each key changes the selection and no key asks the editor for the comment at the caret.
        h.View.Focus();
        for (var i = 0; i < 60; i++)
        {
            h.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
            ViewHarness.Pump();
        }

        Assert.NotNull(session.Selection);
        Assert.False(session.Selection!.Value.IsEmpty);
        Assert.Equal(walks, editor.CommentWalks);
        Assert.Equal(lookups, editor.CommentLookups);
    }

    [AvaloniaFact]
    public async Task TheBoxesAreKeptForALayoutRevisionAndTheMarksAreReadAgainOnlyAfterAnEdit()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        Comment(h, 0, 10, 20, "near");
        Show(h);
        _ = h.Capture();
        var (builds, passes) = (h.View.CommentMarkBuilds, h.View.CommentBoxPasses);
        for (var i = 0; i < 3; i++)
        {
            h.View.InvalidateVisual();
            _ = h.Capture();
        }

        Assert.Equal(passes, h.View.CommentBoxPasses);
        Assert.Equal(builds, h.View.CommentMarkBuilds);

        // A typed character is an edit: nothing is drawn from the older state, and one read after the pause draws again.
        var session = h.Tab.EnsureEditor();
        var at = new TextPosition(StoryRef.Body, P(h, 1), 3);
        session.SetSelection(new TextRange(at, at));
        Assert.NotNull(h.View.ApplyOperation(ed => ed.InsertText(new TextRange(at, at), "x")));
        ViewHarness.Pump();
        Assert.Equal(0, h.View.MarkedCommentThreads);
        h.View.FlushCommentMarks();
        ViewHarness.Pump();
        Assert.Equal(1, h.View.MarkedCommentThreads);
        Assert.Equal(builds + 1, h.View.CommentMarkBuilds);
    }

    [AvaloniaFact]
    public async Task AResolveAndItsUndoAndRedoReadTheMarksAgainOnTheirOwnAfterThePause()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        Comment(h, 0, 10, 20, "near");
        Show(h);
        Assert.Equal(1, h.View.MarkedCommentThreads);
        h.View.CommentRefreshDelay = TimeSpan.FromMilliseconds(1);
        var root = h.Tab.Docx.Model.Comments!.Comments.Single();

        // Nothing but the state of the comment changes: no key, no caret move, no flush by hand. The session says the document changed, the view asks for a read, and the thread has no fill.
        var builds = h.View.CommentMarkBuilds;
        Assert.True(h.View.RunCommentRow(new Raffica.Write.Panes.CommentRowAction(Raffica.Write.Panes.CommentRowCommand.Resolve, root)));
        await ViewHarness.WaitAsync(() =>
        {
            ViewHarness.Pump();
            return h.View.CommentMarkBuilds > builds;
        });
        Assert.True(h.Tab.Docx.Model.Comments!.Comments.Single().Done);
        Assert.Equal(0, h.View.MarkedCommentThreads);

        builds = h.View.CommentMarkBuilds;
        Assert.NotNull(h.View.ApplyOperation(ed => ed.History.Undo()));
        await ViewHarness.WaitAsync(() =>
        {
            ViewHarness.Pump();
            return h.View.MarkedCommentThreads == 1;
        });
        Assert.True(h.View.CommentMarkBuilds > builds);

        builds = h.View.CommentMarkBuilds;
        Assert.NotNull(h.View.ApplyOperation(ed => ed.History.Redo()));
        await ViewHarness.WaitAsync(() =>
        {
            ViewHarness.Pump();
            return h.View.CommentMarkBuilds > builds;
        });
        Assert.Equal(0, h.View.MarkedCommentThreads);
    }

    [AvaloniaFact]
    public async Task PrintAndExportSeeNoFill()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        Comment(h, 0, 10, 20, "near");
        Show(h);
        _ = h.Capture();
        Assert.True(h.View.CommentBoxPasses > 0);

        // The laid out pages are what print and export draw: none holds a fill in the colour of the author (a highlight is a FillItem too, and this document has none).
        var layout = h.Tab.Runner.PageLayout;
        for (var i = 0; i < layout.LaidOutPages; i++)
        {
            Assert.True(layout.TryGetPage(i, out var page));
            Assert.DoesNotContain(page!.Items.OfType<FillItem>(), f => (f.Color & 0x00FFFFFF) == (AuthorColors.For(Ann.Name) & 0x00FFFFFF));
        }

        Assert.Empty(layout.Page(0).Items.OfType<FillItem>());
    }

    [AvaloniaFact]
    public async Task ANestedAndAnOverlappingCommentBothDraw()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        var paper = Paper(h.Capture());
        Comment(h, 0, 10, 30, "outer", Ann);
        Comment(h, 0, 15, 25, "inner", Bob);
        Comment(h, 0, 28, 38, "overlap", Ann);
        var session = h.Tab.EnsureEditor();
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, P(h, 1), 0), new TextPosition(StoryRef.Body, P(h, 1), 0)));
        Show(h);

        Assert.Equal(3, h.View.MarkedCommentThreads);
        var shot = h.Capture();
        Assert.True(Tinted(shot, Blend(paper, AuthorColors.For(Ann.Name), PageView.CommentMarkOpacity)) > 20);
        var (a, b) = (AuthorColors.For(Ann.Name), AuthorColors.For(Bob.Name));
        var both = Tinted(shot, Blend(Blend(paper, a, PageView.CommentMarkOpacity), b, PageView.CommentMarkOpacity)) + Tinted(shot, Blend(Blend(paper, b, PageView.CommentMarkOpacity), a, PageView.CommentMarkOpacity));
        Assert.True(both > 5, "the nested comment shows over the outer one");
    }

    [AvaloniaFact]
    public async Task ADocumentWithoutCommentsMakesNothingOfIt()
    {
        using var h = Open();
        await h.LayOutEverythingAsync();
        _ = h.Capture();
        Show(h);
        Assert.Equal(0, h.View.CommentMarkBuilds);
        Assert.Equal(0, h.View.CommentBoxPasses);
        Assert.Equal(0, h.View.MarkedCommentThreads);
    }
}
