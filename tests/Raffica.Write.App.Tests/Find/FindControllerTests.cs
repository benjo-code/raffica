using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Find;
using Raffica.Write.Model;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Commands;
using Xunit;
using static Raffica.WriteApp.Tests.Find.FindHarness;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Find;

/// <summary>The search behind the find bar (milestone 4.5c): its slices, its marks, going to a hit and replacing.</summary>
public sealed class FindControllerTests(ITestOutputHelper output)
{
    private static string Marked(FindHarness h) =>
        string.Join(' ', h.View.FindMarks.Select(m => h.Tab.Docx.Model.Body.Blocks.IndexOf(m.Start.Paragraph) + ":" + m.Start.Offset + "-" + m.End.Offset));

    [AvaloniaFact]
    public async Task MarksFollowEditsViewSwitchAndTabSwitch()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        var find = h.Search("alpha");
        Assert.Equal("0:0-5 1:6-11", Marked(h));
        Assert.Equal((0, 0), (h.View.CurrentFindMark!.Value.Start.Offset, find.CurrentIndex!.Value));

        // An edit drops the marks at once and the search runs again after the pause, without moving the selection.
        h.Select(0, 0);
        h.View.Focus();
        h.Window.KeyTextInput("xx ");
        WindowFixture.Pump();
        Assert.Equal("0:3-8 1:6-11", Retry(h, Marked));
        Assert.Equal((0, 3, 3), h.Selected());
        Assert.Null(find.CurrentIndex);
        Assert.Equal("2 found", find.Bar.CountLabel.Text);

        // Undo brings the old state back with other paragraph objects: marks of the old ones are never drawn.
        Assert.True(h.Window.RunCommand(WriteCommandIds.Undo));
        Assert.Empty(h.View.FindMarks);
        h.Settle();
        Assert.Equal("0:0-5 1:6-11", Marked(h));
        Assert.True(h.Window.RunCommand(WriteCommandIds.Redo));
        Assert.Empty(h.View.FindMarks);
        h.Settle();
        Assert.Equal("0:3-8 1:6-11", Marked(h));

        h.Window.SetView(WriteView.Writing);
        await WindowFixture.WaitAsync(() => h.View.IsLayoutComplete);
        h.Settle();
        Assert.Equal("0:3-8 1:6-11", Marked(h));
        h.Window.SetView(WriteView.Page);
        h.Settle();
        Assert.Equal("0:3-8 1:6-11", Marked(h));

        var second = StyledDocx.Write(fixture.Folder, "other.docx", StyledDocx.Styles, R("alpha"));
        var other = Assert.IsType<Opened>(await h.Window.Flow.OpenAsync(second)).Tab;
        h.Settle();
        Assert.Same(other, h.Window.Workspace.Active);
        Assert.Null(h.Window.ActiveFind);
        Assert.Empty(h.View.FindMarks);

        // While its tab is away nothing is searched, also not after a change of it.
        var slices = find.SlicesRun;
        h.Session.Apply(ed => ed.History.Undo(), 0);
        WindowFixture.Pump();
        Assert.Equal(slices, find.SlicesRun);

