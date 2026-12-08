using System.Diagnostics;
using System.Globalization;
using Raffica.Hosting;
using Raffica.Write.Layout;
using Raffica.Write.Proofing;
using Raffica.Write.Spelling;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The spell run (<c>--measure-spell</c>) and the typing run with the spell check on (<c>--measure-typing-spell</c>) of <see cref="Measurement"/>, milestone 4.6c. Both measure the thesis as it is (its words are made up, so
/// most of them are marked: the harsh case for the marks).
/// <para>
/// The spell run makes and times its own <see cref="SpellRunner"/>s (the window of this run makes none: <see cref="WriteOptions.RunsSpelling"/> is false) with the checker of <see cref="SpellServices"/> for the folder of
/// <c>--settings-file</c>, so the user dictionary of the run lives there and never in the user's own folder. The rows <c>spell case=&lt;case&gt; view=page n=… median-ms=… p95-ms=… max-ms=…</c> (the words of a typing row)
/// for <see cref="SpellPlaces.Names"/>:
/// </para>
/// <list type="bullet">
/// <item><c>load-german</c> and <c>load-english</c>: the first lookup of a word in a new checker, which loads the dictionary (one sample is a new checker; the load is the whole time of the call).</item>
/// <item><c>first-pass</c>: the time from the moment the runner is made to the moment every paragraph of the blocks in view has an entry (<see cref="SpellRunner.IsViewChecked"/>: its marks, or the fact that it has none, are
/// known), taken at the end of the turn that applied the last result (the runner's <c>Changed</c> event) or, for a paragraph with no words, at the next animation frame. <b>The first sample of a launch is the cold one</b> (a new
/// process: the dictionary of the document's language loads inside it, the runner is made as soon as the whole model is there, the layout of the rest still running, as the window's runner is at the first sharp page); it is
/// the one row the metric <c>spell</c> judges, and it judges the <b>English</b> path only: the thesis is en-US, so the cold first pass is the English dictionary load plus the paragraphs in view, and <c>load-german</c> and the
/// German warm cost are recorded, not judged (a German first page would exceed the 100 ms aim). It starts when the runner is made (once <c>FullModelReady</c>) and so excludes the wait for the full model and the time to the
/// first drawn marks. The later samples (the dictionaries are loaded, the layout is complete) are recorded as <c>first-pass-warm</c>.</item>
/// <item><c>full-pass</c>: a new runner, the time to <see cref="SpellRunner.IsComplete"/> (the whole body checked), dictionaries loaded and layout complete. Recorded.</item>
/// <item><c>suggest</c>: the time of one call of <see cref="SpellChecker.Suggest"/> (eight suggestions) for a fixed list of misspelled words (<see cref="SpellWords"/>, English and German), loaded dictionaries; also
/// <c>suggest-german</c> and <c>suggest-english</c>. Recorded.</item>
/// </list>
/// and one line <c>spell-memory before-bytes=… after-bytes=… workingset-after-bytes=…</c>: the memory of the process (private bytes on Windows, the working set elsewhere, as <c>--measure-memory</c> reads it) after a
/// forced collection with the dictionary of the document loaded (before) and with the German dictionary loaded in the same checker (after), and the working set after. Recorded, never judged: the owner decides a budget for
/// "dictionary loaded". Only <c>first-pass</c> (the cold sample) is judged, as the metric <c>spell</c> of <c>measure.cs</c>, against a fixed limit (<c>CheckCommand.SpellBudget</c>).
/// </para>
/// <para>
/// The typing run is the typing rows at the places of <see cref="TypingSpellPlaces.Names"/> in both views with the window's own runner attached to the view (the marks are drawn): before the first key of a place the run waits
/// until the runner has checked the whole body (<see cref="SpellRunner.IsComplete"/>), so a key is typed into a checked paragraph; its rows count into the judged metric <c>typing</c>.
/// </para>
/// </summary>
internal sealed partial class Measurement
{
    /// <summary>The samples per row and launch of the spell run when the count is the default one.</summary>
    public const int SpellRuns = 5;

    private static readonly TimeSpan s_spellLimit = TimeSpan.FromSeconds(120);

    private readonly bool _spellRun;
    private readonly bool _typingSpellRun;
    private bool _spellReady;
    private long _spellWaitStarted;

    private void StartSpell() => _ = RunSpellSafelyAsync();

    private async Task RunSpellSafelyAsync()
    {
        try
        {
            await RunSpellAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The message names the failure and never a word of the document.
            FailTyping($"the spell run failed ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private async Task RunSpellAsync()
    {
        var runs = _typingKeys == TypingKeys ? SpellRuns : _typingKeys;
        var folder = AppFiles.ConfigDirectoryFor(_options.SettingsFile);
        Directory.CreateDirectory(folder);
        var checker = SpellServices.CheckerFor(_options.SettingsFile);

        // The whole model must be there before a runner can work (as in the window); the layout may still run.
        PageView view;
        var waitStart = Stopwatch.GetTimestamp();
        while (true)
        {
            if (_window.ActiveView is { } active && active.Runner.FullModelReady)
            {
                view = active;
                break;
            }

            if (Stopwatch.GetElapsedTime(waitStart) > s_notReady)
            {
                FailTyping("the document was not ready to be checked within 60 s");
                return;
            }

            await NextFrameAsync();
        }

        var tab = view.Tab;
        SpellRunner NewRunner() => new(tab, checker, Avalonia.Threading.Dispatcher.UIThread, null)
        {
            VisibleBlocks = view.VisibleBlocks,
            LayoutSource = () => tab.Runner.LayoutFor(LayoutMode.Pages),
        };

        // The cold first pass: the dictionary of the document loads inside it.
        var cold = await TimeAsync(NewRunner, r => r.IsViewChecked());
        Write(SpellRow("first-pass", [cold]));

        // The memory with the dictionary of the document loaded, then with the German one too (the same checker).
        while (!view.IsLayoutComplete && !view.Runner.IsFaulted)
        {
            await NextFrameAsync();
        }

        var before = MemoryBytes();
        _ = checker.IsCorrect("Haus", SpellDictionaryId.German);
        var after = MemoryBytes();
        using (var process = Process.GetCurrentProcess())
        {
            process.Refresh();
            Write(string.Create(CultureInfo.InvariantCulture, $"spell-memory before-bytes={before} after-bytes={after} workingset-after-bytes={process.WorkingSet64}"));
        }

        var warm = new List<double>();
        for (var i = 0; i < runs; i++)
        {
            warm.Add(await TimeAsync(NewRunner, r => r.IsViewChecked()));
        }

        Write(SpellRow("first-pass-warm", warm));

        var full = new List<double>();
        for (var i = 0; i < runs; i++)
        {
            full.Add(await TimeAsync(NewRunner, r => r.IsComplete));
        }

        Write(SpellRow("full-pass", full));

        // The loads: a new checker per sample, one lookup of an ordinary word.
        var userFile = Path.Combine(folder, "spell-load-user.txt");
        foreach (var (name, id, word) in new[] { ("load-german", SpellDictionaryId.German, "Haus"), ("load-english", SpellDictionaryId.EnglishUs, "house") })
        {
            var loads = new List<double>();
            for (var i = 0; i < runs; i++)
            {
                var fresh = new SpellChecker(new UserDictionary(userFile), new IgnoreList());
                var start = Stopwatch.GetTimestamp();
                _ = fresh.IsCorrect(word, id);
                loads.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (fresh.Loads != 1)
                {
                    FailTyping($"the load sample '{name}' did not load exactly one dictionary");
                    return;
                }
            }

            Write(SpellRow(name, loads));
        }

        // Suggestions with both dictionaries loaded: a first call per word is the warm-up.
        var english = SuggestSamples(checker, SpellWords.English, SpellDictionaryId.EnglishUs, runs);
        var german = SuggestSamples(checker, SpellWords.German, SpellDictionaryId.German, runs);
        Write(SpellRow("suggest", [.. english, .. german]));
        Write(SpellRow("suggest-english", english));
        Write(SpellRow("suggest-german", german));
        Finish(Success);
    }

    private static List<double> SuggestSamples(SpellChecker checker, string[] words, SpellDictionaryId id, int rounds)
    {
        foreach (var word in words)
        {
            _ = checker.Suggest(word, id, SpellWords.MaxSuggestions, CancellationToken.None);
        }

        var samples = new List<double>();
        for (var round = 0; round < rounds; round++)
        {
            foreach (var word in words)
            {
                var start = Stopwatch.GetTimestamp();
                _ = checker.Suggest(word, id, SpellWords.MaxSuggestions, CancellationToken.None);
                samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        return samples;
    }
    // The time from the making of a runner to the moment the condition holds, taken at the end of the turn that made it true (the runner's Changed event) or at the animation frame that sees it. Every continuation runs inside
    // an animation frame callback (the frame task completes inline), so all of it is on the UI thread whatever the synchronization context is.
    private async Task<double> TimeAsync(Func<SpellRunner> make, Func<SpellRunner, bool> done)
    {
        var finishedAt = 0L;
        var start = Stopwatch.GetTimestamp();
        using var runner = make();
        void Check()
        {
            if (finishedAt == 0 && done(runner))
            {
                finishedAt = Stopwatch.GetTimestamp();
            }
        }

        runner.Changed += _ => Check();
        while (true)
        {
            Check();
            if (finishedAt != 0)
            {
                return Stopwatch.GetElapsedTime(start, finishedAt).TotalMilliseconds;
            }

            if (Stopwatch.GetElapsedTime(start) > s_spellLimit)
            {
                throw new TimeoutException($"the spell check did not finish within {s_spellLimit.TotalSeconds:0} s (turns {runner.Turns}, paragraphs read {runner.ParagraphsRead}, batches {runner.Batches}, failures {runner.Failures}, view {runner.VisibleBlocks?.Invoke()})");
            }

            await NextFrameAsync();
        }
    }

    private Task NextFrameAsync()
    {
        var frame = new TaskCompletionSource();
        _window.RequestAnimationFrame(_ => frame.TrySetResult());
        return frame.Task;
    }
    // The memory after a forced collection, read as --measure-memory reads it.
    private static long MemoryBytes()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        return OperatingSystem.IsWindows() ? process.PrivateMemorySize64 : process.WorkingSet64;
    }

    private static string SpellRow(string name, IReadOnlyList<double> milliseconds) => TypingLine(name, "page", milliseconds, kind: "spell");

    // The typing run waits for the first key of a place until the runner has checked the whole body.
    private bool SpellReadyToType(PageView view)
    {
        if (_spellReady || _keyInJob > 0)
        {
            return true;
        }

        if (_spellWaitStarted == 0)
        {
            _spellWaitStarted = Stopwatch.GetTimestamp();
        }

        if (Stopwatch.GetElapsedTime(_spellWaitStarted) > s_spellLimit)
        {
            FailTyping("the spell check did not finish within 120 s");
            return false;
        }

        if (_window.SpellOf(view.Tab) is { IsComplete: true })
        {
            _spellReady = true;
            return true;
        }

        return false;
    }

    // The typing run: the places of the spell run in both views, with the runner of the window attached to the view.
    private List<Job> PlanTypingSpell(PageView view)
    {
        var places = TypingPlaces.Pick(view.Tab.Docx.Model, view.Runner.PageLayout).Where(p => TypingSpellPlaces.Names.Contains(p.Name)).ToList();
        var jobs = new List<Job>();
        foreach (var mode in new[] { Raffica.Write.Settings.WriteView.Page, Raffica.Write.Settings.WriteView.Writing })
        {
            jobs.AddRange(places.Select(place => new Job(place.Name, mode, null, place, _typingKeys)));
        }

        return jobs;
    }
}

/// <summary>The rows of <c>--measure-spell</c> (<c>WriteRun.SpellNames</c> of <c>measure.cs</c> has the same list: change the two together; <c>first-pass-warm</c>, <c>suggest-english</c> and <c>suggest-german</c> are extra recorded rows).</summary>
internal static class SpellPlaces
{
    public static readonly string[] Names = ["load-german", "load-english", "first-pass", "full-pass", "suggest"];
}

/// <summary>The places of <c>--measure-typing-spell</c> (<c>WriteRun.TypingSpellPlaces</c> of <c>measure.cs</c> has the same list: change the two together; they are places of <c>TypingPlaces</c>).</summary>
internal static class TypingSpellPlaces
{
    public static readonly string[] Names = ["middle", "table-cell"];
}

/// <summary>The misspelled words the suggest rows ask about (fixed, no document text).</summary>
internal static class SpellWords
{
    public const int MaxSuggestions = 8;

    public static readonly string[] English = ["recieve", "definately", "seperate", "occured", "accomodate", "wich", "adress", "untill", "becuase", "tomorow"];

    public static readonly string[] German = ["Kartofel", "Fahrad", "Bibliotek", "Wetterbericth", "Unterschrifft", "Gesellshaft", "Verantwortng", "Zeitungg", "Schmetterlnig", "Geburtstg"];
}
