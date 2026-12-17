using System.Diagnostics;
using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Commands;
using Raffica.WriteApp.Tests.Editing;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;
using TextRange = Raffica.Write.Model.TextRange;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>The word count of a tab: when it begins, what an edit costs and that it is always the count of the document as it is.</summary>
public sealed class WordCountRunnerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-write-wordcount-").FullName;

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

    private string Document(params string[] paragraphs) => StyledDocx.Write(_folder, "doc.docx", StyledDocx.StylesWithHeading2, paragraphs);

    /// <summary>A view over a document that is laid out whole, and a runner over it with a timer the test fires.</summary>
    private sealed class Counting : IDisposable
    {
        private Counting(ViewHarness harness)
        {
            H = harness;
            Runner = new WordCountRunner(harness.Tab, Dispatcher.UIThread, new WordCountSeams { Timers = Clock });
        }

        public ViewHarness H { get; }

        public ManualFieldClock Clock { get; } = new();

        public WordCountRunner Runner { get; }

        public WriteTab Tab => H.Tab;

        public IList<Block> Blocks => Tab.Docx.Model.Body.Blocks;

        public static async Task<Counting> OpenAsync(string path, WriteView mode = WriteView.Page, bool start = true)
        {
            var harness = new ViewHarness(path, mode: mode);
            harness.Tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
            await harness.LayOutEverythingAsync();
            var counting = new Counting(harness);
            if (start)
            {
                counting.Runner.Start();
                await counting.WaitAsync();
            }

            return counting;
        }

        public Task WaitAsync() => ViewHarness.WaitAsync(() => Runner.IsComplete, 60000);

        /// <summary>The pause after an edit ends: the changed blocks are counted.</summary>
        public Task PauseAsync()
        {
            Clock.Fire();
            return WaitAsync();
        }

        public EditResult? Apply(Func<TextEditor, EditResult?> operation)
        {
            var result = H.View.ApplyOperation(operation);
            Assert.False(Tab.Runner.IsFaulted, Tab.Runner.Fault?.ToString());
            return result;
        }

        public TextPosition At(int block, int offset) => new(StoryRef.Body, (Paragraph)Blocks[block], offset);

        public EditResult? Type(int block, int offset, string text) => Apply(ed => ed.InsertText(new TextRange(At(block, offset), At(block, offset)), text));

        public int LengthOf(Paragraph paragraph)
        {
            var runner = Tab.Runner;
            return ParagraphProjection.Build(paragraph, (runner.PageLayoutIsStale ? runner.FlowLayout! : runner.PageLayout).ProjectionHost(StoryRef.Body, paragraph)).Text.Length;
        }

        public void Dispose()
        {
            Runner.Dispose();
            H.Dispose();
        }
    }

    /// <summary>The count of the model as a layout made from scratch reads it.</summary>
    private static TextCounts Fresh(WriteTab tab)
    {
        var layout = DocumentLayout.Create(tab.Docx.Model, tab.Fonts, new LayoutOptions(LayoutMode.Pages, LayoutRunner.FlowTextWidth, tab.Images.Read));
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(layout.IsComplete);
        var counts = default(TextCounts);
        foreach (var block in tab.Docx.Model.Body.Blocks)
        {
            counts += WordCount.OfBlock(block, layout.ProjectionHost);
        }

        return counts;
    }

    // ---- when it begins ----

    [AvaloniaFact]
    public async Task NothingBeforeTheFirstSharpPage()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;

        // The stale table of contents of the thesis stays as it is in the file, so the count is the one WordCountTests pins.
        tab.RefreshesFields = false;

        // The tab is open and no frame has run: the window makes no count.
        Assert.False(window.ViewOf(tab)!.FirstSharpPageShown);
        Assert.Null(window.WordCountOf(tab));

        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true });
        var runner = window.WordCountOf(tab);
        Assert.NotNull(runner);
        Assert.Same(runner, window.WordCountOf(tab));
        Assert.Equal(0, runner.BlocksCounted);
        Assert.Null(runner.Current);
        await ViewHarness.WaitAsync(() => runner.IsComplete, 60000);
        Assert.Equal(new TextCounts(91451, 779682, 867886, 3271), runner.Current);

        window.Workspace.Close(tab);
        WindowFixture.Pump();
        Assert.Null(window.WordCountOf(tab));
    }

    [AvaloniaFact]
    public async Task ARunnerThatIsNotStartedDoesNothing()
    {
        using var c = await Counting.OpenAsync(Document(R("one two")), start: false);
        c.Type(0, 0, "new ");
        ViewHarness.Pump();

        Assert.Equal(0, c.Runner.BlocksCounted);
        Assert.Null(c.Runner.Current);
        Assert.Equal(0, c.Clock.Created);

        c.Runner.Start();
        await c.WaitAsync();
        Assert.Equal(3, c.Runner.Current!.Value.Words);
    }

    [AvaloniaFact]
    public async Task APrefixIsNotCounted()
    {
        using var h = new ViewHarness(WindowFixture.Thesis);
        Assert.True(h.Tab.Docx.IsPrefix);
        using var runner = new WordCountRunner(h.Tab, Dispatcher.UIThread);
        runner.Start();
        ViewHarness.Pump();
        Assert.Equal(0, runner.BlocksCounted);

        await h.LayOutEverythingAsync();
        await ViewHarness.WaitAsync(() => runner.IsComplete, 60000);
        Assert.Equal(3271, runner.Current!.Value.Paragraphs);
        Assert.Equal(h.Tab.Docx.Model.Body.Blocks.Count, runner.BlocksCounted);
    }

    [AvaloniaTheory]
    [InlineData("--measure-startup")]
    [InlineData("--measure-typing")]
    [InlineData("--measure-typing-spell")]
    public async Task NeverInAMeasurementRun(string measureSwitch)
    {
        using var fixture = new WindowFixture { MeasureSwitch = measureSwitch };
        var window = fixture.Show(null, WindowFixture.Thesis);
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true });

        Assert.Null(window.WordCountOf(tab));
    }

    [AvaloniaFact]
    public async Task TheFirstCountIsInBudgetedTurns()
    {
        using var h = new ViewHarness(WindowFixture.Thesis);
        await h.LayOutEverythingAsync();

        // The turns are short by design; a garbage collection or a busy machine can stretch one, so one clean run of three is the proof.
        var longest = new List<double>();
        for (var attempt = 0; attempt < 3 && (longest.Count == 0 || longest[^1] > WordCountRunner.TurnBudgetMs); attempt++)
        {
            // What the tests before this one left behind is collected now, not in the middle of a turn (such a pause alone is 4 to 5 ms); a collection the count itself causes stays in the time.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var worst = 0.0;
            var turns = 0;
            void Post(Action turn) => Dispatcher.UIThread.Post(
                () =>
                {
                    var at = Stopwatch.GetTimestamp();
                    turn();
                    worst = Math.Max(worst, Stopwatch.GetElapsedTime(at).TotalMilliseconds);
                    turns++;
                },
                DispatcherPriority.Background);
            using var runner = new WordCountRunner(h.Tab, Dispatcher.UIThread, new WordCountSeams { Post = Post });
            runner.Start();
            await ViewHarness.WaitAsync(() => runner.IsComplete, 60000);
            Assert.True(turns > 1, "the thesis is counted in several turns");
            longest.Add(worst);
        }

        TestContext.Current.SendDiagnosticMessage("longest turn of each run: " + string.Join(", ", longest.Select(ms => ms.ToString("0.00", CultureInfo.InvariantCulture) + " ms")));
        Assert.True(longest[^1] <= WordCountRunner.TurnBudgetMs, "a turn took longer than 4 ms in every run: " + string.Join(", ", longest.Select(ms => ms.ToString("0.00", CultureInfo.InvariantCulture))));
    }

    // ---- what an edit costs ----

    [AvaloniaFact]
    public async Task TypingRecountsOnlyTheEditedBlock()
    {
        using var c = await Counting.OpenAsync(WindowFixture.Thesis);
        var before = c.Runner.Current!.Value;
        var counted = c.Runner.BlocksCounted;
        var changes = 0;
        c.Runner.Changed += () => changes++;
        var block = Enumerable.Range(c.Blocks.Count / 2, c.Blocks.Count / 2).First(i => c.Blocks[i] is Paragraph p && c.LengthOf(p) > 40);

        foreach (var key in "word ")
        {
            c.Type(block, 0, key.ToString());
            ViewHarness.Pump();
        }

        // Nothing is read while the user types.
        Assert.Equal(counted, c.Runner.BlocksCounted);
        Assert.Equal(before, c.Runner.Current);
        Assert.False(c.Runner.IsComplete);
        Assert.Equal(TimeSpan.FromMilliseconds(300), c.Clock.LastDelay);

        await c.PauseAsync();
        Assert.Equal(counted + 1, c.Runner.BlocksCounted);
        Assert.Equal(1, changes);

        // The letters were typed in front of each other: "drow" and the space is first.
        Assert.Equal(before + new TextCounts(0, 4, 5, 0), c.Runner.Current);
    }

    [AvaloniaFact]
    public async Task AMovedCaretCountsNothing()
    {
        using var c = await Counting.OpenAsync(Document(R("one two"), R("three")));
        c.Apply(_ => null);
        c.Tab.EnsureEditor().SetSelection(new TextRange(c.At(1, 2), c.At(1, 2)));
        ViewHarness.Pump();

        Assert.True(c.Runner.IsComplete);
        Assert.Equal(0, c.Clock.Created);
    }

    [AvaloniaFact]
    public async Task AStyleStepBesideATypedKeyCountsEverything()
    {
        const string heading = "<w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr>";
        using var c = await Counting.OpenAsync(Document(heading + R("Chapter"), R("one two"), R("three")));
        var counted = c.Runner.BlocksCounted;

        // A style may hide text anywhere, and the typed key of the same burst must not make the two look like one placed edit.
        Assert.NotNull(c.Apply(ed => ed.SetHeadingNumbering(true, c.At(0, 0))));
        c.Type(1, 0, "x");
        await c.PauseAsync();

        Assert.Equal(counted + c.Blocks.Count, c.Runner.BlocksCounted);
        Assert.Equal(Fresh(c.Tab), c.Runner.Current);
    }

    [AvaloniaFact]
    public async Task NothingIsReadWhileASaveReadsTheModel()
    {
        using var c = await Counting.OpenAsync(Document(R("one two"), R("three")));
        c.Type(0, 0, "new ");
        var counted = c.Runner.BlocksCounted;
        using (c.Tab.EnsureEditor().BeginSave())
        {
            c.Clock.Fire();
            ViewHarness.Pump();
            Assert.Equal(counted, c.Runner.BlocksCounted);
            Assert.True(c.Clock.IsArmed, "the save is asked again later");
        }

        await c.PauseAsync();
        Assert.Equal(4, c.Runner.Current!.Value.Words);
    }

    // ---- the count is the document's ----

    [AvaloniaTheory]
    [InlineData("generated-revisions")]
    [InlineData("poi-bug54849")]
    public async Task TheCountAfterEveryEditEqualsAFreshCount(string id)
    {
        using var c = await Counting.OpenAsync(RepoPaths.Corpus(id));
        Assert.Equal(Fresh(c.Tab), c.Runner.Current);
        const int seed = 20261217;
        var random = new Random(seed);
        var many = new ClipboardContent(string.Join('\n', Enumerable.Range(0, 60).Select(i => $"pasted line {i}")), null);
        var ran = new Dictionary<string, int>();
        var log = new List<string>();

        async Task StepAsync(string what, Func<TextEditor, EditResult?> operation)
        {
            log.Add(what);
            var moves = c.Tab.Docx.Model.Edits.Moves;
            c.Apply(operation);
            if (c.Tab.Docx.Model.Edits.Moves == moves)
            {
                return;
            }

            ran[what] = ran.GetValueOrDefault(what) + 1;
            await c.PauseAsync();
            Assert.True(Fresh(c.Tab) == c.Runner.Current, $"{id} seed {seed} after {string.Join(", ", log)}: {c.Runner.Current} against {Fresh(c.Tab)}");
        }

        // A delete from the paragraph before a table to the one after it, and Backspace behind a table.
        for (var i = c.Blocks.Count - 2; i > 0; i--)
        {
            if (c.Blocks[i] is Table && c.Blocks[i - 1] is Paragraph first && c.Blocks[i + 1] is Paragraph last)
            {
                await StepAsync("backspace behind a table", ed => ed.Backspace(new TextPosition(StoryRef.Body, last, 0), DeleteUnit.Cluster));
                await StepAsync("delete across a table", ed => ed.Delete(new TextRange(new TextPosition(StoryRef.Body, first, 0), new TextPosition(StoryRef.Body, last, c.LengthOf(last)))));
                await StepAsync("undo", ed => ed.History.Undo());
                break;
            }
        }

        for (var step = 0; step < 40; step++)
        {
            // Every paragraph can be picked, those in cells and controls included.
            var paragraphs = c.Blocks.SelectMany(WordCount.ParagraphsOf).ToList();
            var paragraph = paragraphs[random.Next(paragraphs.Count)];
            var at = new TextPosition(StoryRef.Body, paragraph, random.Next(c.LengthOf(paragraph) + 1));
            await (random.Next(8) switch
            {
                0 or 1 => StepAsync("type", ed => ed.InsertText(new TextRange(at, at), " typed word")),
                2 => StepAsync("enter", ed => ed.InsertText(new TextRange(at, at), "\n")),
                3 => StepAsync("backspace", ed => ed.Backspace(at with { Offset = 0 }, DeleteUnit.Cluster)),
                4 => StepAsync("paste", ed => ed.Paste(new TextRange(at, at), many, _ => true)),
                5 or 6 => StepAsync("undo", ed => ed.History.Undo()),
                _ => StepAsync("redo", ed => ed.History.Redo()),
            });
        }

        foreach (var what in new[] { "delete across a table", "type", "enter", "backspace", "paste", "undo", "redo" })
        {
            Assert.True(ran.GetValueOrDefault(what) > 0, what + " changed nothing in the whole sequence");
        }

        Assert.Equal(0, c.Runner.Failures);
    }

    [AvaloniaFact]
    public async Task TheCountFollowsTheWritingView()
    {
        const string hidden = "<w:r><w:rPr><w:vanish/></w:rPr><w:t xml:space=\"preserve\">hidden words </w:t></w:r>";
        using var c = await Counting.OpenAsync(Document(R("one ") + hidden + R("two"), R("three")), WriteView.Writing);
        await ViewHarness.WaitAsync(() => c.Tab.Runner.FlowLayout is { IsComplete: true }, 30000);
        Assert.Equal(new TextCounts(3, 11, 12, 2), c.Runner.Current);

        // Enter makes paragraphs the stale pages know nothing of: only the strips can tell that a run in them is hidden.
        c.Type(0, 1, "\n");
        Assert.True(c.Tab.Runner.PageLayoutIsStale);
        await c.PauseAsync();

        Assert.Equal(new TextCounts(4, 11, 12, 3), c.Runner.Current);
        Assert.Equal(Fresh(c.Tab), c.Runner.Current);
    }

    [AvaloniaFact]
    public async Task AFieldRefreshIsCounted()
    {
        using var h = await FieldHarness.OpenAsync();
        var clock = new ManualFieldClock();
        using var runner = new WordCountRunner(h.Tab, Dispatcher.UIThread, new WordCountSeams { Timers = clock });
        runner.Start();
        await ViewHarness.WaitAsync(() => runner.IsComplete, 30000);
        var before = runner.Current!.Value;
        var revision = h.Tab.Docx.Model.Edits.Revision;

        // The two captions hold the stale "77" and become 1 and 2: no edit, so the revision stays.
        h.Tab.EnsureFields().Notify(null);
        await h.FireUntilIdleAsync();
        Assert.Equal("Figure 1", FieldTestDocument.TextOf(h.Tab, 1));
        Assert.Equal(revision, h.Tab.Docx.Model.Edits.Revision);
        clock.Fire();
        await ViewHarness.WaitAsync(() => runner.IsComplete, 30000);

        Assert.Equal(before + new TextCounts(0, -2, -2, 0), runner.Current);
        Assert.Equal(Fresh(h.Tab), runner.Current);
    }

    [AvaloniaFact]
    public async Task ANewModelCountsEverything()
    {
        using var c = await Counting.OpenAsync(Document(R("one two"), R("three")));
        Assert.Equal(new TextCounts(3, 11, 12, 2), c.Runner.Current);
        var counted = c.Runner.BlocksCounted;

        c.Tab.CompleteOpen(DocxFile.Open(StyledDocx.Write(_folder, "other.docx", null, R("a b c d"), R("e"), R("f"))));
        Assert.False(c.Runner.IsComplete);
        c.Tab.Runner.NotifyContentChanged();
        await c.WaitAsync();

        Assert.Equal(new TextCounts(6, 6, 9, 3), c.Runner.Current);
        Assert.Equal(counted + 3, c.Runner.BlocksCounted);
    }

    [AvaloniaFact]
    public async Task ItCanBeDisposedAtAnyTime()
    {
        using var h = new ViewHarness(WindowFixture.Thesis);
        await h.LayOutEverythingAsync();

        var never = new WordCountRunner(h.Tab, Dispatcher.UIThread);
        never.Dispose();
        never.Start();

        var turns = new Queue<Action>();
        var midway = new WordCountRunner(h.Tab, Dispatcher.UIThread, new WordCountSeams { Post = turns.Enqueue });
        midway.Start();
        turns.Dequeue()();
        Assert.InRange(midway.BlocksCounted, 1, h.Tab.Docx.Model.Body.Blocks.Count - 1);
        var counted = midway.BlocksCounted;
        midway.Dispose();
        midway.Dispose();
        turns.Dequeue()();

        var told = new WordCountRunner(h.Tab, Dispatcher.UIThread);
        told.Changed += told.Dispose;
        told.Start();
        await ViewHarness.WaitAsync(() => told.Current is not null, 60000);

        var session = h.Tab.EnsureEditor();
        Assert.NotNull(session.Apply(ed => ed.InsertText(session.Selection!.Value, "x"), 0));
        ViewHarness.Pump();
        Assert.Equal(0, never.BlocksCounted);
        Assert.Equal(counted, midway.BlocksCounted);
        Assert.Empty(turns);
        Assert.False(told.IsComplete);
    }
}
