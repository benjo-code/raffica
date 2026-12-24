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
        file.ReadRows(sheet, 101);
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
        Assert.Equal((1, 2, 150, false), (capture.FrozenRows, capture.FrozenColumns, capture.ZoomPercent, capture.ShowGridLines));
        Assert.Equal((2, 2), (capture.UsedRows, capture.UsedColumns));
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

    [Fact]
    public void MergesThatOverlapStillAnswerEveryCellTheyCover()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        CellRange[] merges = [Range("A1:H1"), Range("B1:C1"), Range("D1:E4"), Range("G1:J1")];
        foreach (var merge in merges)
        {
            sheet.Merges.Add(merge);
        }

        var capture = GridSheet.Capture(workbook, sheet, int.MaxValue);

        for (var row = 0; row < 5; row++)
        {
            for (var col = 0; col < 12; col++)
            {
                var cell = new CellRef(row, col);
                var found = capture.MergeAt(cell);
                Assert.Equal(merges.Any(m => m.Contains(cell)), found is not null);
                Assert.True(found is null || found.Value.Contains(cell));
            }
        }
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
