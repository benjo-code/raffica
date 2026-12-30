using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class GridSheetTests
{
    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private static string Rows(int count) => string.Concat(Enumerable.Range(1, count).Select(
        r => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{r}\"><c r=\"A{r}\"><v>{r}</v></c></row>")));

    [Fact]
    public void ACaptureDoesNotChangeWhenTheReaderGoesOn()
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet(Rows(300)).Build());
        var sheet = file.Workbook.Sheets[0];
        file.ReadRows(sheet, 101, TestContext.Current.CancellationToken);
        var capture = GridSheet.Capture(file.Workbook, sheet, 101);

        file.ReadSheet(sheet, TestContext.Current.CancellationToken);

        Assert.Equal(101, capture.LoadedRows);
        Assert.False(capture.IsComplete);
        Assert.Equal(101, capture.UsedRows);
        Assert.Equal(101, capture.Cells.Get(100, 0).Number);
        Assert.False(capture.Cells.Contains(200, 0));
        var all = GridSheet.Capture(file.Workbook, sheet, int.MaxValue);
        Assert.True(all.IsComplete);
        Assert.Equal(300, all.UsedRows);
        Assert.Equal(1, all.UsedColumns);
    }

    [Fact]
    public void ACaptureKeepsItsListsWhenTheSheetIsChanged()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetRow(2, new RowInfo(30, true, false, null, 0, false, []));
        sheet.Columns.Add(new ColumnInfo(0, 0, 20, true, false, 0, []));
        sheet.Merges.Add(Range("A1:B2"));
        sheet.View = new SheetView(1, 2, 150, false, false, null);

        var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);
        sheet.SetRow(2, null);
        sheet.Columns.Clear();
        sheet.Merges.Clear();

        Assert.Equal(30, capture.Rows[2].Height);
        Assert.Single(capture.Columns);
        Assert.Equal(Range("A1:B2"), capture.MergeAt(new CellRef(1, 1)));
        Assert.Equal((default(CellRef), new CellRef(1, 2), 150, false), (capture.FrozenFrom, capture.FrozenTo, capture.ZoomPercent, capture.ShowGridLines));
        Assert.Equal((2, 2), (capture.UsedRows, capture.UsedColumns));
    }

    [Fact]
    public void ACellWithoutItsOwnFormatHasThatOfItsRowOrItsColumn()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetRow(1, new RowInfo(null, false, false, 5, 0, false, []));
        sheet.SetRow(2, new RowInfo(30, true, false, null, 0, false, []));
        sheet.Columns.Add(new ColumnInfo(1, 2, 20, true, false, 7, []));
        sheet.Columns.Add(new ColumnInfo(2, 3, 20, true, false, 8, []));
        var own = workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        sheet.SetStyle(new CellRef(1, 1), own);

        var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);
        Assert.Equal($"{own} 5 5 7 7 8 0", string.Join(' ', "B2 A2 C2 B3 C1 D1 E1".Split(' ').Select(cell => capture.StyleAt(Range(cell).First))));
    }

    private static GridSheet WithView(SheetView view, int loadedRows = int.MaxValue)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.View = view;
        return GridSheet.Capture(workbook, sheet, loadedRows);
    }

    private static readonly SheetView s_plain = new(0, 0, 100, true, false, null);

    [Fact]
    public void ACaptureKnowsWhereTheFileWasScrolledTo()
    {
        var sheet = WithView(s_plain with
        {
            FrozenRows = 3,
            FrozenColumns = 1,
            FrozenFrom = new CellRef(4, 2),
            ScrollStart = new CellRef(19, 7),
            ActiveCell = new CellRef(21, 8),
        });

        Assert.Equal((new CellRef(4, 2), new CellRef(7, 3)), (sheet.FrozenFrom, sheet.FrozenTo));
        Assert.Equal((new CellRef(19, 7), new CellRef(21, 8)), (sheet.ScrollStart, sheet.ActiveCell));
    }

    // The first three are what Excel wrote for a sheet scrolled to C5, and where it showed them again (probed 2026-12-25, Docs/sheets-excel-check.md).
    [Theory]
    [InlineData("ySplit=\"1\" topLeftCell=\"A6\"", "A5", "A6", "C6")]
    [InlineData("xSplit=\"1\" topLeftCell=\"D1\"", "C1", "D1", "D5")]
    [InlineData("xSplit=\"2\" ySplit=\"2\" topLeftCell=\"E7\"", "C5", "E7", "E7")]
    [InlineData("ySplit=\"1\"", "A5", "A6", "C6")]
    [InlineData("xSplit=\"1\"", "C1", "D1", "D5")]
    public void ADirectionWithoutASplitStartsWhereTheViewDoes(string pane, string from, string to, string start)
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet(
            before: $"<sheetViews><sheetView tabSelected=\"1\" topLeftCell=\"C5\" workbookViewId=\"0\"><pane {pane} state=\"frozenSplit\"/></sheetView></sheetViews>").Build());
        file.ReadAll(TestContext.Current.CancellationToken);

        var sheet = GridSheet.Capture(file.Workbook, file.Workbook.Sheets[0], int.MaxValue);

        Assert.Equal((from, to, start), (sheet.FrozenFrom.ToString(), sheet.FrozenTo.ToString(), sheet.ScrollStart.ToString()));
    }

    [Fact]
    public void WithoutFrozenCellsNothingIsHeldBack()
    {
        var sheet = WithView(s_plain with { FrozenFrom = new CellRef(4, 2) });

        Assert.Equal((default(CellRef), default(CellRef), null), (sheet.FrozenFrom, sheet.FrozenTo, sheet.ScrollStart));
    }

    [Fact]
    public void ASavedStartBeforeTheCellsThatScrollIsMovedToThem()
    {
        var sheet = WithView(s_plain with { FrozenRows = 3, FrozenColumns = 1, FrozenFrom = new CellRef(4, 2), ScrollStart = new CellRef(1, 9) });

        Assert.Equal(new CellRef(7, 9), sheet.ScrollStart);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(CellRef.MaxRows, 0)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void AnImpossiblePositionIsNone(int row, int column)
    {
        var cell = new CellRef(row, column);

        var sheet = WithView(s_plain with { FrozenRows = 3, FrozenFrom = cell, ScrollStart = cell, ActiveCell = cell });

        Assert.Equal((default(CellRef), new CellRef(3, 0), null, null), (sheet.FrozenFrom, sheet.FrozenTo, sheet.ScrollStart, sheet.ActiveCell));
    }

    [Fact]
    public void ACaptureAfterOneCellReusesTheRows()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetRow(2, new RowInfo(30, true, false, null, 0, false, []));
        sheet.Columns.Add(new ColumnInfo(0, 0, 20, true, false, 0, []));
        sheet.Merges.Add(Range("A1:B2"));
        sheet.SetValue(new CellRef(9, 3), CellValue.Num(1));
        var before = GridSheet.Capture(workbook, sheet, int.MaxValue);
        var former = GridGeometry.Of(before, 1, 7);

        sheet.SetValue(new CellRef(4, 1), CellValue.Num(5));
        var after = GridSheet.Capture(workbook, sheet, int.MaxValue, before);
        var geometry = GridGeometry.Of(after, 1, 7, former);

        Assert.Equal((false, 5.0), (before.Cells.Contains(4, 1), after.Cells.Get(4, 1).Number));
        Assert.Same(before.Rows, after.Rows);
        Assert.Same(before.Columns, after.Columns);
        Assert.Same(before.Merges, after.Merges);
        Assert.Same(before.ConditionalFormats, after.ConditionalFormats);
        Assert.Same(former.Rows, geometry.Rows);
        Assert.Same(former.Columns, geometry.Columns);
    }

    [Fact]
    public void ACaptureAfterAnotherChangeHasThatChange()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetRow(2, new RowInfo(30, true, false, null, 0, false, []));
        sheet.Merges.Add(Range("A1:B2"));
        var first = GridSheet.Capture(workbook, sheet, int.MaxValue);

        sheet.SetRow(3, new RowInfo(40, true, false, null, 0, false, []));
        sheet.Merges.Add(Range("D1:E2"));
        sheet.Columns.Add(new ColumnInfo(0, 0, 20, true, false, 0, []));
        var second = GridSheet.Capture(workbook, sheet, int.MaxValue, first);

        Assert.Equal((false, 40), (first.Rows.ContainsKey(3), second.Rows[3].Height));
        Assert.Equal((null, Range("D1:E2")), (first.MergeAt(new CellRef(1, 4)), second.MergeAt(new CellRef(1, 4))));
        Assert.Equal((0, 1), (first.Columns.Count, second.Columns.Count));
    }

    [Fact]
    public void TheGeometryAfterAnEditIsThatOfAFreshOne()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        var random = new Random(4242);
        for (var row = 0; row < 400; row += 3)
        {
            sheet.SetRow(row, new RowInfo(random.Next(4) == 0 ? null : random.Next(5, 60), true, random.Next(5) == 0, null, 0, false, []));
        }

        sheet.Columns.Add(new ColumnInfo(2, 30, 20, true, false, 0, []));
        sheet.Columns.Add(new ColumnInfo(40, 45, 5, true, true, 0, []));
        sheet.SetValue(default, CellValue.Num(1));
        var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);
        var geometry = GridGeometry.Of(capture, 1.3, 7);

        // Further down, past the rows with a height, and back up again.
        foreach (var cell in new CellRef[] { new(20, 3), new(150, 41), new(600, 60), new(601, 2) })
        {
            sheet.SetValue(cell, CellValue.Num(1));
            capture = GridSheet.Capture(workbook, sheet, int.MaxValue, capture);
            geometry = GridGeometry.Of(capture, 1.3, 7, geometry);
            AssertSame(GridGeometry.Of(GridSheet.Capture(workbook, sheet, int.MaxValue), 1.3, 7), geometry);
        }

        sheet.SetValue(new CellRef(601, 2), default);
        sheet.SetValue(new CellRef(600, 60), default);
        capture = GridSheet.Capture(workbook, sheet, int.MaxValue, capture);
        AssertSame(GridGeometry.Of(GridSheet.Capture(workbook, sheet, int.MaxValue), 1.3, 7), GridGeometry.Of(capture, 1.3, 7, geometry));
        AssertSame(GridGeometry.Of(capture, 2, 7), GridGeometry.Of(capture, 2, 7, geometry));
    }

    private static void AssertSame(GridGeometry expected, GridGeometry actual)
    {
        foreach (var (one, other) in new[] { (expected.Rows, actual.Rows), (expected.Columns, actual.Columns) })
        {
            Assert.Equal((one.Count, one.Total), (other.Count, other.Total));
            Assert.Equal(Enumerable.Range(0, one.Count + 1).Select(one.Offset), Enumerable.Range(0, one.Count + 1).Select(other.Offset));
            Assert.Equal(Enumerable.Range(0, (int)one.Total + 3).Select(at => one.IndexAt(at)), Enumerable.Range(0, (int)one.Total + 3).Select(at => other.IndexAt(at)));
            Assert.Equal(Enumerable.Range(0, one.Count).Select(at => one.Size(at)), Enumerable.Range(0, one.Count).Select(at => other.Size(at)));
        }
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(0)]
    public void TheGridReachesBehindTheSavedStart(int loadedRows)
    {
        var geometry = GridGeometry.Of(WithView(s_plain with { ScrollStart = new CellRef(4000, 300) }, loadedRows), 1, 7);
        var atTheEnd = GridGeometry.Of(WithView(s_plain with { ScrollStart = new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1) }, loadedRows), 1, 7);

        Assert.Equal((4051, 321), (geometry.Rows.Count, geometry.Columns.Count));
        Assert.Equal((CellRef.MaxRows, CellRef.MaxColumns), (atTheEnd.Rows.Count, atTheEnd.Columns.Count));
    }

    [Fact]
    public void TheDefaultSizesComeFromTheSheetFormat()
    {
        const string format = "<sheetFormatPr baseColWidth=\"10\" defaultColWidth=\"12.5\" defaultRowHeight=\"18\"/>";
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet(Rows(1), before: format).Sheet(Rows(1)).Build());
        file.ReadAll(TestContext.Current.CancellationToken);

        var set = GridSheet.Capture(file.Workbook, file.Workbook.Sheets[0], int.MaxValue);
        var absent = GridSheet.Capture(file.Workbook, file.Workbook.Sheets[1], int.MaxValue);

        Assert.Equal((18.0, 12.5, 10), (set.DefaultRowHeightPt, set.DefaultColumnWidth, set.BaseColumnWidth));
        Assert.Equal(((double?)null, (double?)null, 8), (absent.DefaultRowHeightPt, absent.DefaultColumnWidth, absent.BaseColumnWidth));
    }

    [Fact]
    public void ManyMergesAreFoundQuickly()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        for (var i = 0; i < 100_000; i++)
        {
            sheet.Merges.Add(new CellRange(new CellRef(i * 3, 0), new CellRef((i * 3) + 1, 2)));
        }

        var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);
        var watch = Stopwatch.StartNew();
        var found = 0;
        for (var i = 0; i < 10_000; i++)
        {
            found += capture.MergeAt(new CellRef(((i * 10) * 3) + 1, 2)) is { } merge && merge.First.Row == i * 30 ? 1 : 0;
        }

        watch.Stop();
        Assert.Equal(10_000, found);
        Assert.True(watch.ElapsedMilliseconds < 200, $"{watch.ElapsedMilliseconds} ms");
        Assert.Null(capture.MergeAt(new CellRef(2, 0)));
        Assert.Null(capture.MergeAt(new CellRef(0, 3)));
    }

    [Fact]
    public void AMergeOfTheWholeSheetIsFound()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        var whole = Range("A1:XFD1048576");
        sheet.Merges.Add(whole);

        var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);

        Assert.Equal(whole, capture.MergeAt(default));
        Assert.Equal(whole, capture.MergeAt(new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)));
        Assert.Equal((CellRef.MaxRows, CellRef.MaxColumns), (capture.UsedRows, capture.UsedColumns));
    }

    [Theory]
    [InlineData(12, 12, 4, 4)]
    [InlineData(40, 40, 3, 3)]
    [InlineData(40, 40, 40, 1)]
    [InlineData(40, 40, 1, 40)]
    [InlineData(CellRef.MaxRows, CellRef.MaxColumns, 600_000, 9000)]
    [InlineData(CellRef.MaxRows, 30, 60_000, 3)]
    public void OfMergesThatOverlapTheFirstInTheFileStays(int rows, int columns, int height, int width)
    {
        var random = new Random(4242);
        for (var round = 0; round < 40; round++)
        {
            var workbook = new Workbook();
            var sheet = workbook.AddSheet("S");
            var expected = new List<CellRange>();
            for (var i = 0; i < 150; i++)
            {
                var first = new CellRef(random.Next(rows), random.Next(columns));
                var merge = new CellRange(first, new CellRef(Math.Min(rows - 1, first.Row + random.Next(height)), Math.Min(columns - 1, first.Col + random.Next(width))));
                sheet.Merges.Add(merge);
                if (!expected.Exists(m => Overlap(m, merge)))
                {
                    expected.Add(merge);
                }
            }

            var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);

            Assert.Equal(expected, capture.Merges);
            Assert.Equal(150, sheet.Merges.Count);
            foreach (var merge in sheet.Merges)
            {
                foreach (var cell in new[] { merge.First, merge.Last, new CellRef(merge.First.Row, merge.Last.Col), new CellRef(merge.Last.Row, merge.First.Col) })
                {
                    var owner = expected.FindIndex(m => m.Contains(cell));
                    Assert.Equal(owner < 0 ? null : expected[owner], capture.MergeAt(cell));
                }
            }
        }

        static bool Overlap(CellRange a, CellRange b) =>
            a.First.Row <= b.Last.Row && b.First.Row <= a.Last.Row && a.First.Col <= b.Last.Col && b.First.Col <= a.Last.Col;
    }

    [Fact]
    public void MergesOutsideTheSheetAreLeftOut()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.Merges.Add(new CellRange(new CellRef(-3, -3), new CellRef(int.MaxValue, 2)));
        sheet.Merges.Add(new CellRange(new CellRef(8, 2), new CellRef(1, 0)));
        sheet.Merges.Add(Range("A1:B2"));

        var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);

        Assert.Equal([Range("A1:B2")], capture.Merges);
        Assert.Equal((2, 2), (capture.UsedRows, capture.UsedColumns));
    }

    [Fact]
    public void AMillionMergesThatOverlapAreSortedOutInTime()
    {
        // About the most that the reader takes. The copy at the end makes the file a damaged one.
        var merges = new CellRange[1_000_001];
        for (var i = 0; i < merges.Length - 1; i++)
        {
            var first = new CellRef(i % 500_000 * 2, i / 500_000 * 4);
            merges[i] = new CellRange(first, new CellRef(first.Row + 1, first.Col + 2));
        }

        merges[^1] = merges[0];

        var watch = Stopwatch.StartNew();
        var kept = MergeFilter.Disjoint(merges);
        watch.Stop();

        Assert.True(kept.AsSpan().SequenceEqual(merges.AsSpan(0, merges.Length - 1)));
        Assert.True(watch.ElapsedMilliseconds < 15_000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ManyIdenticalTallMergesTakeLittleMemory()
    {
        // A file may repeat one merge a million times; the index must not keep every copy at every node.
        var tall = Range("A2:B1048575");
        var merges = Enumerable.Repeat(tall, 100_000).ToArray();
        _ = new MergeIndex([tall]).Find(default);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var index = new MergeIndex(merges);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 1, 8 * 1024 * 1024);
        Assert.Equal(tall, index.Find(new CellRef(500_000, 1)));
        Assert.Null(index.Find(new CellRef(0, 0)));
    }
}
