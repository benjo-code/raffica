using System.Collections.Concurrent;
using System.Globalization;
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
/// Shifts of every kind over cells in use, and in a run of their own moves, copies and fills, mixed with values, formulas, hidden rows, undo and redo, in every workbook of the corpus. Again and again the workbook is
/// saved, read and calculated whole: what the editor's workbook calls current is the same there. In the end every step is undone and done again.
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class StructureOracleTests
{
    private const int Steps = 40;

    private static readonly string s_root = Path.Combine(TestData.Root, "testdata", "sheets-corpus");

    private static readonly ShiftKind[] s_kinds =
    [
        ShiftKind.InsertRows, ShiftKind.InsertColumns, ShiftKind.InsertCellsDown, ShiftKind.InsertCellsRight,
        ShiftKind.DeleteRows, ShiftKind.DeleteColumns, ShiftKind.DeleteCellsUp, ShiftKind.DeleteCellsLeft,
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public void WhatIsCurrentAfterShiftsIsWhatAFullCalculationGives(int stepsPerSave)
    {
        var (made, compared, undone) = Run(stepsPerSave, string.Empty, Edit);
        Assert.True(made.Where(each => each.Key is "Insert" or "Delete").Sum(each => each.Value) > 700 && undone > 900 && compared > 40_000, "Too little was done to prove anything.");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public void WhatIsCurrentAfterMovesAndCopiesIsWhatAFullCalculationGives(int stepsPerSave)
    {
        var (made, compared, undone) = Run(stepsPerSave, "moves ", MoveOrCopy);
        Assert.True(made.GetValueOrDefault("Move") > 300 && made.GetValueOrDefault("Copy") > 200 && made.GetValueOrDefault("Fill") > 100 && undone > 700 && compared > 30_000, "Too little was done to prove anything.");
    }

    private static (IReadOnlyDictionary<string, int> Made, long Compared, int Undone) Run(int stepsPerSave, string seed, Func<EditBook, Random, (string What, EditOutcome Outcome)> edit)
    {
        var problems = new ConcurrentBag<string>();
        var made = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var refusals = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var (compared, undone) = (0L, 0);
        Parallel.ForEach(CorpusManifest.Load(s_root).Files.Where(entry => !CorpusEntry.IsCsv(entry.Path)), entry =>
        {
            using var file = XlsxFile.Open(File.ReadAllBytes(CorpusCheck.Resolve(s_root, entry.Path)!).AsMemory());
            file.ReadAll();
            if (file.Workbook.Sheets.Sum(sheet => (long)sheet.Cells.CellsInRowOrder().Count()) > 100_000)
            {
                return;
            }

            var book = new EditBook(file.Workbook);
            book.Calculator.MarkAll();
            book.Run();
            var label = entry.Id;
            try
            {
                var before = Saved(file);
                var random = new Random(unchecked((int)Fnv1a($"{seed}{stepsPerSave} {entry.Id}")));
                for (var step = 0; step < Steps; step++)
                {
                    var (what, outcome) = edit(book, random);
                    label = string.Create(CultureInfo.InvariantCulture, $"{entry.Id}, step {step + 1}, {what}");
                    if (outcome.IsDone)
                    {
                        made.AddOrUpdate(Kind(what), 1, (_, count) => count + 1);
                        book.Run();
                    }
                    else
                    {
                        refusals.AddOrUpdate($"{Kind(what)} {outcome.Refusal}", 1, (_, count) => count + 1);
                    }

                    if ((step + 1) % stepsPerSave == 0 && Saved(file) is { } saved)
                    {
                        Interlocked.Add(ref compared, AssertEqualToFull(book, file, saved, label));
                    }
                }

                var (last, count) = (Saved(file, $"shifted-{seed.Trim()}{stepsPerSave}-{entry.Id}"), 0);
                while (book.Editor.CanUndo)
                {
                    Assert.Equal(EditRefusal.None, book.Editor.Undo().Refusal);
                    Interlocked.Increment(ref undone);
                    count++;
                }

                label = entry.Id + ", all undone";
                book.Run();
                AssertSame(before, Saved(file), label);
                for (; count > 0; count--)
                {
                    Assert.Equal(EditRefusal.None, book.Editor.Redo().Refusal);
                }

                label = entry.Id + ", all done again";
                book.Run();
                AssertSame(last, Saved(file), label);
                Assert.Equal(0, book.Editor.Failures);
            }
            catch (Exception ex)
            {
                problems.Add($"{label}: {ex.GetType().Name} {ex.Message} {ex.StackTrace}");
            }
        });

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{compared} cells compared, {undone} steps undone; {string.Join(", ", made.OrderBy(each => each.Key))}; refused {string.Join(", ", refusals.OrderBy(each => each.Key))}");
        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems.Order(StringComparer.Ordinal).Select(problem => problem[..Math.Min(1500, problem.Length)])));
        return (made, compared, undone);
    }

    // "InsertRows A1 of sheet 1" is an "Insert".
    private static string Kind(string what) => string.Concat(what.Take(1).Concat(what.Skip(1).TakeWhile(char.IsAsciiLetterLower)));

    private static (string What, EditOutcome Outcome) MoveOrCopy(EditBook book, Random random)
    {
        var kind = random.Next(20);
        if (kind < 6)
        {
            return Edit(book, random);
        }

        var sheets = book.Workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).Take(3).ToList();
        var (sheet, other) = (sheets[random.Next(sheets.Count)], sheets[random.Next(sheets.Count)]);
        var used = sheet.Cells.CellsInRowOrder().Aggregate((Row: 6, Col: 4), (most, cell) => (Math.Max(most.Row, Math.Min(cell.Row, 200)), Math.Max(most.Col, Math.Min(cell.Col, 40))));
        var cells = AreaAt(random, used, 5, 3);
        var to = AreaAt(random, used, 8, 6);
        if (kind >= 13 && sheet.Cells.CellsInRowOrder().Take(2_000).ToList() is { Count: > 0 } filled)
        {
            // A copy or a fill of nothing onto nothing would prove nothing.
            var start = filled[random.Next(filled.Count)];
            cells = new CellRange(new CellRef(start.Row, start.Col), new CellRef(start.Row + cells.Last.Row - cells.First.Row, start.Col + cells.Last.Col - cells.First.Col));
        }

        switch (kind)
        {
            case < 13:
                (cells, to) = random.Next(6) switch
                {
                    0 => (EditBook.Rows($"A{cells.First.Row + 1}:A{cells.Last.Row + 1}"), to with { First = to.First with { Col = 0 } }),
                    1 => (new CellRange(cells.First with { Row = 0 }, cells.Last with { Row = CellRef.MaxRows - 1 }), to with { First = to.First with { Row = 0 } }),
                    _ => (cells, to),
                };
                return ($"Move {cells} of sheet {sheet.Index + 1} to {to.First} of sheet {other.Index + 1}", book.Editor.Move(sheet.Index, cells, other.Index, to.First));
            case < 17:
                var what = Enum.GetValues<PasteWhat>()[random.Next(5)];
                return ($"Copy {what} {cells} of sheet {sheet.Index + 1} to {to} of sheet {other.Index + 1}", book.Editor.Copy(sheet.Index, cells, other.Index, to, what));
            case 17:
                return ($"Fill down {cells} of sheet {sheet.Index + 1}", book.Editor.FillDown(sheet.Index, cells));
            case 18:
                return ($"Fill right {cells} of sheet {sheet.Index + 1}", book.Editor.FillRight(sheet.Index, cells));
            default:
                var by = 1 + random.Next(6);
                var target = random.Next(4) switch
                {
                    0 => cells with { Last = cells.Last with { Row = cells.Last.Row + by } },
                    1 => cells with { Last = cells.Last with { Col = cells.Last.Col + by } },
                    2 => cells with { First = cells.First with { Row = Math.Max(0, cells.First.Row - by) } },
                    _ => cells with { First = cells.First with { Col = Math.Max(0, cells.First.Col - by) } },
                };
                return ($"Fill {cells} of sheet {sheet.Index + 1} to {target}", book.Editor.Fill(sheet.Index, cells, target, CultureInfo.InvariantCulture));
        }
    }

    private static CellRange AreaAt(Random random, (int Row, int Col) used, int rows, int columns)
    {
        var at = new CellRef(random.Next(used.Row + 2), random.Next(used.Col + 2));
        return new CellRange(at, new CellRef(at.Row + random.Next(rows), at.Col + random.Next(columns)));
    }

    private static (string What, EditOutcome Outcome) Edit(EditBook book, Random random)
    {
        var sheets = book.Workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).Take(3).ToList();
        var sheet = sheets[random.Next(sheets.Count)];
        var used = sheet.Cells.CellsInRowOrder().Aggregate((Row: 6, Col: 4), (most, cell) => (Math.Max(most.Row, Math.Min(cell.Row, 200)), Math.Max(most.Col, Math.Min(cell.Col, 40))));
        var at = new CellRef(random.Next(used.Row + 2), random.Next(used.Col + 2));
        var area = new CellRange(at, new CellRef(at.Row + random.Next(4), at.Col + random.Next(3)));
        var read = new CellRef(random.Next(used.Row), random.Next(used.Col));
        var range = new CellRange(read, new CellRef(read.Row + random.Next(5), read.Col + random.Next(2)));
        switch (random.Next(14))
        {
            case 0:
                return ("undo", book.Editor.Undo());
            case 1:
                return ("redo", book.Editor.Redo());
            case 2:
                return ($"value at {at}", book.Editor.SetValues(sheet.Index, at, new[,] { { CellValue.Num(random.Next(100)) } }));
            case 3 or 4:
                var name = "'" + sheets[random.Next(sheets.Count)].Name.Replace("'", "''", StringComparison.Ordinal) + "'!";
                var which = random.Next(5);
                var text = which switch
                {
                    0 => $"SUM({name}{range})",
                    1 => $"{name}{read}+1",
                    2 => $"SEQUENCE({1 + random.Next(4)})",
                    3 => $"ROW()+COUNT({range})",
                    _ => $"SUM({read}:INDEX({range},1,1))",
                };
                return ($"formula {which} at {at} of {range}", book.Editor.SetFormula(sheet.Index, at, text));
            case 5:
                var isHidden = random.Next(2) == 0;
                return (isHidden ? "hidden" : "shown", book.Editor.SetHidden(sheet.Index, at.Row, area.Rows, rows: true, isHidden));
            default:
                var kind = s_kinds[random.Next(s_kinds.Length)];
                return ($"{kind} {area} of sheet {sheet.Index + 1}", s_kinds.Take(4).Contains(kind) ? book.Editor.Insert(sheet.Index, area, kind) : book.Editor.Delete(sheet.Index, area, kind));
        }
    }

    /// <summary>The workbook as a save writes it, null when the save is refused: something in a drawing or a note cannot follow.</summary>
    private static Workbook? Saved(XlsxFile file, string? keptAs = null)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "copy.xlsx");
        try
        {
            file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent)).GetAwaiter().GetResult();
        }
        catch (XlsxSaveException ex) when (ex.Problem == XlsxSaveProblem.CellsMoved)
        {
            return null;
        }

        var saved = File.ReadAllBytes(path);
        if (keptAs is not null)
        {
            EditBook.KeepForExcel(keptAs, saved);
        }

        using var copy = XlsxFile.Open(saved.AsMemory());
        copy.ReadAll();
        return copy.Workbook;
    }

    private static void AssertSame(Workbook? expected, Workbook? actual, string label)
    {
        if (expected is not null && actual is not null)
        {
            // A save of a changed workbook asks for a calculation.
            var differences = WorkbookComparer.Differences(expected, actual, limit: 100_000).Where(each => each != "workbook: calc settings").ToList();
            Assert.True(differences.Count == 0, label + ": " + string.Join("; ", differences.Take(4)));
        }
    }

    private static long AssertEqualToFull(EditBook book, XlsxFile file, Workbook saved, string label)
    {
        // A file that asks for a calculation says that the values of formulas that cannot be calculated belong to nothing. It says so of all of them when one is stale,
        // so a cell whose value stands on another of them is compared with a calculation that trusts the file.
        var calculator = Calculated(saved, fullCalcOnLoad: !book.Calculator.CachedValuesAreCurrent);
        (Workbook Workbook, Calculator Calculator)? trusting = null;
        var compared = 0L;
        foreach (var (sheet, full) in book.Workbook.Sheets.Zip(saved.Sheets))
        {
            Assert.Equal(sheet.Cells.CellsInRowOrder().Where(at => !IsEmpty(sheet, at)), full.Cells.CellsInRowOrder().Where(at => !IsEmpty(full, at)));
            foreach (var at in sheet.Cells.CellsInRowOrder())
            {
                var (state, fullState, other) = (book.Calculator.StateOf(sheet.Index, at), calculator.StateOf(full.Index, at), full);
                Assert.Equal(sheet.FormulaText(at), full.FormulaText(at));
                if (state != CellState.Stale && fullState == CellState.Stale && saved.Calc.FullCalcOnLoad)
                {
                    if (trusting is null)
                    {
                        var second = Saved(file)!;
                        trusting = (second, Calculated(second, fullCalcOnLoad: false));
                    }

                    (fullState, other) = (trusting.Value.Calculator.StateOf(full.Index, at), trusting.Value.Workbook.Sheets[full.Index]);
                }

                Assert.True(state == fullState, $"{label}: sheet {sheet.Index + 1} {at} is {state}, a full calculation says {fullState}");
                if (state == CellState.Current)
                {
                    compared++;
                    Assert.True(sheet.Cells.Get(at.Row, at.Col) == other.Cells.Get(at.Row, at.Col), $"{label}: sheet {sheet.Index + 1} {at} has another value than after a full calculation");
                }
            }
        }

        return compared;

        static Calculator Calculated(Workbook workbook, bool fullCalcOnLoad)
        {
            workbook.Calc = workbook.Calc with { FullCalcOnLoad = fullCalcOnLoad };
            var calculator = CalculationOracle.NewCalculator(workbook);
            calculator.MarkAll();
            CalculationOracle.Run(calculator);
            return calculator;
        }

        static bool IsEmpty(Worksheet sheet, CellRef at) => sheet.Cells.Get(at.Row, at.Col).Kind == CellKind.Empty && sheet.Cells.Formula(at.Row, at.Col) < 0;
    }

    private static uint Fnv1a(string text) => text.Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619));
}
