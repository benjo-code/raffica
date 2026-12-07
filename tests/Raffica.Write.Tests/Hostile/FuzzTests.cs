using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OurBugInsideTheBaseLibrary() => _ = Array.Empty<int>().First();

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
        using var runner = new FuzzRunner(journal, TimeSpan.FromSeconds(30), 64L * 1024 * 1024, Report(stuck));
        var mutant = new Mutant("simple", 9, [], []);

        var finding = runner.RunCase(0, mutant, _ => GrowAndWaitForTheReport(stuck, 256L * 1024 * 1024));

        Assert.NotNull(finding);
        Assert.Equal("memory", finding.Kind);
        Assert.Single(stuck);
    }

    [Fact]
    public void GarbageOfAnEarlierCaseDoesNotHideAGrowthOfTheNextOne()
    {
        using var folder = new TempFolder();
        using var journal = new Journal(folder.File("journal.txt"));
        var stuck = new List<FuzzFinding>();
        using var runner = new FuzzRunner(journal, TimeSpan.FromSeconds(30), 64L * 1024 * 1024, Report(stuck));
        var mutant = new Mutant("simple", 10, [], []);

        // What an earlier case left behind and nobody collected: the heap is far above what is alive when the next case starts, and a baseline of "what is allocated" counted all of it.
        Garbage(768L * 1024 * 1024);
        var finding = runner.RunCase(0, mutant, _ => GrowAndWaitForTheReport(stuck, 256L * 1024 * 1024));

        Assert.NotNull(finding);
        Assert.Equal("memory", finding.Kind);
        Assert.Single(stuck);
    }

    private static Action<FuzzFinding> Report(List<FuzzFinding> reported) => finding =>
    {
        lock (reported)
        {
            reported.Add(finding);
        }
    };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Garbage(long bytes) => GC.KeepAlive(new byte[bytes]);

    // Holds the memory until the watchdog has said so (or a generous bound has passed): the verdict must not depend on how long the case happens to run on a busy machine.
    private static bool GrowAndWaitForTheReport(List<FuzzFinding> reported, long bytes)
    {
        var held = new byte[bytes];
        held[^1] = 1;
        var until = Stopwatch.GetTimestamp() + (20 * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < until)
        {
            lock (reported)
            {
                if (reported.Count > 0)
                {
                    break;
                }
            }

            Thread.Sleep(10);
        }

        GC.KeepAlive(held);
        return true;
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
    public void ABugOfOursThatThrowsInsideTheBaseLibraryIsFlagged()
    {
        // The top frames are System.Linq; the first frame that is not the framework is ours.
        var bug = Caught(OurBugInsideTheBaseLibrary);
        Assert.StartsWith("System.", bug.StackTrace!.TrimStart().Substring(3), StringComparison.Ordinal);
        Assert.True(FuzzVerdict.IsOurs(bug));

        var verdict = FuzzVerdict.Judge(new DocxFormatException("bad", bug));
        Assert.True(verdict.IsFinding);
        Assert.Equal("relabelled", verdict.Kind);
    }

    [Fact]
    public void AnExceptionInsideTheOpenXmlSdkIsNotFlaggedEvenWhenOurCodeCalledIt()
    {
        // A package whose related part is missing: the SDK says so from its own frames when it is closed; our test frame is further down the stack.
        var package = ZipMutations.Write([.. ZipMutations.Read(File.ReadAllBytes(Path.Combine(TestData.Root, "testdata", "write-corpus", "poi-bug54849", "poi-bug54849.docx")))!.Where(i => i.Name != "customXml/itemProps1.xml")]);
        var sdk = Caught(() =>
        {
            using var opened = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(package), true, new DocumentFormat.OpenXml.Packaging.OpenSettings { AutoSave = false });
        });
        Assert.False(sdk is XmlException or InvalidDataException or FormatException, "the case needs a type the rule does not exempt: " + sdk.GetType().Name);
        Assert.Contains("Raffica.Write.Tests", sdk.StackTrace!, StringComparison.Ordinal);

        Assert.False(FuzzVerdict.IsOurs(sdk));
        Assert.False(FuzzVerdict.Judge(new DocxFormatException("bad", sdk)).IsFinding);
    }

    [Fact]
    public void TheStartCheckSeesFramesOfOurCode()
    {
        Assert.True(FuzzVerdict.StackTracesNameOurFrames());
        Assert.False(FuzzVerdict.IsOurs(new InvalidOperationException("never thrown, no stack")));
    }

    [Fact]
    public void ASaveCheckRefusalAfterOnlyXmlChangesIsAFinding()
    {
        var refusal = new DocxSaveException(DocxSaveReason.PartsChanged, "/word/styles.xml");
        MutationKind[] xml = [MutationKind.XmlDeleteElement, MutationKind.XmlWrapSubtree];
        MutationKind[] mixed = [MutationKind.XmlDeleteElement, MutationKind.ZipFloodEntries];

        Assert.True(FuzzVerdict.Judge(refusal, xml).IsFinding);
        Assert.Equal("save-refused", FuzzVerdict.Judge(refusal, xml).Kind);
        Assert.Equal("refused-save", FuzzVerdict.Judge(refusal, mixed).Kind);
        Assert.Equal("refused-save", FuzzVerdict.Judge(refusal, [MutationKind.ByteFlip]).Kind);
        Assert.Equal("refused-save", FuzzVerdict.Judge(refusal).Kind);
        Assert.Equal("refused-save", FuzzVerdict.Judge(refusal, []).Kind);

        // The write failure of the package layer stays a typed refusal for any mutant, and an open refusal is counted as one.
        Assert.Equal("refused-save", FuzzVerdict.Judge(new SaveFailureException("x"), xml).Kind);
        Assert.Equal("refused-open", FuzzVerdict.Judge(new DocxFormatException("x"), xml).Kind);
        Assert.Equal("refused-open", FuzzVerdict.Judge(new DocxLimitException(DocxLimitKind.Entries, "x"), xml).Kind);
    }

    [Fact]
    public void RefusalsAtOpenAndAtSaveAreCountedApart()
    {
        using var folder = new TempFolder();
        using var journal = new Journal(folder.File("journal.txt"));
        using var runner = new FuzzRunner(journal, TimeSpan.FromSeconds(30), long.MaxValue, _ => { });
        var mutant = new Mutant("simple", 1, [], [MutationKind.ByteFlip]);

        Assert.Null(runner.RunCase(0, mutant, _ => false));
        Assert.Null(runner.RunCase(1, mutant, _ => throw new SaveFailureException("write failed")));
        Assert.Null(runner.RunCase(2, mutant, _ => throw new DocxSaveException(DocxSaveReason.PartsChanged, "/x")));
        Assert.Null(runner.RunCase(3, mutant, _ => true));

        Assert.Equal(1, runner.RefusedAtOpen);
        Assert.Equal(2, runner.RefusedAtSave);
        Assert.Equal(1, runner.Ran);
    }

    [Fact]
    public void AFileLeftInTheScratchFolderIsAFindingWithTheSeed()
    {
        using var folder = new TempFolder();
        using var journal = new Journal(folder.File("journal.txt"));
        using var runner = new FuzzRunner(journal, TimeSpan.FromSeconds(30), long.MaxValue, _ => { });
        var mutant = new Mutant("simple", 0xBEEF, [], [MutationKind.ZipDropEntry]);
        var scratch = Directory.CreateDirectory(folder.File("scratch")).FullName;

        var finding = runner.RunCase(0, mutant, _ =>
        {
            File.WriteAllText(Path.Combine(scratch, ".pw-1.tmp"), "x");
            throw new SaveFailureException("write failed");
        }, () => Directory.GetFileSystemEntries(scratch).Length == 0 ? null : "left");

        Assert.NotNull(finding);
        Assert.Equal("leak", finding.Kind);
        Assert.Equal(0xBEEFUL, finding.Seed);
        Assert.Null(runner.RunCase(1, mutant, _ => true, () => null));
    }

    [Fact]
    public void ACaseThatFailsItsSaveLeavesNothingInItsScratchFolder()
    {
        using var folder = new TempFolder();
        var bytes = ZipMutations.Write([.. ZipMutations.Read(File.ReadAllBytes(Path.Combine(TestData.Root, "testdata", "write-corpus", "poi-bug54849", "poi-bug54849.docx")))!.Where(i => i.Name != "customXml/itemProps1.xml")]);

        var thrown = Assert.ThrowsAny<Exception>(() => FuzzCase.Run(bytes, 1, folder.Path, CancellationToken.None));

        Assert.False(FuzzVerdict.Judge(thrown).IsFinding, thrown.GetType().Name);
        Assert.Empty(folder.Names());
    }

    [Theory]
    [InlineData("--seconds", "0")]
    [InlineData("--iterations", "0")]
    [InlineData("--seconds", "-5")]
    public void ANonPositiveRunLengthExitsWithCodeTwo(string option, string value)
    {
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);

        Assert.Equal(2, FuzzCommand.Run(["--root", Path.Combine(TestData.Root, "testdata", "write-corpus"), option, value], output, error));
        Assert.Contains("write-corpus:", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSmokeStepsOfTheCiWorkflowHaveAFixedSeedAndAFixedNumberOfCases()
    {
        var lines = File.ReadAllLines(Path.Combine(TestData.Root, ".github", "workflows", "ci.yml")).Where(l => l.Contains("write-corpus", StringComparison.Ordinal) && l.Contains(" fuzz ", StringComparison.Ordinal)).ToList();

        Assert.Equal(2, lines.Count);
        Assert.All(lines, l =>
        {
            Assert.Contains(" --seed ", l, StringComparison.Ordinal);
            Assert.Contains(" --iterations ", l, StringComparison.Ordinal);
            Assert.DoesNotContain("--seconds", l, StringComparison.Ordinal);
        });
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

    [Theory]
    [InlineData(0x488790ef0d5c0465UL, 55662L)]
    [InlineData(0x1d4740e17cffd1fcUL, 80276L)]
    [InlineData(0x16d3623cf88694ddUL, 71814L)]
    public void TheCasesThatKilledTheFirstHostedRunsMakeAMutant(ulong runSeed, long index)
    {
        // Run 47755449186 ended on these cases with an ArgumentException from the mutators: a byte splice left a package whose entry has an empty name, which ZipArchive reads and cannot write again.
        var root = Path.Combine(TestData.Root, "testdata", "write-corpus");
        var files = CorpusManifest.Load(root).Files;
        Assert.Equal(18, files.Count);
        var entry = files[(int)(index % files.Count)];
        var bytes = File.ReadAllBytes(CorpusCheck.Resolve(root, entry.Path)!);

        var mutant = Mutator.Make(entry.Id, bytes, CaseSeed.Of(entry.Id, runSeed, index));

        Assert.NotEmpty(mutant.Bytes);
    }

    [Fact]
    public void AnEntryThatCannotBeWrittenAgainIsNotAChangeAnEntryLevelKindCanMake()
    {
        Assert.False(ZipMutations.CanBeWritten(string.Empty));
        Assert.False(ZipMutations.CanBeWritten(new string('a', 66000)));
        Assert.True(ZipMutations.CanBeWritten("word/document.xml"));

        // A package whose entry name is cut to nothing (the name length of its central record is 0, the name bytes stay behind as extra data): the framework reads it with an empty name, so Read says "does not fit".
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var data = zip.CreateEntry("a", System.IO.Compression.CompressionLevel.NoCompression).Open();
            data.Write("x"u8);
        }

        var package = stream.ToArray();
        Assert.NotNull(ZipMutations.Read(package));
        var central = package.AsSpan().IndexOf(new byte[] { 0x50, 0x4b, 0x01, 0x02 });
        Assert.True(central > 0);
        package[central + 28] = 0;
        package[central + 30] = 1;
        var items = ZipMutations.Read(package);
        Assert.True(items is null, "the entry with an empty name is not handed to a mutation");
    }

    [Fact]
    public void AMutatorThatThrowsIsAFindingOfItsOwnKindAndTheRunGoesOn()
    {
        using var folder = new TempFolder();
        var root = folder.File("corpus");
        Directory.CreateDirectory(root);
        var source = Path.Combine(TestData.Root, "testdata", "write-corpus");
        var manifest = new CorpusManifest();
        foreach (var id in new[] { "poi-comment", "poi-fld-simple" })
        {
            var relative = id + "/" + id + ".docx";
            Directory.CreateDirectory(Path.Combine(root, id));
            File.Copy(Path.Combine(source, id, id + ".docx"), Path.Combine(root, relative));
            manifest.Files.Add(new CorpusEntry { Id = id, Path = relative });
        }

        manifest.Save(root);
        var made = 0;
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);

        var code = FuzzCommand.Run(["--root", root, "--iterations", "6", "--seed", "7", "--journal", folder.File("j.txt")], output, error, (id, original, seed, stats) =>
            ++made % 3 == 0 ? ThrowFromTheMutator("SECRETTEXT") : Mutator.Make(id, original, seed, stats));

        var text = output + error.ToString();
        Assert.Equal(1, code);
        Assert.Equal(6, made);
        Assert.Equal(2, Regex.Count(text, "(?m)^finding mutator-failed "));
        Assert.Contains("6 cases", text, StringComparison.Ordinal);
        Assert.Contains("2 findings", text, StringComparison.Ordinal);
        Assert.Contains("ThrowFromTheMutator", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETTEXT", text, StringComparison.Ordinal);
        var journal = File.ReadAllText(folder.File("j.txt"));
        Assert.Contains("finding mutator-failed ", journal, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETTEXT", journal, StringComparison.Ordinal);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Mutant ThrowFromTheMutator(string message) => throw new ArgumentException(message);
}