        h.Window.Workspace.Select(h.Tab);
        h.Settle();
        Assert.Same(find, h.Window.ActiveFind);
        Assert.True(find.Bar.IsEffectivelyVisible);
        await WindowFixture.WaitAsync(() => h.View.FindMarks.Count == 2);
    }

    private static string Retry(FindHarness h, Func<FindHarness, string> read)
    {
        h.Settle();
        return read(h);
    }

    [AvaloniaFact]
    public async Task MarksAreNotPartOfALaidOutPage()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        var layout = h.Tab.Runner.PageLayout;
        var page = layout.Page(0);
        var items = page.Items.Count;
        var revision = layout.Revision;

        h.Search("alpha");

        Assert.Equal(2, h.View.FindMarks.Count);
        Assert.Same(page, layout.Page(0));
        Assert.Equal(items, page.Items.Count);
        Assert.Equal(revision, layout.Revision);
        var boxes = new List<Raffica.Write.Layout.TextBox>();
        var marks = h.View.FindMarks;
        layout.AddRangeBoxes(
            0,
            (_, paragraph) => marks.Where(m => ReferenceEquals(m.Start.Paragraph, paragraph)).Select(m => (m.Start.Offset, m.End.Offset)).ToList(),
            boxes,
            100);
        Assert.Equal(marks.SelectMany(m => layout.SelectionBoxes(m, 0)), boxes);

        // The overlay draws them again without rendering a page.
        var renders = h.View.RenderCount;
        var overlay = h.View.OverlayRenderCount;
        h.Find.Next();
        h.Settle();
        h.Window.CaptureRenderedFrame();
        Assert.True(h.View.OverlayRenderCount > overlay);
        Assert.InRange(h.View.RenderCount - renders, 0, 1);
    }

    [AvaloniaFact]
    public async Task AHitOnAFarPageScrollsWhenItsPageExists()
    {
        using var fixture = new WindowFixture();
        var paragraphs = Enumerable.Range(0, 3000).Select(i => R(i == 2990 ? "the needle" : $"paragraph {i} of a long document")).ToArray();
        var h = await OpenAsync(fixture, paragraphs);
        var complete = h.Tab.Runner.PageLayout.LaidOutPages;
        var far = h.P(2990);

        // An edit cuts the pages behind the one in view; the lease keeps the background layout from making them again.
        h.Select(0, 0);
        using (h.CutAndHold(() => h.View.ApplyOperation(ed => ed.InsertText(h.Session.Selection!.Value, string.Concat(Enumerable.Repeat("shift ", 150))))))
        {
            Assert.True(h.Tab.Runner.PageLayout.LaidOutPages < complete);
            var pages = h.Tab.Runner.PageLayout.LaidOutPages;
            h.View.ShowRange(new TextRange(new TextPosition(StoryRef.Body, far, 4), new TextPosition(StoryRef.Body, far, 10)), select: true);
            Assert.True(h.View.IsShowPending);
            Assert.Equal(0, h.View.OffsetY);
            Assert.Equal(pages, h.Tab.Runner.PageLayout.LaidOutPages);
        }

        await WindowFixture.WaitAsync(() => !h.View.IsShowPending);
        Assert.True(h.View.OffsetY > 0);
        Assert.Equal((2990, 4, 10), h.Selected());
        var caret = h.View.CaretBounds(h.Session.Selection!.Value.Start)!.Value;
        Assert.InRange(caret.Top, 0, h.View.Viewport.Height - caret.Height);

        // A scroll by the user ends a wait. The caret goes back to the start first, and is drawn there: an edit lays out through the page the caret was last seen on.
        h.Select(0, 0);
        h.View.ScrollToStart();
        h.Window.CaptureRenderedFrame();
        using (h.CutAndHold(() =>
        {
            h.View.ApplyOperation(ed => ed.InsertText(h.Session.Selection!.Value, string.Concat(Enumerable.Repeat("again ", 150))));
            h.View.ScrollToStart();
        }))
        {
            h.View.ShowRange(new TextRange(new TextPosition(StoryRef.Body, far, 0), new TextPosition(StoryRef.Body, far, 3)), select: false);
            Assert.True(h.View.IsShowPending);
            h.View.ScrollByWheel(-1);
            Assert.False(h.View.IsShowPending);
        }
    }

    [AvaloniaFact]
    public async Task AHitInATableOfContentsIsMarkedNotSelected()
    {
        using var fixture = new WindowFixture();
        const string Toc = "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> TOC \\o \"1-3\" </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>needle first</w:t></w:r>";
        var h = await OpenAsync(fixture, R("start here"), Toc, R("needle second") + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>", R("a needle after"));
        h.Tab.RefreshesFields = false;
        h.Select(0, 2);

        var find = h.Search("needle");

        Assert.Equal(3, find.HitCount);
        Assert.Equal(0, find.CurrentIndex);
        Assert.Equal((0, 2, 2), h.Selected());
        Assert.Equal(1, h.Tab.Docx.Model.Body.Blocks.IndexOf(h.View.CurrentFindMark!.Value.Start.Paragraph));
        Assert.Equal("1 of 3", find.Bar.CountLabel.Text);

        find.Next();
        h.Settle();
        Assert.Equal(1, find.CurrentIndex);
        Assert.Equal((0, 2, 2), h.Selected());

        find.Next();
        h.Settle();
        Assert.Equal((3, 2, 8), h.Selected());

        find.Previous();
        h.Settle();
        Assert.Equal(1, find.CurrentIndex);
        Assert.Equal(2, h.Tab.Docx.Model.Body.Blocks.IndexOf(h.View.CurrentFindMark!.Value.Start.Paragraph));
    }

    [AvaloniaFact]
    public async Task AHitInAFieldResultSelectsTheWholeResult()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("by ") + Field("An Author"), R("end"));
        h.Search("Auth");
        var range = h.Session.Selection!.Value;
        Assert.Equal((3, 12), (range.Start.Offset, range.End.Offset));
        Assert.Equal((6, 10), (h.View.CurrentFindMark!.Value.Start.Offset, h.View.CurrentFindMark!.Value.End.Offset));
    }

    [AvaloniaFact]
    public async Task ReplaceReplacesTheCurrentHitAndGoesOn()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("cat one cat"), R("by ") + Field("a cat"), R("two cat"));
        h.Tab.RefreshesFields = false;
        var find = h.Search("cat", replace: true);
        find.SetReplacement("cats");
        Assert.Equal((0, 0, 3), h.Selected());

        find.Replace();
        h.Settle();

        // The replacement holds the search text and is not the next hit.
        Assert.Equal("cats one cat", h.TextOf(0));
        Assert.Equal((0, 9, 12), h.Selected());
        find.Replace();
        h.Settle();
        Assert.Equal("cats one cats", h.TextOf(0));

        // The next hit is in a field: found and shown, and Replace says why it does not replace it.
        Assert.Equal(1, h.Tab.Docx.Model.Body.Blocks.IndexOf(h.View.CurrentFindMark!.Value.Start.Paragraph));
        var steps = h.Session.Editor.History.UndoCount;
        find.Replace();
        h.Settle();
        Assert.Equal(steps, h.Session.Editor.History.UndoCount);
        Assert.Equal(
            "This result cannot be replaced: it is inside a field, a table of contents or a locked content control, or lies across the edge of a link, a content control, a tracked change or hidden text.",
            find.Bar.MessageLabel.Text);

        find.Next();
        h.Settle();
        Assert.Equal((2, 4, 7), h.Selected());
        Assert.False(find.Bar.MessageLabel.IsEffectivelyVisible);

        // A caret the user moved is not followed by a replace somewhere else: the next hit from there is shown first.
        h.Select(0, 1);
        find.Replace();
        h.Settle();
        Assert.Equal(steps, h.Session.Editor.History.UndoCount);
        Assert.Equal((0, 5 + 4, 5 + 7), (h.Selected().Paragraph, h.Selected().Start, h.Selected().End));

        // The only hit left that holds the text of the replaced one: nothing is current.
        var other = h.Search("two");
        other.SetReplacement("two two");
        h.Settle();
        other.Replace();
        h.Settle();
        Assert.Equal("two two cat", h.TextOf(2));
        Assert.Null(other.CurrentIndex);
        Assert.Equal(2, other.HitCount);
    }

    [AvaloniaFact]
    public async Task ReplaceAllMovesNoViewAndAnEmptyReplacementDeletes()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 400).Select(i => R(i % 100 == 0 ? "gone word" : $"line {i}"))]);
        var find = h.Search("gone ", replace: true);
        h.View.ScrollToPage(3);
        h.Settle();
        var offset = h.View.OffsetY;

        find.ReplaceAll();
        h.Settle();

        Assert.Equal(offset, h.View.OffsetY);
        Assert.Equal("word", h.TextOf(300));
        Assert.Equal("4 replaced", find.Bar.MessageLabel.Text);
        Assert.Equal(0, find.HitCount);
        Assert.Equal("0 of 0", find.Bar.CountLabel.Text);
    }

    [AvaloniaFact]
    public async Task ReplaceIsDisabledWithAReasonDuringASaveAndWhenReadOnly()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        var find = h.Search(string.Empty, replace: true);
        Assert.False(find.Bar.ReplaceButton.IsEnabled);
        Assert.Equal(WriteStrings.ReasonFindEmpty, ToolTip.GetTip(find.Bar.ReplaceAllButton));
        Assert.True(ToolTip.GetShowOnDisabled(find.Bar.ReplaceButton));

        find.SetQuery("alpha");
        find.SetReplacement("omega");
        h.Settle();
        Assert.True(find.Bar.ReplaceButton.IsEnabled);
        Assert.True(find.Bar.ReplaceAllButton.IsEnabled);

        using (h.Session.BeginSave())
        {
            WindowFixture.Pump();
            Assert.False(find.Bar.ReplaceButton.IsEnabled);
            Assert.False(find.Bar.ReplaceAllButton.IsEnabled);
            Assert.Equal(WriteStrings.ReasonEditSaving, ToolTip.GetTip(find.Bar.ReplaceButton));
            Assert.False(h.Window.RunCommand(WriteCommandIds.FindReplace));
            find.Replace();
            find.ReplaceAll();
            h.Settle();
            Assert.Equal(0, h.Session.PendingCount);
            Assert.Equal("alpha beta", h.TextOf(0));

            // The key says why it is refused.
            h.View.Focus();
            if (!OperatingSystem.IsMacOS())
            {
                h.Stroke(PhysicalKey.H, Avalonia.Input.RawInputModifiers.Control);
                Assert.Equal(WriteStrings.ReasonEditSaving, h.Window.Status.Hint);
            }
        }

        // The end of the save is heard from the window or the next search.
        await WindowFixture.WaitAsync(() =>
        {
            find.Bar.Refresh();
            return find.Bar.ReplaceButton.IsEnabled;
        });

        h.Tab.Runner.FailEdit(new InvalidOperationException("broken"));
        find.Bar.Refresh();
        Assert.False(find.Bar.ReplaceButton.IsEnabled);
        Assert.Equal(WriteStrings.EditUnavailable, ToolTip.GetTip(find.Bar.ReplaceButton));
        find.ReplaceAll();
        h.Settle();
        Assert.Equal("alpha beta", h.TextOf(0));
        Assert.False(h.Window.RunCommand(WriteCommandIds.FindReplace));
        Assert.False(h.Window.RunCommand(WriteCommandIds.FindNext));
    }

    [AvaloniaFact]
    public async Task APrefixDocumentWaitsForTheFullModel()
    {
        using var fixture = new WindowFixture();
        using var gate = new ManualResetEventSlim();
        var window = fixture.Show();
        var path = fixture.Copy(WindowFixture.Thesis, "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.BeforeFullOpen = () => gate.Wait(TimeSpan.FromSeconds(60));
        try
        {
            tab.Runner.Start();
            WindowFixture.Pump();
            Assert.True(tab.Docx.IsPrefix);

            Assert.True(window.RunCommand(WriteCommandIds.FindOpen));
            Assert.False(window.RunCommand(WriteCommandIds.FindReplace));
            var find = window.ActiveFind!;
            find.SetQuery("the");
            find.Flush();
            WindowFixture.Pump();
            Assert.Equal(0, find.HitCount);
            Assert.Equal(0, find.SlicesRun);
            Assert.Equal("The document is still opening. The search starts when it is complete.", find.Bar.MessageLabel.Text);
            find.Next();
            find.Replace();
            find.ReplaceAll();
            Assert.Empty(window.ActiveView!.FindMarks);

            gate.Set();
            await WindowFixture.WaitAsync(() => find.HitCount > 0 && !find.IsSearching);
            Assert.False(tab.Docx.IsPrefix);
            Assert.NotNull(find.CurrentIndex);
            Assert.False(find.Bar.MessageLabel.IsEffectivelyVisible);
        }
        finally
        {
            gate.Set();
        }
    }

    [AvaloniaFact]
    public async Task TypingInTheBoxIsNeverBlockedBySearch()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 500).Select(i => R($"abc {i}"))]);
        h.Stroke(PhysicalKey.F, WindowCommandKey);
        var find = h.Find;
        find.SliceBudget = TimeSpan.Zero;
        h.Window.KeyTextInput("ab");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
        find.Debounce!.Flush();
        var slices = find.SlicesRun;

        // Starting a search runs no slice itself: it is posted behind the input.
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
        Assert.Equal(slices, find.SlicesRun);
        Assert.True(find.IsSearching);

        // A key typed while the search waits for its next turn goes into the box and starts the search again.
        find.Slice();
        Assert.True(find.IsSearching);
        Assert.True(find.HitCount <= 1);
        h.Window.KeyTextInput("c");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
        Assert.Equal("abc", find.Bar.FindBox.Text);

        var started = Stopwatch.GetTimestamp();
        h.Settle();
        output.WriteLine($"500 paragraphs, one paragraph a slice: {find.SlicesRun - slices} slices, {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
        Assert.False(find.IsSearching);
        Assert.Equal(500, find.HitCount);
        Assert.True(find.SlicesRun - slices > 400);
    }

    [AvaloniaFact]
    public async Task ClosingTheTabMidSearchThrowsNothing()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 500).Select(i => R($"abc {i}"))]);
        Assert.True(h.Window.RunCommand(WriteCommandIds.FindOpen));
        var find = h.Find;
        find.SliceBudget = TimeSpan.Zero;
        find.SetQuery("abc");
        find.Debounce!.Flush();
        find.Slice();
        Assert.True(find.IsSearching);

        h.Window.CloseActiveTab();
        WindowFixture.Pump();

        Assert.True(h.Tab.IsDisposed);
        Assert.False(find.IsOpen);
        Assert.False(find.IsSearching);
        Assert.False(find.Debounce.IsPending);
        var slices = find.SlicesRun;
        find.Slice();
        find.Next();
        find.ReplaceAll();
        WindowFixture.Pump();
        Assert.Equal(slices, find.SlicesRun);
        Assert.Null(h.Window.ActiveFind);

        // And the window, with a search of another tab under way.
        var other = await OpenAsync(fixture, [.. Enumerable.Range(0, 100).Select(i => R($"abc {i}"))]);
        Assert.True(other.Window.RunCommand(WriteCommandIds.FindOpen));
        var last = other.Find;
        last.SliceBudget = TimeSpan.Zero;
        last.SetQuery("abc");
        last.Debounce!.Flush();
        other.Window.Close();
        WindowFixture.Pump();
        Assert.False(last.IsOpen);
        Assert.False(last.Debounce.IsPending);
    }

    // What the search read of every paragraph is dropped with the bar and with the tab; opened again, it searches again and Replace works.
    [AvaloniaFact]
    public async Task ClosingTheBarOrTheTabReleasesTheSearch()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, R("cat one"), R("cat two"));
        var find = h.Search("cat", replace: true);
        var editor = h.Session.Editor;
        Assert.True(editor.HoldsSearch);

        find.Close();

        Assert.False(editor.HoldsSearch);
        Assert.Equal(0, find.HitCount);
        Assert.True(h.Window.RunCommand(WriteCommandIds.FindReplace));
        h.Settle();
        Assert.True(editor.HoldsSearch);
        Assert.Equal(2, find.HitCount);
        find.SetReplacement("dog");
        find.Replace();
        h.Settle();
        find.Replace();
        h.Settle();
        Assert.Equal("dog one|dog two", h.TextOf(0) + "|" + h.TextOf(1));

        // Find next with the bar closed opens it and searches again, too.
        h.Search("one");
        find.Close();
        Assert.False(editor.HoldsSearch);
        find.Next();
        h.Settle();
        Assert.Equal(1, find.HitCount);
        Assert.True(editor.HoldsSearch);

        // A clean document closes without a question.
        Assert.True(h.Window.RunCommand(WriteCommandIds.Undo));
        Assert.True(h.Window.RunCommand(WriteCommandIds.Undo));
        h.Settle();
        Assert.False(h.Tab.IsDirty);
        Assert.True(find.IsOpen);
        Assert.True(editor.HoldsSearch);
        h.Window.CloseActiveTab();
        WindowFixture.Pump();

        Assert.True(h.Tab.IsDisposed);
        Assert.False(editor.HoldsSearch);
    }

    [AvaloniaFact]
    public async Task ABarThatIsClosedFollowsNothing()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture);
        var find = h.Search("alpha");
        find.Close();
        var slices = find.SlicesRun;
        h.View.Focus();
        h.Window.KeyTextInput("alpha");
        h.Settle();
        Assert.Equal(slices, find.SlicesRun);
        Assert.False(find.Debounce!.IsPending);
        Assert.Empty(h.View.FindMarks);
    }

    // What one turn may do, whatever the machine: one kind of work, and no more of it than its bound. Counts, not times, so a slow or busy machine cannot fail it.
    private static void AssertBounded(IReadOnlyList<FindTurn> turns)
    {
        Assert.All(turns, turn =>
        {
            switch (turn.Kind)
            {
                case FindTurnKind.Step:
                    Assert.InRange(turn.Paragraphs, 0, FindController.MaxParagraphsPerTurn);
                    Assert.Equal(0, turn.Ranges);
                    break;
                case FindTurnKind.Resolve:
                    // The hits of the paragraph the search started in, and the hit it shows.
                    Assert.Equal((0, 0), (turn.Paragraphs, turn.NewHits));
                    Assert.InRange(turn.Ranges, 0, 20);
                    break;
                default:
                    // The paragraph that reaches the bound is finished; and the current hit.
                    Assert.Equal((0, 0), (turn.Paragraphs, turn.NewHits));
                    Assert.InRange(turn.Ranges, 0, FindController.MaxRangesPerTurn + FindController.MaxMarksPerParagraph + 1);
                    break;
            }
        });
    }

    [AvaloniaFact]
    public async Task EveryTurnOfASearchDoesOneKindOfWorkWithinItsBound()
    {
        using var fixture = new WindowFixture();
        var h = await OpenAsync(fixture, [.. Enumerable.Range(0, 2500).Select(_ => R("ab ab ab ab ab ab ab ab ab ab"))]);
        Assert.True(h.Window.RunCommand(WriteCommandIds.FindOpen));
        var find = h.Find;
        var turns = new List<FindTurn>();
        find.Probe = turns.Add;

        // One paragraph a turn when the time of a turn is nothing.
        find.SliceBudget = TimeSpan.Zero;
        find.SetQuery("ab");
        h.Settle();
        Assert.False(find.IsSearching);
        AssertBounded(turns);
        Assert.Equal(25_000, turns.Sum(t => t.NewHits));
        // Each searching turn takes one paragraph; the last one only finds the end.
        var steps = turns.Where(t => t.Kind == FindTurnKind.Step).ToList();
        Assert.All(steps.SkipLast(1), t => Assert.Equal((1, 10), (t.Paragraphs, t.NewHits)));
        Assert.Equal((2501, 0, 0), (steps.Count, steps[^1].Paragraphs, steps[^1].NewHits));
        Assert.All(turns.Where(t => t.Kind == FindTurnKind.Marks), t => Assert.InRange(t.Ranges, 0, 11));
        Assert.Single(turns, t => t.Kind == FindTurnKind.Resolve);
        Assert.True(turns.Count(t => t.Kind == FindTurnKind.Marks) > 1);
        Assert.InRange(h.View.FindMarks.Count, 10, 5_000);

        // With all the time in the world a turn still stops at its paragraphs and ranges.
        turns.Clear();
        find.SliceBudget = TimeSpan.FromMinutes(1);
        find.SetQuery("a");
        h.Settle();
        Assert.False(find.IsSearching);
        AssertBounded(turns);
        Assert.Equal([1000, 1000, 500], turns.Where(t => t.Kind == FindTurnKind.Step).Select(t => t.Paragraphs).ToArray());
    }

    [AvaloniaFact]
    public async Task TheThesisAndAFileOfFiftyThousandHitsStayUsable()
    {
        using var fixture = new WindowFixture();
        var thesis = await FindHarness.OpenPathAsync(fixture, fixture.Copy(WindowFixture.Thesis, "thesis.docx"));
        Time(thesis, "um", "thesis");
        thesis.Find.Close();
        Time(thesis, "er", "thesis warm");
        thesis.Find.Close();
        Time(thesis, "um", "thesis warm 2");

        using var second = new WindowFixture();
        var many = await OpenAsync(second, [.. Enumerable.Range(0, 5000).Select(_ => R("ab ab ab ab ab ab ab ab ab ab"))]);
        Time(many, "ab", "50,000 hits");
        many.Find.Close();
        Time(many, "ab", "50,000 hits warm");
        many.Find.Close();
        Time(many, "ab", "50,000 hits warm 2");
        Assert.Equal(50_000, many.Find.HitCount);
        Assert.InRange(many.View.FindMarks.Count, 10, 5_000);

        // Reports the times (a machine's, never asserted) and asserts the work.
        void Time(FindHarness h, string query, string name)
        {
            Assert.True(h.Window.RunCommand(WriteCommandIds.FindOpen));
            var find = h.Find;
            var turns = new List<FindTurn>();
            find.Probe = turns.Add;
            var started = Stopwatch.GetTimestamp();
            find.SetQuery(query);
            h.Settle();
            for (var i = 0; i < 20 && find.IsSearching; i++)
            {
                h.Settle();
            }

            var total = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Assert.False(find.IsSearching);
            AssertBounded(turns);
            var search = turns.ToList();
            started = Stopwatch.GetTimestamp();
            find.Next();
            h.Settle();
            var next = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            started = Stopwatch.GetTimestamp();
            h.View.ScrollToPage(h.View.PageCount / 2);
            h.Settle();
            var scroll = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            output.WriteLine($"{name}: {find.HitCount} hits, search {total:0} ms in {search.Count} turns, next {next:0.0} ms, scroll with marks {scroll:0.0} ms, {h.View.FindMarks.Count} marks");
            foreach (var kind in search.GroupBy(t => t.Kind))
            {
                var worst = kind.MaxBy(t => t.Milliseconds);
                output.WriteLine($"  {kind.Key}: {kind.Count()} turns, median {Median(kind):0.0} ms, longest {worst.Milliseconds:0.0} ms, {kind.Count(t => t.Milliseconds > 8)} above 8 ms; allocated {kind.Sum(t => t.AllocatedBytes) / 1024} KB, collections {kind.Sum(t => t.Gen0)}/{kind.Sum(t => t.Gen1)}/{kind.Sum(t => t.Gen2)}, pause {kind.Sum(t => t.GcPauseMs):0.0} ms");
            }

            foreach (var turn in search.Where(t => t.Milliseconds > 8))
            {
                output.WriteLine($"    above 8 ms: {turn.Kind} {turn.Milliseconds:0.0} ms, pause {turn.GcPauseMs:0.0} ms, compiling {turn.CompilingMs:0.0} ms, collections {turn.Gen0}/{turn.Gen1}/{turn.Gen2}, {turn.AllocatedBytes / 1024} KB, {turn.Paragraphs} paragraphs, {turn.Ranges} ranges, {turn.NewHits} new hits");
            }
        }

        static double Median(IEnumerable<FindTurn> turns)
        {
            var times = turns.Select(t => t.Milliseconds).Order().ToList();
            return times[times.Count / 2];
        }
    }
}
