using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>What is calculated, and what is called current, when sheets are added, renamed, deleted and moved, and when that is taken back.</summary>
public sealed class SheetChangeCalculationTests
{
    private static readonly string[] s_changes = ["insert", "rename", "case", "delete", "delete last", "move"];

    public static TheoryData<string, bool> ChangesAndRuns()
    {
        var data = new TheoryData<string, bool>();
        foreach (var change in s_changes)
        {
            data.Add(change, true);
            data.Add(change, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ChangesAndRuns))]
    public void AfterEachSheetChangeTheResultsEqualAFullCalculation(string change, bool isCalculatedBetween)
    {
        var (book, twin) = (new SheetBook(Filled()), new SheetBook(Filled()));
        book.Open();
        var tally = new OracleTally();
        foreach (var step in new[] { "", "undo", "redo", "undo" })
        {
            foreach (var each in new[] { book, twin })
            {
                _ = step switch
                {
                    "undo" => each.Undo(),
                    "redo" => each.Redo(),
                    _ => each.Change(change),
                };
            }

            if (isCalculatedBetween || step == "redo")
            {
                book.AssertEqualToFull(twin, $"{change} {step}", tally);
            }
        }

        book.AssertEqualToFull(twin, change, tally);
        Assert.True(tally.SaidCurrent > 0 && tally.Spills > 0, tally.ToString());
        Assert.Equal(tally.Comparisons, tally.SaidCurrent);
    }

    // With values typed, calculations that are interrupted or left out, and changes before the formulas were read again.
    [Fact]
    public void AnyOrderOfChangesGivesTheResultsOfAFullCalculation()
    {
        var tally = new OracleTally();
        for (var seed = 1; seed <= 60; seed++)
        {
            var random = new Random(seed);
            var (book, twin) = (new SheetBook(Filled()), new SheetBook(Filled()));
            if (seed % 2 == 0)
            {
                book.Open();
            }

            var steps = new List<string>();
            for (var i = 0; i < 25; i++)
            {
                var kind = random.Next(12);
                var (change, seedOfChange) = (s_changes[random.Next(s_changes.Length)], random.Next());
                steps.Add($"{kind} {change}");
                switch (kind)
                {
                    case < 4:
                        Assert.Equal(twin.Change(change, seedOfChange), book.Change(change, seedOfChange));
                        break;
                    case < 6:
                        Assert.Equal(twin.Undo(), book.Undo());
                        break;
                    case 6:
                        Assert.Equal(twin.Redo(), book.Redo());
                        break;
                    case 7 or 8:
                        twin.Type(seedOfChange);
                        book.Type(seedOfChange);
                        break;
                    case 9:
                        var left = random.Next(40);
                        book.Calculator.Run(() => left-- <= 0);
                        break;
                    case 10:
                        book.Calculator.MarkAll();
                        break;
                    default:
                        book.AssertEqualToFull(twin, $"seed {seed}: {string.Join(", ", steps)}", tally);
                        break;
                }
            }

            book.AssertEqualToFull(twin, $"seed {seed}: {string.Join(", ", steps)}", tally);
        }

        Assert.True(tally is { Comparisons: > 100, Spills: > 50 }, tally.ToString());
    }

    [Theory]
    [InlineData("insert")]
    [InlineData("rename")]
    [InlineData("move")]
    public void AStaleCellStaysStaleAfterAMove(string change)
    {
        var book = new SheetBook(new CalculatedBook("Home", "Data", "Last").Fill("A1", 1).Fill("B1", "=MEDIAN(A1)", 7).Fill("C1", "=B1+1", 8).Fill("D1", "=MEDIAN(Z1)", 9).Fill("E1", "=A1+1", 2));
        book.Open();
        book.Cells.EditAndRun("A1", 5);
        Assert.Equal("B1=7 Stale, C1=8 Stale, D1=9 NotSupported, E1=6 Current", book.Cells.Show("B1", "C1", "D1", "E1"));

        foreach (var hasRun in new[] { false, true })
        {
            if (hasRun)
            {
                book.Run();
            }
            else
            {
                book.Change(change);
            }

            Assert.Equal((CellState.Stale, CellState.Stale), (book.Cells.State("B1"), book.Cells.State("C1")));
            Assert.Equal(2, book.Calculator.NotCurrentCells);
        }

        // What no change has reached is worth what it was, and nothing was calculated for that.
        Assert.Equal("B1=7 Stale, C1=8 Stale, D1=9 NotSupported, E1=6 Current", book.Cells.Show("B1", "C1", "D1", "E1"));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
    }

