using System.Diagnostics;
using System.Globalization;

namespace WriteCorpus.Fuzz;

/// <summary>
/// <c>write-corpus fuzz</c>: mutants of the corpus files at byte, zip and XML level, each through open, layout, draw, three edits, save and re-open (<see cref="FuzzCase"/>). The case seed is
/// <see cref="CaseSeed"/> of the corpus id, the run seed and the case index, so a finding is reproduced by <c>--replay &lt;seed&gt; [--id &lt;corpus id&gt;]</c>. Exit 0: no finding; 1: a finding; 2: bad input.
/// The output holds counts, ids, seeds and mutation kind names, never text of a document.
/// </summary>
internal static class FuzzCommand
{
    public const string Usage = "write-corpus fuzz --root <dir> [--seconds <n> | --iterations <n>] [--seed <n>] [--journal <file>] [--out <dir>] [--replay <seed> [--id <corpus id>]]";

    /// <summary>The longest one case may take.</summary>
    public static readonly TimeSpan CaseBound = TimeSpan.FromSeconds(10);

    /// <summary>The most one case may grow the managed heap by.</summary>
    public const long HeapBound = 1L << 30;

    private const int MaxFindings = 50;

    /// <summary>Makes a mutant; <see cref="Mutator.Make"/> in the tool, a throwing one in the test of the `mutator-failed` finding.</summary>
    internal delegate Mutant MutantMaker(string corpusId, ReadOnlyMemory<byte> original, ulong seed, MutationStats? stats);

    public static int Run(string[] args, TextWriter output, TextWriter error) => Run(args, output, error, Mutator.Make);

