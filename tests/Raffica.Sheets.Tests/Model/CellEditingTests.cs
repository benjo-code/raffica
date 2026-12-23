using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class CellEditingTests
{
    private static readonly CellExtra s_metadata = new("1", "2", false, "d", "raw", null);
    private static readonly CellRef s_a1 = new(0, 0);
    private static readonly CellRef s_a2 = new(1, 0);
    private static readonly CellRef s_a3 = new(2, 0);

    private static Worksheet NewSheet(Workbook workbook) => workbook.AddSheet("Sheet1");

    /// <summary>A shared group in A1 to A3 with the master in A1 ("B1*2"), each with a cached value; filled as a reader does.</summary>
    private static (Workbook Workbook, Worksheet Sheet) SharedGroup()
    {
        var workbook = new Workbook();
        var sheet = NewSheet(workbook);
        var id = sheet.Formulas.Add(new CellFormula(FormulaKind.Shared, "B1*2", s_a1, new CellRange(s_a1, s_a3), [new RawAttr("", "ca", "", "1")]));
        for (var row = 0; row < 3; row++)
        {
            sheet.Cells.SetFormula(row, 0, id);
            sheet.Cells.Set(row, 0, CellValue.Num(row));
        }

        workbook.MarkClean();
        return (workbook, sheet);
    }

    /// <summary>An array formula with its anchor in A1 and results down to A3; A2 and A3 only hold values.</summary>
    private static (Workbook Workbook, Worksheet Sheet) Array(FormulaKind kind = FormulaKind.Array)
    {
        var workbook = new Workbook();
        var sheet = NewSheet(workbook);
        sheet.Cells.SetFormula(0, 0, sheet.Formulas.Add(new CellFormula(kind, "B1:B3", s_a1, new CellRange(s_a1, s_a3), [])));
        for (var row = 0; row < 3; row++)
        {
            sheet.Cells.Set(row, 0, CellValue.Num(row + 1));
        }

        sheet.FillExtra(s_a1, s_metadata);
        workbook.MarkClean();
        return (workbook, sheet);
    }

    [Fact]
    public void OverwritingASharedMasterGivesEveryFollowerItsOwnText()
    {
        var (workbook, sheet) = SharedGroup();

        Assert.Equal(CellChange.Changed, sheet.SetValue(s_a1, CellValue.Num(7)));

        Assert.Null(sheet.FormulaText(s_a1));
        Assert.Equal("B2*2", sheet.FormulaText(s_a2));
        Assert.Equal("B3*2", sheet.FormulaText(s_a3));
        var second = sheet.Formulas[sheet.Cells.Formula(1, 0)];
        Assert.Equal((FormulaKind.Normal, s_a2, null), (second.Kind, second.Anchor, second.Range));
        Assert.Equal("ca", Assert.Single(second.OtherAttributes).LocalName);
        Assert.Equal(CellValue.Num(2), sheet.Cells.Get(2, 0));
        Assert.Equal(1, sheet.Revision);
        Assert.True(sheet.FormulasChanged);
        Assert.True(workbook.ChangedCells);
    }

    [Fact]
    public void SetFormulaOnASharedMasterKeepsTheFollowers()
    {
        var (_, sheet) = SharedGroup();

        sheet.SetFormula(s_a1, "1+1");

        Assert.Equal("1+1", sheet.FormulaText(s_a1));
        Assert.Equal("B2*2", sheet.FormulaText(s_a2));
    }

    // In a file a cell that is not there takes the format of its row, or else of its column.
    [Theory]
    [InlineData(1, null, true)]
    [InlineData(1, 0, true)]
    [InlineData(null, 1, true)]
    [InlineData(0, 1, false)]
    [InlineData(null, null, false)]
    [InlineData(null, 0, false)]
    public void ACellThatLosesItsStyleOrValueStaysWhereItsRowOrColumnHasOne(int? rowStyle, int? columnStyle, bool stays)
    {
        var workbook = new Workbook();
        var sheet = NewSheet(workbook);
        workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        workbook.Styles.AddCellFormat(new CellFormat(0, 0, 1, 0, 0, "<xf/>"));
        if (rowStyle is not null)
        {
            sheet.SetRow(0, new RowInfo(null, false, false, rowStyle, 0, false, []));
        }

        if (columnStyle is { } style)
        {
            sheet.Columns.Add(new ColumnInfo(0, 2, null, false, false, style, []));
        }

        workbook.MarkClean();
        var (blank, styled, valued) = (new CellRef(0, 0), new CellRef(0, 1), new CellRef(0, 2));

        // A cell that was not there: the default style is a change only where the cell looks otherwise without it.
        sheet.SetStyle(blank, 0);
        Assert.Equal((stays, stays), (sheet.Cells.Contains(0, 0), sheet.IsDirty));
        var revision = sheet.Revision;
        sheet.SetStyle(blank, 0);
        Assert.Equal(revision, sheet.Revision);

        sheet.SetStyle(styled, 1);
        sheet.SetStyle(styled, 0);
        Assert.Equal((stays, 0), (sheet.Cells.Contains(0, 1), sheet.Cells.Style(0, 1)));

        sheet.SetValue(valued, CellValue.Num(1));
        sheet.SetValue(valued, default);
        Assert.Equal((stays, default), (sheet.Cells.Contains(0, 2), sheet.Cells.Get(0, 2)));

        Assert.Equal(stays ? [blank, styled, valued] : [], sheet.Cells.CellsInRowOrder());
    }

    [Fact]
    public void TheCellsOfARemovedArrayStayInAStyledRow()
    {
        var (_, sheet) = Array();
        sheet.SetRow(1, new RowInfo(null, false, false, 1, 0, false, []));
        sheet.SetValue(s_a1, default);

        Assert.True(sheet.Cells.Contains(1, 0));
        Assert.Equal([s_a2], sheet.Cells.CellsInRowOrder());
    }

    [Fact]
    public void OverwritingAFollowerLeavesTheGroup()
    {
        var (_, sheet) = SharedGroup();
        var group = sheet.Cells.Formula(0, 0);

        sheet.SetValue(s_a2, CellValue.Str("x"));

        Assert.Null(sheet.FormulaText(s_a2));
        Assert.Equal(group, sheet.Cells.Formula(0, 0));
        Assert.Equal(group, sheet.Cells.Formula(2, 0));
        Assert.Equal("B3*2", sheet.FormulaText(s_a3));
        Assert.True(sheet.FormulasChanged);
    }

    [Theory]
    [InlineData(FormulaKind.Array, 1)]
    [InlineData(FormulaKind.Array, 2)]
    [InlineData(FormulaKind.DataTable, 0)]
    [InlineData(FormulaKind.DataTable, 2)]
    public void ACellInsideAnArrayRangeIsRefusedAndNothingChanges(FormulaKind kind, int row)
    {
        var (workbook, sheet) = Array(kind);
        var at = new CellRef(row, 0);

        Assert.Equal(CellChange.PartOfArray, sheet.SetValue(at, CellValue.Num(9)));
        Assert.Equal(CellChange.PartOfArray, sheet.SetFormula(at, "1"));

        Assert.Equal(CellValue.Num(row + 1), sheet.Cells.Get(row, 0));
        Assert.Equal(s_metadata, sheet.Extras[s_a1]);
        Assert.Equal(0, sheet.Revision);
        Assert.False(sheet.FormulasChanged);
        Assert.False(workbook.ChangedCells);
    }

    [Fact]
    public void SettingTheArrayAnchorRemovesTheArrayAndItsMetadata()
    {
        var (_, sheet) = Array();
        sheet.Cells.SetStyle(1, 0, 0);

        Assert.Equal(CellChange.Changed, sheet.SetValue(s_a1, CellValue.Num(9)));

        Assert.Equal(CellValue.Num(9), sheet.Cells.Get(0, 0));
        Assert.Equal(default, sheet.Cells.Get(1, 0));
        Assert.Equal(default, sheet.Cells.Get(2, 0));
        Assert.Null(sheet.FormulaText(s_a1));
        Assert.Empty(sheet.Extras);
        Assert.Equal(1, sheet.Revision);
        Assert.True(sheet.FormulasChanged);
        Assert.Equal(CellChange.Changed, sheet.SetValue(s_a2, CellValue.Num(1)));
    }

    [Fact]
    public void TheAnchorOfALegacyArrayOfSeveralCellsIsRefusedAndNothingChanges()
    {
        var (workbook, sheet) = Array();
        var extra = s_metadata with { CellMetadata = null };
        sheet.FillExtra(s_a1, extra);

        Assert.Equal(CellChange.PartOfArray, sheet.SetValue(s_a1, CellValue.Num(9)));
        Assert.Equal(CellChange.PartOfArray, sheet.SetFormula(s_a1, "1"));

        Assert.Equal(CellValue.Num(1), sheet.Cells.Get(0, 0));
        Assert.Equal(CellValue.Num(2), sheet.Cells.Get(1, 0));
        Assert.Equal("B1:B3", sheet.FormulaText(s_a1));
        Assert.Equal(extra, sheet.Extras[s_a1]);
        Assert.Equal(0, sheet.Revision);
        Assert.False(sheet.FormulasChanged);
        Assert.False(workbook.ChangedCells);
    }

    [Fact]
    public void ALegacyArrayOfOneCellCanBeOverwritten()
    {
        var sheet = NewSheet(new Workbook());
        sheet.Cells.SetFormula(0, 0, sheet.Formulas.Add(new CellFormula(FormulaKind.Array, "SUM(B1:B3)", s_a1, new CellRange(s_a1, s_a1), [])));

        Assert.Equal(CellChange.Changed, sheet.SetValue(s_a1, CellValue.Num(9)));
        Assert.Null(sheet.FormulaText(s_a1));
    }

    [Fact]
    public void RemovingAnArrayDropsTheExtrasOfEveryCellOfItsRange()
    {
        var (_, sheet) = Array();
        var raw = new CellExtra(null, null, false, "d", "2026-01-01", null);
        sheet.Cells.Set(1, 0, default);
        sheet.FillExtra(s_a2, raw);
        sheet.FillExtra(s_a3, raw with { Phonetic = true });
        sheet.FillExtra(new CellRef(3, 0), raw);

        sheet.SetValue(s_a1, CellValue.Num(9));

        Assert.False(sheet.Extras.ContainsKey(s_a2));
        Assert.Equal(new CellExtra(null, null, true, null, null, null), sheet.Extras[s_a3]);
        Assert.Equal(raw, sheet.Extras[new CellRef(3, 0)]);
    }

    [Fact]
    public void SetValueKeepsTheRestOfAnExtra()
    {
        var sheet = NewSheet(new Workbook());
        sheet.FillExtra(s_a1, new CellExtra("1", "2", true, "d", "raw", "<extLst/>"));

        sheet.SetValue(s_a1, CellValue.Bool(true));

        Assert.Equal(new CellExtra(null, null, true, null, null, "<extLst/>"), sheet.Extras[s_a1]);
    }

    [Fact]
    public void FormulaRevisionMovesWhenAFormulaIsAddedOrRemoved()
    {
        var workbook = new Workbook();
        var sheet = NewSheet(workbook);
        var revision = sheet.Cells.FormulaRevision;

        sheet.SetValue(s_a1, CellValue.Num(1));
        Assert.Equal(revision, sheet.Cells.FormulaRevision);

        sheet.SetFormula(s_a1, "A2+1");
        Assert.True(sheet.Cells.FormulaRevision > revision);
        Assert.Equal(default, sheet.Cells.Get(0, 0));
        Assert.Equal("A2+1", sheet.FormulaText(s_a1));
        Assert.Equal(FormulaKind.Normal, sheet.Formulas[sheet.Cells.Formula(0, 0)].Kind);

        revision = sheet.Cells.FormulaRevision;
        sheet.SetFormula(s_a1, "A2+2");
        Assert.True(sheet.Cells.FormulaRevision > revision);

        revision = sheet.Cells.FormulaRevision;
        sheet.SetValue(s_a1, default);
        Assert.True(sheet.Cells.FormulaRevision > revision);
        Assert.Null(sheet.FormulaText(s_a1));
        Assert.Equal(4, sheet.Revision);
    }

    [Fact]
    public void SettingWhatIsThereIsNoChange()
    {
        var workbook = new Workbook();
        var sheet = NewSheet(workbook);
        sheet.SetValue(s_a1, CellValue.Str("x"));
        sheet.SetFormula(s_a2, "1+1");
        workbook.MarkClean();
        Assert.False(workbook.ChangedCells);

        Assert.Equal(CellChange.Changed, sheet.SetValue(s_a1, CellValue.Str("x")));
        Assert.Equal(CellChange.Changed, sheet.SetFormula(s_a2, "1+1"));
        Assert.Equal(CellChange.Changed, sheet.SetValue(s_a3, default));

        Assert.False(sheet.IsDirty);
        Assert.False(sheet.FormulasChanged);
        Assert.False(workbook.ChangedCells);
    }

    [Fact]
    public void TheSameTextWithoutItsRunsAndMinusZeroAreChanges()
    {
        var workbook = new Workbook();
        var sheet = NewSheet(workbook);
        sheet.Cells.SetTextId(0, 0, workbook.Strings.AddShared(0, "x", "<r/>"));
        sheet.Cells.Set(1, 0, CellValue.Num(0));
        workbook.MarkClean();

        sheet.SetValue(s_a1, CellValue.Str("x"));
        sheet.SetValue(s_a2, CellValue.Num(-0.0));

        Assert.Equal(2, sheet.Revision);
        Assert.Null(workbook.Strings[sheet.Cells.TextId(0, 0)].RichXml);
    }

    [Fact]
    public void ARefusedOrInvalidEditChangesNothing()
    {
        var (workbook, sheet) = SharedGroup();

        Assert.Throws<ArgumentException>(() => sheet.SetValue(s_a1, new CellValue(CellKind.Error, 0, null, CellError.None)));
        Assert.Throws<ArgumentException>(() => sheet.SetFormula(s_a1, string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.SetValue(new CellRef(CellRef.MaxRows, 0), default));
        sheet.IsLoaded = false;
        Assert.Throws<InvalidOperationException>(() => sheet.SetValue(s_a1, CellValue.Num(1)));
        Assert.Throws<InvalidOperationException>(() => sheet.SetFormula(s_a1, "1"));

        sheet.IsLoaded = true;
        Assert.Equal("B1*2", sheet.FormulaText(s_a1));
        Assert.False(sheet.IsDirty);
        Assert.False(workbook.ChangedCells);
    }
}
