using System.Diagnostics;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;
using Xunit.Sdk;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>
/// The recalculation oracle: every workbook of the corpus is edited cell by cell, and after each edit the results have to be those of a full calculation of the same
/// file with the same edits. The seed is an FNV-1a hash of the file id, never <c>GetHashCode</c>, so a failure comes back with the next run. The output of each test
/// says how much was compared and what was left out (<see cref="OracleTally"/>).
/// </summary>
public sealed class CorpusCalculationTests
{
    private const int EditsPerFile = 30;

    /// <summary>One edit in that many types a formula that spills.</summary>
    private const int EditsPerSpill = 5;

    /// <summary>A workbook with that many cells is compared after every tenth edit only.</summary>
    private const long CellsOfALargeFile = 100_000;

    private static readonly string s_root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    [Fact]
    public void IncrementalEqualsFullAfterSeededEdits() => RunCorpus("edits", fromStoredValues: false);

    [Fact]
    public void IncrementalFromStoredValuesEqualsFull()
    {
        var files = RunCorpus("stored", fromStoredValues: true);

        // The others hold something that is not current after a full calculation, so the saved file asks for one.
        Assert.InRange(files.Count(file => file is { HasFormulas: true, AsksForCalculation: false }), 15, files.Count);
    }

    // Not the guard of every way a blocked spill gets room: when it is not asked after another spill became smaller, one edit of one file shows it. The unit tests in
    // SpillTests and BlockedSpillTests are the guard of that.
    [Fact]
    public void TheOracleTypesSpills()
    {
        var files = RunCorpus("spills", fromStoredValues: false);

        Assert.All(files.Where(file => file.HasFormulas), file => Assert.Contains(file.Edits, edit => edit.Kind == EditKind.Spill));

        // Some have no room, and some get it by a later edit.
        Assert.InRange(files.Count(file => file.Tally.Blocked > 0), 15, files.Count);
        Assert.InRange(files.Sum(file => file.Unblocked), 5, int.MaxValue);
    }

    // As when the user calculates by hand: what is typed gets a result at once, also from cells that wait, and all the others get theirs with every second edit.
    [Fact]
    public void ByHandEqualsFullAfterSeededEdits() => RunCorpus("by hand", fromStoredValues: false, byHand: true);