    [Theory]
    [InlineData("SUM(Home:Last!A1)")]
    [InlineData("SUM('Home:My Sheet'!A1)")]
    [InlineData("SUM(Home:'Last'!A1)")]
    [InlineData("SUM(home : 'Last'!A1)")]
    [InlineData("SUM(A1,Home:'Last'!A1)")]
    [InlineData("SUM(Q1:'Last'!A1)")]
    [InlineData("SUM(B2:Q1:'Last'!A1)")]
    [InlineData("SUM(A1:Home:'Last'!A1)")]
    [InlineData("SUM(A1:A2:Home:'Last'!A1)")]
    [InlineData("SUM([0]Home:Last!A1)")]
    [InlineData("[0]Data!A1")]
    [InlineData("Everywhere")]
    [InlineData("EverywhereElse*2")]
    [InlineData("SHEET()")]
    [InlineData("SHEETS()")]
    [InlineData("MEDIAN(1)+_xlfn.SHEET(Data!A1)")]
    [InlineData("Place")]
    [InlineData("CELL(\"address\",Data!A1)")]
    [InlineData("CELL(\"filename\")")]
    public void AReferenceOverSheetsIsNotCurrentAfterAMove(string formula)
    {
        foreach (var change in s_changes)
        {
            var book = new SheetBook(new CalculatedBook("Home", "Data", "Last", "My Sheet", "Q1").Fill("A1", 1).Fill("B9", "=" + formula, 7).Fill("C9", "=B9+1", 8).Fill("D9", "=A1+1", 2));
            book.Workbook.Names.Add(new DefinedName("Everywhere", null, "SUM(Home:Last!$A$1)", false, []));
            book.Workbook.Names.Add(new DefinedName("EverywhereElse", null, "SUM(Home:'Last'!$A$1)", false, []));
            book.Workbook.Names.Add(new DefinedName("Place", null, "_xlfn.SHEET()", false, []));
            book.Open();
            Assert.Equal("B9=7 NotSupported, C9=8 Current, D9=2 Current", book.Cells.Show("B9", "C9", "D9"));

            // The formula stays as it is, also where a rename or a removal would be refused for it.
            book.Change(change, rewrites: false);
            Assert.NotEqual(CellState.NotSupported, book.Cells.State("B9"));
            Assert.NotEqual(CellState.Current, book.Cells.State("C9"));
            book.Run();

            Assert.Equal($"{change}: B9=7 Stale, C9=8 Stale, D9=2 Current", $"{change}: {book.Cells.Show("B9", "C9", "D9")}");
            Assert.False(book.Calculator.CachedValuesAreCurrent);
        }
    }

    // The two formulas with Q differ only in where they stand, as if they had been filled down.
    [Fact]
    public void ACellInFrontOfAnotherSheetIsARangeUntilThereIsASheetOfThatName()
    {
        var book = new SheetBook(new CalculatedBook("Home", "Last").Fill("A1", 1).Fill("C1", 28).Fill("A2", 2)
            .Fill("B5", "=SUM(Q1:'Home'!A1)").Fill("B6", "=SUM(Q2:'Home'!A2)").Fill("B7", "=SUM(Nowhere:'Home'!A1)"));
        book.Open();
        book.Run();
        Assert.Equal("B5=29 Current, B6=2 Current, B7=#Name Current", book.Cells.Show("B5", "B6", "B7"));

        book.Workbook.InsertSheet(1, "Q1");
        book.Calculator.SheetsChanged();
        book.Run();

        Assert.Equal("B5=29 Stale, B6=2 Current, B7=#Name Current", book.Cells.Show("B5", "B6", "B7"));
    }

