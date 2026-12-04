using System.Diagnostics;
using System.IO.Compression;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.Write.Tests.Layout;
using Raffica.WriteApp.Tests.Commands;
using Raffica.WriteApp.Tests.Documents;
using Raffica.WriteApp.Tests.Viewing;
using Xunit;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.WriteApp.Tests.Spelling;

/// <summary>
/// Spelling over a real document and while typing (milestone 4.6c, Task 8): marks never reach a page, a key on the thesis stays inside the 16 ms of the typing criterion with the check on, and
/// a save or a recovery copy is the same file whether the check ran or not.
/// </summary>
public sealed class TypingWithSpellingTests
{
    private static string Corpus(string id) => RepoPaths.Corpus(id);

    // ---- pages ----

    private static string[] Signatures(DocumentLayout layout)
    {
        var pages = new string[layout.LaidOutPages];
        for (var i = 0; i < pages.Length; i++)
        {
            var page = layout.Page(i);
            var hash = new HashCode();
            hash.Add(page.Number);
            hash.Add(page.Text);
            hash.Add(page.Width);
            hash.Add(page.Height);
            hash.Add(page.IsProvisional);
            foreach (var item in page.Items)
            {
                // Only the five kinds of item that a page can hold: a squiggle or any other kind would fall into the default and fail.
                switch (item)
                {
                    case GlyphRunItem x:
                        hash.Add(1);
                        hash.Add(x.Size);
                        hash.Add(x.Color);
                        hash.Add(x.X);
                        hash.Add(x.Baseline);
                        foreach (var glyph in x.Glyphs.Span)
                        {
                            hash.Add(glyph);
                        }

                        foreach (var at in x.Xs.Span)
                        {
                            hash.Add(at);
                        }

                        break;
                    case RuleItem x:
                        hash.Add(2);
                        hash.Add((x.X, x.Y, x.Width, x.Height, x.Color));
                        break;
                    case FillItem x:
                        hash.Add(3);
                        hash.Add((x.X, x.Y, x.Width, x.Height, x.Color));
                        break;
                    case ImageItem x:
                        hash.Add(4);
                        hash.Add((x.Image, x.X, x.Y, x.Width, x.Height));
                        break;
                    case PlaceholderItem x:
                        hash.Add(5);
                        hash.Add((x.X, x.Y, x.Width, x.Height));
                        break;
                    default:
                        Assert.Fail("a page holds an item of an unknown kind: " + item.GetType().Name);
                        break;
                }
            }

            foreach (var line in page.TextLines)
            {
                hash.Add((line.Start, line.End, line.X, line.Top, line.Baseline, line.Height, line.Runs.Length));
            }

            pages[i] = $"{page.Items.Count} items, {page.TextLines.Length} lines, {hash.ToHashCode()}";
        }

        return pages;
    }