    private static List<PlayedFile> RunCorpus(string run, bool fromStoredValues, bool byHand = false)
    {
        var entries = CorpusManifest.Load(s_root).Files.Where(entry => !CorpusEntry.IsCsv(entry.Path)).ToList();
        var watch = Stopwatch.StartNew();
        var files = entries.ConvertAll(entry => new PlayedFile(entry.Id, unchecked((int)Fnv1a(run + " " + entry.Id))));
        Parallel.For(0, files.Count, i => Play(files[i], File.ReadAllBytes(CorpusCheck.Resolve(s_root, entries[i].Path)!), fromStoredValues, byHand));

        var tally = new OracleTally();
        files.ForEach(file => tally.Add(file.Tally));
        var kinds = files.SelectMany(file => file.Edits).CountBy(edit => edit.Kind).ToDictionary();
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{files.Count} files in {watch.ElapsedMilliseconds} ms; {string.Join(", ", kinds.Select(kind => $"{kind.Key} {kind.Value}"))}, refused {files.Sum(file => file.Refused)}; {tally}"));

        var problems = files.Where(file => file.Problem is not null).Select(file => file.Problem).ToList();
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));

        // That it was not nothing.
        Assert.All(Enum.GetValues<EditKind>(), kind => Assert.InRange(kinds.GetValueOrDefault(kind), files.Count, int.MaxValue));
        Assert.InRange(files.Sum(file => file.Refused), 1, int.MaxValue);
        Assert.InRange(files.Count(file => file.HasFormulas), 15, files.Count);
        Assert.InRange(files.Count(file => file.Id.StartsWith("generated-", StringComparison.Ordinal)), 12, files.Count);
        Assert.All(files, file => Assert.Equal(EditsPerFile, file.Edits.Count));
        Assert.All(files, file => Assert.Equal(EditsPerFile / (file.IsLarge ? 10 : byHand ? 2 : 1), file.Tally.Comparisons));
        Assert.InRange(tally.Spills, 100, long.MaxValue);
        Assert.InRange(files.Sum(file => file.Entered), byHand ? files.Count : 0, int.MaxValue);
        Assert.InRange(tally.SaidCurrent, tally.Comparisons / 2, tally.Comparisons);

        // What was left out stays the exception, and so are the files whose edits had to be calculated one by one.
        Assert.InRange(tally.OneByOne, 0, tally.Comparisons / 10);
        Assert.InRange(tally.KeptValues + tally.KeptInCircles, 0, tally.Formulas.Values.Sum() / 1000);
        return files;
    }

    private static void Play(PlayedFile file, byte[] content, bool fromStoredValues, bool byHand)
    {
        try
        {
            if (fromStoredValues)
            {
                content = Calculated(content);
            }

            var workbook = Open(content);
            var calculator = CalculationOracle.NewCalculator(workbook);
            if (!fromStoredValues)
            {
                calculator.MarkAll();
                CalculationOracle.Run(calculator);
            }

            var maker = new EditMaker(workbook, calculator, new Random(file.Seed));
            file.HasFormulas = maker.HasFormulas;
            file.AsksForCalculation = workbook.Calc.FullCalcOnLoad;
            file.IsLarge = workbook.Sheets.Sum(sheet => sheet.Cells.CellsInRowOrder().LongCount()) >= CellsOfALargeFile;
            var full = new FullCalculations(() => Open(content), startsCalculated: !fromStoredValues);
            while (file.Edits.Count < EditsPerFile)
            {
                var edit = file.Edits.Count % EditsPerSpill == 0 ? maker.NextSpill() : maker.Next();
                if (!edit.TryApply(workbook, calculator))
                {
                    file.Refused++;
                    continue;
                }

                var blocked = CalculationOracle.BlockedSpills(workbook, calculator);
                file.Edits.Add(edit);
                if (byHand)
                {
                    Assert.True(calculator.RunEntered(() => false, (edit.Sheet, new CellRange(edit.At, edit.At))));
                    Assert.Equal(0, calculator.Failures);
                    if (edit.Formula is not null && workbook.Sheets[edit.Sheet].Cells.Get(edit.At.Row, edit.At.Col).Kind != CellKind.Empty)
                    {
                        file.Entered++;
                    }

                    if (file.Edits.Count % 2 != 0)
                    {
                        continue;
                    }
                }

                CalculationOracle.Run(calculator);
                file.Unblocked += blocked.Count(cell => cell != (edit.Sheet, edit.At) && calculator.SpillOf(cell.Sheet, cell.At) is { } range && range.First != range.Last);
                if (!file.IsLarge || file.Edits.Count % 10 == 0)
                {
                    CalculationOracle.AssertEqualToFull(workbook, calculator, full, file.Edits, file.Label, file.Tally);
                }
            }
        }
        catch (XunitException ex)
        {
            file.Problem = ex.Message;
        }
        catch (Exception ex)
        {
            file.Problem = file.Label + ": " + ex;
        }
    }

    private static Workbook Open(byte[] content)
    {
        using var file = XlsxFile.Open(content.AsMemory());
        file.ReadAll();
        return file.Workbook;
    }

    // The file as it is saved after a full calculation.
    private static byte[] Calculated(byte[] content)
    {
        using var file = XlsxFile.Open(content.AsMemory());
        file.ReadAll();
        var calculator = CalculationOracle.NewCalculator(file.Workbook);
        calculator.MarkAll();
        CalculationOracle.Run(calculator);

        // Some files ask for the calculation that they have got now.
        file.Workbook.Calc = file.Workbook.Calc with { FullCalcOnLoad = !calculator.CachedValuesAreCurrent };
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "calculated.xlsx");
        file.SaveAsync(path, new XlsxSaveOptions(CachedValues: calculator.CachedValuesAreCurrent ? CachedValues.Current : CachedValues.NotCurrent)).GetAwaiter().GetResult();
        return File.ReadAllBytes(path);
    }

    private static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var value in Encoding.UTF8.GetBytes(text))
        {
            hash = unchecked((hash ^ value) * 16777619u);
        }

        return hash;
    }

    private sealed class PlayedFile(string id, int seed)
    {
        public string Id => id;

        public int Seed => seed;

        public string Label => string.Create(CultureInfo.InvariantCulture, $"{id}, seed {seed}, edit {Edits.Count}");

        public List<Edit> Edits { get; } = [];

        /// <summary>The edits that the model refused, because the cell belongs to an array formula.</summary>
        public int Refused { get; set; }

        /// <summary>How often a formula without room for its result got it by an edit of another cell.</summary>
        public int Unblocked { get; set; }

        /// <summary>The formulas that got a result while the user calculates by hand.</summary>
        public int Entered { get; set; }

        public bool HasFormulas { get; set; }

        /// <summary>Whether the file the edits begin with asks for a full calculation, so that its stored values do not count.</summary>
        public bool AsksForCalculation { get; set; }

        public bool IsLarge { get; set; }

        public OracleTally Tally { get; } = new();

        public string? Problem { get; set; }
    }
}
