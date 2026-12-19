using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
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

    /// <summary>Changes the text of entries of a DOCX (an entry that is not there is made).</summary>
    private static string Patch(string path, params (string Entry, Func<string, string> Edit)[] edits)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        foreach (var (name, edit) in edits)
        {
            var text = string.Empty;
            if (zip.GetEntry(name) is { } old)
            {
                using (var reader = new StreamReader(old.Open()))
                {
                    text = reader.ReadToEnd();
                }

                old.Delete();
            }

            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(edit(text));
        }

        return path;
    }

    private static Func<string, string> Before(string closing, string added) => text =>
    {
        Assert.Contains(closing, text, StringComparison.Ordinal);
        return text.Replace(closing, added + closing, StringComparison.Ordinal);
    };

    private const string HiddenStyle = "HiddenWords";

    /// <summary>A copy of a corpus file with a character style that hides text.</summary>
    private string CorpusWithAHiddenStyle(string id)
    {
        var path = Path.Combine(_folder, id + ".docx");
        File.Copy(RepoPaths.Corpus(id), path, overwrite: true);
        return Patch(path, ("word/styles.xml", Before("</w:styles>", $"<w:style w:type=\"character\" w:styleId=\"{HiddenStyle}\"><w:name w:val=\"Hidden Words\"/><w:rPr><w:vanish/></w:rPr></w:style>")));
    }

    /// <summary>A document with the footnote 1, whose paragraph holds <paramref name="note"/>; a paragraph refers to it with <c>w:footnoteReference</c>.</summary>
    private string DocumentWithAFootnote(string note, params string[] paragraphs) => Patch(
        Document(paragraphs),
        ("[Content_Types].xml", Before("</Types>", "<Override PartName=\"/word/footnotes.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml\"/>")),
        ("word/_rels/document.xml.rels", Before("</Relationships>", "<Relationship Id=\"rId9\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes\" Target=\"footnotes.xml\"/>")),
        ("word/footnotes.xml", _ => $"<w:footnotes {StyledDocx.W}><w:footnote w:id=\"1\"><w:p><w:r><w:footnoteRef/></w:r>{note}</w:p></w:footnote></w:footnotes>"));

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

        /// <summary>Shows the other view and waits for its layout.</summary>
        public async Task ShowAsync(WriteView mode)
        {
            H.View.Mode = mode;
            ViewHarness.Pump();
            await ViewHarness.WaitAsync(() => mode == WriteView.Writing ? Tab.Runner.FlowLayout is { IsComplete: true } : !Tab.Runner.PageLayoutIsStale && Tab.Runner.PageLayout.IsComplete, 60000);
            await WaitAsync();
        }

        public EditResult? Type(int block, int offset, string text) => Apply(ed => ed.InsertText(new TextRange(At(block, offset), At(block, offset)), text));

        public ParagraphProjection Projection(Paragraph paragraph)
        {
            var runner = Tab.Runner;
            return ParagraphProjection.Build(paragraph, (runner.PageLayoutIsStale ? runner.FlowLayout! : runner.PageLayout).ProjectionHost(StoryRef.Body, paragraph));
        }

        public int LengthOf(Paragraph paragraph) => Projection(paragraph).Text.Length;

        public void Dispose()
        {
            Runner.Dispose();
            H.Dispose();
        }
    }

    /// <summary>The count of the model as a layout made from scratch reads it; the pages and the strips give the same one.</summary>
    private static TextCounts Fresh(WriteTab tab)
    {
        var counts = Fresh(tab, LayoutMode.Pages);
        Assert.Equal(counts, Fresh(tab, LayoutMode.Flow));
        return counts;
    }

    private static TextCounts Fresh(WriteTab tab, LayoutMode mode)
    {
        var layout = DocumentLayout.Create(tab.Docx.Model, tab.Fonts, new LayoutOptions(mode, LayoutRunner.FlowTextWidth, tab.Images.Read));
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
        var view = window.ViewOf(tab)!;
        Assert.False(view.FirstSharpPageShown);
        Assert.Null(window.WordCountOf(tab));
        Assert.Equal(0, window.WordCountsMade);

        // The state is read in the same dispatcher turn as the window's own handler of the first sharp page (subscribed after it, so it runs right after), before any turn the runner posted can run: a wait that
        // pumps the dispatcher would let a slow machine count blocks before the test looks.
        var madeAtFirstPage = -1;
        WordCountRunner? runnerAtFirstPage = null;
        var countedAtFirstPage = -1;
        TextCounts? currentAtFirstPage = default(TextCounts);
        view.FirstSharpPage += () =>
        {
            madeAtFirstPage = window.WordCountsMade;
            runnerAtFirstPage = window.WordCountOf(tab);
            countedAtFirstPage = runnerAtFirstPage?.BlocksCounted ?? -1;
            currentAtFirstPage = runnerAtFirstPage?.Current;
        };

        await WindowFixture.WaitAsync(() => view.FirstSharpPageShown);
        Assert.Equal(1, madeAtFirstPage);
        var runner = window.WordCountOf(tab);
        Assert.NotNull(runner);
        Assert.Same(runner, runnerAtFirstPage);
        Assert.Same(runner, window.WordCountOf(tab));
        Assert.Equal(1, window.WordCountsMade);
        Assert.Equal(0, countedAtFirstPage);
        Assert.Null(currentAtFirstPage);
        await ViewHarness.WaitAsync(() => runner.IsComplete, 60000);
        Assert.Equal(new TextCounts(91446, 779585, 867789, 3243), runner.Current);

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
        Assert.Equal(3243, runner.Current!.Value.Paragraphs);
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

        // The turns are short by design; a busy machine can stretch one, so one clean run of three is the proof. The pause of a garbage collection is taken out of a turn: its length is that of the heap of this process (the tests before
        // this one leave it at 150 MB and more, where one small collection takes 6 to 8 ms), not of the work of the turn. The message says what it was.
        var longest = new List<double>();
        var pauses = new List<double>();
        for (var attempt = 0; attempt < 3 && (longest.Count == 0 || longest[^1] > WordCountRunner.TurnBudgetMs); attempt++)
        {
            var worst = 0.0;
            var worstPause = 0.0;
            var turns = 0;
            void Post(Action turn) => Dispatcher.UIThread.Post(
                () =>
                {
                    var paused = GC.GetTotalPauseDuration();
                    var at = Stopwatch.GetTimestamp();
                    turn();
                    var took = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                    var pause = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
                    worst = Math.Max(worst, took - pause);
                    worstPause = Math.Max(worstPause, pause);
                    turns++;
                },
                DispatcherPriority.Background);
            using var runner = new WordCountRunner(h.Tab, Dispatcher.UIThread, new WordCountSeams { Post = Post });
            runner.Start();
            await ViewHarness.WaitAsync(() => runner.IsComplete, 60000);
            Assert.True(turns > 1, "the thesis is counted in several turns");
            longest.Add(worst);
            pauses.Add(worstPause);
        }

        static string Text(List<double> values) => string.Join(", ", values.Select(ms => ms.ToString("0.00", CultureInfo.InvariantCulture)));
        TestContext.Current.SendDiagnosticMessage($"longest turn of each run in ms: {Text(longest)}; longest collection in a turn: {Text(pauses)}");
        Assert.True(longest[^1] <= WordCountRunner.TurnBudgetMs, "a turn took longer than 4 ms in every run: " + Text(longest));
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
    [InlineData("generated-revisions", false)]
    [InlineData("generated-revisions", true)]
    [InlineData("poi-bug54849", false)]
    [InlineData("poi-bug54849", true)]
    public async Task TheCountAfterEveryEditEqualsAFreshCount(string id, bool writing)
    {
        var view = writing ? WriteView.Writing : WriteView.Page;
        using var c = await Counting.OpenAsync(CorpusWithAHiddenStyle(id), view);
        await c.ShowAsync(view);
        Assert.Equal(Fresh(c.Tab), c.Runner.Current);
        const int seed = 20261217;
        var random = new Random(seed);
        var many = new ClipboardContent(string.Join('\n', Enumerable.Range(0, 60).Select(i => $"pasted line {i}")), null);
        var ran = new Dictionary<string, int>();
        var log = new List<string>();
        var body = (IList<Block>)c.Blocks;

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
            CheckCount();
        }

        void CheckCount()
        {
            var fresh = Fresh(c.Tab);
            Assert.True(fresh == c.Runner.Current, $"{id} seed {seed} after {string.Join(", ", log)}: {c.Runner.Current} against {fresh}");
        }

        async Task SwitchAsync()
        {
            log.Add("switch the view");
            ran["switch the view"] = ran.GetValueOrDefault("switch the view") + 1;
            await c.ShowAsync(c.H.View.Mode == WriteView.Page ? WriteView.Writing : WriteView.Page);
            CheckCount();
        }

        List<(StoryRef Story, Note Note)> Notes() =>
        [
            .. (c.Tab.Docx.Model.Footnotes?.Notes ?? []).Where(n => n.Kind == NoteKind.Normal).Select(n => (NoteOperations.StoryOf(NoteType.Footnote, n.Id), n)),
            .. (c.Tab.Docx.Model.Endnotes?.Notes ?? []).Where(n => n.Kind == NoteKind.Normal).Select(n => (NoteOperations.StoryOf(NoteType.Endnote, n.Id), n)),
        ];

        Task TypeInANoteAsync()
        {
            var notes = Notes();
            if (notes.Count == 0)
            {
                return Task.CompletedTask;
            }

            var (story, note) = notes[random.Next(notes.Count)];
            var at = new TextPosition(story, note.Content.Blocks.OfType<Paragraph>().First(), 0);
            return StepAsync("type in a note", ed => ed.InsertText(new TextRange(at, at), "note words "));
        }

        Task DeleteANoteAsync()
        {
            // The note goes with its reference in the body.
            foreach (var paragraph in body.SelectMany(WordCount.ParagraphsOf))
            {
                if (c.Projection(paragraph).Pieces.OfType<AtomicPiece>().FirstOrDefault(p => p is { Atomic: AtomicKind.NoteReference, Length: > 0 }) is { } mark)
                {
                    return StepAsync("delete a note", ed => ed.Delete(new TextRange(new TextPosition(StoryRef.Body, paragraph, mark.Start), new TextPosition(StoryRef.Body, paragraph, mark.End))));
                }
            }

            return Task.CompletedTask;
        }

        Task HideAsync(Paragraph paragraph)
        {
            var start = random.Next(c.LengthOf(paragraph) + 1);
            return StepAsync("hide", ed => ed.ApplyCharacterStyle(new TextRange(new TextPosition(StoryRef.Body, paragraph, start), new TextPosition(StoryRef.Body, paragraph, c.LengthOf(paragraph))), HiddenStyle));
        }

        Task DeleteATableAsync()
        {
            var tables = Enumerable.Range(0, body.Count).Where(i => body[i] is Table).ToList();
            return tables.Count == 0 ? Task.CompletedTask : StepAsync("delete a table", ed => ed.DeleteTable(new TableRef(StoryRef.Body, tables[random.Next(tables.Count)])));
        }

        Task MoveABlockAsync()
        {
            var first = random.Next(body.Count - 1);
            var count = random.Next(1, Math.Min(3, body.Count - 1 - first) + 1);
            return StepAsync("move blocks", ed => ed.MoveBlocks(first, count, random.Next(body.Count - 1)));
        }

        // A delete from the paragraph before a table to the one after it, and Backspace behind a table.
        for (var i = body.Count - 2; i > 0; i--)
        {
            if (body[i] is Table && body[i - 1] is Paragraph first && body[i + 1] is Paragraph last)
            {
                await StepAsync("backspace behind a table", ed => ed.Backspace(new TextPosition(StoryRef.Body, last, 0), DeleteUnit.Cluster));
                await StepAsync("delete across a table", ed => ed.Delete(new TextRange(new TextPosition(StoryRef.Body, first, 0), new TextPosition(StoryRef.Body, last, c.LengthOf(last)))));
                await StepAsync("undo", ed => ed.History.Undo());
                break;
            }
        }

        for (var step = 0; step < 80; step++)
        {
            // Every paragraph can be picked, those in cells and controls included.
            var paragraphs = body.SelectMany(WordCount.ParagraphsOf).ToList();
            var paragraph = paragraphs[random.Next(paragraphs.Count)];
            var at = new TextPosition(StoryRef.Body, paragraph, random.Next(c.LengthOf(paragraph) + 1));
            await (random.Next(20) switch
            {
                0 or 1 => StepAsync("type", ed => ed.InsertText(new TextRange(at, at), " typed word")),
                2 => StepAsync("enter", ed => ed.InsertText(new TextRange(at, at), "\n")),
                3 => StepAsync("backspace", ed => ed.Backspace(at with { Offset = 0 }, DeleteUnit.Cluster)),
                4 => StepAsync("paste", ed => ed.Paste(new TextRange(at, at), many, _ => true)),
                5 or 6 or 7 => StepAsync("insert a note", ed => ed.InsertNote(at, step % 2 == 0 ? NoteType.Footnote : NoteType.Endnote)),
                8 or 9 => TypeInANoteAsync(),
                10 => DeleteANoteAsync(),
                11 or 12 => HideAsync(paragraph),
                13 => MoveABlockAsync(),
                14 => DeleteATableAsync(),
                15 => SwitchAsync(),
                16 or 17 => StepAsync("undo", ed => ed.History.Undo()),
                _ => StepAsync("redo", ed => ed.History.Redo()),
            });
        }

        // Everything at once, the tracked rows and notes included, and back.
        await StepAsync("reject all", ed => ed.ResolveRevisions(RevisionAction.Reject, new RevisionSelector.All()));
        await StepAsync("undo", ed => ed.History.Undo());

        TestContext.Current.SendDiagnosticMessage($"{id} {view}: " + string.Join(", ", ran.Select(r => $"{r.Key} {r.Value}")));
        var kinds = new[] { "delete across a table", "type", "enter", "backspace", "paste", "insert a note", "type in a note", "delete a note", "hide", "move blocks", "delete a table", "switch the view", "undo", "redo" };
        foreach (var what in id == "generated-revisions" ? [.. kinds, "reject all"] : kinds)
        {
            Assert.True(ran.GetValueOrDefault(what) > 0, what + " changed nothing in the whole sequence");
        }

        Assert.Equal(0, c.Runner.Failures);
    }

    [AvaloniaFact]
    public async Task ATableThatGoesWithAChangeInANoteIsNotCountedAnyMore()
    {
        const string tracked = "w:author=\"A\" w:date=\"2026-01-01T00:00:00Z\"";
        static string Inserted(int id, string text) => $"<w:ins w:id=\"{id}\" {tracked}>{R(text)}</w:ins>";
        var table = $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:trPr><w:ins w:id=\"1\" {tracked}/></w:trPr><w:tc><w:p>{Inserted(2, "in the table")}</w:p></w:tc></w:tr></w:tbl>";

        // The paragraph is closed in front of the table and opened again behind it: the writer puts one around every item.
        using var c = await Counting.OpenAsync(DocumentWithAFootnote(R(" note ") + Inserted(3, "more"), R("one two") + "<w:r><w:footnoteReference w:id=\"1\"/></w:r></w:p>" + table + "<w:p>" + R("three")));
        Assert.IsType<Table>(c.Blocks[1]);
        Assert.Equal(new TextCounts(6, 6 + 1 + 10 + 5, 7 + 1 + 12 + 5, 3), c.Runner.Current);

        var rejected = c.Apply(ed => ed.ResolveRevisions(RevisionAction.Reject, new RevisionSelector.All()));
        Assert.Contains(rejected!.Changes, change => change.Story.Kind == StoryKind.Body && change.Added == 0);
        Assert.Contains(rejected.Changes, change => change.Story.Kind == StoryKind.Note);
        Assert.False(c.Runner.IsComplete);
        await c.PauseAsync();

        Assert.Equal(new TextCounts(3, 12, 13, 2), c.Runner.Current);
        Assert.Equal(Fresh(c.Tab), c.Runner.Current);
    }

    [AvaloniaFact]
    public async Task AStyleUndoneBesideATypedKeyWhileASaveRunsIsCounted()
    {
        const string styles = "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style><w:style w:type=\"paragraph\" w:styleId=\"Secret\"><w:name w:val=\"Secret\"/><w:rPr><w:vanish/></w:rPr></w:style>";
        const string secret = "<w:pPr><w:pStyle w:val=\"Secret\"/></w:pPr>";
        var path = StyledDocx.Write(_folder, "styled.docx", styles, secret + "<w:r><w:rPr><w:vanish w:val=\"0\"/></w:rPr><w:t>shown</w:t></w:r>", secret + R("not shown"), R("plain"));
        using var c = await Counting.OpenAsync(path);
        Assert.Equal(2, c.Runner.Current!.Value.Words);

        Assert.NotNull(c.Apply(ed => ed.UpdateStyleToMatch(new TextRange(c.At(0, 0), c.At(0, 0))))?.Style);
        await c.PauseAsync();
        Assert.Equal(4, c.Runner.Current!.Value.Words);

        // Both wait for the save and are replayed as one batch, so the runner hears of them once.
        using (c.Tab.EnsureEditor().BeginSave())
        {
            c.Apply(ed => ed.History.Undo());
            c.Type(2, 0, "x ");
        }

        await c.PauseAsync();
        Assert.Equal(3, c.Runner.Current!.Value.Words);
        Assert.Equal(Fresh(c.Tab), c.Runner.Current);
    }

    [AvaloniaFact]
    public async Task TheCountFollowsTheWritingView()
    {
        const string hidden = "<w:r><w:rPr><w:vanish/></w:rPr><w:t xml:space=\"preserve\">hidden words </w:t></w:r>";
        const string reference = "<w:r><w:footnoteReference w:id=\"1\"/></w:r>";
        using var c = await Counting.OpenAsync(DocumentWithAFootnote(R(" the note"), R("one ") + hidden + R("two") + reference, R("three")), WriteView.Writing);
        await c.ShowAsync(WriteView.Writing);
        Assert.Equal(new TextCounts(3, 12, 13, 2), c.Runner.Current);

        // Enter makes paragraphs the stale pages know nothing of: only the strips can tell that a run in them is hidden, and they do not know the number of the note.
        c.Type(0, 1, "\n");
        Assert.True(c.Tab.Runner.PageLayoutIsStale);
        await c.PauseAsync();
        Assert.Equal(new TextCounts(4, 12, 13, 3), c.Runner.Current);
        Assert.Equal(Fresh(c.Tab), c.Runner.Current);

        // Back in the pages nothing is counted again, and nothing needs to be.
        var counted = c.Runner.BlocksCounted;
        await c.ShowAsync(WriteView.Page);
        Assert.Equal(counted, c.Runner.BlocksCounted);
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
