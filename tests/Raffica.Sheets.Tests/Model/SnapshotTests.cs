using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class SnapshotTests
{
    private static readonly RowInfo s_tall = new(30, true, false, null, 0, false, []);

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    [Fact]
    public void AListIsCopiedOnlyAfterAChange()
    {
        var sheet = new Workbook().AddSheet("S");
        sheet.Merges.Add(Range("A1:B2"));
        var first = sheet.Merges.Snapshot();
        Assert.Same(first, sheet.Merges.Snapshot());

        sheet.Merges.Add(Range("D1:E2"));
        var second = sheet.Merges.Snapshot();
        sheet.Merges.RemoveAt(0);
        var third = sheet.Merges.Snapshot();
        sheet.Merges[0] = Range("G1:H2");
        var fourth = sheet.Merges.Snapshot();
        sheet.Merges.Clear();

        Assert.Equal(["A1:B2", "A1:B2 D1:E2", "D1:E2", "G1:H2", ""], new[] { first, second, third, fourth, sheet.Merges.Snapshot() }.Select(list => string.Join(' ', list)));
    }

    [Fact]
    public void TheRowsAreCopiedOnlyAfterAChange()
    {
        var sheet = new Workbook().AddSheet("S");
        sheet.SetRow(2, s_tall);
        var first = sheet.SnapshotRows();
        sheet.SetValue(default, CellValue.Num(1));
        Assert.Same(first, sheet.SnapshotRows());

        sheet.SetRow(5, s_tall);
        var second = sheet.SnapshotRows();
        sheet.SetRow(2, null);

        Assert.Equal(["2", "2 5", "5"], new[] { first, second, sheet.SnapshotRows() }.Select(rows => string.Join(' ', rows.Keys.Order())));
    }

    [Fact]
    public void AFrozenWorkbookAndASnapshotShareTheRows()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        sheet.SetRow(2, s_tall);
        var snapshot = sheet.SnapshotRows();
        var frozen = workbook.Freeze();

        sheet.SetRow(3, s_tall);

        Assert.Equal((1, 1, 2), (snapshot.Count, frozen.Sheets[0].SnapshotRows().Count, sheet.SnapshotRows().Count));
    }

    [Theory]
    [InlineData("A1", 1.0, true)] // The value it has.
    [InlineData("A1", 2.0, false)]
    [InlineData("A1", null, false)]
    [InlineData("B2", 9.0, false)] // An empty cell inside.
    [InlineData("D1", 9.0, true)] // Outside.
    [InlineData("A900", 9.0, true)]
    [InlineData("C300", 9.0, false)]
    public void ValuesOfARangeAreComparedByCell(string at, double? value, bool isSame)
    {
        var sheet = new Workbook().AddSheet("S");
        sheet.SetValue(default, CellValue.Num(1));
        sheet.SetValue(new CellRef(299, 1), CellValue.Str("x"));
        var before = sheet.Cells.Snapshot();

        sheet.SetValue(Range(at).First, value is { } number ? CellValue.Num(number) : default);

        Assert.Equal(isSame, sheet.Cells.Snapshot().HasSameValues(before, Range("A1:C500")));
        Assert.Equal(isSame, before.HasSameValues(sheet.Cells.Snapshot(), Range("A1:C500")));
    }

    [Fact]
    public void AStyleIsNoValueAndAFormulaWithoutAValueIsNotAnEmptyCell()
    {
        var sheet = new Workbook().AddSheet("S");
        sheet.SetValue(default, CellValue.Num(1));
        var before = sheet.Cells.Snapshot();

        sheet.SetStyle(default, 0);
        sheet.SetStyle(new CellRef(4, 0), 0);
        Assert.True(sheet.Cells.Snapshot().HasSameValues(before, Range("A1:A9")));
        sheet.SetFormula(new CellRef(4, 0), "1+1");
        Assert.False(sheet.Cells.Snapshot().HasSameValues(before, Range("A1:A9")));
    }
}
