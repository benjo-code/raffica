using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using Raffica.Hosting;
using Raffica.Write.Docx;
using Raffica.Write.Find;
using Raffica.Write.Model;
using Xunit;

namespace Raffica.WriteApp.Tests;

public sealed class MeasurementTests
{
    private static readonly string[] s_viewNames = ["page", "writing"];

    private static readonly string[] s_switches = ["--measure-startup", "--measure-second", "--measure-scroll", "--measure-memory", "--measure-typing", "--measure-typing-background", "--measure-typing-pane", "--measure-format", "--measure-structure", "--measure-sections", "--measure-objects", "--measure-gesture", "--measure-typing-objects", "--measure-typing-sections-pane", "--measure-typing-snapshot", "--measure-fields", "--measure-typing-fields", "--measure-find", "--measure-typing-find", "--measure-review", "--measure-typing-review", "--measure-typing-outline", "--measure-comments", "--measure-typing-comments", "--measure-spell", "--measure-typing-spell"];

    /// <summary>Collects the lines and the exit codes of a <see cref="Measurement"/>.</summary>
    private sealed class Probe
    {
        public StringWriter Output { get; } = new() { NewLine = "\n" };

        public List<int> Exits { get; } = [];

        public string[] Lines => Output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static Measurement Create(WindowFixture f, Probe probe, string option, int scrollSteps = 600, int typingKeys = Measurement.TypingKeys)
    {
        var options = WriteOptions.Parse([option, "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, scrollSteps, typingKeys: typingKeys);
        measurement.Start();
        return measurement;
    }

    [AvaloniaFact]
    public async Task FirstPageLineIsWrittenOnceAfterTheFirstSharpPage()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-startup");

        Assert.Empty(probe.Lines);
        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        await WindowFixture.WaitAsync(() => probe.Exits.Count == 1);

        // A further file with its own first sharp page must not write a second line.
        await f.Window.OpenFilesAsync([WindowFixture.Poi]);
        await Task.Delay(300);
        WindowFixture.Pump();

        Assert.Equal(["first-page"], probe.Lines);
        Assert.Equal([0], probe.Exits);
    }

    [AvaloniaFact]
    public async Task TheSecondFileIsTimedFromTheArrivalOfTheHandover()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-second");

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        await WindowFixture.WaitAsync(() => probe.Lines.Contains("first-page"));
        Assert.Empty(probe.Exits);

        f.Window.OnHandover([WindowFixture.Poi]);
        await WindowFixture.WaitAsync(() => probe.Exits.Count == 1);

        Assert.Equal("first-page", probe.Lines[0]);
        Assert.Matches(@"^second-page ms=\d+\.\d\d$", probe.Lines[1]);
        Assert.Equal(2, probe.Lines.Length);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("no document")]
    public async Task ASecondFileThatDoesNotOpenEndsTheRunAtOnce(string? content)
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter { NewLine = "\n" };
        var second = Path.Combine(f.Folder, "second.docx");
        if (content is not null)
        {
            File.WriteAllText(second, content);
        }

        var options = WriteOptions.Parse(["--measure-second", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error);
        measurement.Start(MeasurementKind.Second, second);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        await WindowFixture.WaitAsync(() => probe.Exits.Count == 1);

        Assert.Equal(["first-page"], probe.Lines);
        Assert.Equal([MeasurementRun.Failed], probe.Exits);
        Assert.Equal("error: the second file could not be opened (InvalidOperationException)\n", error.ToString());
    }

    [AvaloniaFact]
    public async Task TheScrollRunWritesOneLineAndEnds()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-scroll", scrollSteps: 12);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        await WindowFixture.WaitAsync(() => probe.Exits.Count == 1);

        Assert.Equal("first-page", probe.Lines[0]);
        Assert.Matches(@"^scroll p99-ms=\d+\.\d\d max-ms=\d+\.\d\d$", probe.Lines[1]);
        Assert.Equal(2, probe.Lines.Length);
        Assert.Equal([0], probe.Exits);
    }

    [AvaloniaFact]
    public async Task TheMemoryRunWritesTheBytesTwoSecondsAfterTheFirstPage()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-memory");

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        await WindowFixture.WaitAsync(() => probe.Lines.Contains("first-page"));
        var seen = System.Diagnostics.Stopwatch.StartNew();
        await WindowFixture.WaitAsync(() => probe.Exits.Count == 1);

