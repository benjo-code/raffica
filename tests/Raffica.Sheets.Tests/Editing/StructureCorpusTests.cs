using System.Collections.Concurrent;
using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>Insertions and deletions in every workbook of the corpus.</summary>
[Collection(WallClockGroup.Name)]
public sealed class StructureCorpusTests
{
    private static readonly string s_root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    [Fact]
    public void InsertThenDeleteGivesTheOriginalWorkbook()
    {
        var (problems, refusals, done) = (new ConcurrentBag<string>(), new ConcurrentDictionary<string, int>(), new ConcurrentDictionary<string, int>());
        var allSmaller = 0;
        Parallel.ForEach(CorpusManifest.Load(s_root).Files.Where(entry => !CorpusEntry.IsCsv(entry.Path)), entry =>
        {
            var content = File.ReadAllBytes(CorpusCheck.Resolve(s_root, entry.Path)!);
            var (original, book) = (Open(content), new EditBook(Open(content)));
            foreach (var calculator in (Calculator[])[CalculationOracle.NewCalculator(original), book.Calculator])
            {
                Assert.True(calculator.Prepare(() => false));
                calculator.MarkAll();
                CalculationOracle.Run(calculator);
            }

            var smaller = 0;
            var random = new Random(unchecked((int)Fnv1a(entry.Id)));
            foreach (var (sheet, area, insert, delete) in Shifts(original, random))
            {
                var label = string.Create(CultureInfo.InvariantCulture, $"{entry.Id}, sheet {sheet + 1}, {insert} {area}");
                try
                {
                    var marks = book.Marks();
                    if (book.Editor.Insert(Nth(sheet), area, insert) is { IsDone: false } refused)
                    {
                        refusals.AddOrUpdate($"{entry.Id} {refused.Refusal}", 1, (_, count) => count + 1);
                        Assert.Equal(marks, book.Marks());
                        continue;
                    }

                    done.AddOrUpdate(entry.Id, 1, (_, count) => count + 1);
                    Assert.Single(book.Workbook.Changes);
                    book.Run();
                    marks = book.Marks();
                    if (book.Editor.Delete(Nth(sheet), area, delete) is { IsDone: false } kept)
                    {
                        // A formula that Excel writes anew in a way that Sheets does not know, or cells of rows that a filter hides, which Excel does not delete.
                        refusals.AddOrUpdate($"{entry.Id} deletion {kept.Refusal}", 1, (_, count) => count + 1);
                        Assert.Equal(marks, book.Marks());
                        Assert.Equal(FilteredRows.AreIn(book.Workbook.Sheets[sheet], area) ? EditRefusal.HiddenByFilter : EditRefusal.CannotMove, kept.Refusal);
                        Assert.Equal(EditRefusal.None, book.Editor.Undo().Refusal);
                        book.Run();
                        AssertOriginal(label + " and undo", isUndone: true, sheet, area, insert, delete);
                        continue;
                    }

                    book.Run();
                    AssertOriginal(label + " and deletion", isUndone: false, sheet, area, insert, delete);
                    Assert.Equal(2, book.Workbook.Changes.Count);

                    // Each way back leads to the original too, whatever was calculated meanwhile.
                    Assert.Equal(EditRefusal.None, book.Editor.Undo().Refusal);
                    Assert.Equal(EditRefusal.None, book.Editor.Undo().Refusal);
                    book.Run();
                    AssertOriginal(label + " and two undos", isUndone: true, sheet, area, insert, delete);
                    Assert.Empty(book.Workbook.Changes);
                    Assert.Equal(0, book.Editor.Failures);
                }
                catch (Exception ex)
                {
                    problems.Add($"{label}: {ex.GetType().Name} {ex.Message} {ex.StackTrace}");
                    return;
                }
            }

            Interlocked.Add(ref allSmaller, smaller);

            void AssertOriginal(string label, bool isUndone, int sheet, CellRange area, ShiftKind insert, ShiftKind delete)
            {
                var differences = WorkbookComparer.Differences(original, book.Workbook, limit: 100_000).ToList();
                if (isUndone || differences.Count == 0)
                {
                    Assert.True(differences.Count == 0, label + ": " + string.Join("; ", differences.Take(3)));
                    return;
                }

                // Where Excel makes a range smaller for good when a part of its cells goes, the values follow.
                Shift[] shifts = [new(Nth(sheet), insert, area), new(Nth(sheet), delete, area)];
                var formulas = original.Sheets.Select(each => Formulas(each, text => shifts.Aggregate(text, (now, shift) => Follow(original, each.Index, now, shift)))).ToList();
                var names = original.Names.Select(name => shifts.Aggregate(name.Formula, (now, shift) => FollowName(original, name.Sheet, now, shift))).ToList();
                var areSame = original.Sheets.Zip(formulas).All(pair => Formulas(pair.First, text => text).SequenceEqual(pair.Second)) && original.Names.Select(name => name.Formula).SequenceEqual(names);
                Assert.Equal(names, book.Workbook.Names.Select(name => name.Formula));
                smaller += areSame ? 0 : 1;

                // Ways to say the same: which cells share a formula, which columns have one element together, and whether an empty cell that looks as its column does is there.
                differences.RemoveAll(each => each.EndsWith(": formula", StringComparison.Ordinal) || each.Contains(": column ", StringComparison.Ordinal)
                    || ((each.EndsWith(": blank cell", StringComparison.Ordinal) || each.EndsWith(": style", StringComparison.Ordinal)) && LooksTheSame(original, book.Workbook, each))
                    || (!areSame && (each.StartsWith("workbook: name ", StringComparison.Ordinal) || each.EndsWith(": value", StringComparison.Ordinal) || each.EndsWith(": kind", StringComparison.Ordinal))));
                Assert.True(differences.Count == 0, label + ": " + string.Join("; ", differences.Take(3)));
                foreach (var (expected, actual) in original.Sheets.Zip(book.Workbook.Sheets))
                {
                    Assert.Equal(formulas[expected.Index].ConvertAll(Text), Formulas(actual, text => text).ConvertAll(Text));
                    Assert.Equal(ColumnsOf(expected).Take(CellRef.MaxColumns - 3), ColumnsOf(actual).Take(CellRef.MaxColumns - 3));
                }

                // An array can fill other cells with a smaller range.
                string Text(string formula) => areSame ? formula : formula[..(formula.LastIndexOf(' ') is > 0 and var end ? end : formula.Length)];
            }
        });

        foreach (var (what, count) in refusals.OrderBy(each => each.Key, StringComparer.Ordinal))
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {count}");
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(", ", done.OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => $"{each.Key} {each.Value}")));
        TestContext.Current.TestOutputHelper?.WriteLine($"Smaller ranges after {allSmaller}.");
        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems.Order(StringComparer.Ordinal).Select(problem => problem[..Math.Min(1200, problem.Length)])));
        Assert.True(done.Count >= 35 && done.Values.Sum() > 800, "Too little was done to prove anything.");
    }

    private static IEnumerable<(int Sheet, CellRange Area, ShiftKind Insert, ShiftKind Delete)> Shifts(Workbook workbook, Random random)
    {
        foreach (var sheet in workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).Take(6))
        {
            var used = sheet.Cells.CellsInRowOrder().Select(cell => (cell.Row, cell.Col)).Aggregate((Row: 3, Col: 3), (most, cell) => (Math.Max(most.Row, cell.Row), Math.Max(most.Col, cell.Col)));
            for (var i = 0; i < 12; i++)
            {
                var at = new CellRef(i == 0 ? 0 : random.Next(used.Row + 2), i == 0 ? 0 : random.Next(used.Col + 2));
                var area = new CellRange(at, new CellRef(at.Row + random.Next(4), at.Col + random.Next(3)));
                var (insert, delete) = (i % 4) switch
                {
                    0 => (ShiftKind.InsertRows, ShiftKind.DeleteRows),
                    1 => (ShiftKind.InsertColumns, ShiftKind.DeleteColumns),
                    2 => (ShiftKind.InsertCellsDown, ShiftKind.DeleteCellsUp),
                    _ => (ShiftKind.InsertCellsRight, ShiftKind.DeleteCellsLeft),
                };
                yield return (sheet.Index, area, insert, delete);
            }
        }
    }

    private static List<string> Formulas(Worksheet sheet, Func<string, string> follow) => sheet.IsLoaded
        ? [.. sheet.FormulaCells(new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)))
            .Select(at => (At: at, Formula: sheet.Formulas[sheet.Cells.Formula(at.Row, at.Col)]))
            .Select(each => $"{each.At}={follow(sheet.FormulaText(each.At)!)} {(each.Formula.Kind is FormulaKind.Normal or FormulaKind.Shared ? null : each.Formula.Kind + " " + each.Formula.Range)}")]
        : [];

    private static string Follow(Workbook workbook, int sheet, string text, Shift shift) => ReferenceRewrite.TryRewrite(text, Nth(sheet), shift, workbook, out var now) ? now : "refused";

    private static string FollowName(Workbook workbook, SheetId? sheet, string text, Shift shift) => ReferenceRewrite.TryRewriteName(text, sheet, shift, workbook, out var now) ? now : "refused";

    private static bool LooksTheSame(Workbook expected, Workbook actual, string difference)
    {
        // "sheet 1 B3: blank cell"
        var words = difference.Split(' ');
        Assert.True(CellRef.TryParse(words[2].TrimEnd(':'), out var at));
        var sheet = int.Parse(words[1], CultureInfo.InvariantCulture) - 1;
        return EditBook.Shown(expected.Sheets[sheet], at) == EditBook.Shown(actual.Sheets[sheet], at);
    }

    /// <summary>What each column of a sheet looks like.</summary>
    private static List<string> ColumnsOf(Worksheet sheet)
    {
        var columns = Enumerable.Repeat(string.Empty, CellRef.MaxColumns).ToList();
        foreach (var column in sheet.Columns)
        {
            var text = $"{column.Width} {column.CustomWidth} {column.Hidden} {column.Style} {string.Join(' ', column.OtherAttributes)}";
            for (var i = column.Min; i <= column.Max; i++)
            {
                columns[i] = text;
            }
        }

        return columns;
    }

    private static uint Fnv1a(string text) => text.Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619));

    private static Workbook Open(byte[] content)
    {
        using var file = XlsxFile.Open(content.AsMemory());
        file.ReadAll();
        return file.Workbook;
    }
}
