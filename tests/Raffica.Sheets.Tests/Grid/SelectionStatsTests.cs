using System.Diagnostics;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

[Collection(WallClockGroup.Name)]
public sealed class SelectionStatsTests
{
    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;

    public SelectionStatsTests() => _sheet = _workbook.AddSheet("S");

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private void Set(int row, int col, CellValue value) => _sheet.SetValue(new CellRef(row, col), value);

    private SelectionStats Of(string primary, params string[] others)
    {
        var (first, last) = Range(primary);
        var selection = new GridSelection(last, first, [.. others.Select(Range)]);
        return SelectionStats.Of(GridSheet.Capture(_workbook, _sheet, int.MaxValue), selection, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void OnlyNumbersAreAddedUp()
    {
        Set(0, 0, CellValue.Num(2));
        Set(1, 0, CellValue.Num(-4));
        Set(2, 0, CellValue.Str("7"));
        Set(3, 0, CellValue.Bool(true));
        Set(4, 0, CellValue.Err(CellError.NA));
        _sheet.SetFormula(new CellRef(5, 0), "1+1");
        _sheet.SetStyle(new CellRef(6, 0), 0);

        Assert.Equal(new SelectionStats(6, 2, -2, -1, -4, 2) { Errors = 1 }, Of("A1:C20"));
        Assert.Equal(new SelectionStats(1, 0, 0, null, null, null), Of("A3"));
        Assert.Equal(new SelectionStats(0, 0, 0, null, null, null), Of("XFD1048576"));
    }

    [Fact]
    public void StatsOfOverlappingRangesCountOnce()
    {
        for (var row = 0; row < 10; row++)
        {
            for (var col = 0; col < 10; col++)
            {
                Set(row, col, CellValue.Num(1));
            }
        }

        Assert.Equal(16 + 16 - 4, Of("A1:D4", "C3:F6").Count);
        Assert.Equal(100, Of("A1:J10", "B2:C3", "A1:J10", "A10:J10").Sum);
        Assert.Equal(3 + 2, Of("A8:A9", "A1:A3", "A2").Numbers);
        Assert.Equal(10 + 10 - 1, Of("A1:A1048576", "A1:XFD1").Numbers);
    }

    [Fact]
    public void StatsOfAWholeColumnOfAMillionRowsAreUnderHalfASecond()
    {
        for (var row = 0; row < CellRef.MaxRows; row++)
        {
            _sheet.Cells.Set(row, 0, CellValue.Num(1));
        }

        var sheet = GridSheet.Capture(_workbook, _sheet, int.MaxValue);
        var selection = new GridSelection(new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1), default, []);

        var watch = Stopwatch.StartNew();
        var stats = SelectionStats.Of(sheet, selection, TestContext.Current.CancellationToken);
        watch.Stop();

        Assert.Equal((CellRef.MaxRows, 1.0), (stats.Numbers, stats.Average));
        Assert.InRange(watch.ElapsedMilliseconds, 0, 500);
    }

    // The rows of Docs/sheets-excel-check.md, "The status bar".
    [Fact]
    public void HiddenRowsAreLeftOutAndHiddenColumnsCount()
    {
        for (var i = 0; i < 6; i++)
        {
            Set(i + 1, 0, CellValue.Num(1 << i));
            Set(i + 1, 1, CellValue.Num(100 << i));
            Set(i + 1, 2, CellValue.Num(10_000 << i));
        }

        _sheet.Columns.Add(new ColumnInfo(1, 1, 9, true, true, 0, []));
        Assert.Equal((18, 636_363.0), (Of("A2:C7").Count, Of("A2:C7").Sum));

        HideRow(3);
        Assert.Equal((5, 59.0, 11.8), (Of("A1:A7").Count, Of("A1:A7").Sum, Of("A1:A7").Average));
        Assert.Equal(59, Of("A1:A1048576").Sum);
        Assert.Equal(0, Of("A4").Count);

        // A row without a height is hidden too, also at an end.
        _sheet.SetRow(6, new RowInfo(0, true, false, null, 0, false, []));
        HideRow(1);
        Assert.Equal(2 + 8 + 16, Of("A1:A7", "A3:A6").Sum);
    }

    [Fact]
    public void ErrorsAreCountedApartUnlessTheirRowIsHidden()
    {
        Set(0, 0, CellValue.Num(1));
        Set(1, 0, CellValue.Err(CellError.NA));
        Set(2, 1, CellValue.Err(CellError.Div0));
        _sheet.Columns.Add(new ColumnInfo(1, 1, 9, true, true, 0, []));

        Assert.Equal((3, 2), (Of("A1:B3").Count, Of("A1:B3").Errors));

        HideRow(1);
        Assert.Equal((1, 0), (Of("A1:A3").Count, Of("A1:A3").Errors));
    }

    [Fact]
    public void EveryOtherRowHiddenIsStillFast()
    {
        for (var row = 0; row < CellRef.MaxRows; row++)
        {
            _sheet.Cells.Set(row, 0, CellValue.Num(1));
        }

        for (var row = 0; row < CellRef.MaxRows; row += 2)
        {
            HideRow(row);
        }

        // A cell far on the right: the empty columns between are not read run by run.
        Set(1, CellRef.MaxColumns - 1, CellValue.Num(1));
        var sheet = GridSheet.Capture(_workbook, _sheet, int.MaxValue);
        var selection = new GridSelection(new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1), default, []);

        var watch = Stopwatch.StartNew();
        var stats = SelectionStats.Of(sheet, selection, TestContext.Current.CancellationToken);
        watch.Stop();

        Assert.Equal((CellRef.MaxRows / 2) + 1, stats.Numbers);
        Assert.InRange(watch.ElapsedMilliseconds, 0, 1000);
    }

    [Fact]
    public void StatisticsOfAColumnOfTextsMakeNoStrings()
    {
        const int Rows = 100_000;
        for (var row = 0; row < Rows; row++)
        {
            _sheet.Cells.Set(row, 0, CellValue.Str($"text {row}"));
        }

        var sheet = GridSheet.Capture(_workbook, _sheet, int.MaxValue);
        var selection = new GridSelection(new CellRef(CellRef.MaxRows - 1, 0), default, []);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var stats = SelectionStats.Of(sheet, selection, TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal((Rows, 0), (stats.Count, stats.Numbers));
        Assert.InRange(allocated, 0, 1024 * 1024);
    }

    private void HideRow(int row) => _sheet.SetRow(row, new RowInfo(null, false, true, null, 0, false, []));

    [Fact]
    public void ACancelledReadStops()
    {
        Set(0, 0, CellValue.Num(1));
        var sheet = GridSheet.Capture(_workbook, _sheet, int.MaxValue);

        Assert.Throws<OperationCanceledException>(() => SelectionStats.Of(sheet, GridSelection.At(default), new CancellationToken(true)));
    }
}