        Assert.True(seen.Elapsed >= TimeSpan.FromSeconds(1.5), "the memory line must wait about two seconds");
        Assert.Equal("first-page", probe.Lines[0]);
        Assert.Matches(@"^memory-bytes [1-9]\d+$", probe.Lines[1]);
        Assert.Equal(2, probe.Lines.Length);
    }

    /// <summary>A writer that does something when a line is written (here: the document goes away between the first page and the first scroll step).</summary>
    private sealed class HookedWriter(Action<string> onLine) : StringWriter
    {
        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            if (value is not null)
            {
                onLine(value);
            }
        }
    }

    [AvaloniaFact]
    public async Task AScrollRunWithoutADocumentFailsInsteadOfWritingAPerfectResult()
    {
        using var f = new WindowFixture();
        f.Show();
        var exits = new List<int>();
        var error = new StringWriter();
        var output = new HookedWriter(line =>
        {
            if (line == "first-page")
            {
                // The tab closes before the first scroll step (a clean tab closes at once).
                f.Window.Workspace.Close(f.Window.Workspace.Active!);
            }
        });
        var options = WriteOptions.Parse(["--measure-scroll", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, output, exits.Add, Timeout.InfiniteTimeSpan, 12, error);
        measurement.Start();

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        await WindowFixture.WaitAsync(() => exits.Count == 1);

        Assert.Equal([Measurement.Failed], exits);
        Assert.DoesNotContain("scroll", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("error:", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("no document", error.ToString(), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void TheWatchdogEndsAStuckRunWithExitCode3AndNamesTheTimeout()
    {
        using var f = new WindowFixture();
        f.Show();
        var exits = new List<int>();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-startup", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, new StringWriter(), _ => { }, TimeSpan.FromMilliseconds(100), error: error, exitProcess: exits.Add);
        measurement.Start();

        // No file is ever opened, so no first page: the timer thread ends the run.
        SpinWait.SpinUntil(() => exits.Count > 0, TimeSpan.FromSeconds(10));

        Assert.Equal([Measurement.TimedOut], exits);
        Assert.Equal(3, Measurement.TimedOut);
        Assert.Contains("no result within 0.1 s", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TypingMeasurementNeedsSettingsFileAndFile()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-measure-typing-").FullName;
        try
        {
            var ex = Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-typing", WindowFixture.Thesis]));
            Assert.Contains("--settings-file", ex.Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-typing", "--settings-file", Path.Combine(folder, "s.json")]));
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-typing", "--measure-scroll", "--settings-file", Path.Combine(folder, "s.json"), "a.docx"]));

            var options = WriteOptions.Parse(["--measure-typing", "--settings-file", Path.Combine(folder, "s.json"), WindowFixture.Thesis]);
            Assert.True(options.IsMeasuring);
            Assert.Equal("--measure-typing", options.MeasureSwitch);
            Assert.Equal(folder, Path.GetDirectoryName(AppFiles.Write.RecentPathFor(options.SettingsFile)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task TypingMeasurementWritesOneRowPerCase()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-typing", typingKeys: 3);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        var lines = probe.Lines;
        Assert.Equal("first-page", lines[0]);

        // Two first-edit rows (no limit), then one row per case and view.
        var first = lines.Where(l => l.StartsWith("typing-first ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, first.Length);
        Assert.Matches(@"^typing-first when=after-open view=page ms=\d+\.\d\d$", first[0]);
        Assert.Matches(@"^typing-first when=after-switch view=writing ms=\d+\.\d\d$", first[1]);

        var rows = lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        string[] cases = ["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"];
        Assert.Equal(cases.Length * 2, rows.Length);
        var index = 0;
        foreach (var view in new[] { "page", "writing" })
        {
            foreach (var name in cases)
            {
                Assert.Matches($@"^typing case={name} view={view} n=3 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d render-median-ms=\d+\.\d\d render-p95-ms=\d+\.\d\d draw-median-ms=\d+\.\d\d draw-p95-ms=\d+\.\d\d( ph-[a-z-]+-(median|p95)-ms=\d+\.\d\d){{32}} alloc-median-kb=\d+\.\d\d alloc-p95-kb=\d+\.\d\d gc0=\d+ gc1=\d+ gc2=\d+ gc-pause-ms=\d+\.\d\d$", rows[index++]);
            }
        }
    }

    [Fact]
    public void MeasureFormatNeedsASettingsFileAndAFile()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-measure-format-").FullName;
        try
        {
            var ex = Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-format", WindowFixture.Thesis]));
            Assert.Contains("--settings-file", ex.Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-format", "--settings-file", Path.Combine(folder, "s.json")]));
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-format", "--measure-typing", "--settings-file", Path.Combine(folder, "s.json"), "a.docx"]));

            var options = WriteOptions.Parse(["--measure-format", "--settings-file", Path.Combine(folder, "s.json"), WindowFixture.Thesis]);
            Assert.True(options.IsMeasuring);
            Assert.Equal("--measure-format", options.MeasureSwitch);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheBenchAndTheAppUseTheSamePlaces()
    {
        // The bench keeps the same two lists (EditCases, pinned by the same test name in Raffica.Write.Tests): change both together.
        Assert.Equal(["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"], TypingPlaces.Names);
        Assert.Equal(["format-word", "format-paragraph"], TypingPlaces.FormatNames);
    }

    [AvaloniaFact]
    public async Task FormatMeasurementWritesOneRowPerKindPlaceAndView()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-format", typingKeys: 3);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        var rows = probe.Lines.Where(l => l.StartsWith("format case=", StringComparison.Ordinal)).ToArray();
        string[] places = ["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"];
        Assert.Equal(2 * 2 * places.Length, rows.Length);
        var index = 0;
        foreach (var view in new[] { "page", "writing" })
        {
            foreach (var kind in new[] { "format-word", "format-paragraph" })
            {
                foreach (var place in places)
                {
                    Assert.Matches($@"^format case={kind}/{place} view={view} n=3 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d render-median-ms=\d+\.\d\d render-p95-ms=\d+\.\d\d draw-median-ms=\d+\.\d\d draw-p95-ms=\d+\.\d\d( ph-[a-z-]+-(median|p95)-ms=\d+\.\d\d){{32}} alloc-median-kb=\d+\.\d\d alloc-p95-kb=\d+\.\d\d gc0=\d+ gc1=\d+ gc2=\d+ gc-pause-ms=\d+\.\d\d$", rows[index++]);
                }
            }
        }
    }

    [AvaloniaFact]
    public async Task StructureMeasurementWritesOneRowPerCaseAndLeavesTheDocumentAsFound()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-structure", typingKeys: 2);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        Assert.Equal(["move-first-to-last", "move-middle", "move-last-to-first", "numbering-on", "numbering-off", "toggle-list"], StructurePlaces.Names);
        var rows = probe.Lines.Where(l => l.StartsWith("structure case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(StructurePlaces.All.Length, rows.Length);
        Assert.Equal([.. StructurePlaces.Names, "move-last-to-first-far-caret"], StructurePlaces.All);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^structure case={StructurePlaces.All[i]} view=page n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d", rows[i]);
        }

        var refreshes = probe.Lines.Where(l => l.StartsWith("structure-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(StructurePlaces.All.Length, refreshes.Length);
        Assert.All(refreshes, r => Assert.Matches(@"^structure-refresh case=[a-z-]+ view=page n=1 ms=\d+\.\d\d$", r));

        // Every run restores what it changed: the outline and the heading numbering are the file's again.
        using var original = Raffica.Write.Docx.DocxFile.Open(WindowFixture.Thesis);
        var model = f.Window.Workspace.Active!.Docx.Model;
        Assert.Equal(Raffica.Write.Panes.OutlineSource.Read(original.Model).Select(e => e.Text), Raffica.Write.Panes.OutlineSource.Read(model).Select(e => e.Text));
        Assert.Equal(Raffica.Write.Editing.HeadingNumbering.StateOf(original.Model), Raffica.Write.Editing.HeadingNumbering.StateOf(model));
        Assert.Equal(original.Model.Body.Blocks.Count, model.Body.Blocks.Count);
    }

    [AvaloniaFact]
    public async Task SectionsMeasurementWritesOneRowPerCommandAndLeavesTheDocumentAsFound()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-sections", typingKeys: 2);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);

        // The six commands of the section milestone, in this order (measure.cs lists the same six: WriteRun.SectionsNames; the bench has the same six).
        string[] names = ["number-from-page-3", "appendix-prefix", "remove-marker", "page-setup-whole", "page-setup-section", "insert-page-number"];
        Assert.Equal(names, SectionPlaces.Names);
        var rows = probe.Lines.Where(l => l.StartsWith("sections case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^sections case={names[i]} view=page n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d", rows[i]);
        }

        // The full layout after a command and the refresh of the ribbon states: one row each per case, recorded and never judged.
        var fulls = probe.Lines.Where(l => l.StartsWith("sections-full case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, fulls.Length);
        Assert.All(fulls, r => Assert.Matches(@"^sections-full case=[a-z0-9-]+ view=page n=2 median-ms=\d+\.\d\d max-ms=\d+\.\d\d$", r));
        var refreshes = probe.Lines.Where(l => l.StartsWith("sections-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, refreshes.Length);
        Assert.All(refreshes, r => Assert.Matches(@"^sections-refresh case=[a-z0-9-]+ view=page n=1 ms=\d+\.\d\d$", r));

        // Every run is undone: the file's sections and body are the document's again, and nothing of autosave or recovery ran.
        using var original = Raffica.Write.Docx.DocxFile.Open(WindowFixture.Thesis);
        var model = f.Window.Workspace.Active!.Docx.Model;
        Assert.Equal(Raffica.Write.Model.SectionList.Of(original.Model).Count, Raffica.Write.Model.SectionList.Of(model).Count);
        Assert.Equal(original.Model.Body.Blocks.Count, model.Body.Blocks.Count);
        Assert.False(Directory.Exists(f.Window.RecoveryFolder) && Directory.GetFiles(f.Window.RecoveryFolder).Length > 0, "a measurement run starts no autosave");
    }

    // What a leftover would change: the blocks, the paragraphs' inlines and run contents (an inserted, resized or moved picture, a footnote reference), the grid of every table and its rows (a changed column width).
    private static string Fingerprint(Raffica.Write.Model.WordDocument model)
    {
        var text = new System.Text.StringBuilder();
        foreach (var block in model.Body.Blocks)
        {
            switch (block)
            {
                case Raffica.Write.Model.Table table:
                    text.Append(CultureInfo.InvariantCulture, $"T{string.Join(',', table.GridColumns)}/{table.Rows.Count};");
                    break;
                case Raffica.Write.Model.Paragraph paragraph:
                    text.Append(CultureInfo.InvariantCulture, $"P{paragraph.Inlines.Count}/{paragraph.Inlines.OfType<Raffica.Write.Model.Run>().Sum(r => r.Content.Count)};");
                    break;
                default:
                    text.Append('B');
                    break;
            }
        }

        text.Append(CultureInfo.InvariantCulture, $"F{model.Footnotes?.Notes.Count}");
        return text.ToString();
    }

    [AvaloniaFact]
    public async Task AnUndoThatDoesNothingIsReportedAndNeverSkipped()
    {
        using var f = new WindowFixture();
        f.Show();
        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        await WindowFixture.WaitAsync(() => f.Window.Workspace.Active is { } tab && tab.Runner.FullModelReady && tab.Runner.PageLayout.IsComplete);
        var view = f.Window.ActiveView!;
        var session = view.Tab.EnsureEditor();
        var model = view.Tab.Docx.Model;
        var paragraph = model.Body.Blocks.OfType<Raffica.Write.Model.Paragraph>().First();
        var at = new Raffica.Write.Model.TextPosition(Raffica.Write.Model.StoryRef.Body, paragraph, 0);
        session.SetSelection(new Raffica.Write.Model.TextRange(at, at));

        // One edit, one undo: true. A second undo finds an empty history (a restore that miscounted or a history cleared behind the run): false, the measurement then ends with an error.
        view.RunTableCommand(Raffica.Write.Commands.WriteCommandIds.TableInsert, new Raffica.Write.Commands.TableSize(2, 2));
        Assert.Equal(1, session.Editor.History.UndoCount);
        Assert.True(Measurement.UndoSteps(view, 1));
        Assert.Equal(0, session.Editor.History.UndoCount);
        Assert.False(Measurement.UndoSteps(view, 1));
    }

    [AvaloniaFact]
    public async Task ObjectsMeasurementWritesOneRowPerCaseAndLeavesTheDocumentAsFound()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-objects", typingKeys: 2);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);

        // The ten commands of the objects milestone, in this order (measure.cs lists the same ten: WriteRun.ObjectsNames; the bench has the same ten).
        string[] names = ["table-insert", "table-add-row", "table-merge", "table-border-set", "picture-insert", "picture-paste", "picture-resize", "picture-float-move", "footnote-insert", "footnote-delete"];
        Assert.Equal(names, ObjectPlaces.Names);
        var rows = probe.Lines.Where(l => l.StartsWith("objects case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^objects case={names[i]} view=page n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d", rows[i]);
        }

        var refreshes = probe.Lines.Where(l => l.StartsWith("objects-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, refreshes.Length);
        Assert.All(refreshes, r => Assert.Matches(@"^objects-refresh case=[a-z-]+ view=page n=1 ms=\d+\.\d\d$", r));

        // Every run is undone: the file's body is the document's again, tables and footnotes included, and nothing of autosave or recovery ran.
        using var original = Raffica.Write.Docx.DocxFile.Open(WindowFixture.Thesis);
        var model = f.Window.Workspace.Active!.Docx.Model;
        Assert.Equal(original.Model.Body.Blocks.Count, model.Body.Blocks.Count);
        Assert.Equal(original.Model.Body.Blocks.OfType<Raffica.Write.Model.Table>().Count(), model.Body.Blocks.OfType<Raffica.Write.Model.Table>().Count());
        Assert.Equal(original.Model.Footnotes?.Notes.Count, model.Footnotes?.Notes.Count);
        Assert.Equal(Fingerprint(original.Model), Fingerprint(model));
        Assert.Equal(0, f.Window.Workspace.Active!.Editor!.Editor.History.UndoCount);
        Assert.False(Directory.Exists(f.Window.RecoveryFolder) && Directory.GetFiles(f.Window.RecoveryFolder).Length > 0, "a measurement run starts no autosave");
    }

    [AvaloniaFact]
    public async Task GestureMeasurementWritesOneRowPerDragKindAndChangesNothing()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-gesture", typingKeys: 4);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        string[] names = ["column-border", "table-edge", "row", "cell-range", "picture-resize", "picture-float-move"];
        Assert.Equal(names, GesturePlaces.Names);
        var rows = probe.Lines.Where(l => l.StartsWith("gesture case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^gesture case={names[i]} view=page n=4 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d", rows[i]);
        }

        // A gesture is cancelled at the end of its kind and the inserted pictures are undone: the document is the file's again.
        using var original = Raffica.Write.Docx.DocxFile.Open(WindowFixture.Thesis);
        var model = f.Window.Workspace.Active!.Docx.Model;
        Assert.Equal(original.Model.Body.Blocks.Count, model.Body.Blocks.Count);
        Assert.True(f.Window.ActiveView?.ObjectGesture is not { IsActive: true }, "no drag is left");
        Assert.Equal(Fingerprint(original.Model), Fingerprint(model));
        Assert.Equal(0, f.Window.Workspace.Active!.Editor!.Editor.History.UndoCount);
    }

    [AvaloniaFact]
    public async Task TypingAtObjectsIsMeasuredInAPictureParagraphAndATableCell()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-typing-objects", typingKeys: 3);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.Equal(["picture-paragraph", "table-cell", "picture-paragraph", "table-cell"], rows.Select(r => r.Split(' ')[1]["case=".Length..]));
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=3 median-ms=", r));
    }

    [AvaloniaFact]
    public async Task TypingWithTheSectionsPaneOpenIsMeasuredWithTheRealSubscribers()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-typing-sections-pane", typingKeys: 3);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        Assert.True(f.Window.IsSectionsOpen, "the Sections pane is open during the typing run");
        Assert.False(f.Window.IsFormattingOpen, "the formatting pane has the slot of the other run");
        var pane = f.Window.SectionsOf(f.Window.Workspace.Active!);
        Assert.NotNull(pane);
        Assert.True(pane.Refresh.TimerCreated, "the pane's own refresh was requested by the session");
        var refreshes = probe.Lines.Where(l => l.StartsWith("typing-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(18, refreshes.Length);
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, rows.Length);
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=3 median-ms=", r));
    }

    [AvaloniaFact]
    public async Task TypingWithTheOutlinePaneOpenIsMeasuredAtTheEightPlacesInBothViews()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-typing-outline", typingKeys: 3);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        Assert.True(f.Window.IsOutlineOpen, "the Outline pane is open during the typing run");
        Assert.False(f.Window.IsFormattingOpen, "the right slot is not used by this run");
        var pane = f.Window.OutlineOf(f.Window.Workspace.Active!);
        Assert.NotNull(pane);
        Assert.True(pane.RefreshTimerCreated, "the pane heard of the edits and made its refresh timer");
        Assert.True(pane.ReadCount > 1, "the end of a job ran the read the timer waits for");
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        string[] expected = [.. s_viewNames.SelectMany(v => TypingOutlinePlaces.Names.Select(c => $"{c}/{v}"))];
        Assert.Equal(expected, rows.Select(r => r.Split(' ')[1]["case=".Length..] + "/" + r.Split(' ')[2]["view=".Length..]));
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=3 median-ms=", r));
        Assert.Equal(18, probe.Lines.Count(l => l.StartsWith("typing-refresh case=", StringComparison.Ordinal)));
    }

    [AvaloniaFact]
    public async Task TypingWithTheFormattingPaneOpenIsMeasuredWithTheRealSubscribers()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-typing-pane", typingKeys: 3);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        Assert.True(f.Window.IsFormattingOpen, "the pane is open during the typing run");

        // The subscribers heard of the keys: the window's refresh made its timer, the pane followed the session and showed a state again after the first fill, and each job ended with a recorded refresh.
        Assert.True(f.Window.FormatRefresh?.TimerCreated == true, "the window's display refresh was requested");
        var pane = f.Window.FormattingOf(f.Window.Workspace.Active!);
        Assert.NotNull(pane);
        Assert.True(pane.RefreshCount > 1, "the pane read the selection again (a live session subscription)");
        Assert.True(pane.Refresh.TimerCreated, "the pane's own refresh was requested by the session");
        var refreshes = probe.Lines.Where(l => l.StartsWith("typing-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(18, refreshes.Length);
        Assert.All(refreshes, r => Assert.Matches(@"^typing-refresh case=[a-z-]+ view=(page|writing) n=1 ms=\d+\.\d\d window-ms=\d+\.\d\d pane-ms=\d+\.\d\d$", r));
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, rows.Length);
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=3 median-ms=", r));
    }

    [AvaloniaFact]
    public async Task FieldsMeasurementWritesOneRowPerCaseAndLeavesTheDocumentAsPrepared()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-fields", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 2);
        measurement.Start();

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);

        // The cases of the fields run, in this order (measure.cs lists the same eight: WriteRun.FieldsNames; the bench has the first seven).
        string[] names = ["caption-insert", "xref-insert", "toc-insert", "bookmark-add", "refresh-heading-edit", "refresh-pages", "first-settle", "refresh-heading-edit-far-view"];
        Assert.Equal(names, FieldPlaces.All);
        Assert.Equal(["caption-insert", "xref-insert", "toc-insert", "bookmark-add"], FieldPlaces.Commands);
        var rows = probe.Lines.Where(l => l.StartsWith("fields case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^fields case={names[i]} view=page n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d", rows[i]);
        }

        var settles = probe.Lines.Where(l => l.StartsWith("fields-settle case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, settles.Length);
        Assert.All(settles, r => Assert.Matches(@"^fields-settle case=[a-z-]+ view=page n=2 flush-median-ms=\d+\.\d\d flush-max-ms=\d+\.\d\d full-median-ms=\d+\.\d\d full-max-ms=\d+\.\d\d passes=\d+$", r));
        Assert.Single(probe.Lines, l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^fields-open view=page n=1 flush-ms=\d+\.\d\d full-ms=\d+\.\d\d passes=[1-9]\d*$"));

        // The prepared document stands at the end: a table of contents of more than 100 entries beside the file's own, one caption and one cross-reference, and the refresh followed every undo.
        var tab = f.Window.Workspace.Active!;
        var body = tab.Docx.Model.Body.Blocks.OfType<Raffica.Write.Model.Paragraph>().ToList();
        Assert.True(body.Count(p => p.Properties.StyleId is "TOC1" or "TOC2") >= 130, "the prepared table of contents is there");
        // The headings of the thesis are numbered already, so the preparation has three steps.
        Assert.Equal(Raffica.Write.Editing.HeadingNumberingState.On, Raffica.Write.Editing.HeadingNumbering.StateOf(tab.Docx.Model));
        Assert.Equal(3, tab.Editor!.Editor.History.UndoCount);
        Assert.Equal(0, tab.Fields!.Failures);
        Assert.False(Directory.Exists(f.Window.RecoveryFolder) && Directory.GetFiles(f.Window.RecoveryFolder).Length > 0, "a measurement run starts no autosave");
    }

    [AvaloniaFact]
    public async Task TypingWithFieldsIsMeasuredWithARefreshAtEveryPause()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-typing-fields", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: Measurement.FieldKeysPerPause);
        measurement.Start();

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);
        string[] names = ["middle", "numbered-heading", "caption", "table-cell"];
        Assert.Equal(names, FieldPlaces.TypingNames);
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Concat(names), rows.Select(r => r.Split(' ')[1]["case=".Length..]));
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=10 median-ms=", r));
        var refreshes = probe.Lines.Where(l => l.StartsWith("fields-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(8, refreshes.Length);
        Assert.All(refreshes, r => Assert.Matches(@"^fields-refresh case=[a-z-]+ view=(page|writing) n=1 median-ms=\d+\.\d\d max-ms=\d+\.\d\d full-median-ms=\d+\.\d\d full-max-ms=\d+\.\d\d passes=[1-9]\d*$", r));
        Assert.Equal(0, f.Window.Workspace.Active!.Fields!.Failures);
    }

    [AvaloniaFact]
    public async Task FindMeasurementWritesOneRowPerCaseAndLeavesTheDocumentAsFound()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-find", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 2);
        measurement.Start();

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);

        // The cases of the find run, in this order (measure.cs lists the same four: WriteRun.FindNames; the bench has the same four).
        string[] names = ["first-hit", "next-far", "replace-all", "link-insert"];
        Assert.Equal(names, FindPlaces.Names);
        var rows = probe.Lines.Where(l => l.StartsWith("find case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^find case={names[i]} view=page n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d .* alloc-median-kb=\d+\.\d\d alloc-p95-kb=\d+\.\d\d gc0=\d+ gc1=\d+ gc2=\d+ gc-pause-ms=\d+\.\d\d$", rows[i]);
        }

        var turns = probe.Lines.Where(l => l.StartsWith("find-turns case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names, turns.Select(r => r.Split(' ')[1]["case=".Length..]));
        Assert.All(turns, r => Assert.Matches(@"^find-turns case=[a-z-]+ view=page n=\d+ median-ms=\d+\.\d\d max-ms=\d+\.\d\d step-max-ms=\d+\.\d\d resolve-max-ms=\d+\.\d\d marks-max-ms=\d+\.\d\d over8=\d+ alloc-kb=\d+ gc0=\d+ gc1=\d+ gc2=\d+ gc-pause-ms=\d+\.\d\d sum-median-ms=\d+\.\d\d keys=0 running=0$", r));

        // The searching cases ran turns of the search.
        Assert.DoesNotContain(" n=0 ", turns[0], StringComparison.Ordinal);
        Assert.Single(probe.Lines, l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^find-link-first view=page n=1 ms=\d+\.\d\d handler-ms=\d+\.\d\d$"));

        // Every sample was undone, no search text is in a line and no recovery copy was written.
        var tab = f.Window.Workspace.Active!;
        Assert.Equal(0, tab.Editor!.Editor.History.UndoCount);
        Assert.DoesNotContain(probe.Lines, l => Measurement.FindWords.Any(w => l.Contains(w, StringComparison.OrdinalIgnoreCase)));
        Assert.False(Directory.Exists(f.Window.RecoveryFolder) && Directory.GetFiles(f.Window.RecoveryFolder).Length > 0, "a measurement run starts no autosave");
    }

    [AvaloniaFact]
    public async Task TypingWithTheFindBarIsMeasuredWhileTheSearchRecounts()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-typing-find", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 4);
        measurement.Start();

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);
        string[] places = ["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"];
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(places.Concat(places), rows.Select(r => r.Split(' ')[1]["case=".Length..]));
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=4 median-ms=\d+\.\d\d p95-ms=", r));

        // Every key found the bar open; every other key went in while the search was still at work, the rest right behind the turn that put the marks.
        var turns = probe.Lines.Where(l => l.StartsWith("find-turns case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, turns.Length);
        Assert.All(turns, r => Assert.Matches(@"^find-turns case=[a-z-]+ view=(page|writing) n=[1-9]\d* .* keys=4 running=[2-4]$", r));
        Assert.True(f.Window.ActiveFind!.IsOpen);
    }

    [Fact]
    public void TheFindTurnsLineUsesTheInvariantCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var step = new FindTurn(FindTurnKind.Step, 10, 0, 1, 2.0, 2048, 1, 0, 0, 0.5, 0);
            var marks = new FindTurn(FindTurnKind.Marks, 0, 5, 0, 10.0, 0, 0, 0, 0, 0, 0);
            Assert.Equal(
                "find-turns case=first-hit view=page n=2 median-ms=6.00 max-ms=10.00 step-max-ms=2.00 resolve-max-ms=0.00 marks-max-ms=10.00 over8=1 alloc-kb=2 gc0=1 gc1=0 gc2=0 gc-pause-ms=0.50 sum-median-ms=8.00 keys=0 running=0",
                Measurement.FindTurnsLine("first-hit", "page", [step, marks], [12.0, 4.0]));
            Assert.Equal(
                "find-turns case=middle view=writing n=0 median-ms=0.00 max-ms=0.00 step-max-ms=0.00 resolve-max-ms=0.00 marks-max-ms=0.00 over8=0 alloc-kb=0 gc0=0 gc1=0 gc2=0 gc-pause-ms=0.00 sum-median-ms=0.00 keys=4 running=3",
                Measurement.FindTurnsLine("middle", "writing", [], [], keys: 4, running: 3));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void TheFindRunsFingerprintSeesAChangeInACellAndInANote()
    {
        using var docx = DocxFile.Open(WindowFixture.Thesis);
        var model = docx.Model;
        var before = Measurement.ContentFingerprint(model);
        Assert.Equal(before, Measurement.ContentFingerprint(model));

        var cell = model.Body.Blocks.OfType<Table>().First().Rows.OfType<TableRow>().First().Items.OfType<TableCell>().First().Blocks.OfType<Paragraph>().First();
        var note = model.Footnotes!.Notes.SelectMany(n => n.Content.Blocks.OfType<Paragraph>()).Last();
        foreach (var paragraph in new[] { cell, note })
        {
            var text = paragraph.Inlines.OfType<Run>().SelectMany(r => r.Content.OfType<TextContent>()).First(t => t.Text.Length > 0);
            var old = text.Text;
            text.Text = old + "x";
            Assert.NotEqual(before, Measurement.ContentFingerprint(model));
            text.Text = old;
            Assert.Equal(before, Measurement.ContentFingerprint(model));

            // A run left behind with no text of its own shows too.
            var added = new Run();
            paragraph.Inlines.Add(added);
            Assert.NotEqual(before, Measurement.ContentFingerprint(model));
            paragraph.Inlines.Remove(added);
        }
    }

    [Fact]
    public void OptionsAcceptTheNewSwitch()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-measure-snapshot-").FullName;
        try
        {
            var ex = Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-typing-snapshot", WindowFixture.Thesis]));
            Assert.Contains("--settings-file", ex.Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-typing-snapshot", "--settings-file", Path.Combine(folder, "s.json")]));
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-typing-snapshot", "--measure-typing", "--settings-file", Path.Combine(folder, "s.json"), "a.docx"]));

            var options = WriteOptions.Parse(["--measure-typing-snapshot", "--settings-file", Path.Combine(folder, "s.json"), WindowFixture.Thesis]);
            Assert.True(options.IsMeasuring);
            Assert.Equal("--measure-typing-snapshot", options.MeasureSwitch);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task TheSnapshotRunWritesTheSameRowsAsTyping()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-typing-snapshot", typingKeys: 2);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);

        // The real measurement run has no field refresh (WriteOptions.IsMeasuring); the window of this test is not made with those options, so it is switched off here before the table of contents of the thesis can be rewritten under the run.
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, rows.Length);
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=", r));

        // The snapshot loop wrote copies meanwhile, into the folder that follows the settings file, and reports their lease and total times.
        var snapshot = Assert.Single(probe.Lines, l => l.StartsWith("snapshot n=", StringComparison.Ordinal));
        Assert.Matches(@"^snapshot n=[1-9]\d* lease-median-ms=\d+\.\d\d lease-max-ms=\d+\.\d\d total-median-ms=\d+\.\d\d total-max-ms=\d+\.\d\d blocks=\d+ blocks-written-median=\d+ blocks-written-max=\d+ whole-passes=\d+ gc0=\d+ gc1=\d+ gc2=\d+ gc-pause-ms=\d+$", snapshot);
        Assert.StartsWith(f.Folder, f.Window.RecoveryFolder, StringComparison.Ordinal);
        Assert.NotEmpty(Directory.GetFiles(f.Window.RecoveryFolder, "*.docx"));
    }

    [AvaloniaFact]
    public async Task TypingBackgroundMeasurementWritesOneRowWithTheLeaseWait()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        using var measurement = Create(f, probe, "--measure-typing-background", typingKeys: 6);

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        for (var i = 0; i < 2400 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([0], probe.Exits);
        Assert.Equal("first-page", probe.Lines[0]);
        Assert.Equal(2, probe.Lines.Length);
        Assert.Matches(@"^typing-background n=6 incomplete=\d+ median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d lease-median-ms=\d+\.\d\d lease-p95-ms=\d+\.\d\d lease-max-ms=\d+\.\d\d incomplete-median-ms=\d+\.\d\d incomplete-max-ms=\d+\.\d\d$", probe.Lines[1]);
    }

    [Fact]
    public void TypingBackgroundLineSeparatesTheLeaseAndTheKeysThatStartedIncomplete()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(
                "typing-background n=4 incomplete=2 median-ms=2.50 p95-ms=9.00 max-ms=9.00 lease-median-ms=0.75 lease-p95-ms=4.00 lease-max-ms=4.00 incomplete-median-ms=6.50 incomplete-max-ms=9.00",
                Measurement.TypingBackgroundLine([1.0, 2.0, 3.0, 9.0], [0.5, 0.5, 1.0, 4.0], [4.0, 9.0]));
            Assert.Equal(
                "typing-background n=1 incomplete=0 median-ms=1.00 p95-ms=1.00 max-ms=1.00 lease-median-ms=0.00 lease-p95-ms=0.00 lease-max-ms=0.00 incomplete-median-ms=0.00 incomplete-max-ms=0.00",
                Measurement.TypingBackgroundLine([1.0], [0.0], []));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void TypingLineUsesTheInvariantCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("typing case=middle view=page n=5 median-ms=2.00 p95-ms=4.00 max-ms=4.00", Measurement.TypingLine("middle", "page", [1.0, 1.5, 2.0, 3.0, 4.0]));
            Assert.Equal("typing-first when=after-open view=page ms=12.35", Measurement.TypingFirstLine("after-open", "page", 12.3456));
            Assert.Equal(
                "typing case=header view=writing n=3 median-ms=2.00 p95-ms=3.00 max-ms=3.00 handler-median-ms=0.50 frame-median-ms=17.00 frame-p95-ms=18.00",
                Measurement.TypingLine("header", "writing", [1.0, 2.0, 3.0], [0.5, 0.5, 0.5], [16.0, 17.0, 18.0]));
            Assert.Equal(
                "typing case=header view=writing n=3 median-ms=2.00 p95-ms=3.00 max-ms=3.00 handler-median-ms=0.50 frame-median-ms=17.00 frame-p95-ms=18.00 render-median-ms=0.25 render-p95-ms=0.50 draw-median-ms=1.25 draw-p95-ms=2.50",
                Measurement.TypingLine("header", "writing", [1.0, 2.0, 3.0], [0.5, 0.5, 0.5], [16.0, 17.0, 18.0], "typing", [0.25, 0.25, 0.5], [1.25, 1.25, 2.5]));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void ScrollLineHasP99AndMax()
    {
        var gaps = Enumerable.Range(1, 100).Select(i => (double)i).Reverse().ToArray();

        // Nearest rank: ceil(0.99 x 100) = 99th value of the sorted gaps.
        Assert.Equal("scroll p99-ms=99.00 max-ms=100.00", Measurement.ScrollLine(gaps));
        Assert.Equal("scroll p99-ms=16.70 max-ms=16.70", Measurement.ScrollLine([16.7]));
    }

    [Fact]
    public void ResultLinesUseTheInvariantCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("scroll p99-ms=12.50 max-ms=40.25", Measurement.ScrollLine([.. Enumerable.Repeat(1.0, 98), 12.5, 40.25]));
            Assert.Equal("second-page ms=1234.57", Measurement.SecondLine(1234.5678));
            Assert.Equal("memory-bytes 123456789", Measurement.MemoryLine(123456789));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void MeasurementNeverReadsOrWritesTheUsersFiles()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-measure-options-").FullName;
        try
        {
            foreach (var name in s_switches)
            {
                // A measurement without its own settings file would meet the user's settings, recent files and instance pipe.
                var ex = Assert.Throws<ArgumentException>(() => WriteOptions.Parse([name, WindowFixture.Thesis]));
                Assert.Contains("--settings-file", ex.Message, StringComparison.Ordinal);

                var options = WriteOptions.Parse([name, "--settings-file", Path.Combine(folder, "s.json"), WindowFixture.Thesis]);
                Assert.True(options.IsMeasuring);
                Assert.Equal(Path.Combine(folder, "s.json"), AppFiles.Write.ShellPathFor(options.SettingsFile));
                Assert.Equal(folder, Path.GetDirectoryName(AppFiles.Write.AppSettingsPathFor(options.SettingsFile)));
                Assert.Equal(folder, Path.GetDirectoryName(AppFiles.Write.RecentPathFor(options.SettingsFile)));
            }

            // One measure switch per run, and a file to open.
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-startup", "--measure-memory", "--settings-file", Path.Combine(folder, "s.json"), "a.docx"]));
            Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--measure-startup", "--settings-file", Path.Combine(folder, "s.json")]));
            Assert.False(WriteOptions.Parse(["a.docx"]).IsMeasuring);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void OnlyTheReviewSwitchesMakeTheCopyWithTrackedChanges()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-measure-review-").FullName;
        try
        {
            foreach (var name in s_switches)
            {
                var options = WriteOptions.Parse([name, "--settings-file", Path.Combine(folder, "s.json"), WindowFixture.Thesis]);
                Assert.Equal(name is "--measure-review" or "--measure-typing-review", options.MeasuresReview);
            }

            Assert.False(WriteOptions.Parse(["a.docx"]).MeasuresReview);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheReviewSeedMakesTheSameTwoHundredChangesTheBenchMakes()
    {
        // The bench's ReviewSeed (EngineBenchTests pins the same text) is a near copy of this one: both must put the same 200 changes into the thesis.
        Assert.Equal(["accept-one", "reject-one", "accept-all", "reject-all", "toggle-markup", "next-change"], ReviewPlaces.Names);
        using var docx = DocxFile.Open(WindowFixture.Thesis);
        Assert.Equal(ReviewSeed.Count, ReviewSeed.Add(docx.Model, ReviewSeed.Count));
        var scan = RevisionScanner.Scan(docx.Model);
        var blocks = docx.Model.Body.Blocks;
        var text = string.Join(';', scan.Items.Select(i => string.Create(CultureInfo.InvariantCulture, $"{i.Kind}|{i.Author}|{i.Id}|{blocks.ToList().FindIndex(b => ReferenceEquals(b, i.Position.Paragraph))}|{i.Position.Offset}")));
        Assert.Equal(200, scan.Count);
        Assert.Equal("50B9DE28FA6BA0B2", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16]);
    }

    [Fact]
    public void ThePreparedCopyHoldsTheChangesAndLeavesTheOriginalAlone()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-review-seed-").FullName;
        try
        {
            var before = File.ReadAllBytes(WindowFixture.Thesis);
            var path = ReviewSeed.Prepare(WindowFixture.Thesis, Path.Combine(folder, "m.json"));

            Assert.Equal(Path.Combine(folder, ReviewSeed.FileName), path);
            using var prepared = DocxFile.Open(path);
            Assert.Equal(ReviewSeed.Count, RevisionScanner.Scan(prepared.Model).Count);
            using var plain = DocxFile.Open(WindowFixture.Thesis);
            Assert.True(RevisionScanner.Scan(plain.Model).Count < ReviewSeed.Count);
            Assert.Equal(before, File.ReadAllBytes(WindowFixture.Thesis));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ReviewMeasurementWritesOneRowPerCommandAndLeavesTheDocumentAsFound()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var settings = Path.Combine(f.Folder, "m.json");
        var options = WriteOptions.Parse(["--measure-review", "--settings-file", settings, WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 2);
        measurement.Start();

        // The app opens the prepared copy (App.CreateWindow); the test window is made without it, so the copy is opened here.
        var prepared = ReviewSeed.Prepare(WindowFixture.Thesis, settings);
        await f.Window.OpenFilesAsync([prepared]);
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);

        // The six commands of the review milestone, in this order (measure.cs lists the same six: WriteRun.ReviewNames; the bench has the same six).
        string[] names = ["accept-one", "reject-one", "accept-all", "reject-all", "toggle-markup", "next-change"];
        var rows = probe.Lines.Where(l => l.StartsWith("review case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^review case={names[i]} view=page n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d", rows[i]);
        }

        var refreshes = probe.Lines.Where(l => l.StartsWith("review-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names, refreshes.Select(r => r.Split(' ')[1]["case=".Length..]));
        Assert.All(refreshes, r => Assert.Matches(@"^review-refresh case=[a-z-]+ view=page n=1 ms=\d+\.\d\d$", r));

        // Every sample was undone and the markup is shown again: the document holds its 200 changes and nothing is left on the history.
        var tab = f.Window.Workspace.Active!;
        Assert.Equal(ReviewSeed.Count, RevisionScanner.Scan(tab.Docx.Model).Count);
        Assert.Equal(0, tab.Editor!.Editor.History.UndoCount);
        Assert.True(f.Window.MarkupOn);
        Assert.True(tab.Runner.MarkupShown);
        Assert.False(Directory.Exists(f.Window.RecoveryFolder) && Directory.GetFiles(f.Window.RecoveryFolder).Length > 0, "a measurement run starts no autosave");
    }

    [AvaloniaFact]
    public async Task ReviewMeasurementOnAFileWithoutTheChangesFailsAndSaysSo()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-review", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 2);
        measurement.Start();

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([Measurement.Failed], probe.Exits);
        Assert.Contains("tracked changes", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(probe.Lines, l => l.StartsWith("review case=", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task TypingWithTheRevisionsPaneOpenIsMeasuredWithTheRealSubscribers()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var settings = Path.Combine(f.Folder, "m.json");
        var options = WriteOptions.Parse(["--measure-typing-review", "--settings-file", settings, WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 3);
        measurement.Start();

        await f.Window.OpenFilesAsync([ReviewSeed.Prepare(WindowFixture.Thesis, settings)]);
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);
        Assert.True(f.Window.IsRevisionsOpen, "the revisions pane is open during the typing run");
        Assert.False(f.Window.IsFormattingOpen, "the formatting pane has the slot of the other run");
        var pane = f.Window.RevisionsOf(f.Window.Workspace.Active!);
        Assert.NotNull(pane);
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, rows.Length);
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=3 median-ms=", r));
        Assert.Equal(18, probe.Lines.Count(l => l.StartsWith("typing-refresh case=", StringComparison.Ordinal)));
    }

    [Fact]
    public void OnlyTheCommentSwitchesMakeTheCopyWithComments()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-measure-comments-").FullName;
        try
        {
            foreach (var name in s_switches)
            {
                var options = WriteOptions.Parse([name, "--settings-file", Path.Combine(folder, "s.json"), WindowFixture.Thesis]);
                Assert.Equal(name is "--measure-comments" or "--measure-typing-comments", options.MeasuresComments);
            }

            Assert.False(WriteOptions.Parse(["a.docx"]).MeasuresComments);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // The fingerprint of the document both CommentSeeds make (the bench's EngineBenchTests pins the same text): every comment with its number, author, state, kind, block and range.
    internal static string CommentFingerprint(WordDocument model)
    {
        var blocks = model.Body.Blocks;
        var view = Raffica.Write.Editing.CommentAnchors.View(model, static (_, _) => new NoRoom());
        var text = string.Join(';', model.Comments!.Comments.Select(c =>
        {
            var anchor = view.AnchorOf(c)!;
            return string.Create(CultureInfo.InvariantCulture, $"{c.Id}|{c.Author}|{c.Done}|{c.ParentParaId is not null}|{blocks.ToList().FindIndex(b => ReferenceEquals(b, anchor.Start.Paragraph))}|{anchor.Start.Offset}|{anchor.End.Offset}");
        }));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
    }

    private sealed class NoRoom : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        public string? NoteMarkText(RunContent reference) => null;

        public bool IsHidden(Run run) => false;

        public bool HasText(RunContent content) => content is not CommentReference;
    }

    [Fact]
    public void TheCommentSeedMakesTheSameThreeHundredCommentsTheBenchMakes()
    {
        // The bench's CommentSeed (EngineBenchTests pins the same text) is a near copy of this one: both must put the same 300 comments into the thesis.
        Assert.Equal(["add", "reply", "resolve", "delete-thread", "open-pane"], CommentPlaces.Names);
        Assert.Equal(["outside", "in-range", "caret-move"], TypingCommentPlaces.Names);
        using var docx = DocxFile.Open(WindowFixture.Thesis);
        Assert.Equal(CommentSeed.Count, CommentSeed.Add(docx.Model, CommentSeed.Count));
        Assert.Equal(300, docx.Model.Comments!.Comments.Count);
        Assert.Equal(60, docx.Model.Comments.Comments.Count(c => c.ParentParaId is not null));
        Assert.Equal("4C6809668ED4053F", CommentFingerprint(docx.Model));
    }

    [Fact]
    public void ThePreparedCopyHoldsTheCommentsAndLeavesTheOriginalAlone()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-comment-seed-").FullName;
        try
        {
            var before = File.ReadAllBytes(WindowFixture.Thesis);
            var path = CommentSeed.Prepare(WindowFixture.Thesis, Path.Combine(folder, "m.json"));

            Assert.Equal(Path.Combine(folder, CommentSeed.FileName), path);
            using var prepared = DocxFile.Open(path);
            Assert.Equal(CommentSeed.Count, prepared.Model.Comments!.Comments.Count);
            using var plain = DocxFile.Open(WindowFixture.Thesis);
            Assert.True((plain.Model.Comments?.Comments.Count ?? 0) < CommentSeed.Count);
            Assert.Equal(before, File.ReadAllBytes(WindowFixture.Thesis));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<(WindowFixture Fixture, Probe Probe, StringWriter Error, Measurement Measurement)> RunCommentsAsync(string switchName, int keys, string? file = null)
    {
        var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var settings = Path.Combine(f.Folder, "m.json");
        var options = WriteOptions.Parse([switchName, "--settings-file", settings, WindowFixture.Thesis]);
        var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: keys);
        measurement.Start();

        // The app opens the prepared copy (App.CreateWindow); the test window is made without it, so the copy is opened here.
        await f.Window.OpenFilesAsync([file ?? CommentSeed.Prepare(WindowFixture.Thesis, settings)]);
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        return (f, probe, error, measurement);
    }

    [AvaloniaFact]
    public async Task CommentMeasurementWritesOneRowPerCaseAndLeavesTheDocumentAsFound()
    {
        var (f, probe, error, measurement) = await RunCommentsAsync("--measure-comments", 2);
        using var _ = f;
        using var __ = measurement;
        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);

        // The five cases of the comments milestone, in this order (measure.cs lists the same five: WriteRun.CommentsNames; the bench starts with the same four).
        string[] names = ["add", "reply", "resolve", "delete-thread", "open-pane"];
        var rows = probe.Lines.Where(l => l.StartsWith("comments case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names.Length, rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Matches($@"^comments case={names[i]} view=page n=2 median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d handler-median-ms=\d+\.\d\d frame-median-ms=\d+\.\d\d frame-p95-ms=\d+\.\d\d", rows[i]);
        }

        var refreshes = probe.Lines.Where(l => l.StartsWith("comments-refresh case=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(names, refreshes.Select(r => r.Split(' ')[1]["case=".Length..]));
        Assert.All(refreshes, r => Assert.Matches(@"^comments-refresh case=[a-z-]+ view=page n=1 ms=\d+\.\d\d$", r));

        // Every sample was undone: the document holds its 300 comments as the seed made them and nothing is left on the history.
        var tab = f.Window.Workspace.Active!;
        Assert.Equal(CommentSeed.Count, tab.Docx.Model.Comments!.Comments.Count);
        Assert.Equal("4C6809668ED4053F", CommentFingerprint(tab.Docx.Model));
        Assert.Equal(0, tab.Editor!.Editor.History.UndoCount);
        Assert.False(f.Window.IsCommentsOpen, "the pane of the last case (the opening) is closed again");
        Assert.False(Directory.Exists(f.Window.RecoveryFolder) && Directory.GetFiles(f.Window.RecoveryFolder).Length > 0, "a measurement run starts no autosave");
    }

    [AvaloniaFact]
    public async Task CommentMeasurementOnAFileWithoutTheCommentsFailsAndSaysSo()
    {
        using var f = new WindowFixture();
        f.Show();
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-comments", "--settings-file", Path.Combine(f.Folder, "m.json"), WindowFixture.Thesis]);
        using var measurement = new Measurement(options, f.Window, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 2);
        measurement.Start();

        await f.Window.OpenFilesAsync([WindowFixture.Thesis]);
        f.Window.Workspace.Active!.RefreshesFields = false;
        for (var i = 0; i < 4800 && probe.Exits.Count == 0; i++)
        {
            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal([Measurement.Failed], probe.Exits);
        Assert.Contains("comments", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(probe.Lines, l => l.StartsWith("comments case=", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task TypingWithTheCommentsPaneOpenIsMeasuredAtTheThreePlacesInBothViews()
    {
        var (f, probe, error, measurement) = await RunCommentsAsync("--measure-typing-comments", 3);
        using var _ = f;
        using var __ = measurement;
        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);
        Assert.True(f.Window.IsCommentsOpen, "the comments pane is open during the typing run");
        Assert.NotNull(f.Window.CommentsOf(f.Window.Workspace.Active!));
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        string[] expected = [.. s_viewNames.SelectMany(v => TypingCommentPlaces.Names.Select(c => $"{c}/{v}"))];
        Assert.Equal(expected, rows.Select(r => r.Split(' ')[1]["case=".Length..] + "/" + r.Split(' ')[2]["view=".Length..]));
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=3 median-ms=", r));
        Assert.Equal(6, probe.Lines.Count(l => l.StartsWith("typing-refresh case=", StringComparison.Ordinal)));
    }

    [Fact]
    public void OnlyTheTypingSpellSwitchLetsTheWindowMakeASpellRunner()
    {
        foreach (var name in s_switches)
        {
            // The spell run (--measure-spell) makes and times its own runner: the window of every run but the typing one makes none.
            var options = WriteOptions.Parse([name, "--settings-file", "s.json", WindowFixture.Thesis]);
            Assert.Equal(name == "--measure-typing-spell", options.RunsSpelling);
        }

        Assert.False(WriteOptions.Parse(["a.docx"]).RunsSpelling);
    }

    [Fact]
    public void TheSpellCasesAreTheOnesMeasureCsHas()
    {
        // measure.cs lists the same names (WriteRun.SpellNames and TypingSpellPlaces): change the three together.
        Assert.Equal(["load-german", "load-english", "first-pass", "full-pass", "suggest"], SpellPlaces.Names);
        Assert.Equal(["middle", "table-cell"], TypingSpellPlaces.Names);
        Assert.All(TypingSpellPlaces.Names, n => Assert.Contains(n, TypingPlaces.Names));
    }

    [Fact]
    public void TheUserDictionaryOfAMeasurementRunLivesInTheFolderOfItsSettingsFile()
    {
        var folder = Directory.CreateTempSubdirectory("raffica-write-measure-spell-dictionary-").FullName;
        try
        {
            var checker = Raffica.Write.Spelling.SpellServices.CheckerFor(Path.Combine(folder, "m.json"));
            Assert.True(checker.AddToUserDictionary("zzmeasureword"));
            Assert.True(File.Exists(Path.Combine(folder, Raffica.Write.Spelling.SpellServices.UserDictionaryName)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task SpellMeasurementWritesOneRowPerCaseAndTheMemoryLineAndMakesNoWindowRunner()
    {
        using var f = new WindowFixture { MeasureSwitch = "--measure-spell" };
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-spell", "--settings-file", f.SettingsFile, WindowFixture.Thesis]);
        Measurement? measurement = null;

        // The window opens the file given on its command line as soon as it is shown and draws its first sharp page within the pumps of the fixture: the run must be listening before that, as App.CreateWindow
        // makes it before the window shows (a run made after the show missed the event whenever the page was drawn quickly, which it is in a process that has already warmed up).
        f.BeforeShow = w =>
        {
            measurement = new Measurement(options, w, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 2);
            measurement.Start();
        };
        var window = f.ShowWith(Raffica.Write.Settings.WriteSettings.Default with { Spelling = true }, null, deferRibbon: false, WindowFixture.Thesis);
        using var run = measurement;
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            if (window.Workspace.Active is { } active)
            {
                active.RefreshesFields = false;
            }

            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.True(error.ToString().Length == 0, error.ToString());
        Assert.Equal([0], probe.Exits);
        Assert.Null(window.SpellOf(window.Workspace.Active!));
        var rows = probe.Lines.Where(l => l.StartsWith("spell case=", StringComparison.Ordinal)).ToArray();
        string[] expected = ["first-pass", "first-pass-warm", "full-pass", "load-german", "load-english", "suggest", "suggest-english", "suggest-german"];
        Assert.Equal(expected, rows.Select(r => r.Split(' ')[1]["case=".Length..]));
        Assert.All(SpellPlaces.Names, n => Assert.Contains(n, expected));
        Assert.All(rows, r => Assert.Matches(@"^spell case=[a-z-]+ view=page n=\d+ median-ms=\d+\.\d\d p95-ms=\d+\.\d\d max-ms=\d+\.\d\d$", r));
        Assert.Matches(@"^spell case=first-pass view=page n=1 ", rows[0]);
        Assert.Single(probe.Lines, l => Regex.IsMatch(l, @"^spell-memory before-bytes=\d+ after-bytes=\d+ workingset-after-bytes=\d+$"));
    }

    [AvaloniaFact]
    public async Task TypingWithTheSpellCheckOnIsMeasuredAtTheTwoPlacesInBothViewsWithTheMarksDrawn()
    {
        using var f = new WindowFixture { MeasureSwitch = "--measure-typing-spell" };
        var probe = new Probe();
        var error = new StringWriter();
        var options = WriteOptions.Parse(["--measure-typing-spell", "--settings-file", f.SettingsFile, WindowFixture.Thesis]);
        Measurement? measurement = null;

        // The window opens the file given on its command line as soon as it is shown and draws its first sharp page within the pumps of the fixture: the run must be listening before that, as App.CreateWindow
        // makes it before the window shows (a run made after the show missed the event whenever the page was drawn quickly, which it is in a process that has already warmed up).
        f.BeforeShow = w =>
        {
            measurement = new Measurement(options, w, probe.Output, probe.Exits.Add, Timeout.InfiniteTimeSpan, error: error, typingKeys: 3);
            measurement.Start();
        };
        var window = f.ShowWith(Raffica.Write.Settings.WriteSettings.Default with { Spelling = true }, null, deferRibbon: false, WindowFixture.Thesis);
        using var run = measurement;
        for (var i = 0; i < 9600 && probe.Exits.Count == 0; i++)
        {
            if (window.Workspace.Active is { } active)
            {
                active.RefreshesFields = false;
            }

            await Task.Delay(25);
            WindowFixture.Pump();
        }

        Assert.Equal(string.Empty, error.ToString());
        Assert.Equal([0], probe.Exits);
        var runner = window.SpellOf(window.Workspace.Active!);
        Assert.NotNull(runner);
        var rows = probe.Lines.Where(l => l.StartsWith("typing case=", StringComparison.Ordinal)).ToArray();
        string[] expected = [.. s_viewNames.SelectMany(v => TypingSpellPlaces.Names.Select(c => $"{c}/{v}"))];
        Assert.Equal(expected, rows.Select(r => r.Split(' ')[1]["case=".Length..] + "/" + r.Split(' ')[2]["view=".Length..]));
        Assert.All(rows, r => Assert.Matches(@"^typing case=[a-z-]+ view=(page|writing) n=3 median-ms=", r));
    }
}
