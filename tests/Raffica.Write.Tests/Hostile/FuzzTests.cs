using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml;
using Raffica.Core.Saving;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Tests.Editing;
using Raffica.Write.Tests.Support;
using WriteCorpus;
using WriteCorpus.Fuzz;
using Xunit;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// The fuzzer of the corpus tool (<c>write-corpus fuzz</c>): its seeds are deterministic, every kind of change is applied, its verdict rules judge the right things, its watchdog and journal name the seed of a case that
/// hangs or kills the process. The class asserts time, so it runs alone (<see cref="WallClockGroup"/>).
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class FuzzTests
{
    private static byte[] SimpleDocx()
    {
        using var folder = new TempFolder();
        var path = folder.File("simple.docx");
        DocxBuilder.Simple(path);
        return File.ReadAllBytes(path);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowFromOurCode() => throw new InvalidOperationException("a bug of ours");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowOurMalformedSignal() => throw new XmlException("a malformed part");

    private static Exception Caught(Action throwing)
    {
        try
        {
            throwing();
        }
        catch (Exception ex)
        {
            return ex;
        }

        throw new InvalidOperationException("nothing was thrown");
    }

    [Fact]
    public void TheSameSeedMakesTheSameMutant()
    {
        var original = SimpleDocx();
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var first = Mutator.Make("simple", original, seed);
            var second = Mutator.Make("simple", original, seed);
            Assert.Equal(first.Bytes, second.Bytes);
            Assert.Equal(first.Kinds, second.Kinds);
            distinct.Add(Convert.ToHexString(first.Bytes));
        }

        Assert.True(distinct.Count > 10, "the seeds make a variety of files");
    }

    [Fact]
    public void TheCaseSeedIsAFixedFunctionOfIdRunSeedAndIndex()
    {
        // FNV-1a over the UTF-8 of the id, then the eight bytes of the run seed and of the index: the values are pinned so a change shows (and never GetHashCode).
        Assert.Equal(CaseSeed.Of("thesis", 1, 0), CaseSeed.Of("thesis", 1, 0));
        Assert.NotEqual(CaseSeed.Of("thesis", 1, 0), CaseSeed.Of("thesis", 1, 1));
        Assert.NotEqual(CaseSeed.Of("thesis", 1, 0), CaseSeed.Of("thesis", 2, 0));
        Assert.NotEqual(CaseSeed.Of("thesis", 1, 0), CaseSeed.Of("poi-comment", 1, 0));
        Assert.Equal(16489786725592624380UL, CaseSeed.Of("thesis", 1, 0));
    }

    [Fact]
    public void EveryMutationKindIsExercised()
    {
        var original = SimpleDocx();
        var stats = new MutationStats();
        for (ulong seed = 1; seed <= 1500; seed++)
        {
            Mutator.Make("simple", original, seed, stats);
        }

        var missing = Enum.GetValues<MutationKind>().Where(k => stats.Applied(k) == 0).ToList();
        Assert.True(missing.Count == 0, "never applied: " + string.Join(", ", missing));
    }

    [Fact]
    public void AnUnexpectedExceptionIsAFinding()
    {
        var verdict = FuzzVerdict.Judge(new InvalidOperationException("SECRETTEXT"));
        Assert.True(verdict.IsFinding);
        Assert.Equal("unexpected", verdict.Kind);
        Assert.DoesNotContain("SECRETTEXT", verdict.Detail, StringComparison.Ordinal);
        Assert.False(FuzzVerdict.Judge(null).IsFinding);
    }

    [Fact]
    public void ATypedRefusalIsNotAFinding()
    {
        Assert.False(FuzzVerdict.Judge(new DocxFormatException("bad")).IsFinding);
        Assert.False(FuzzVerdict.Judge(new DocxLimitException(DocxLimitKind.Entries, "x")).IsFinding);
        Assert.False(FuzzVerdict.Judge(new SaveFailureException("write failed")).IsFinding);
        Assert.False(FuzzVerdict.Judge(new DocxSaveException(DocxSaveReason.PartsChanged, "/flood/f1.bin")).IsFinding);
        Assert.False(FuzzVerdict.Judge(new DocxFormatException("bad", new XmlException("not well-formed"))).IsFinding);
        Assert.False(FuzzVerdict.Judge(new DocxFormatException("bad", new DocxFormatException("inner"))).IsFinding);
        Assert.False(FuzzVerdict.Judge(new DocxFormatException("bad", Caught(ThrowOurMalformedSignal))).IsFinding);
    }

    [Fact]
    public void ARelabelledCodecBugIsAFinding()
    {
        var bug = Caught(ThrowFromOurCode);
        var verdict = FuzzVerdict.Judge(new DocxFormatException("The file is not a usable DOCX document.", bug));
        Assert.True(verdict.IsFinding);
        Assert.Equal("relabelled", verdict.Kind);
        Assert.Contains("ThrowFromOurCode", verdict.Detail, StringComparison.Ordinal);
        Assert.True(FuzzVerdict.Judge(new SaveFailureException("The package could not be written.", bug)).IsFinding);

        // The same exception type thrown by the framework is the file's fault.
        var framework = Caught(() => _ = new System.IO.Compression.ZipArchive(new MemoryStream([1, 2, 3])));
        Assert.False(FuzzVerdict.Judge(new DocxFormatException("bad", framework)).IsFinding);
    }

    [Fact]
    public void AHangingCaseIsReportedWithItsSeed()
    {
        using var folder = new TempFolder();
        using var journal = new Journal(folder.File("journal.txt"));
        var stuck = new List<FuzzFinding>();
        using var runner = new FuzzRunner(journal, TimeSpan.FromMilliseconds(150), long.MaxValue, stuck.Add);
        var mutant = new Mutant("simple", 0x1234, [], [MutationKind.ByteFlip]);

        var watch = Stopwatch.StartNew();
        var finding = runner.RunCase(5, mutant, _ =>
        {
            Thread.Sleep(900);
            return true;
        });

        Assert.NotNull(finding);
        Assert.Equal("slow", finding.Kind);
        Assert.Equal(0x1234UL, finding.Seed);
        Assert.Equal("simple", finding.CorpusId);
        Assert.Single(stuck);
        Assert.Equal(0x1234UL, stuck[0].Seed);
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(800));
        Assert.Contains("0x0000000000001234", finding.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAllocationOverTheBoundIsReported()
    {
        using var folder = new TempFolder();
        using var journal = new Journal(folder.File("journal.txt"));
        var stuck = new List<FuzzFinding>();
        using var runner = new FuzzRunner(journal, TimeSpan.FromSeconds(30), 64L * 1024 * 1024, stuck.Add);
        var mutant = new Mutant("simple", 9, [], []);
        byte[]? held = null;

        var finding = runner.RunCase(0, mutant, _ =>
        {
            held = new byte[256 * 1024 * 1024];
            held[^1] = 1;
            Thread.Sleep(400);
            return true;
        });

        GC.KeepAlive(held);
        Assert.NotNull(finding);
        Assert.Equal("memory", finding.Kind);
        Assert.Single(stuck);
    }

    [Fact]
    public void TheJournalNamesTheCurrentSeedBeforeEachCase()
    {
        using var folder = new TempFolder();
        var path = folder.File("journal.txt");
        using var journal = new Journal(path);
        using var runner = new FuzzRunner(journal, TimeSpan.FromSeconds(30), long.MaxValue, _ => { });
        var mutant = new Mutant("poi-comment", 0xABCDEF, [], [MutationKind.ZipDropEntry, MutationKind.XmlWrapSubtree]);
        string[]? seenByTheCase = null;

        var finding = runner.RunCase(3, mutant, _ =>
        {
            // The case reads the journal while it runs, as a person reads it after a crash: the line is there already.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            seenByTheCase = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            throw new InvalidOperationException("the case throws");
        });

        Assert.NotNull(seenByTheCase);
        Assert.Equal("case 3 poi-comment 0x0000000000abcdef ZipDropEntry,XmlWrapSubtree", seenByTheCase[^1]);
        Assert.NotNull(finding);
        Assert.Equal("unexpected", finding.Kind);
    }

    [Fact]
    public void AMutantOfTheSameSeedReplaysTheSameVerdict()
    {
        var original = SimpleDocx();
        using var folder = new TempFolder();
        var verdicts = new List<string>();
        for (var run = 0; run < 2; run++)
        {
            var mutant = Mutator.Make("simple", original, 77);
            string kind;
            try
            {
                kind = FuzzCase.Run(mutant.Bytes, mutant.Seed, folder.Path, CancellationToken.None) ? "ran" : "refused";
            }
            catch (Exception ex)
            {
                kind = FuzzVerdict.Judge(ex).Kind;
            }

            verdicts.Add(kind);
        }

        Assert.Equal(verdicts[0], verdicts[1]);
    }

    [Fact]
    public void ASmokeRunOfTwoHundredSeedsFindsNothing()
    {
        using var folder = new TempFolder();
        var root = folder.File("corpus");
        Directory.CreateDirectory(root);
        var source = Path.Combine(TestData.Root, "testdata", "write-corpus");
        var manifest = new CorpusManifest();
        foreach (var id in new[] { "poi-comment", "poi-fld-simple", "poi-endnotes", "poi-table-columns", "generated-revisions", "generated-rtl" })
        {
            var relative = id + "/" + id + ".docx";
            Directory.CreateDirectory(Path.Combine(root, id));
            File.Copy(Path.Combine(source, id, id + ".docx"), Path.Combine(root, relative));
            manifest.Files.Add(new CorpusEntry { Id = id, Path = relative });
        }

        manifest.Save(root);
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);

        var watch = Stopwatch.StartNew();
        var code = FuzzCommand.Run(["--root", root, "--iterations", "200", "--seed", "7", "--journal", folder.File("j.txt")], output, error);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"200 cases took {watch.Elapsed}");
        Assert.True(code == 0, output + error.ToString());
        Assert.Contains("200 cases", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotMatch("(?m)^finding ", output.ToString());
    }

    [Fact]
    public void TheCommandRefusesBadInputWithExitCodeTwo()
    {
        using var folder = new TempFolder();
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);
        Assert.Equal(2, FuzzCommand.Run([], output, error));
        Assert.Equal(2, FuzzCommand.Run(["--root", folder.Path], output, error));
        Assert.Equal(2, FuzzCommand.Run(["--root", Path.Combine(TestData.Root, "testdata", "write-corpus"), "--seconds", "abc"], output, error));
    }
}