    private static async Task<(WriteWindow Window, WriteTab Tab)> OpenAsync(WindowFixture fixture, bool spelling, string source, OpenWork? work = null)
    {
        fixture.BeforeShow = w => w.SpellCheckerFactory = () => new SpellChecker(new UserDictionary(Path.Combine(fixture.Folder, "user.txt")), new IgnoreList());
        var window = fixture.ShowWith(Raffica.Write.Settings.WriteSettings.Default with { Spelling = spelling }, work);
        var path = fixture.Copy(source, "doc.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        WindowFixture.Pump();
        tab.Runner.Start();
        await ViewHarness.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        tab.EnsureEditor();
        await ViewHarness.WaitAsync(() => tab.Runner.PageLayout.IsComplete, 60000);
        if (spelling)
        {
            await ViewHarness.WaitAsync(() => window.SpellOf(tab) is { IsComplete: true }, 60000);
        }
        else
        {
            Assert.Null(window.SpellOf(tab));
        }

        return (window, tab);
    }

    private static async Task<string[]> PagesAfterAsync(bool spelling, int edits)
    {
        using var fixture = new WindowFixture();
        var work = new OpenWork();
        var (window, tab) = await OpenAsync(fixture, spelling, Corpus("poi-60329"), work);
        var view = window.ViewOf(tab)!;
        _ = window.CaptureRenderedFrame();
        if (spelling)
        {
            Assert.True(view.SpellLinesDrawn > 0, "a mark is drawn, so the comparison is not vacuous");
        }

        for (var i = 0; i < edits; i++)
        {
            SaveHarness.Edit(tab, "wrold blorp ");
            await ViewHarness.WaitAsync(() => tab.Runner.PageLayout.IsComplete, 60000);
            if (spelling)
            {
                await ViewHarness.WaitAsync(() => window.SpellOf(tab) is { IsComplete: true }, 60000);
                _ = window.CaptureRenderedFrame();
            }
        }

        if (spelling)
        {
            // The oracle: a layout made from scratch over the same model (with the fonts of the window) equals the live layout of the window that checks spelling, item by item.
            LayoutOracle.AssertEqualToFull(tab.Runner.PageLayout, tab.Docx.Model, new Raffica.Write.Layout.LayoutOptions(Raffica.Write.Layout.LayoutMode.Pages), $"spelling on, {edits} edits", work.Fonts());
        }

        return Signatures(tab.Runner.PageLayout);
    }

    [AvaloniaFact]
    public async Task ThePagesAreTheSameWithSpellingOnAndOff()
    {
        foreach (var edits in new[] { 0, 3 })
        {
            var off = await PagesAfterAsync(spelling: false, edits);
            var on = await PagesAfterAsync(spelling: true, edits);
            Assert.True(off.Length > 1, "a document of several pages");
            Assert.Equal(off.Length, on.Length);
            for (var i = 0; i < off.Length; i++)
            {
                Assert.True(off[i] == on[i], $"page {i} after {edits} edits: {on[i]} with spelling, {off[i]} without");
            }
        }
    }

    // ---- typing on the thesis ----

    private static double Percentile95(List<double> samples)
    {
        var sorted = samples.Order().ToArray();
        return sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1];
    }

    [AvaloniaFact]
    public async Task TypingWithSpellingOnStaysInTheKeyBudgetOnTheThesis()
    {
        var swept = Stopwatch.StartNew();
        using var v = await SpellView.OpenFileAsync(Corpus("thesis"));
        var opened = swept.Elapsed;
        var view = v.View;

        // The thesis is made of invented words, so nearly every word is marked: the worst case for the squiggles.
        _ = v.H.Capture();
        Assert.True(v.Runner.IsComplete, "the first sweep of the thesis is complete");
        Assert.True(view.SpellLinesDrawn > 0, "marks are drawn on the first page");

        var blocks = v.H.Tab.Docx.Model.Body.Blocks;
        var paragraph = Enumerable.Range(blocks.Count / 2, blocks.Count / 2).First(i => blocks[i] is Paragraph { SectionBreak: null } && v.TextOf(i).Length >= 60);
        v.Place(paragraph, v.TextOf(paragraph).Length);
        view.Focus();

        // The probes the measurement uses: the page render pass, the overlay render pass (the squiggles are drawn there) and the draws.
        var renderStart = 0L;
        var renderTicks = 0L;
        var drawTicks = 0L;
        view.RenderProbe = handed =>
        {
            if (handed < 0)
            {
                renderStart = Stopwatch.GetTimestamp();
            }
            else if (renderStart != 0)
            {
                renderTicks += Stopwatch.GetTimestamp() - renderStart;
                renderStart = 0;
            }
        };
        var overlayStart = 0L;
        view.OverlayProbe = handed =>
        {
            if (handed < 0)
            {
                overlayStart = Stopwatch.GetTimestamp();
            }
            else if (overlayStart != 0)
            {
                renderTicks += Stopwatch.GetTimestamp() - overlayStart;
                overlayStart = 0;
            }
        };
        view.DrawProbe = (start, end) => drawTicks += end - start;

        const int warmup = 20;
        const int keys = 200;
        const int attempts = 3;
        var (projected, read, lookups, inRender) = (v.Runner.ParagraphsProjected, v.Runner.ParagraphsRead, view.SpellMarkLookups, v.Runner.ProjectionsInRenderPass);

        // Flake policy (ruling of the controller): the bound is exactly p95 < 16.0 ms and stays. A PC under load, a GC pause or a slower hosted runner can push the p95 of one run of 200 keys over it
        // (single keys reach 20 to 32 ms), so the test passes when ANY of up to three complete runs passes (each with its own warm-up, on the same document, with the caret put back at the end of the
        // paragraph); it stops at the first pass, and when all three fail the message holds all three values. The gate that counts is the AOT measurement of the typing cases (Task 9), not this headless JIT test.
        var p95s = new List<double>();
        var passed = false;
        for (var attempt = 0; attempt < attempts && !passed; attempt++)
        {
            v.Place(paragraph, v.TextOf(paragraph).Length);
            view.Focus();
            var samples = new List<double>();
            double first = 0;
            for (var i = 0; i < warmup + keys; i++)
            {
                renderTicks = 0;
                drawTicks = 0;
                var text = i % 6 == 5 ? " " : ((char)('a' + (i * 7 % 26))).ToString();
                var at = Stopwatch.GetTimestamp();
                view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text, Source = view });
                var handler = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                _ = v.H.Capture();
                var cost = handler + Stopwatch.GetElapsedTime(0, renderTicks).TotalMilliseconds + Stopwatch.GetElapsedTime(0, drawTicks).TotalMilliseconds;
                if (i == 0)
                {
                    first = cost;
                }

                if (i >= warmup)
                {
                    samples.Add(cost);
                }
            }