    [Fact]
    public void WhatWaitsGoesOnToWaitAndWhatIsGoneDoesNot()
    {
        var book = new SheetBook(new CalculatedBook("Home", "Data", "Last").Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("A1", 1, null, 1).Fill("B1", "=A1+1", 2, 1).Fill("C1", "=MEDIAN(A1)", 1, 1)
            .Fill("D1", "=D1", 0, 1));
        book.Open();
        book.Cells.EditAndRun("A1", 3, 1);
        book.Cells.EditAndRun("D1", "=D1", 1);
        Assert.Equal((CellState.Stale, CellState.Cycle), (book.Cells.State("C1", 1), book.Cells.State("D1", 1)));
        book.Cells.Edit("A1", 5, 0);
        book.Cells.Edit("A1", 5, 1);
        Assert.Equal(3, book.Calculator.WaitingCells);

        book.Change("delete");
        Assert.Equal((CellState.Waiting, 0), (book.Cells.State("B1"), book.Calculator.NotCurrentCells));
        Assert.True(book.Calculator.Prepare(() => false));
        Assert.Equal(1, book.Calculator.WaitingCells);
        book.Run();
        Assert.Equal("B1=6 Current", book.Cells.Show("B1"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.Undo();
        Assert.Equal((CellState.Waiting, CellState.Waiting), (book.Cells.State("B1", 1), book.Cells.State("C1", 1)));
        Assert.False(book.Calculator.CachedValuesAreCurrent);
        book.Run();
        Assert.Equal((CellValue.Num(6), CellState.Current), (book.Cells["B1", 1], book.Cells.State("B1", 1)));
        Assert.Equal((CellState.Stale, CellState.Cycle, 2), (book.Cells.State("C1", 1), book.Cells.State("D1", 1), book.Calculator.NotCurrentCells));
    }

    // The values of the file are old, and the calculation that finds it out is made while the sheet is gone.
    [Fact]
    public void ASheetThatComesBackFollowsWhatWasCalculatedWithoutIt()
    {
        var book = new SheetBook(new CalculatedBook("Home", "Data", "Last").Fill("A1", 1).Fill("B1", "=A1+1", 77).Fill("A1", "=Home!B1", 77, 1).Fill("B1", "=MEDIAN(Home!B1)", 77, 1).Fill("C1", 4, null, 1));
        book.Open();
        book.Change("delete");
        book.Calculator.MarkAll();
        book.Run();
        Assert.Equal(CellValue.Num(2), book.Cells["B1"]);

        book.Undo();
        book.Run();

        Assert.Equal((CellValue.Num(2), CellState.Current), (book.Cells["A1", 1], book.Cells.State("A1", 1)));
        Assert.Equal(CellState.Stale, book.Cells.State("B1", 1));
        Assert.Equal(1, book.Calculator.NotCurrentCells);
    }

    [Fact]
    public void RoomThatADeletedSheetGivesIsTaken()
    {
        var cells = new CalculatedBook("Home", "Data", "Last").Fill("A1", 30).FillDynamic("C1", "=SEQUENCE(A1)");
        for (var row = 1; row <= 80; row++)
        {
            cells.Fill($"B{row}", row, null, 1);
        }

        var book = new SheetBook(cells);
        cells.OpenWithRoomFor(100);
        book.Run();
        Assert.Equal("C1=#Name Stale, C2=- Current", cells.Show("C1", "C2"));

        book.Change("delete");
        book.Run();
        Assert.Equal("C1=1 Current, C30=30 Current", cells.Show("C1", "C30"));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    [Fact]
    public void AnArrayWithoutRoomGoesWithItsSheetAndComesBack()
    {
        var cells = new CalculatedBook("Data", "Home", "Last").Fill("A1", 200).FillDynamic("C1", "=SEQUENCE(A1)").FillArray("E1:E150", "=A1:A150", 1).Fill("A1", "=Data!C1", 1, 1);
        var book = new SheetBook(cells);
        cells.OpenWithRoomFor(100);
        cells.EditAndRun("A1", 300);
        Assert.Equal((CellState.Stale, CellState.Stale), (cells.State("C1"), cells.State("E140")));

        book.Change("delete");
        book.Run();
        Assert.Equal((CellValue.Err(CellError.Ref), 0), (cells["A1"], book.Calculator.NotCurrentCells));
        Assert.True(book.Calculator.CachedValuesAreCurrent);

        book.Undo();
        book.Run();
        Assert.Equal((CellState.Stale, CellState.Stale, CellState.Stale), (cells.State("C1"), cells.State("E140"), cells.State("A1", 1)));

        cells.EditAndRun("A1", 3);
        Assert.Equal("C1:C3", cells.Spill("C1"));
    }

    // C4 wants C4:E4, and the array that is in the way has a size nobody knows.
    [Fact]
    public void ASpillInDoubtGoesWithItsSheetAndComesBack()
    {
        var cells = new CalculatedBook("Data", "Home", "Last").Fill("A1", 2).Fill("B1", "=MEDIAN(A1)", 2).FillDynamic("D2:D4", "=SEQUENCE(B1+1)", 1, 2, 3);
        var book = new SheetBook(cells);
        book.Open();
        cells.EditAndRun("A1", 1);
        cells.EditDynamic("C4", "=SEQUENCE(1,3)");
        book.Run();
        Assert.Equal((CellState.Stale, CellState.Stale), (cells.State("C4"), cells.State("E4")));

        book.Change("delete");
        Assert.Equal(0, book.Calculator.NotCurrentCells);
        book.Run();
        Assert.False(book.Calculator.HasNotCurrent);

        book.Undo();
        book.Run();
        Assert.Equal((CellState.Stale, CellState.Stale), (cells.State("C4"), cells.State("E4")));
    }

    [Fact]
    public void WhatWasToldBeforeTheFormulasWereReadGoesWithItsSheet()
    {
        var cells = new CalculatedBook("Home", "Data", "Last").Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("A1", 1, null, 1).Fill("B1", "=A1+1", 2, 1).Fill("C1", 1, null, 1);
        var book = new SheetBook(cells);
        cells.Edit("A1", 5, 1);
        cells.Edit("C1", "=A1", 1);
        Assert.False(book.Calculator.RunEntered(() => true, (Nth(1), new CellRange(new CellRef(0, 2), new CellRef(0, 2)))));
        Assert.True(book.Calculator.HasEntered);

        book.Change("delete");
        Assert.False(book.Calculator.HasEntered);
        cells.Edit("A1", 5);
        book.Run();
        Assert.Equal("B1=6 Current", cells.Show("B1"));

        book.Undo();
        book.Run();
        Assert.Equal((CellValue.Num(6), CellValue.Num(5)), (cells["B1", 1], cells["C1", 1]));
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // It is deleted before it was read, and comes back before it was: what changed meanwhile is made up for when it is loaded at last.
    [Fact]
    public void ASheetThatWasNotLoadedGoesAndComesBack()
    {
        var book = new SheetBook(new CalculatedBook("Home", "Data", "Last").Fill("A1", 1).Fill("B1", "=A1+1", 2).Fill("A1", "=Home!B1", 2, 1).Fill("B1", "=MEDIAN(1)", 1, 1));
        book.Workbook.Sheets[1].IsLoaded = false;
        book.Open();
        book.Cells.EditAndRun("A1", 4);
        Assert.True(book.Calculator.HasUnknown);

        var data = book.Workbook.Sheets[1];
        var before = book.Workbook.Capture();
        book.Workbook.RemoveSheet(data.Id);
        before.Shrink();
        book.Calculator.SheetsChanged();
        book.Run();
        Assert.Equal((false, true), (book.Calculator.HasUnknown, book.Calculator.CachedValuesAreCurrent));
        book.Cells.EditAndRun("A1", 6);

        before.Restore();
        book.Calculator.SheetsChanged();
        book.Run();
        Assert.False(book.Calculator.CachedValuesAreCurrent);

        data.IsLoaded = true;
        book.Calculator.Reset();
        book.Run();
        Assert.Equal((CellValue.Num(7), CellState.Current, CellState.Stale), (book.Cells["A1", 1], book.Cells.State("A1", 1), book.Cells.State("B1", 1)));
    }

    // "[0]" is the workbook itself: what the formula reads is here, though Sheets does not calculate it.
    [Theory]
    [InlineData("[0]Data!A1", CellState.Stale)]
    [InlineData("[0]!Rate", CellState.Stale)]
    [InlineData("[1]Data!A1", CellState.NotSupported)]
    public void AnEditIsNotMissedByAFormulaThatCallsTheWorkbookByItsNumber(string formula, CellState expected)
    {
        var book = new CalculatedBook("Home", "Data").Fill("A1", 1, null, 1).Fill("B9", "=" + formula, 7).Open();

        book.EditAndRun("A1", 2, 1);

        Assert.Equal((CellValue.Num(7), expected), (book["B9"], book.State("B9")));
    }

    // Nothing but a move: no name means anything else, and the formulas are the same.
    [Fact]
    public void AMoveCalculatesOnlyWhatCanFollowIt()
    {
        var book = new SheetBook(new CalculatedBook("Home", "Data", "Last").Fill("A1", 1).Fill("B1", "=A1+Data!A1", 77).Fill("C1", "=INDIRECT(\"Data!A1\")", 77).Fill("A1", 4, null, 1));
        book.Open();

        book.Change("move");
        book.Run();

        Assert.Equal("B1=77 Current, C1=4 Current", book.Cells.Show("B1", "C1"));
        Assert.Equal(1, book.Calculator.Evaluations);
        Assert.True(book.Calculator.CachedValuesAreCurrent);
    }

    // Everything can change with the sheets here and nothing else: no circle, no formula that Sheets does not calculate, and one spill.
    private static CalculatedBook Filled()
    {
        var book = new CalculatedBook("Home", "Data", "Last")
            .Fill("C1", 5).Fill("A1", "=Data!B1*2").Fill("A2", "=SUM(Data!A1:B1)").Fill("A3", "=Rate*10").Fill("A4", "=INDIRECT(\"Data!A1\")+1").Fill("A5", "=IFERROR(INDIRECT(\"New!A1\")+1,0)")
            .Fill("A6", "=INDIRECT(\"Renamed!A2\")").Fill("A7", "=Last!A1+A1").Fill("A8", "=ISERROR(Data!A1)").Fill("A9", "=Last!Own").Fill("A10", "=SUM(A1:A3)").FillDynamic("E1", "=Data!A1:A2")
            .Fill("F1", "=SUM(E1#)").Fill("F2", "=E2")
            .Fill("A1", 2, null, 1).Fill("A2", 3, null, 1).Fill("B1", "=A1+A2", null, 1).Fill("B2", "=Home!C1+1", null, 1).Fill("B3", "=INDIRECT(\"Last!A1\")", null, 1).Fill("B4", "=Rate+Last!A1", null, 1)
            .Fill("A1", 7, null, 2).Fill("A2", "=Home!A1+Data!B3", null, 2).Fill("A3", "=Own+1", null, 2).Fill("A4", "=COUNTA(Home!A1:A10)", null, 2);
        book.Workbook.Names.Add(new DefinedName("Rate", null, "Data!$A$2", false, []));
        book.Workbook.Names.Add(new DefinedName("Own", Nth(2), "Last!$A$1", false, []));
        return book;
    }

    /// <summary>
    /// A workbook whose sheets change as the editing library does it: the formulas and names are rewritten first, then the list changes, then the calculator is told of the
    /// sheets and of each formula with another text. A former state comes back as an undo brings it back.
    /// </summary>
    private sealed class SheetBook(CalculatedBook cells)
    {
        private readonly Stack<Step> _undo = new();
        private readonly Stack<Step> _redo = new();

        public CalculatedBook Cells => cells;

        public Workbook Workbook => cells.Workbook;

        public Calculator Calculator => cells.Calculator;

        public void Open() => cells.Open();

        public void Run() => cells.Run();

        /// <summary>False when the workbook has no sheet left for the change.</summary>
        public bool Change(string kind, int seed = 0, bool rewrites = true)
        {
            var random = new Random(seed);
            var sheets = Workbook.Sheets;
            var target = seed == 0 ? sheets.SingleOrDefault(sheet => sheet.Name == (kind == "delete last" ? "Last" : "Data")) : sheets[random.Next(sheets.Count)];
            if (target is null || (kind.StartsWith("delete", StringComparison.Ordinal) && sheets.Count == 1))
            {
                return false;
            }

            var number = Enumerable.Range(0, 100).First(i => !IsTaken(NewName(i)));
            switch (kind)
            {
                case "insert":
                    return Do(null, () => Workbook.InsertSheet(random.Next(sheets.Count + 1), NewName(number)));
                case "rename" or "case":
                    var (from, to) = (target.Name, kind == "case" ? target.Name.ToUpperInvariant() : IsTaken("Renamed") ? NewName(number) : "Renamed");
                    return Do(rewrites ? text => ReferenceRewrite.TryRenameSheet(text, from, to, out var result) ? result : null : null, () => Workbook.RenameSheet(target.Id, to));
                case "move":
                    return Do(null, () => Workbook.MoveSheet(target.Id, seed == 0 ? sheets.Count - 1 : random.Next(sheets.Count)));
                default:
                    var name = target.Name;
                    return Do(rewrites ? text => ReferenceRewrite.TryRemoveSheet(text, name, new HashSet<string>(), out var result) ? result : null : null, () => Workbook.RemoveSheet(target.Id), target);
            }

            bool IsTaken(string name) => sheets.Any(sheet => string.Equals(sheet.Name, name, StringComparison.OrdinalIgnoreCase));

            static string NewName(int i) => i == 0 ? "New" : $"New{i}";
        }

        /// <summary>Types a number into one of the cells with one.</summary>
        public void Type(int seed)
        {
            var random = new Random(seed);
            var sheet = Workbook.Sheets[random.Next(Workbook.Sheets.Count)];
            var at = sheet.FormulaText(default) is null ? default : new CellRef(0, 2);
            Record([sheet], null, () =>
            {
                sheet.SetValue(at, CellValue.Num(random.Next(100)));
                return [(sheet.Id, new CellRange(at, at))];
            }, hasSheets: false);
        }

        public bool Undo() => TakeBack(_undo, _redo);

        public bool Redo() => TakeBack(_redo, _undo);

        public void AssertEqualToFull(SheetBook twin, string label, OracleTally tally)
        {
            Run();
            var full = CalculationOracle.NewCalculator(twin.Workbook);
            full.MarkAll();
            CalculationOracle.Run(full);
            CalculationOracle.AssertSameResults(twin.Workbook, full, Workbook, Calculator, label, tally);
        }

        private bool Do(Func<string, string?>? rewrite, Action change, Worksheet? removed = null)
        {
            var changed = new List<(Worksheet Sheet, CellRef At, string Text)>();
            var names = Workbook.Names.ToList();
            if (rewrite is not null)
            {
                foreach (var sheet in Workbook.Sheets.Where(sheet => sheet != removed))
                {
                    foreach (var at in CellsOf(sheet))
                    {
                        if (sheet.FormulaText(at) is { } text && (rewrite(text) ?? throw new InvalidOperationException("The formula is refused.")) is var now && now != text)
                        {
                            changed.Add((sheet, at, now));
                        }
                    }
                }

                names = names.ConvertAll(name => name with { Formula = rewrite(name.Formula) ?? name.Formula });
            }

            Record([.. Workbook.Sheets.Where(sheet => sheet != removed)], names, () =>
            {
                foreach (var (sheet, at, text) in changed)
                {
                    if (sheet.IsDynamicArray(at))
                    {
                        // With the cells it has filled, which are calculated with it.
                        var range = sheet.Formulas.At(sheet.Cells.Formula(at.Row, at.Col)).More!.Range;
                        sheet.Cells.SetFormula(at.Row, at.Col, sheet.Formulas.Add(new CellFormula(FormulaKind.Array, text, at, range, [])));
                    }
                    else
                    {
                        sheet.SetFormula(at, text);
                    }
                }

                change();
                return [.. changed.Select(each => (each.Sheet.Id, new CellRange(each.At, each.At)))];
            }, hasSheets: true);
            return true;
        }

        private static IEnumerable<CellRef> CellsOf(Worksheet sheet) =>
            from col in Enumerable.Range(0, sheet.Cells.ColumnCount) from row in Enumerable.Range(0, sheet.Cells.RowCount) select new CellRef(row, col);

        private void Record(List<Worksheet> sheets, List<DefinedName>? names, Func<List<(SheetId Sheet, CellRange Range)>> work, bool hasSheets)
        {
            _undo.Push(Captured(sheets, hasSheets, () =>
            {
                if (names is not null && !names.SequenceEqual(Workbook.Names))
                {
                    Workbook.Names.Replace(names);
                }

                return work();
            }));
            _redo.Clear();
        }

        private bool TakeBack(Stack<Step> from, Stack<Step> to)
        {
            if (!from.TryPop(out var step))
            {
                return false;
            }

            to.Push(Captured([.. step.Sheets.Select(state => state.Sheet).Select(Workbook.Sheet)], step.HasSheets, () =>
            {
                var told = step.Changed.ToLookup(each => each.Sheet, each => each.Range);
                List<(SheetId, CellRange)> freed = [.. step.Sheets.SelectMany(state => Workbook.Sheet(state.Sheet).Restore(state, [.. told[state.Sheet]]).Select(range => (state.Sheet, range)))];
                step.Workbook.Restore();
                return [.. step.Changed, .. freed];
            }));
            return true;
        }

        private Step Captured(List<Worksheet> sheets, bool hasSheets, Func<List<(SheetId Sheet, CellRange Range)>> work)
        {
            var workbook = Workbook.Capture();
            var states = sheets.ConvertAll(sheet => sheet.Capture());
            var changed = work();
            states.ForEach(state => state.Shrink());
            workbook.Shrink();
            states.ForEach(state => state.Keep());
            if (hasSheets)
            {
                Calculator.SheetsChanged();
            }

            changed.ForEach(each => Calculator.CellsChanged(each.Sheet, each.Range));
            return new Step(states, workbook, changed, hasSheets);
        }

        private sealed record Step(List<SheetState> Sheets, WorkbookState Workbook, List<(SheetId Sheet, CellRange Range)> Changed, bool HasSheets);
    }
}