    internal static int Run(string[] args, TextWriter output, TextWriter error, MutantMaker make)
    {
        if (!Options.TryParse(args, ["--root", "--seconds", "--iterations", "--seed", "--journal", "--out", "--replay", "--id"], [], 0, out var options, out var problem)
            || options.Value("--root") is not { } root)
        {
            error.WriteLine("write-corpus: " + (problem ?? "fuzz needs --root"));
            error.WriteLine(Usage);
            return 2;
        }

        if (!TryNumber(options.Value("--seconds"), out var seconds) || !TryNumber(options.Value("--iterations"), out var iterations)
            || !TryNumber(options.Value("--seed"), out var seed) || !TryNumber(options.Value("--replay"), out var replay))
        {
            error.WriteLine("write-corpus: a number is not a number (decimal or 0x hexadecimal)");
            return 2;
        }

        if (seconds is <= 0 || iterations is <= 0)
        {
            error.WriteLine("write-corpus: --seconds and --iterations must be more than 0");
            return 2;
        }

        if (!FuzzVerdict.StackTracesNameOurFrames())
        {
            // The rule that tells a bug of ours from a bad file reads stack frames; without them it would judge nothing.
            error.WriteLine("write-corpus: this build gives no stack frames of Raffica code, so the fuzzer cannot tell our bugs from bad files; it does not run");
            return 2;
        }

        if (!File.Exists(CorpusManifest.PathIn(root)))
        {
            error.WriteLine($"write-corpus: {CorpusManifest.FileName} is missing in the root");
            return 2;
        }

        var corpus = Load(root, error);
        if (corpus is null)
        {
            return 2;
        }

        if (options.Value("--id") is { } id)
        {
            corpus = [.. corpus.Where(c => string.Equals(c.Id, id, StringComparison.Ordinal))];
            if (corpus.Count == 0)
            {
                error.WriteLine("write-corpus: the id is not a file of the corpus");
                return 2;
            }
        }

        var outFolder = options.Value("--out");
        try
        {
            if (outFolder is not null)
            {
                Directory.CreateDirectory(outFolder);
            }

            using var journal = new Journal(options.Value("--journal"));
            var scratch = Path.Combine(Path.GetTempPath(), "write-fuzz-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                return replay is { } one
                    ? Replay(corpus, (ulong)one, journal, scratch, outFolder, output, make)
                    : Fuzz(corpus, seconds, iterations, seed is { } s ? (ulong)s : (ulong)Random.Shared.NextInt64(), journal, scratch, outFolder, output, make);
            }
            finally
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"write-corpus: a journal, output or scratch file cannot be used ({ex.GetType().Name})");
            return 2;
        }
    }

    private static List<(string Id, byte[] Bytes)>? Load(string root, TextWriter error)
    {
        try
        {
            var result = new List<(string, byte[])>();
            foreach (var entry in CorpusManifest.Load(root).Files)
            {
                var path = CorpusCheck.Resolve(root, entry.Path);
                if (path is null || !File.Exists(path))
                {
                    error.WriteLine("write-corpus: a corpus file is missing (run check)");
                    return null;
                }

                result.Add((entry.Id, File.ReadAllBytes(path)));
            }

            if (result.Count == 0)
            {
                error.WriteLine("write-corpus: the corpus has no files");
                return null;
            }

            return result;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"write-corpus: the corpus cannot be read ({ex.GetType().Name})");
            return null;
        }
    }

    private static int Fuzz(List<(string Id, byte[] Bytes)> corpus, long? seconds, long? iterations, ulong runSeed, Journal journal, string scratch, string? outFolder, TextWriter output, MutantMaker make)
    {
        var limit = seconds is null && iterations is null ? TimeSpan.FromSeconds(60) : seconds is { } sec ? TimeSpan.FromSeconds(sec) : TimeSpan.MaxValue;
        var stats = new MutationStats();
        var findings = new List<FuzzFinding>();
        long index = 0;
        journal.Write($"run seed {Journal.Hex(runSeed)} files {corpus.Count}");
        output.WriteLine($"fuzz: run seed {Journal.Hex(runSeed)}, {corpus.Count} corpus files");
        using var runner = new FuzzRunner(journal, CaseBound, HeapBound, finding => EndRun(finding, journal, output, outFolder));
        var clock = Stopwatch.StartNew();
        var lastProgress = TimeSpan.Zero;
        while (clock.Elapsed < limit && (iterations is null || index < iterations) && findings.Count < MaxFindings)
        {
            var (id, bytes) = corpus[(int)(index % corpus.Count)];
            var seed = CaseSeed.Of(id, runSeed, index);
            var mutant = TryMake(make, id, bytes, seed, stats, out var failure);
            if (mutant is null)
            {
                // The change itself failed (a bug of the tool): the case never ran and there is no file, but the run goes on and ends red.
                journal.Write(string.Create(CultureInfo.InvariantCulture, $"case {index} {id} {Journal.Hex(seed)} no mutant"));
                findings.Add(failure!);
                Report(failure!, journal, output, null, outFolder);
            }
            else
            {
                var finding = RunOne(runner, index, mutant, scratch, outFolder);
                if (finding is not null)
                {
                    findings.Add(finding);
                    Report(finding, journal, output, mutant, outFolder);
                }
            }

            index++;
            if (clock.Elapsed - lastProgress >= TimeSpan.FromSeconds(60))
            {
                lastProgress = clock.Elapsed;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"fuzz: {clock.Elapsed.TotalMinutes:0.0} min, {index} cases, {findings.Count} findings"));
            }
        }

        var rate = index / Math.Max(clock.Elapsed.TotalSeconds, 0.001);
        var summary = string.Create(CultureInfo.InvariantCulture, $"fuzz: {index} cases in {clock.Elapsed.TotalSeconds:0.0} s ({rate:0.0} per second): {runner.Ran} ran through, {runner.RefusedAtOpen} refused at open and {runner.RefusedAtSave} at save with a typed exception, {findings.Count} findings");
        journal.Write(summary);
        output.WriteLine(summary);
        output.WriteLine("fuzz: applied " + string.Join(", ", Enum.GetValues<MutationKind>().Select(k => $"{k}={stats.Applied(k)}")));
        return findings.Count == 0 ? 0 : 1;
    }

    private static int Replay(List<(string Id, byte[] Bytes)> corpus, ulong seed, Journal journal, string scratch, string? outFolder, TextWriter output, MutantMaker make)
    {
        var failed = false;
        long index = 0;
        using var runner = new FuzzRunner(journal, CaseBound, HeapBound, finding => EndRun(finding, journal, output, outFolder));
        foreach (var (id, bytes) in corpus)
        {
            var mutant = TryMake(make, id, bytes, seed, null, out var failure);
            var finding = mutant is null ? failure : RunOne(runner, index, mutant, scratch, outFolder);
            index++;
            output.WriteLine($"replay {id} {Journal.Hex(seed)} {mutant?.KindList ?? "no mutant"}: " + (finding is null ? "ok" : finding.Line));
            if (finding is not null)
            {
                failed = true;
                Report(finding, journal, output, mutant, outFolder);
            }
        }

        return failed ? 1 : 0;
    }

    /// <summary>
    /// The mutant of the seed, or null with the finding `mutator-failed`: the exception type and the first frames of the tool and the framework (never its message, which can hold a value of the file).
    /// </summary>
    private static Mutant? TryMake(MutantMaker make, string id, byte[] bytes, ulong seed, MutationStats? stats, out FuzzFinding? failure)
    {
        try
        {
            failure = null;
            return make(id, bytes, seed, stats);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = new FuzzFinding("mutator-failed", id, seed, "none", FuzzVerdict.Describe(ex, FuzzVerdict.ToolFrames));
            return null;
        }
    }

    private static FuzzFinding? RunOne(FuzzRunner runner, long index, Mutant mutant, string scratch, string? outFolder)
    {
        if (outFolder is not null)
        {
            // The file of the case in progress: a stack overflow leaves it, and the journal names its seed.
            File.WriteAllBytes(Path.Combine(outFolder, "current.docx"), mutant.Bytes);
        }

        return runner.RunCase(index, mutant, m => FuzzCase.Run(m.Bytes, m.Seed, scratch, CancellationToken.None), () => Leftovers(scratch));
    }

    /// <summary>What a case left in the scratch folder (it is emptied again so the run goes on); null when there is nothing.</summary>
    private static string? Leftovers(string scratch)
    {
        var left = Directory.GetFileSystemEntries(scratch);
        if (left.Length == 0)
        {
            return null;
        }

        foreach (var entry in left)
        {
            try
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still locked: the next case reports it again.
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"{left.Length} file(s) left in the scratch folder");
    }

    private static void Report(FuzzFinding finding, Journal journal, TextWriter output, Mutant? mutant, string? outFolder)
    {
        journal.Write(finding.Line);
        output.WriteLine(finding.Line);
        if (outFolder is not null && mutant is not null)
        {
            File.WriteAllBytes(Path.Combine(outFolder, $"{finding.CorpusId}-{Journal.Hex(finding.Seed)}.docx"), mutant.Bytes);
        }
    }

    /// <summary>The watchdog's end: the case is stuck, so the process cannot go on; the line is in the journal first.</summary>
    private static void EndRun(FuzzFinding finding, Journal journal, TextWriter output, string? outFolder)
    {
        journal.Write(finding.Line);
        output.WriteLine(finding.Line);
        output.Flush();
        if (outFolder is not null && File.Exists(Path.Combine(outFolder, "current.docx")))
        {
            File.Copy(Path.Combine(outFolder, "current.docx"), Path.Combine(outFolder, $"{finding.CorpusId}-{Journal.Hex(finding.Seed)}.docx"), overwrite: true);
        }

        Environment.Exit(1);
    }

    private static bool TryNumber(string? text, out long? value)
    {
        value = null;
        if (text is null)
        {
            return true;
        }

        var parsed = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? (long?)unchecked((long)hex) : null
            : long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var dec) ? dec : null;
        value = parsed;
        return parsed is not null;
    }
}
