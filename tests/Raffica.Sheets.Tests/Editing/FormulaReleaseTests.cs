using System.Collections.Concurrent;
using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.TestSupport;
using SheetsCorpus.Generate;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// The formulas that shifts write anew go once nothing can ask for them, and never earlier: one that is read later would be a lost formula. <see cref="EditOracleTests"/>
/// lets go of them after every step.
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class FormulaReleaseTests
{
    private const long MiB = 1L << 20;

    /// <summary>Without it each row left about 83 MiB behind for good.</summary>
    [Fact]
    public void TenRowInsertsKeepTheHeap()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, LargeFiles.FormulasName);
        FormulaBooks.Write(path, LargeFiles.FormulaRules);
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        Insert(book);
        var (first, heaps) = (Heap(), new List<long>());
        for (var i = 1; i < 10; i++)
        {
            Insert(book);
            heaps.Add(Heap() - first);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{first / MiB} MiB after the first insert, then {string.Join(", ", heaps.Select(heap => heap / MiB))} MiB more; {book.Editor.ReleasedFormulas} formulas let go of, {file.Workbook.Sheets.Sum(sheet => (long)sheet.Formulas.Count)} ids"));
        Assert.True(heaps.Max() <= 200 * MiB, $"{heaps.Max() / MiB} MiB more than after the first insert.");
        Assert.True(book.Editor.ReleasedFormulas > 3_000_000, $"Only {book.Editor.ReleasedFormulas} formulas were let go of.");

        // The step that is left still works.
        Done(book.Editor.Undo());
        Done(book.Editor.Redo());
        Assert.Equal(0, book.Editor.Failures);
        GC.KeepAlive(book);

        static void Insert(EditBook book) => Done(book.Editor.Insert(Nth(0), Rows("A1"), ShiftKind.InsertRows));

        static long Heap()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return GC.GetTotalMemory(forceFullCollection: true);
        }
    }

    /// <summary>
    /// With a history of three steps nearly every edit drops one, and with it formulas. The twin keeps all of them and has to come to the same, also in what a save reads
    /// again, and in the snapshot and the frozen workbook that were made on the way.
    /// </summary>
    [Fact]
    public void NoFormulaThatIsLetGoOfIsMissed()
    {
        var (problems, released, files) = (new ConcurrentBag<string>(), 0L, 0);
        CorpusBooks.ForEach("release", problems, (label, open, random) =>
        {
            using var file = open();
            using var twinFile = open();
            var options = new EditOptions(MaxSteps: 3);
            var book = new EditBook(file.Workbook, options).ReleaseAlways();
            var twin = new EditBook(twinFile.Workbook, options);
            twin.Editor.ReleaseFrom = long.MaxValue;
            var frozenWhile = 0;
            for (var round = 0; round < 3; round++)
            {
                CorpusBooks.Play(book, random, count: 8, twin);
                var (frozen, before) = (book.Workbook.Freeze(), book.Editor.ReleasedFormulas);
                var snapshots = book.Workbook.Sheets.Select(sheet => new Shown(sheet)).ToList();
                SavedBook.AssertSame(twin.Workbook, frozen, label);
                CalculationOracle.AssertSameResults(twin.Workbook, twin.Calculator, book.Workbook, book.Calculator, label, new OracleTally());

                CorpusBooks.Play(book, random, count: int.MaxValue, twin);
                SavedBook.AssertSame(twin.Workbook, book.Workbook, label);
                CalculationOracle.AssertSameResults(twin.Workbook, twin.Calculator, book.Workbook, book.Calculator, label, new OracleTally());
                Assert.All(snapshots, each => Assert.Equal(each.Texts, each.Read()));
                AssertCanBeRead(frozen);
                frozenWhile += book.Editor.ReleasedFormulas > before ? 1 : 0;
            }

            CorpusBooks.AssertNoFailures(book, twin);
            Assert.Equal(0, twin.Editor.ReleasedFormulas);
            Interlocked.Add(ref released, book.Editor.ReleasedFormulas);
            Interlocked.Add(ref files, frozenWhile > 0 ? 1 : 0);
        });

        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems.Take(5)));
        TestContext.Current.TestOutputHelper?.WriteLine($"{files} files, {released} formulas let go of");
        Assert.True(files > 30 && released > 400_000, $"{files} files, {released} formulas let go of: too little was done.");
    }

    /// <summary>The results that a deleted array formula left behind are looked for by its formula, which no cell has any more, when the calculator reads the formulas again.</summary>
    [Fact]
    public void AnArrayFormulaThatIsGoneIsKnownUntilTheCalculatorHasSeenIt()
    {
        var (book, twin) = (Sample(new EditOptions(MaxSteps: 0, AllowUnrecorded: true)).ReleaseAlways(), Sample(new EditOptions(MaxSteps: 0, AllowUnrecorded: true)));
        twin.Editor.ReleaseFrom = long.MaxValue;
        foreach (var each in (EditBook[])[book, twin])
        {
            // One that is among nothing else: "J4" says how far it spills.
            Done(each.Set("J4", 4));
            Done(each.Editor.Copy(Nth(0), Range("C1"), Nth(0), Range("L1"), PasteWhat.All));
            Done(each.Formula("N1", "L3*2"));
            each.Run();
            Assert.Equal(CellValue.Num(6), each["N1"]);

            // No formula has moved to another cell, but the calculator reads all of them again.
            Done(each.Editor.Insert(Nth(0), Rows("A15"), ShiftKind.InsertRows));
            Assert.False(each.Calculator.IsPrepared);
            Done(each.Clear("L1"));
            Done(each.Set("K1", 1));
            each.Run();
            Assert.Equal((default, CellValue.Num(0)), (each["L3"], each["N1"]));
        }

        AssertSame(twin.Workbook, book.Workbook);
        CalculationOracle.AssertSameResults(twin.Workbook, twin.Calculator, book.Workbook, book.Calculator, "sample", new OracleTally());

        // It has by now.
        var before = book.Editor.ReleasedFormulas;
        Done(book.Formula("J1", "1"));
        Assert.True(book.Editor.ReleasedFormulas > before);
    }

    /// <summary>An edit that is not recorded, and one that ends what could be done again, leave formulas behind too.</summary>
    [Fact]
    public void FormulasGoWithTheirStep()
    {
        var book = Sample().ReleaseAlways();
        Done(book.Formula("J1", "1+1"));
        Done(book.Formula("J1", "1+2"));
        Assert.Equal(0, book.Editor.ReleasedFormulas);
        Done(book.Editor.Undo());
        Assert.Equal((0, "1+1"), (book.Editor.ReleasedFormulas, book.FormulaOf("J1")));

        // "1+2" can be done again until something else is done.
        Done(book.Set("K1", 1));
        var one = book.Editor.ReleasedFormulas;
        Assert.True(one > 0);
        book.Editor.Options = new EditOptions(MaxSteps: 0, AllowUnrecorded: true);
        Done(book.Formula("J1", "1+3"));
        Assert.True(book.Editor.ReleasedFormulas > one);
        Assert.Equal("1+3", book.FormulaOf("J1"));
        Assert.False(book.Editor.CanUndo);
    }

    /// <summary>
    /// The ids are not given again, so after very many shifts of cells a sheet has none left. The edit that comes to that is refused and nothing of it stays, on whichever
    /// sheet it was.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 500)]
    [InlineData(0, 700)]
    [InlineData(0, 2_500)]
    [InlineData(1, 0)]
    [InlineData(1, 500)]
    [InlineData(1, 700)]
    [InlineData(1, 2_500)]
    public void AnEditWithoutIdsForItsFormulasIsRefusedWhole(int sheet, int left)
    {
        var (book, twin) = (WithFormulasOnTwoSheets(), WithFormulasOnTwoSheets());
        var table = book.Workbook.Sheets[sheet].Formulas;
        table.SkipTo(FormulaTable.MaxCount - left);
        var marks = book.Marks();

        var outcome = book.Editor.Insert(Nth(0), Rows("A1"), ShiftKind.InsertRows);

        Assert.Equal((EditRefusal.TooLarge, MoveObstacle.None, marks), (outcome.Refusal, outcome.Obstacle, book.Marks()));
        Assert.Equal((FormulaTable.MaxCount - left, 0), (table.Count, book.Workbook.Changes.Count));
        AssertSame(twin.Workbook, book.Workbook);

        // Whatever needs fewer goes on as before, also a shift.
        foreach (var each in (EditBook[])[book, twin])
        {
            Done(each.Set("B7", 5));
            Done(each.Editor.Insert(Nth(0), Rows("A3500"), ShiftKind.InsertRows));
            each.Run();
            Done(each.Editor.Undo());
            each.Run();
        }

        AssertSame(twin.Workbook, book.Workbook);
        CalculationOracle.AssertSameResults(twin.Workbook, twin.Calculator, book.Workbook, book.Calculator, "two sheets", new OracleTally());
    }

    [Fact]
    public void AnEditThatNeedsTheLastIdsIsMade()
    {
        var book = WithFormulasOnTwoSheets();
        book.Workbook.Sheets[1].Formulas.SkipTo(FormulaTable.MaxCount - 3_000);
        Done(book.Editor.Insert(Nth(0), Rows("A1"), ShiftKind.InsertRows));
        Assert.Equal(FormulaTable.MaxCount, book.Workbook.Sheets[1].Formulas.Count);
        Assert.Equal("Sheet1!A3001*2", book.Workbook.Sheets[1].FormulaText(new CellRef(2_999, 2)));
        Assert.Equal(EditRefusal.TooLarge, book.Editor.SetFormula(Nth(1), At("K1"), "1").Refusal);
        Done(book.Editor.Undo());
        Assert.Equal("Sheet1!A3000*2", book.Workbook.Sheets[1].FormulaText(new CellRef(2_999, 2)));
    }

    /// <summary>The edit is made and recorded by then, so it is not reported as one that failed. The formulas stay.</summary>
    [Fact]
    public void AFaultWhileFormulasAreLetGoOfDoesNotFailTheEdit()
    {
        var book = Sample(new EditOptions(MaxSteps: 1)).ReleaseAlways();
        Done(book.Formula("J1", "1+1"));
        book.Editor.Releasing = () => throw new InvalidOperationException("A fault.");

        Done(book.Formula("J1", "1+2"));

        Assert.Equal((1, 0L, "1+2", true), (book.Editor.Failures, book.Editor.ReleasedFormulas, book.FormulaOf("J1"), book.Editor.CanUndo));
        book.Editor.Releasing = null;
        Done(book.Editor.Undo());
        Assert.Equal("1+1", book.FormulaOf("J1"));
        Done(book.Editor.Redo());
        Done(book.Formula("J1", "1+3"));
        Assert.True(book.Editor.ReleasedFormulas > 0);
        Assert.Equal(1, book.Editor.Failures);
    }

    // C1:C3000 on each sheet reads the cell in column A of the same row of the first one, so a row above it writes all of them anew.
    private static EditBook WithFormulasOnTwoSheets()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Sheet1");
        workbook.AddSheet("Sheet2");
        for (var row = 0; row < 3_000; row++)
        {
            workbook.Sheets[0].SetValue(new CellRef(row, 0), CellValue.Num(row));
            foreach (var sheet in workbook.Sheets)
            {
                sheet.SetFormula(new CellRef(row, 2), string.Create(CultureInfo.InvariantCulture, $"Sheet1!A{row + 1}*2"));
            }
        }

        var book = new EditBook(workbook);
        book.Run();
        return book;
    }

    /// <summary>The look for them takes the time of a walk over all cells, so it waits until enough have come together.</summary>
    [Fact]
    public void FewFormulasAreNotLookedFor()
    {
        var book = Sample(new EditOptions(MaxSteps: 1)).ReleaseAlways();
        Assert.Equal(100_000, new WorkbookEditor(book.Workbook, book.Calculator, new EditOptions()).ReleaseFrom);
        book.Editor.ReleaseFrom = 5;
        for (var i = 1; i <= 5; i++)
        {
            Done(book.Formula("J1", "1+" + i.ToString(CultureInfo.InvariantCulture)));
            Assert.Equal(0, book.Editor.ReleasedFormulas);
        }

        Done(book.Formula("J1", "1+6"));
        Assert.True(book.Editor.ReleasedFormulas > 0);
    }

    private static void AssertCanBeRead(Workbook workbook) =>
        Assert.All(workbook.Sheets.Where(sheet => sheet.IsLoaded), sheet => Assert.All(sheet.Cells.CellsInRowOrder().Where(at => sheet.Cells.Formula(at.Row, at.Col) >= 0), at => Assert.NotNull(sheet.FormulaText(at))));

    /// <summary>What the UI thread has of a sheet.</summary>
    private sealed class Shown
    {
        private readonly CellSnapshot _cells;
        private readonly FormulaSnapshot _formulas;
        private readonly List<CellRef> _places;

        public Shown(Worksheet sheet)
        {
            (_cells, _formulas) = (sheet.Cells.Snapshot(), sheet.Formulas.Snapshot());
            _places = [.. sheet.Cells.CellsInRowOrder().Where(at => sheet.Cells.Formula(at.Row, at.Col) >= 0)];
            Texts = Read();
        }

        public List<string?> Texts { get; }

        public List<string?> Read()
        {
            var texts = _places.ConvertAll(at => _formulas.TextAt(_cells.Formula(at.Row, at.Col), at));
            Assert.DoesNotContain(null, texts);
            return texts;
        }
    }
}
