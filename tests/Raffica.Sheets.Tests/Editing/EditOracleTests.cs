using System.Collections.Concurrent;
using System.Globalization;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// The oracle of the editor: every file of the corpus gets edits of every kind, with steps back and forth between them. After each edit
/// <list type="bullet">
/// <item>the results are those of a twin that gets the same edits and is calculated whole after each (<see cref="CalculationOracle.AssertSameResults"/>), and those of the
/// saved file, read again and calculated whole (<see cref="SavedBook.AssertEqualToFull"/>);</item>
/// <item>a refused edit has changed nothing, and the twin refuses it too. Every edit is refused once, after it was made, because the history has no room for it.</item>
/// </list>
/// In the end every step is undone and done again, one by one, and each leads to the workbook that was there before.
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class EditOracleTests
{
    private static readonly string s_root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SeededOperationsUndoToTheOriginalAndRedoToTheEdited(int seed)
    {
        var entries = CorpusManifest.Load(s_root).Files.ToList();
        var files = entries.ConvertAll(entry => new PlayedFile(entry.Id, new Random(unchecked((int)Fnv1a($"edits {seed} {entry.Id}")))));
        Parallel.For(0, files.Count, i =>
        {
            try
            {
                files[i].Play(Content(CorpusCheck.Resolve(s_root, entries[i].Path)!));
            }
            catch (Exception ex)
            {
                files[i].Problem = $"{files[i].Id} {files[i].Label}: {ex.GetType().Name} {ex.Message} {ex.StackTrace}";
            }
        });

        var made = files.SelectMany(file => file.Made).CountBy(kind => kind).ToDictionary();
        var refused = files.SelectMany(file => file.Refused).ToLookup(each => each.Kind, each => each.Refusal);
        var tally = new OracleTally();
        files.ForEach(file => tally.Add(file.Tally));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{files.Count} files, {files.Sum(file => file.CellsCompared)} cells compared with the saved file, {files.Sum(file => file.Undone)} steps undone, {files.Sum(file => file.Redone)} done again, {files.Sum(file => file.TakenBack)} taken back; {tally}"));
        foreach (var kind in Enum.GetValues<StepKind>())
        {
            var (done, not) = (made.GetValueOrDefault(kind), refused[kind].Count());
            TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{kind}: made {done}, refused {not} ({(done + not == 0 ? 0 : 100.0 * not / (done + not)):0} %) {string.Join(", ", refused[kind].CountBy(each => each).OrderBy(each => each.Key).Select(each => $"{each.Key} {each.Value}"))}"));
        }

        var problems = files.Where(file => file.Problem is not null).Select(file => file.Problem![..Math.Min(1500, file.Problem!.Length)]).ToList();
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));

        // Only three files of the corpus have a table with a header.
        Assert.All(Enum.GetValues<StepKind>(), kind => Assert.True(made.GetValueOrDefault(kind) >= (kind == StepKind.RenameHeader ? 1 : 10), $"{kind}: made {made.GetValueOrDefault(kind)} times."));
        Assert.True(files.Sum(file => file.CellsCompared) > 1_000_000 && tally.Formulas[CellState.Current] > 500_000, "Too little was compared.");
        Assert.All(files, file => Assert.True(file.Made.Count > 10 && file.Undone > 0 && file.Redone > 0, file.Id + ": nothing was done."));
    }

    // A text file is edited as the workbook that a save makes of it.
    private static byte[] Content(string path)
    {
        if (!CorpusEntry.IsCsv(path))
        {
            return File.ReadAllBytes(path);
        }

        using var csv = CsvFile.Open(path);
        using var file = XlsxFile.From(csv.ReadRest(TestContext.Current.CancellationToken).Workbook);
        using var folder = new TempFolder();
        var saved = Path.Combine(folder.Path, "text.xlsx");
        file.SaveAsync(saved, new XlsxSaveOptions()).GetAwaiter().GetResult();
        return File.ReadAllBytes(saved);
    }

    private static uint Fnv1a(string text) => text.Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619));

    private sealed class PlayedFile(string id, Random random)
    {
        /// <summary>The workbook after each step that is done, the opened one first.</summary>
        private readonly List<Workbook> _states = [];

        /// <summary>What each of these steps was.</summary>
        private readonly List<string> _steps = [];

        private int _at;

        public string Id => id;

        public string Label { get; private set; } = string.Empty;

        public string? Problem { get; set; }

        public List<StepKind> Made { get; } = [];

        public List<(StepKind Kind, EditRefusal Refusal)> Refused { get; } = [];

        public OracleTally Tally { get; } = new();

        public long CellsCompared { get; private set; }

        /// <summary>The edits that were made and taken back at once.</summary>
        public int TakenBack { get; private set; }

        public int Undone { get; private set; }

        public int Redone { get; private set; }

        public void Play(byte[] content)
        {
            using var file = Open(content);
            using var twinFile = Open(content);
            var (book, twin) = (new EditBook(file.Workbook), new EditBook(twinFile.Workbook));
            CalculateWhole(book);
            CalculateWhole(twin);
            _states.Add(SavedBook.Of(file));
            var steps = new EditSteps(book, random);
            var kinds = Enum.GetValues<StepKind>();
            random.Shuffle(kinds);
            foreach (var kind in kinds)
            {
                // An edit that finds nothing to change gets another place.
                for (var tries = 0; tries < 4 && steps.Next(kind) is { } step && Make(step, book, twin, file) == EditRefusal.Nothing; tries++)
                {
                }

                if (random.Next(6) == 0)
                {
                    // Some steps back, and some of these forth again: the next edit ends the others.
                    var back = Math.Min(_at, 1 + random.Next(3));
                    Go(back, isBack: true, book, twin, file);
                    Go(random.Next(back + 1), isBack: false, book, twin, file);
                }
            }

            Go(_at, isBack: true, book, twin, file);
            Assert.False(book.Editor.CanUndo);
            Go(_states.Count - 1, isBack: false, book, twin, file);
            Assert.False(book.Editor.CanRedo);
            Assert.Equal((0, 0), (book.Editor.Failures, twin.Editor.Failures));
        }

        private EditRefusal Make(PlannedStep step, EditBook book, EditBook twin, XlsxFile file)
        {
            Label = $"{Id}, step {_at + 1}, {step.Where}";
            var (marks, styles) = (book.Marks(), book.Workbook.Styles.Mark());

            // With a history that has no room for it, the edit is made and taken back.
            book.Editor.Options = new EditOptions(MaxSteps: 1_000, MaxBytes: 0);
            var tooLarge = step.Make(book);
            book.Editor.Options = new EditOptions();
            AssertNothingChanged(marks, styles, book, file);
            var outcome = step.Make(book);
            Assert.Equal(outcome.IsDone ? EditRefusal.DoesNotFitHistory : outcome.Refusal, tooLarge.Refusal);
            TakenBack += outcome.IsDone ? 1 : 0;
            Assert.True(outcome.Refusal == step.Make(twin).Refusal, $"{Label}: only one of two equal workbooks takes the edit, or for another reason.");
            if (!outcome.IsDone)
            {
                Refused.Add((step.Kind, outcome.Refusal));
                AssertNothingChanged(marks, styles, book, file);
                return outcome.Refusal;
            }

            Made.Add(step.Kind);
            _states.RemoveRange(_at + 1, _states.Count - _at - 1);
            _steps.RemoveRange(_at, _steps.Count - _at);
            book.Run();
            CalculateWhole(twin);
            _states.Add(SavedBook.Of(file));
            _steps.Add(step.Where);
            _at++;
            Compare(book, twin, file);
            return EditRefusal.None;
        }

        private void AssertNothingChanged(string marks, object styles, EditBook book, XlsxFile file)
        {
            Assert.Equal(marks, book.Marks());
            Assert.Equal(styles, book.Workbook.Styles.Mark());
            AssertIsState(file.Workbook, Label + ", refused");
        }

        private void Go(int steps, bool isBack, EditBook book, EditBook twin, XlsxFile file)
        {
            for (; steps > 0; steps--)
            {
                Label = $"{Id}, {(isBack ? "undo" : "redo")} of {_steps[isBack ? _at - 1 : _at]}";
                foreach (var each in (EditBook[])[book, twin])
                {
                    Assert.Equal(EditRefusal.None, (isBack ? each.Editor.Undo() : each.Editor.Redo()).Refusal);
                }

                book.Run();
                CalculateWhole(twin);
                (_at, Undone, Redone) = isBack ? (_at - 1, Undone + 1, Redone) : (_at + 1, Undone, Redone + 1);
                AssertIsState(file.Workbook, Label);
                Compare(book, twin, file);
            }
        }

        private void Compare(EditBook book, EditBook twin, XlsxFile file)
        {
            CalculationOracle.AssertSameResults(twin.Workbook, twin.Calculator, book.Workbook, book.Calculator, Label, Tally);
            CellsCompared += SavedBook.AssertEqualToFull(book, file, _states[_at], Label);
        }

        // The formats that an edit has added to the tables of the workbook stay there when it is undone (Docs/DECISIONS.md): they are behind the ones that were there, and no
        // cell has them. Nothing else may differ: neither a format that was there nor one that is gone.
        private void AssertIsState(Workbook now, string label)
        {
            var (then, styles) = (_states[_at].Styles, now.Styles);
            var expected = new List<string> { "workbook: calc settings" };
            foreach (var (what, before, after) in ((string, int, int)[])[
                ("cell format", then.CellFormats.Count, styles.CellFormats.Count), ("font", then.Fonts.Count, styles.Fonts.Count),
                ("fill", then.Fills.Count, styles.Fills.Count), ("border", then.Borders.Count, styles.Borders.Count)])
            {
                if (after > before)
                {
                    expected.Add($"styles: {what} count");
                }
            }

            expected.AddRange(styles.NumberFormats.Keys.Except(then.NumberFormats.Keys).Select(id => string.Create(CultureInfo.InvariantCulture, $"styles number format {id}: code")));

            // The state comes from a file, which has no name for #SPILL! and #CALC! and says #VALUE! for them.
            foreach (var (before, sheet) in _states[_at].Sheets.Zip(now.Sheets).Where(each => each.Second.Cells.HasErrorsWithoutName()))
            {
                expected.AddRange(sheet.Cells.CellsInRowOrder()
                    .Where(at => sheet.Cells.Get(at.Row, at.Col) is { Kind: CellKind.Error } value && value.Error.IsWithoutName() && before.Cells.Get(at.Row, at.Col) == CellValue.Err(CellError.Value))
                    .Select(at => $"sheet {sheet.Index + 1} {at}: value"));
            }

            var differences = WorkbookComparer.Differences(_states[_at], now, limit: 100_000).Except(expected).ToList();
            Assert.True(differences.Count == 0, label + ": " + string.Join("; ", differences.Take(4)));
        }

        private static void CalculateWhole(EditBook book)
        {
            book.Calculator.MarkAll();
            book.Run();
        }

        private static XlsxFile Open(byte[] content)
        {
            var file = XlsxFile.Open(content.AsMemory());
            file.ReadAll();
            return file;
        }
    }
}
