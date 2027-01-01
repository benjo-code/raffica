using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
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
/// <item>the twin keeps every formula, while the workbook lets go of those that nothing refers to after each edit;</item>
/// <item>a refused edit has changed nothing, and the twin refuses it too. Every edit is refused once, after it was made, because the history has no room for it.</item>
/// </list>
/// In the end every step is undone and done again, and each leads to the workbook that was there before. Now and then nothing is calculated between a few of them, as when
/// somebody holds the keys down; the twin is calculated after each all the same.
/// <para>
/// Sheets are added, renamed, deleted and moved among the others, and in rounds of their own with some other edits between them.
/// </para>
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
        var kinds = Enum.GetValues<StepKind>();
        var (files, made) = PlayAll($"edits {seed}", kinds);

        // Only three files of the corpus have a table with a header.
        Assert.All(kinds, kind => Assert.True(made.GetValueOrDefault(kind) >= (kind == StepKind.RenameHeader ? 1 : 10), $"{kind}: made {made.GetValueOrDefault(kind)} times."));
        Assert.True(files.Sum(file => file.CellsCompared) > 1_000_000 && files.Sum(file => file.Tally.Formulas.GetValueOrDefault(CellState.Current)) > 500_000, "Too little was compared.");
        Assert.True(files.Sum(file => file.Uncalculated) > 500, "Something was calculated after nearly every step.");
        Assert.True(files.Sum(file => file.Released) > 20_000, "Nearly no formula was let go of.");
        Assert.All(files, file => Assert.True(file.Made.Count > 10 && file.Undone > 0 && file.Redone > 0, file.Id + ": nothing was done."));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ChangesOfTheSheetsAmongOthersUndoToTheOriginalAndRedoToTheEdited(int seed)
    {
        // The edits between them are those that bring formulas to other sheets, take cells there, and shift what formulas read.
        StepKind[] kinds =
        [
            .. EditSteps.OfSheets, .. EditSteps.OfSheets, .. EditSteps.OfSheets, StepKind.Values, StepKind.Entry, StepKind.Formula, StepKind.Formula, StepKind.InsertRows,
            StepKind.DeleteColumns, StepKind.CopyAll, StepKind.MoveToAnotherSheet, StepKind.PasteCells,
            .. Enumerable.Repeat(StepKind.Formula, 8),
        ];
        var (files, made) = PlayAll($"sheets {seed}", kinds);

        Assert.All(kinds, kind => Assert.True(made.GetValueOrDefault(kind) >= 10, $"{kind}: made {made.GetValueOrDefault(kind)} times."));
        Assert.True(files.Sum(file => file.CellsCompared) > 500_000, "Too little was compared.");
        Assert.True(files.Sum(file => file.ValuesKept) > 150, $"Only {files.Sum(file => file.ValuesKept)} formulas with a sheet in them were there when one changed.");
        Assert.True(files.Sum(file => file.Undone) > 500 && files.Sum(file => file.Redone) > 500 && files.Sum(file => file.Uncalculated) > 100, "Too little was undone and done again.");
    }

    private static (List<PlayedFile> Files, Dictionary<StepKind, int> Made) PlayAll(string purpose, StepKind[] kinds)
    {
        var entries = CorpusManifest.Load(s_root).Files.ToList();
        var files = entries.ConvertAll(entry => new PlayedFile(entry.Id, new Random(unchecked((int)Fnv1a($"{purpose} {entry.Id}"))), kinds));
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
            $"{files.Count} files, {files.Sum(file => file.CellsCompared)} cells compared with a whole calculation, {files.Sum(file => file.ValuesKept)} formulas with a sheet kept their value, {files.Sum(file => file.Undone)} steps undone, {files.Sum(file => file.Redone)} done again, {files.Sum(file => file.Uncalculated)} of both without a calculation before the next, {files.Sum(file => file.TakenBack)} taken back, {files.Sum(file => file.Released)} formulas let go of; {tally}"));
        foreach (var kind in kinds.Distinct())
        {
            var (done, not) = (made.GetValueOrDefault(kind), refused[kind].Count());
            TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{kind}: made {done}, refused {not} ({(done + not == 0 ? 0 : 100.0 * not / (done + not)):0} %) {string.Join(", ", refused[kind].CountBy(each => each).OrderBy(each => each.Key).Select(each => $"{each.Key} {each.Value}"))}"));
        }

        var problems = files.Where(file => file.Problem is not null).Select(file => file.Problem![..Math.Min(1500, file.Problem!.Length)]).ToList();
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        return (files, made);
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

    private sealed class PlayedFile(string id, Random random, StepKind[] played)
    {
        /// <summary>What a save makes of the workbook after each step that is done, the opened one first, with the ids its sheets have here: a file has others.</summary>
        private readonly List<(Workbook Saved, SheetId[] Ids)> _states = [];

        /// <summary>What each of these steps was.</summary>
        private readonly List<string> _steps = [];

        // The cells of each state whose formulas could not be calculated.
        private readonly List<HashSet<(int Sheet, CellRef At)>> _stale = [];

        private int _at;

        public string Id => id;

        public string Label { get; private set; } = string.Empty;

        public string? Problem { get; set; }

        public List<StepKind> Made { get; } = [];

        public List<(StepKind Kind, EditRefusal Refusal)> Refused { get; } = [];

        public OracleTally Tally { get; } = new();

        public long CellsCompared { get; private set; }

        /// <summary>The formulas with a sheet in them whose value was the same after a sheet got another name or place.</summary>
        public long ValuesKept { get; private set; }

        /// <summary>The edits that were made and taken back at once.</summary>
        public int TakenBack { get; private set; }

        /// <summary>The formulas that were let go of, with those that fill up their groups.</summary>
        public long Released { get; private set; }

        public int Undone { get; private set; }

        public int Redone { get; private set; }

        /// <summary>The steps back and forth after which nothing was calculated before the next one.</summary>
        public int Uncalculated { get; private set; }

        public void Play(byte[] content)
        {
            using var file = Open(content);
            using var twinFile = Open(content);
            var (book, twin) = (new EditBook(file.Workbook), new EditBook(twinFile.Workbook));
            book.ReleaseAlways();
            CalculateWhole(book);
            CalculateWhole(twin);
            Keep(book, file);
            var steps = new EditSteps(book, random);
            StepKind[] kinds = [.. played];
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
            Released = book.Editor.ReleasedFormulas;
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
            if (EditSteps.OfSheets.Contains(step.Kind))
            {
                // A sheet that was taken back has used its id, and the steps name the sheets of both workbooks by the same ids.
                twin.Editor.Options = new EditOptions(MaxSteps: 1_000, MaxBytes: 0);
                Assert.Equal(tooLarge.Refusal, step.Make(twin).Refusal);
                twin.Editor.Options = new EditOptions();
            }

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
            _stale.RemoveRange(_at + 1, _stale.Count - _at - 1);
            _steps.RemoveRange(_at, _steps.Count - _at);
            book.Run();
            CalculateWhole(twin);
            Keep(book, file);
            _steps.Add(step.Where);
            _at++;
            Compare(book, twin, file);
            if (step.Kind is StepKind.RenameSheet or StepKind.MoveSheet)
            {
                AssertSameValues(_states[_at - 1], book);
            }

            return EditRefusal.None;
        }

        // The twin follows a sheet with the same code, so a formula that was forgotten would be wrong in both. But no value depends on what a sheet is called or where it is.
        private void AssertSameValues((Workbook Saved, SheetId[] Ids) before, EditBook book)
        {
            foreach (var (sheet, sheetId) in before.Saved.Sheets.Zip(before.Ids))
            {
                var now = book.Workbook.Sheet(sheetId);
                foreach (var at in now.Cells.CellsInRowOrder().Where(at => book.Calculator.StateOf(sheetId, at) == CellState.Current))
                {
                    var (then, value) = (sheet.Cells.Get(at.Row, at.Col), now.Cells.Get(at.Row, at.Col));
                    Assert.True(then == value || IsWithoutName(then, value), $"{Label}: sheet {now.Index + 1} {at} has another value than before.");
                    ValuesKept += now.Cells.Formula(at.Row, at.Col) >= 0 && now.FormulaText(at)!.Contains('!', StringComparison.Ordinal) ? 1 : 0;
                }
            }
        }

        private void AssertNothingChanged(string marks, object styles, EditBook book, XlsxFile file)
        {
            Assert.Equal(marks, book.Marks());
            Assert.Equal(styles, book.Workbook.Styles.Mark());
            AssertIsState(file.Workbook, Label + ", refused");
        }

        private void Go(int steps, bool isBack, EditBook book, EditBook twin, XlsxFile file)
        {
            for (var uncalculated = Together(); steps > 0; steps--)
            {
                Label = $"{Id}, {(isBack ? "undo" : "redo")} of {_steps[isBack ? _at - 1 : _at]}";
                foreach (var each in (EditBook[])[book, twin])
                {
                    Assert.Equal(EditRefusal.None, (isBack ? each.Editor.Undo() : each.Editor.Redo()).Refusal);
                }

                CalculateWhole(twin);
                (_at, Undone, Redone) = isBack ? (_at - 1, Undone + 1, Redone) : (_at + 1, Undone, Redone + 1);
                if (uncalculated > 0 && steps > 1)
                {
                    uncalculated--;
                    Uncalculated++;
                    continue;
                }

                uncalculated = Together();
                book.Run();
                AssertIsState(file.Workbook, Label, [.. KeptValues(book), .. EmptiedResults(_states[_at].Saved, file.Workbook)]);
                Compare(book, twin, file);
            }
        }

        // How many steps come before one that something is calculated after.
        private int Together() => random.Next(3) == 0 ? 1 + random.Next(3) : 0;

        private void Compare(EditBook book, EditBook twin, XlsxFile file)
        {
            CalculationOracle.AssertSameResults(twin.Workbook, twin.Calculator, book.Workbook, book.Calculator, Label, Tally);
            CellsCompared += SavedBook.AssertEqualToFull(book, file, _states[_at].Saved, Label);
        }

        // The formats that an edit has added to the tables of the workbook stay there when it is undone (Docs/DECISIONS.md): they are behind the ones that were there, and no
        // cell has them. Nothing else may differ: neither a format that was there nor one that is gone.
        private void AssertIsState(Workbook now, string label, IEnumerable<string>? others = null)
        {
            var (then, styles) = (_states[_at].Saved.Styles, now.Styles);
            var expected = new List<string>(others ?? []) { "workbook: calc settings" };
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
            foreach (var (before, sheet) in _states[_at].Saved.Sheets.Zip(now.Sheets).Where(each => each.Second.Cells.HasErrorsWithoutName()))
            {
                expected.AddRange(sheet.Cells.CellsInRowOrder()
                    .Where(at => IsWithoutName(before.Cells.Get(at.Row, at.Col), sheet.Cells.Get(at.Row, at.Col)))
                    .Select(at => $"sheet {sheet.Index + 1} {at}: value"));
            }

            // A save selects the active sheet and gives a file without views one when another sheet than the first is active. An undo brings the sheet back and leaves both to
            // the next save.
            expected.AddRange(_states[_at].Saved.Sheets.Zip(now.Sheets)
                .Where(each => each.First.View != each.Second.View && WithoutSelection(each.First.View) == WithoutSelection(each.Second.View))
                .Select(each => $"sheet {each.Second.Index + 1}: view"));
            if (WithoutViews(_states[_at].Saved).SequenceEqual(WithoutViews(now)))
            {
                expected.Add("workbook: unknown element count");
                expected.AddRange(now.Unknown.Elements.Select((_, i) => string.Create(CultureInfo.InvariantCulture, $"workbook: unknown element {i + 1}")));
            }

            Assert.Equal(_states[_at].Ids, now.Sheets.Select(sheet => sheet.Id));
            var differences = WorkbookComparer.Differences(_states[_at].Saved, now, limit: 100_000).Except(expected).ToList();
            Assert.True(differences.Count == 0, label + ": " + string.Join("; ", differences.Take(4)));
        }

        private void Keep(EditBook book, XlsxFile file)
        {
            _states.Add((SavedBook.Of(file), [.. file.Workbook.Sheets.Select(sheet => sheet.Id)]));
            _stale.Add([.. StaleCells(book)]);
        }

        // A formula that cannot be calculated keeps its last value by design, and which one that is depends on the steps after which something was calculated. So where one
        // could not be calculated when the state was kept, and cannot be now, its value may be another one. No calculator calls such a value current, and Compare asks for the
        // same formula and the same state as in the twin.
        private IEnumerable<string> KeptValues(EditBook book)
        {
            foreach (var (sheet, at) in StaleCells(book).Where(_stale[_at].Contains))
            {
                yield return $"sheet {sheet + 1} {at}: kind";
                yield return $"sheet {sheet + 1} {at}: value";
            }
        }

        // A cell that a result has made goes on to look as it did when a calculation empties it, and so it is there with that style, also when its row has the same. Whether
        // one was made and emptied depends on what was calculated between the steps. It has to be empty in both, and to look the same.
        private static IEnumerable<string> EmptiedResults(Workbook then, Workbook now) =>
            from pair in then.Sheets.Zip(now.Sheets)
            from at in pair.First.Cells.CellsInRowOrder().Concat(pair.Second.Cells.CellsInRowOrder())
            where pair.First.Cells.Contains(at.Row, at.Col) != pair.Second.Cells.Contains(at.Row, at.Col)
                && IsEmpty(pair.First, at) && IsEmpty(pair.Second, at) && EditBook.Shown(pair.First, at) == EditBook.Shown(pair.Second, at)
            select $"sheet {pair.Second.Index + 1} {at}: style";

        private static SheetView WithoutSelection(SheetView view) => view with { Xml = view.Xml is { } xml ? Regex.Replace(xml, " tabSelected=\"[^\"]*\"", string.Empty) : null };

        // Views that say nothing are as good as none.
        private static IEnumerable<string> WithoutViews(Workbook workbook) =>
            workbook.Unknown.Elements
                .Where(each => each.LocalName != "bookViews" || XElement.Parse(each.Xml).DescendantsAndSelf().Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                .Select(each => each.Xml);

        // An error that a file has no name for, and what the file says instead.
        private static bool IsWithoutName(CellValue inFile, CellValue value) => value.Kind == CellKind.Error && value.Error.IsWithoutName() && inFile == CellValue.Err(CellError.Value);

        private static bool IsEmpty(Worksheet sheet, CellRef at) => sheet.Cells.Get(at.Row, at.Col).Kind == CellKind.Empty && sheet.Cells.Formula(at.Row, at.Col) < 0;

        private static IEnumerable<(int Sheet, CellRef At)> StaleCells(EditBook book) =>
            from sheet in book.Workbook.Sheets
            from at in sheet.Cells.CellsInRowOrder()
            where book.Calculator.StateOf(sheet.Id, at) == CellState.Stale
            select (sheet.Index, at);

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