            var p95 = Percentile95(samples);
            p95s.Add(p95);
            passed = p95 < 16.0;
            var median = samples.Order().ElementAt(samples.Count / 2);
            TestContext.Current.SendDiagnosticMessage($"thesis with spelling, run {attempt + 1}: opened and first sweep {opened.TotalSeconds:0.0} s, first key {first:0.00} ms, {keys} keys median {median:0.00} ms, p95 {p95:0.00} ms, max {samples.Max():0.00} ms, projections {v.Runner.ParagraphsProjected - projected}, reads {v.Runner.ParagraphsRead - read}, lookups {view.SpellMarkLookups - lookups}");
        }

        view.RenderProbe = null;
        view.OverlayProbe = null;
        view.DrawProbe = null;

        // The cost of a key is the key handler plus the render passes of the page and of the overlay plus the page draws (the definition of the typing run of the measurement).
        Assert.True(passed, $"the p95 of {keys} keys stayed at or over 16.0 ms in all {p95s.Count} runs: " + string.Join(", ", p95s.Select(x => x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ms")));
        var total = p95s.Count * (keys + warmup);

        // Bounded work per key: the edited paragraph is read, never the document (3,271 paragraphs).
        Assert.InRange(v.Runner.ParagraphsProjected - projected, 0, total * 3);
        Assert.InRange(v.Runner.ParagraphsRead - read, 0, total * 3);
        Assert.InRange(view.SpellMarkLookups - lookups, 0, total * 3);
        Assert.Equal(inRender, v.Runner.ProjectionsInRenderPass);
        Assert.Equal(0, v.Runner.ProjectionsInRenderPass);
        await v.WaitCompleteAsync();
        Assert.InRange(v.Runner.ParagraphsProjected - projected, 0, total * 3);
    }

    // ---- save and recovery ----

    private static byte[] MainPart(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stream = zip.GetEntry("word/document.xml")!.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static int Count(string text, string what) => text.Split(what).Length - 1;

    private static async Task<(byte[] Saved, byte[] Copy)> EditSaveAndSnapshotAsync(bool spelling)
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, spelling, Corpus("poi-60329"));
        SaveHarness.Edit(tab, "wrold blorp ");
        await ViewHarness.WaitAsync(() => tab.Runner.PageLayout.IsComplete, 60000);
        if (spelling)
        {
            await ViewHarness.WaitAsync(() => window.SpellOf(tab) is { IsComplete: true }, 60000);
        }

        // The recovery copy first (a save marks the tab clean and would stop the copy), then the save.
        var store = new Raffica.Write.Recovery.RecoveryStore(Path.Combine(fixture.Folder, "recovery"));
        var subject = new Raffica.Write.Recovery.WriteTabRecoverySubject(tab, Raffica.Write.Recovery.RecoveryStore.NewId());
        var result = await SaveHarness.AwaitAsync(Raffica.Write.Recovery.RecoverySnapshot.WriteAsync(subject, store, CancellationToken.None));
        Assert.IsType<Raffica.Write.Recovery.SnapshotResult.Written>(result);
        var copyPath = Path.Combine(store.Folder, Assert.Single(store.List().Entries).Id + ".docx");
        var copy = MainPart(copyPath);

        var outcome = await SaveHarness.AwaitAsync(window.SaveActiveAsync());
        Assert.IsType<Saved>(outcome);
        return (MainPart(Assert.IsType<Saved>(outcome).Path), copy);
    }

    [AvaloniaFact]
    public async Task ASaveAndARecoveryCopyAreUnchangedBySpelling()
    {
        var off = await EditSaveAndSnapshotAsync(spelling: false);
        var on = await EditSaveAndSnapshotAsync(spelling: true);
        Assert.Equal(off.Saved, on.Saved);
        Assert.Equal(off.Copy, on.Copy);
        // The source file carries Word's own proofErr marks (kept as they are); spelling adds none and no noProof or language of its own.
        var source = System.Text.Encoding.UTF8.GetString(MainPart(Corpus("poi-60329")));
        foreach (var part in new[] { off.Saved, on.Saved, off.Copy, on.Copy })
        {
            var xml = System.Text.Encoding.UTF8.GetString(part);
            Assert.Equal(Count(source, "proofErr"), Count(xml, "proofErr"));
            Assert.Equal(Count(source, "noProof"), Count(xml, "noProof"));
            Assert.Equal(Count(source, "<w:lang "), Count(xml, "<w:lang "));
        }

        Assert.Contains("wrold blorp", System.Text.Encoding.UTF8.GetString(on.Saved), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ASaveWhileTheSweepIsInFlightLosesAndCorruptsNothing()
    {
        using var fixture = new WindowFixture();
        fixture.BeforeShow = w => w.SpellCheckerFactory = () => new SpellChecker(new UserDictionary(Path.Combine(fixture.Folder, "user.txt")), new IgnoreList());
        var window = fixture.ShowWith(Raffica.Write.Settings.WriteSettings.Default with { Spelling = true });
        var path = fixture.Copy(Corpus("thesis"), "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        WindowFixture.Pump();
        tab.Runner.Start();
        await ViewHarness.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted, 60000);
        Assert.True(tab.Runner.FullModelReady);
        await ViewHarness.WaitAsync(() => window.SpellOf(tab) is not null, 60000);
        var runner = window.SpellOf(tab)!;
        SaveHarness.Edit(tab, "Savetext ");

        // The sweep has just begun: the thesis has 3,271 paragraphs and the runner works in turns of 4 ms.
        var inFlight = !runner.IsComplete;
        var saving = window.SaveActiveAsync();
        var outcome = await SaveHarness.AwaitAsync(saving, 60000);
        Assert.True(inFlight, "the sweep was in flight when the save began");
        Assert.Equal(new Saved(path), outcome);

        // A save settles the fields first (the thesis' table of contents is rewritten), so what is compared is the model after the save, read back from the disk.
        using (var again = Raffica.Write.Docx.DocxFile.Open(path))
        {
            Assert.Equal(tab.Docx.Model.Body.Blocks.Count, again.Model.Body.Blocks.Count);
        }

        Assert.Equal(SaveHarness.TextOfModel(tab), SaveHarness.TextOf(path));
        Assert.StartsWith("Savetext ", SaveHarness.TextOf(path), StringComparison.Ordinal);
        Assert.DoesNotContain("proofErr", System.Text.Encoding.UTF8.GetString(MainPart(path)), StringComparison.Ordinal);
        await ViewHarness.WaitAsync(() => runner.IsComplete, 120000);
    }
}
