using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class CellStoreTests
{
    private static CellStore NewStore() => new(new StringPool());

    [Fact]
    public void ValuesOfEveryKindReadBack()
    {
        var store = NewStore();
        CellValue[] values = [CellValue.Num(-1.5), CellValue.Str("text"), CellValue.Str(string.Empty), CellValue.Bool(true), CellValue.Bool(false), CellValue.Err(CellError.Div0)];

        // One cell takes every kind in turn, and each kind also has a row of its own in the same block.
        for (var i = 0; i < values.Length; i++)
        {
            store.Set(0, 0, values[i]);
            store.Set(i + 1, 0, values[i]);
            Assert.Equal(values[i], store.Get(0, 0));
        }

        Assert.Equal(values, Enumerable.Range(1, values.Length).Select(row => store.Get(row, 0)));

        store.Set(1, 0, default);
        Assert.Equal(CellKind.Empty, store.Get(1, 0).Kind);
        Assert.Equal(default, store.Get(1, 0));
        Assert.Equal(default, store.Get(500_000, 9_000));
    }

    [Fact]
    public void TheLastCellOfTheSheetIsStored()
    {
        var store = NewStore();
        store.Set(1_048_575, 16_383, CellValue.Num(7));

        Assert.Equal(CellValue.Num(7), store.Get(1_048_575, 16_383));
        Assert.Equal((1_048_576, 16_384), (store.RowCount, store.ColumnCount));
        Assert.Equal([new CellRef(1_048_575, 16_383)], store.CellsInRowOrder());

        foreach (var (row, col) in new[] { (1_048_576, 0), (0, 16_384), (-1, 0), (0, -1) })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Set(row, col, CellValue.Num(1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.SetStyle(row, col, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.SetFormula(row, col, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.SetTextId(row, col, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Get(row, col));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Snapshot().Get(row, col));
        }
    }

    [Fact]
    public void StyleFormulaAndValueOfACellAreIndependent()
    {
        var store = NewStore();
        Assert.Equal((0, -1, -1), (store.Style(3, 2), store.Formula(3, 2), store.TextId(3, 2)));

        store.SetStyle(3, 2, 5);
        store.SetFormula(3, 2, 0);
        store.Set(3, 2, CellValue.Num(1));
        store.Set(3, 2, default);
        Assert.Equal((5, 0), (store.Style(3, 2), store.Formula(3, 2)));

        store.SetFormula(3, 2, -1);
        Assert.Equal((5, -1), (store.Style(3, 2), store.Formula(3, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetStyle(3, 2, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetFormula(3, 2, -2));
    }

    [Fact]
    public void ATextIsStoredByItsPoolId()
    {
        var pool = new StringPool();
        var store = new CellStore(pool);
        var id = pool.AddShared(4, "rich", "<r><t>rich</t></r>");
        store.SetTextId(0, 0, id);
        store.Set(1, 0, CellValue.Str("rich"));
        store.Set(2, 0, CellValue.Num(id));

        Assert.Equal(CellValue.Str("rich"), store.Get(0, 0));
        Assert.Equal(id, store.TextId(0, 0));
        Assert.NotEqual(id, store.TextId(1, 0));
        Assert.Equal(-1, store.TextId(2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetTextId(0, 0, pool.Count));
    }

    [Fact]
    public void ReadingCellsMakesNoStrings()
    {
        const int Rows = 2_000;
        var store = new CellStore(new StringPool());
        for (var row = 0; row < Rows; row++)
        {
            store.Set(row, 0, CellValue.Str($"text {row}"));
        }

        var values = new CellValue[Rows];
        var cells = store.Snapshot();
        cells.Read(0, 0, 1, 1, values);
        var before = GC.GetAllocatedBytesForCurrentThread();
        cells.Read(0, 0, Rows, 1, values);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(Enumerable.Range(0, Rows).Select(row => $"text {row}"), values.Select(v => v.Text));
        Assert.Same(values[7].Text, cells.Get(7, 0).Text);
    }

    [Fact]
    public void AValueReadFromACellEqualsOneMadeOfAString()
    {
        var (pool, other) = (new StringPool(), new StringPool());
        var (store, stranger) = (new CellStore(pool), new CellStore(other));
        store.SetTextId(0, 0, pool.AddShared(0, "a", null));
        store.SetTextId(1, 0, pool.AddShared(1, "a", null));
        store.SetTextId(2, 0, pool.AddShared(2, "b", null));
        store.SetTextId(3, 0, pool.AddShared(3, string.Empty, null));
        stranger.SetTextId(0, 0, other.AddShared(9, "a", null));
        var a = store.Get(0, 0);

        Assert.Equal((CellKind.Text, 0d, "a", CellError.None), (a.Kind, a.Number, a.Text, a.Error));
        Assert.All([store.Get(0, 0), store.Get(1, 0), stranger.Get(0, 0), CellValue.Str("a")], same =>
        {
            Assert.True(a == same && same == a);
            Assert.Equal(a.GetHashCode(), same.GetHashCode());
            Assert.Equal(CellValue.Str("a").ToString(), same.ToString());
        });
        Assert.All([store.Get(2, 0), store.Get(3, 0), CellValue.Str("A"), default, CellValue.Num(0)], another => Assert.True(a != another && another != a));

        // An empty text is not a missing one.
        Assert.Equal(CellValue.Str(string.Empty), store.Get(3, 0));
        Assert.NotEqual(new CellValue(CellKind.Text, 0, null, CellError.None), store.Get(3, 0));
    }

    [Fact]
    public void ReadGivesARectangleInRowMajorOrder()
    {
        var store = NewStore();
        store.Set(1_023, 1, CellValue.Num(1));
        store.Set(1_024, 1, CellValue.Num(2));
        store.Set(1_024, 3, CellValue.Str("x"));
        var snapshot = store.Snapshot();

        CellValue[] expected = [default, CellValue.Num(1), default, default, default, CellValue.Num(2), default, CellValue.Str("x")];
        var into = new CellValue[8];
        Array.Fill(into, CellValue.Num(99));
        store.Read(1_023, 0, 2, 4, into);
        Assert.Equal(expected, into);

        Array.Fill(into, CellValue.Num(99));
        snapshot.Read(1_023, 0, 2, 4, into);
        Assert.Equal(expected, into);

        Assert.Throws<ArgumentException>(() => store.Read(0, 0, 3, 3, new CellValue[8]));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Read(1_048_575, 0, 2, 1, new CellValue[8]));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Read(0, 16_383, 1, 2, new CellValue[8]));
    }

    [Fact]
    public void ASnapshotDoesNotSeeLaterWrites()
    {
        var store = NewStore();
        store.Set(0, 0, CellValue.Num(1));
        store.SetStyle(0, 0, 1);
        store.SetFormula(0, 0, 1);
        store.Set(2, 0, CellValue.Num(1));
        store.Set(3, 0, CellValue.Str("before"));
        var first = store.Snapshot();

        store.Set(0, 0, CellValue.Str("later"));
        store.SetStyle(0, 0, 2);
        store.SetFormula(0, 0, 2);
        store.Set(2, 0, CellValue.Num(2));        // same kind, so only the number changes
        store.Set(3, 0, CellValue.Str("after"));  // same kind, so only the text id changes
        store.Set(1, 0, CellValue.Num(5));        // same block
        store.Set(5_000, 0, CellValue.Num(5));    // new block of a known column
        store.Set(0, 40, CellValue.Num(5));       // new column
        var second = store.Snapshot();
        store.Set(0, 0, CellValue.Bool(true));

        Assert.Equal(CellValue.Num(1), first.Get(0, 0));
        Assert.Equal((1, 1), (first.Style(0, 0), first.Formula(0, 0)));
        Assert.Equal(CellValue.Num(1), first.Get(2, 0));
        Assert.Equal(CellValue.Str("before"), first.Get(3, 0));
        Assert.Equal(default, first.Get(1, 0));
        Assert.Equal(default, first.Get(5_000, 0));
        Assert.Equal(default, first.Get(0, 40));

        Assert.Equal(CellValue.Str("later"), second.Get(0, 0));
        Assert.Equal((2, 2), (second.Style(0, 0), second.Formula(0, 0)));
        Assert.Equal(CellValue.Num(2), second.Get(2, 0));
        Assert.Equal(CellValue.Str("after"), second.Get(3, 0));
        Assert.Equal(CellValue.Num(5), second.Get(0, 40));
        Assert.Equal(CellValue.Bool(true), store.Get(0, 0));
    }

    [Fact]
    public void OnlyTheFirstWriteAfterASnapshotCopiesTheBlock()
    {
        var store = NewStore();
        store.Set(0, 0, CellValue.Num(1));
        store.Set(5_000, 0, CellValue.Num(1));
        _ = store.Snapshot();
        store.Set(1, 0, CellValue.Num(2));

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var row = 2; row < 1_000; row++)
        {
            store.Set(row, 0, CellValue.Num(row));
        }

        // The block was cloned by the first write after the snapshot; the next writes reuse the clone.
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public async Task ASnapshotReadWhileAnotherThreadWritesStaysConsistent()
    {
        const int Rows = 2_000;
        var token = TestContext.Current.CancellationToken;
        var store = NewStore();
        for (var row = 0; row < Rows; row++)
        {
            store.Set(row, 0, row % 2 == 0 ? CellValue.Num(row) : CellValue.Str("old " + row));
            store.SetStyle(row, 0, 1);
        }

        var snapshot = store.Snapshot();
        using var writing = new ManualResetEventSlim();
        var readerIsDone = false;
        var writer = Task.Run(
            () =>
            {
                // At least 10,000 writes, and on until the reader is done, so every pass of the reader runs beside writes.
                for (var i = 0; i < 10_000 || !Volatile.Read(ref readerIsDone); i++)
                {
                    // Numbers over numbers and texts over texts in the first column: only the content of the arrays changes there.
                    var row = i % Rows;
                    store.Set(row, 0, row % 2 == 0 ? CellValue.Num(-1 - row) : CellValue.Str("new " + row));
                    store.Set(row, i % 7, row % 2 == 0 ? CellValue.Num(-1 - row) : CellValue.Str("new " + row));
                    store.SetStyle(i % Rows, 0, 2);
                    writing.Set();
                }
            },
            token);

        try
        {
            writing.Wait(token);
            var into = new CellValue[Rows * 2];
            for (var pass = 0; pass < 50; pass++)
            {
                snapshot.Read(0, 0, Rows, 2, into);
                for (var row = 0; row < Rows; row++)
                {
                    Assert.Equal(row % 2 == 0 ? CellValue.Num(row) : CellValue.Str("old " + row), into[row * 2]);
                    Assert.Equal(default, into[(row * 2) + 1]);
                    Assert.Equal(1, snapshot.Style(row, 0));
                }
            }
        }
        finally
        {
            Volatile.Write(ref readerIsDone, true);
            await writer;
        }

        Assert.Equal((CellValue.Num(-1), 2), (store.Get(0, 0), store.Style(0, 0)));
        Assert.Equal(CellValue.Str("new 1"), store.Get(1, 0));
    }

    [Fact]
    public void ASnapshotWithoutAWriteSinceIsTheSameOne()
    {
        var store = NewStore();
        Assert.Same(store.Snapshot(), store.Snapshot());

        store.Set(0, 0, CellValue.Num(1));
        var first = store.Snapshot();
        store.Set(5, 5, default);       // changes nothing
        Assert.Same(first, store.Snapshot());

        store.SetStyle(0, 0, 1);
        Assert.NotSame(first, store.Snapshot());
        Assert.Equal(1, store.Snapshot().Style(0, 0));
    }

    [Fact]
    public void ASnapshotKeepsTheRevisionItWasTakenAt()
    {
        var store = NewStore();
        store.Set(0, 0, CellValue.Num(1));
        var snapshot = store.Snapshot();
        store.SetFormula(0, 0, 0);

        Assert.Equal(1, snapshot.Revision);
        Assert.Equal(2, store.Snapshot().Revision);
        Assert.Equal(store.Revision, store.Snapshot().Revision);
    }

    [Fact]
    public void AnErrorValueNeedsAnError()
    {
        var store = NewStore();
        Assert.Throws<ArgumentException>(() => CellValue.Err(CellError.None));
        Assert.Throws<ArgumentException>(() => store.Set(0, 0, new CellValue(CellKind.Error, 0, null, CellError.None)));
        Assert.Equal(0, store.Revision);
    }

    [Fact]
    public void FormulaRevisionMovesOnlyWithFormulas()
    {
        var store = NewStore();
        store.Set(0, 0, CellValue.Num(1));
        store.SetStyle(0, 0, 3);
        Assert.Equal((2L, 0L), (store.Revision, store.FormulaRevision));

        store.SetFormula(0, 0, 0);
        Assert.Equal((3L, 1L), (store.Revision, store.FormulaRevision));

        store.SetFormula(0, 0, -1);
        Assert.Equal((4L, 2L), (store.Revision, store.FormulaRevision));

        // What changes nothing raises nothing: no formula to remove, no value to empty, the style it has.
        store.SetFormula(0, 0, -1);
        store.Set(9, 9, default);
        store.SetStyle(0, 0, 3);
        Assert.Equal((4L, 2L), (store.Revision, store.FormulaRevision));
        Assert.Equal((1, 1), (store.RowCount, store.ColumnCount));
    }

    [Fact]
    public void ABlankCellWithTheDefaultStyleCanBeThere()
    {
        var store = new CellStore(new StringPool());
        store.SetBlank(3, 2);
        var before = store.Snapshot();
        var revision = store.Revision;

        Assert.True(store.Contains(3, 2));
        Assert.False(store.Contains(3, 1));
        Assert.Equal((default, 0, -1), (store.Get(3, 2), store.Style(3, 2), store.Formula(3, 2)));
        Assert.Equal([new CellRef(3, 2)], store.CellsInRowOrder());

        // Nothing to change: it is there, and it has the style.
        store.SetBlank(3, 2);
        store.SetStyle(3, 2, 0);
        Assert.Equal(revision, store.Revision);
        Assert.True(store.Contains(3, 2));

        // It is still there when a value came and went, and a style takes its place.
        store.Set(3, 2, CellValue.Num(1));
        Assert.Equal(0, store.Style(3, 2));
        store.Set(3, 2, default);
        Assert.True(store.Contains(3, 2));
        store.SetStyle(3, 2, 5);
        Assert.Equal(5, store.Style(3, 2));
        store.SetBlank(3, 2);
        Assert.Equal(5, store.Style(3, 2));
        store.SetStyle(3, 2, 0);
        Assert.False(store.Contains(3, 2));
        Assert.True(before.Contains(3, 2));
    }

    [Fact]
    public void CellsInRowOrderAreRowThenColumn()
    {
        var store = NewStore();
        store.Set(2_000, 0, CellValue.Num(1));
        store.SetStyle(1, 5, 1);
        store.Set(1, 2, CellValue.Num(1));
        store.SetFormula(0, 9, 0);
        store.Set(3, 3, CellValue.Num(1));
        store.Set(3, 3, default);

        Assert.Equal([new CellRef(0, 9), new CellRef(1, 2), new CellRef(1, 5), new CellRef(2_000, 0)], store.CellsInRowOrder());
    }

    [Fact]
    public void AFilledCellReplacesTheOldOneAndASnapshotKeepsIt()
    {
        var pool = new StringPool();
        var store = new CellStore(pool);
        store.Fill(3, 2, CellKind.Number, 1.5, 0, 4, 7);
        var snapshot = store.Snapshot();
        var (revision, formulas) = (store.Revision, store.FormulaRevision);

        store.Fill(3, 2, CellKind.Text, 0, pool.Intern("a"), 0, -1);

        Assert.Equal((CellValue.Str("a"), 0, -1), (store.Get(3, 2), store.Style(3, 2), store.Formula(3, 2)));
        Assert.Equal((CellValue.Num(1.5), 4, 7), (snapshot.Get(3, 2), snapshot.Style(3, 2), snapshot.Formula(3, 2)));
        Assert.Equal((revision + 1, formulas + 1), (store.Revision, store.FormulaRevision));
        Assert.Equal(1, store.BlockCount);
        store.Fill(CellBlock.Rows, 2, CellKind.Bool, 1, 0, 0, -1);
        Assert.Equal((2, formulas + 1), (store.BlockCount, store.FormulaRevision));
    }

    [Fact]
    public void OnlyTheEmptiedBlocksOfTheRangeAreReleasedAndASnapshotKeepsThem()
    {
        var store = new CellStore(new StringPool());
        (int Row, int Col)[] emptied = [(5, 1), (CellBlock.Rows, 1), (5, 2), (CellBlock.Rows * 2, 1), (5, 3)];
        foreach (var (row, col) in emptied)
        {
            store.Set(row, col, CellValue.Num(1));
        }

        store.Set(6, 2, CellValue.Num(2));
        var snapshot = store.Snapshot();
        foreach (var (row, col) in emptied)
        {
            store.Set(row, col, default);
        }

        Assert.Equal(5, store.BlockCount);
        store.ReleaseEmptyBlocks(new CellRange(new CellRef(3, 1), new CellRef(CellBlock.Rows + 3, 2)));

        // Column 2 has another cell there; row 2,048 and column 3 are beside the range.
        Assert.Equal((3, CellValue.Num(2)), (store.BlockCount, store.Get(6, 2)));
        Assert.All(emptied, cell => Assert.Equal((CellValue.Num(1), default), (snapshot.Get(cell.Row, cell.Col), store.Get(cell.Row, cell.Col))));
        store.ReleaseEmptyBlocks(new CellRange(new CellRef(0, 0), new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)));
        Assert.Equal((1L, 1), store.CountUsed());
        store.Set(5, 1, CellValue.Num(3));
        Assert.Equal((2, CellValue.Num(3)), (store.BlockCount, store.Get(5, 1)));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ANumberMustBeFinite(double number)
    {
        var sheet = new Workbook().AddSheet("a");

        Assert.Throws<ArgumentOutOfRangeException>(() => CellValue.Num(number));

        // Also one made around the factory.
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.SetValue(default, new CellValue(CellKind.Number, number, null, CellError.None)));
        Assert.False(sheet.IsDirty);
    }

    [Fact]
    public void AColumnOfAReaderIsPutInPlaceAsOneChange()
    {
        var pool = new StringPool();
        var store = new CellStore(pool);
        store.Set(0, 0, CellValue.Num(1));
        var snapshot = store.Snapshot();
        var revision = store.Revision;

        var block = new CellBlock(0) { Numbers = new double[CellBlock.Rows], Codes = new int[CellBlock.Rows] };
        (block.Kinds[2], block.Numbers[2]) = ((byte)CellKind.Number, 7);
        (block.Kinds[5], block.Codes[5]) = ((byte)CellKind.Text, pool.Intern("x"));
        store.FillColumn(20, [null, block, null, null]);

        Assert.Equal(revision + 1, store.Revision);
        Assert.Equal((1030, 21, 2), (store.RowCount, store.ColumnCount, store.BlockCount));
        Assert.Equal((7, "x"), (store.Get(1026, 20).Number, store.Get(1029, 20).Text));
        Assert.Equal(CellKind.Empty, snapshot.Get(1026, 20).Kind);

        // It is copied on write like every other column.
        var after = store.Snapshot();
        store.Set(1026, 20, CellValue.Num(8));
        Assert.Equal((7, 8), (after.Get(1026, 20).Number, store.Get(1026, 20).Number));

        Assert.Throws<InvalidOperationException>(() => store.FillColumn(20, [block]));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.FillColumn(CellRef.MaxColumns, [block]));
        store.FillColumn(30, [null]);
        Assert.Equal(21, store.ColumnCount);
    }

    [Fact]
    public void TheCellsOfAColumnAreReplacedAsOneChange()
    {
        var store = new CellStore(new StringPool());
        store.Set(1026, 2, CellValue.Num(7));
        store.Set(3, 0, CellValue.Num(1));
        var before = store.Snapshot();
        var revision = store.Revision;

        var block = new CellBlock(0) { Numbers = new double[CellBlock.Rows] };
        (block.Kinds[2], block.Numbers[2]) = ((byte)CellKind.Number, 8);
        store.ReplaceColumn(2, [null, block]);

        Assert.Equal((revision + 1, 1027, 3, 2), (store.Revision, store.RowCount, store.ColumnCount, store.BlockCount));
        Assert.Equal((7, 8, 1), (before.Get(1026, 2).Number, store.Get(1026, 2).Number, store.Get(3, 0).Number));

        var after = store.Snapshot();
        store.Set(1026, 2, CellValue.Num(9));
        Assert.Equal((7, 8, 9), (before.Get(1026, 2).Number, after.Get(1026, 2).Number, store.Get(1026, 2).Number));

        Assert.Throws<InvalidOperationException>(() => store.ReplaceColumn(1, [block]));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.ReplaceColumn(CellRef.MaxColumns, [block]));
    }

    [Fact]
    public void ASnapshotFindsTheNextFilledOrEmptyRow()
    {
        var store = new CellStore(new StringPool());
        for (var row = 1000; row < 1100; row++)
        {
            store.Set(row, 2, CellValue.Num(1));
        }

        store.SetFormula(5000, 2, 0);
        store.SetStyle(3000, 2, 4);
        var cells = store.Snapshot();

        Assert.Equal((true, true, false, false), (cells.IsFilled(1000, 2), cells.IsFilled(5000, 2), cells.IsFilled(3000, 2), cells.IsFilled(1000, 9)));
        Assert.Equal((1000, 5000, -1), (Find(0, 9000, true), Find(1100, 9000, true), Find(5001, 9000, true)));
        Assert.Equal((5000, 1099, -1), (Find(9000, 0, true), Find(4999, 0, true), Find(999, 0, true)));
        Assert.Equal((1100, 999, 0), (Find(1000, 9000, false), Find(1099, 0, false), Find(0, 9000, false)));
        Assert.Equal((-1, -1), (Find(1000, 1099, false), Find(1100, 1100, true)));
        Assert.Equal((-1, 7), (cells.FindRow(9, 0, 100, true), cells.FindRow(9, 7, 100, false)));
        Assert.Throws<ArgumentOutOfRangeException>(() => cells.FindRow(2, 0, CellRef.MaxRows, true));

        int Find(int from, int to, bool filled) => cells.FindRow(2, from, to, filled);
    }

    [Fact]
    public void KindsAndNumbersOfASnapshotAreThoseOfItsValues()
    {
        var store = new CellStore(new StringPool());
        store.Set(0, 1, CellValue.Num(-2.5));
        store.Set(1, 1, CellValue.Str("7"));
        store.Set(2, 1, CellValue.Bool(true));
        store.Set(3, 1, CellValue.Err(CellError.NA));
        store.SetStyle(4, 1, 3);
        store.SetFormula(5, 1, 0);
        store.Set(5_000, 1, CellValue.Num(9));
        var cells = store.Snapshot();

        int[] rows = [0, 1, 2, 3, 4, 5, 6, 2_000, 5_000];
        Assert.All(rows, row => Assert.Equal(cells.Get(row, 1).Kind, cells.KindOf(row, 1)));
        Assert.Equal(CellKind.Empty, cells.KindOf(0, 9));
        Assert.Throws<ArgumentOutOfRangeException>(() => cells.KindOf(CellRef.MaxRows, 0));

        foreach (var (first, last) in new[] { (0, CellRef.MaxRows - 1), (2, 5), (4, 4), (6, 4_999) })
        {
            var (values, numbers) = (new List<(CellKind, double)>(), new List<(CellKind, double)>());
            var lookedAtValues = cells.VisitColumn(1, first, last, value =>
            {
                values.Add((value.Kind, value.Number));
                return true;
            });
            var lookedAtNumbers = cells.VisitNumbers(1, first, last, (kind, number) =>
            {
                numbers.Add((kind, number));
                return true;
            });

            Assert.Equal(values, numbers);
            Assert.Equal(lookedAtValues, lookedAtNumbers);
        }

        // It stops where it is told to, and a column that was never written is not looked at.
        Assert.Equal((2, 0), (cells.VisitNumbers(1, 0, 100, (kind, _) => kind == CellKind.Number), cells.VisitNumbers(9, 0, 100, (_, _) => true)));
    }
}
