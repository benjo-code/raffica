using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

/// <summary>Results of formulas, which a calculation puts into cells without editing them.</summary>
public sealed class CellResultTests
{
    private static readonly CellRef s_a1 = new(0, 0);
    private static readonly CellRef s_d2 = new(1, 3);

    private static CellRange Range(string a1) => CellRange.TryParse(a1, out var range) ? range : throw new ArgumentException(a1);

    private static CellRef At(string a1) => CellRef.TryParse(a1, out var cell) ? cell : throw new ArgumentException(a1);

    private static (Workbook Workbook, Worksheet Sheet) Formula()
    {
        var workbook = new Workbook();
        workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        var sheet = workbook.AddSheet("s");
        sheet.SetFormula(s_a1, "1+1");
        sheet.SetStyle(s_a1, 1);
        workbook.MarkClean();
        return (workbook, sheet);
    }

    // A dynamic array in D2:D5 with the results 1 to 4.
    private static (Workbook Workbook, Worksheet Sheet) Array()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("s");
        for (var i = 0; i < 4; i++)
        {
            sheet.Cells.Set(s_d2.Row + i, s_d2.Col, CellValue.Num(i + 1));
        }

        sheet.Cells.SetFormula(s_d2.Row, s_d2.Col, sheet.Formulas.Add(new CellFormula(FormulaKind.Array, "SEQUENCE(4)", s_d2, Range("D2:D5"), [])));
        sheet.FillExtra(s_d2, new CellExtra("1", null, false, null, null, null));
        workbook.MarkClean();
        return (workbook, sheet);
    }

    [Fact]
    public void AResultKeepsFormulaStyleAndRevision()
    {
        var (workbook, sheet) = Formula();
        var (revision, formulas) = (sheet.Revision, sheet.Cells.FormulaRevision);

        sheet.SetResult(s_a1, CellValue.Num(7));

        Assert.Equal(CellValue.Num(7), sheet.Cells.Get(0, 0));
        Assert.Equal("1+1", sheet.FormulaText(s_a1));
        Assert.Equal(1, sheet.Cells.Style(0, 0));
        Assert.Equal((revision, formulas), (sheet.Revision, sheet.Cells.FormulaRevision));
        Assert.False(sheet.IsDirty);
        Assert.False(workbook.ChangedCells);
        Assert.False(sheet.FormulasChanged);
        Assert.True(sheet.ResultsChanged);
    }

    [Fact]
    public void AnEqualResultChangesNothing()
    {
        var (_, sheet) = Formula();
        sheet.SetResult(s_a1, CellValue.Str("x"));
        sheet.MarkClean();
        var revision = sheet.Cells.Revision;

        sheet.SetResult(s_a1, CellValue.Str("x"));

        Assert.Equal(revision, sheet.Cells.Revision);
        Assert.False(sheet.ResultsChanged);
    }

    [Fact]
    public void AnEqualResultKeepsItsValueMetadata()
    {
        var (_, sheet) = Formula();
        var extra = new CellExtra(null, "1", false, null, null, null);
        sheet.FillExtra(s_a1, extra);

        sheet.SetResult(s_a1, default);

        Assert.Equal(extra, sheet.Extras[s_a1]);
        Assert.False(sheet.ResultsChanged);
    }

    [Fact]
    public void ANewResultDropsTheRawValueAndTheValueMetadata()
    {
        var (_, sheet) = Formula();
        sheet.FillExtra(s_a1, new CellExtra("1", "2", true, "d", "2026-01-01", "<extLst/>"));

        sheet.SetResult(s_a1, default);

        Assert.Equal(new CellExtra("1", null, true, null, null, "<extLst/>"), sheet.Extras[s_a1]);
        Assert.True(sheet.ResultsChanged);
    }

    [Fact]
    public void AResultInACellWithoutFormulaIsRefused()
    {
        var (_, sheet) = Formula();
        sheet.SetValue(At("B1"), CellValue.Num(1));
        sheet.MarkClean();

        Assert.Throws<InvalidOperationException>(() => sheet.SetResult(At("B1"), CellValue.Num(2)));
        Assert.Throws<InvalidOperationException>(() => sheet.SetResult(At("C1"), CellValue.Num(2)));

        Assert.Equal(CellValue.Num(1), sheet.Cells.Get(0, 1));
        Assert.False(sheet.ResultsChanged);
    }

    [Fact]
    public void AResultOfAnUnloadedSheetIsRefused()
    {
        var (_, sheet) = Formula();
        sheet.IsLoaded = false;

        Assert.Throws<InvalidOperationException>(() => sheet.SetResult(s_a1, CellValue.Num(2)));
        Assert.Throws<InvalidOperationException>(() => sheet.SetArrayRange(s_a1, Range("A1:A2")));
    }

    [Fact]
    public void ACellOfAnArrayRangeTakesAResult()
    {
        var (workbook, sheet) = Array();

        sheet.SetResult(At("D5"), CellValue.Num(40));

        Assert.Equal(CellValue.Num(40), sheet.Cells.Get(4, 3));
        Assert.True(sheet.ResultsChanged);
        Assert.False(sheet.IsDirty);
        Assert.False(workbook.ChangedCells);
    }

    [Fact]
    public void ASmallerArrayRangeEmptiesTheRest()
    {
        var (workbook, sheet) = Array();
        var formulas = sheet.Cells.FormulaRevision;
        sheet.FillExtra(At("D5"), new CellExtra(null, "1", false, "d", "2026-01-01", null));

        sheet.SetArrayRange(s_d2, Range("D2:D3"));

        Assert.False(sheet.Extras.ContainsKey(At("D5")));

        Assert.Equal(CellValue.Num(2), sheet.Cells.Get(2, 3));
        Assert.Equal(default, sheet.Cells.Get(3, 3));
        Assert.Equal(default, sheet.Cells.Get(4, 3));
        Assert.Equal("1", sheet.Extras[s_d2].CellMetadata);
        Assert.True(sheet.IsDynamicArray(s_d2));
        Assert.Equal(Range("D2:D3"), sheet.Formulas[sheet.Cells.Formula(1, 3)].Range);
        Assert.Equal(formulas, sheet.Cells.FormulaRevision);
        Assert.False(sheet.IsDirty);
        Assert.False(workbook.ChangedCells);
        Assert.True(sheet.ResultsChanged);
        Assert.Throws<InvalidOperationException>(() => sheet.SetResult(At("D4"), CellValue.Num(1)));
    }

    [Fact]
    public void ALargerArrayRangeTakesResultsInItsNewCells()
    {
        var (_, sheet) = Array();

        sheet.SetArrayRange(s_d2, Range("D2:E5"));
        sheet.SetResult(At("E5"), CellValue.Bool(true));

        Assert.Equal(CellValue.Bool(true), sheet.Cells.Get(4, 4));
    }

    [Fact]
    public void TheSameArrayRangeChangesNothing()
    {
        var (_, sheet) = Array();
        var revision = sheet.Cells.Revision;

        sheet.SetArrayRange(s_d2, Range("D2:D5"));

        Assert.Equal(revision, sheet.Cells.Revision);
        Assert.False(sheet.ResultsChanged);
    }

    [Fact]
    public void AnArrayRangeWithoutAnArrayFormulaOrNotFromItsAnchorIsRefused()
    {
        var (_, sheet) = Array();
        sheet.SetFormula(s_a1, "1");
        sheet.MarkClean();

        Assert.Throws<InvalidOperationException>(() => sheet.SetArrayRange(s_a1, Range("A1:A2")));
        Assert.Throws<InvalidOperationException>(() => sheet.SetArrayRange(At("D3"), Range("D3:D4")));
        Assert.Throws<ArgumentException>(() => sheet.SetArrayRange(s_d2, Range("D1:D5")));
        Assert.False(sheet.ResultsChanged);
    }

    [Fact]
    public void OnlyAnArrayWithCellMetadataIsDynamic()
    {
        var (_, sheet) = Array();
        Assert.True(sheet.IsDynamicArray(s_d2));
        Assert.False(sheet.IsDynamicArray(At("D3")));

        sheet.FillExtra(s_d2, null);

        Assert.False(sheet.IsDynamicArray(s_d2));
    }

    [Fact]
    public void AResultInAStyledColumnKeepsTheLookOfTheColumn()
    {
        var (_, sheet) = Array();
        sheet.Columns.Add(new ColumnInfo(4, 4, 10, false, false, 1, []));

        sheet.SetArrayRange(s_d2, Range("D2:E3"));
        sheet.SetResult(At("E2"), CellValue.Num(5));
        Assert.Equal(1, sheet.Cells.Style(1, 4));

        sheet.SetResult(At("E2"), default);
        Assert.True(sheet.Cells.Contains(1, 4));
        Assert.Equal(1, sheet.Cells.Style(1, 4));
    }
}
