using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class WorkbookModelTests
{
    private static readonly RowInfo s_row = new(20, true, false, null, 0, false, []);
    private static readonly CellExtra s_extra = new("1", null, false, null, null, null);
    private static readonly CellRef s_b3 = new(2, 1);

    /// <summary>One change for every part of a sheet that can be changed. Each works on the sheet of <see cref="NewSheet"/>.</summary>
    private static readonly Dictionary<string, Action<Worksheet>> s_changes = new()
    {
        ["column"] = s => s.Columns.Add(new ColumnInfo(0, 1, 12, true, false, 0, [])),
        ["merge"] = s => s.Merges.Add(new CellRange(new CellRef(0, 0), s_b3)),
        ["conditional format"] = s => s.ConditionalFormats.Add(new ConditionalFormat([], [])),
        ["validation"] = s => s.Validations.Add(new DataValidation([], "list", null, null, null, [])),
        ["hyperlink"] = s => s.Hyperlinks.Add(new Hyperlink(default, null, "A1", null, null)),
        ["table"] = s => s.Tables.Add(new SheetTable(1, "T", default, true, false, [], null, "<table/>")),
        ["unknown element"] = s => s.Unknown.Elements.Add(new UnknownElement("drawing", "<drawing/>")),
        ["root attribute"] = s => s.Unknown.RootAttributes.Add(new RawAttr("", "a", "", "b")),
        ["view"] = s => s.View = s.View with { ZoomPercent = 150 },
        ["row"] = s => s.SetRow(5, s_row),
        ["row removed"] = s => s.SetRow(1, null),
        ["style"] = s => s.SetStyle(s_b3, 1),
        ["extra"] = s => s.Extras.Add(s_b3, s_extra),
        ["extra set"] = s => s.Extras[s_b3] = s_extra,
        ["extra removed"] = s => s.Extras.Remove(default(CellRef)),
        ["extras cleared"] = s => s.Extras.Clear(),
        ["list item set"] = s => s.Merges[0] = default,
        ["list item removed"] = s => s.Merges.RemoveAt(0),
        ["list cleared"] = s => s.Merges.Clear(),
    };

    public static TheoryData<string> Changes => [.. s_changes.Keys];

    private static Worksheet NewSheet() => NewWorkbook().Sheets[0];

    private static Workbook NewWorkbook()
    {
        var workbook = new Workbook();
        workbook.Styles.FillCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        workbook.Styles.FillCellFormat(new CellFormat(14, 0, 0, 0, 0, "<xf numFmtId=\"14\"/>"));
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsLoaded = false;
        sheet.Merges.Fill(new CellRange(new CellRef(8, 8), new CellRef(9, 9)));
        sheet.FillRow(1, s_row);
        sheet.FillExtra(default, s_extra);
        sheet.FillView(sheet.View with { FrozenRows = 1 });
        sheet.Cells.SetFormula(0, 0, sheet.Formulas.Add(new CellFormula(FormulaKind.Normal, "1+1", default, null, [])));
        Assert.Equal(0, sheet.Revision);
        Assert.False(sheet.FormulasChanged);
        sheet.IsLoaded = true;
        workbook.MarkClean();
        return workbook;
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void ChangingAnyPartOfASheetRaisesItsRevision(string change)
    {
        var sheet = NewSheet();
        Assert.False(sheet.IsDirty);

        s_changes[change](sheet);

        Assert.Equal(1, sheet.Revision);
        Assert.True(sheet.IsDirty);
        Assert.False(sheet.FormulasChanged);
        sheet.MarkClean();
        Assert.False(sheet.IsDirty);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void ASheetThatIsNotLoadedRefusesEveryChange(string change)
    {
        var sheet = NewSheet();
        sheet.IsLoaded = false;

        Assert.Throws<InvalidOperationException>(() => s_changes[change](sheet));

        Assert.Equal(0, sheet.Revision);
        Assert.Single(sheet.Merges);
        Assert.Single(sheet.RowInfos);
        Assert.Single(sheet.Extras);
        Assert.Equal(0, sheet.Cells.Style(2, 1));
        Assert.Empty(sheet.Columns);
        Assert.Equal(100, sheet.View.ZoomPercent);
    }

    [Fact]
    public void SettingWhatIsThereIsNoChange()
    {
        var sheet = NewSheet();

        sheet.SetRow(1, s_row with { });
        sheet.SetRow(7, null);
        sheet.SetStyle(s_b3, 0);
        sheet.View = sheet.View with { };
        sheet.Extras[default] = s_extra with { };
        Assert.False(sheet.Extras.Remove(s_b3));
        sheet.Columns.Clear();

        Assert.False(sheet.IsDirty);
    }

    [Fact]
    public void AChangedFormulaIsSeenUntilTheNextMark()
    {
        var sheet = NewSheet();
        sheet.Cells.SetFormula(0, 0, -1);

        Assert.True(sheet.FormulasChanged);
        sheet.MarkClean();
        Assert.False(sheet.FormulasChanged);
    }

    [Fact]
    public void RowsComeInAscendingOrder()
    {
        var sheet = NewSheet();
        sheet.SetRow(9, s_row);
        sheet.SetRow(0, s_row);

        Assert.Equal([0, 1, 9], sheet.RowInfos.Keys);
    }

    [Fact]
    public void AStyleWithoutAFormatAndACellOutsideTheSheetAreRefused()
    {
        var sheet = NewSheet();

        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.SetStyle(s_b3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.SetStyle(s_b3, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.SetStyle(new CellRef(CellRef.MaxRows, 0), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.SetRow(CellRef.MaxRows, s_row));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.Extras.Add(new CellRef(0, CellRef.MaxColumns), s_extra));
        Assert.False(sheet.IsDirty);
    }

    [Fact]
    public void TheWorkbookIsDirtyForItsOwnPartsOnly()
    {
        var workbook = NewWorkbook();
        workbook.AddSheet("Sheet2");
        Assert.True(workbook.IsDirty);
        Assert.True(workbook.Sheets[1].IsLoaded);
        Assert.Equal(1, workbook.Sheets[1].Index);
        workbook.MarkClean();

        workbook.Sheets[1].SetStyle(s_b3, 1);
        workbook.Styles.AddFont("<font/>");
        workbook.ActiveSheet = Nth(0);
        workbook.Calc = workbook.Calc with { };
        Assert.False(workbook.IsDirty);

        Action[] changes =
        [
            () => workbook.ActiveSheet = Nth(1),
            () => workbook.Calc = workbook.Calc with { Manual = true },
            () => workbook.Names.Add(new DefinedName("N", null, "1", false, [])),
            () => workbook.Unknown.Elements.Add(new UnknownElement("x", "<x/>")),
        ];
        Assert.All(changes, change =>
        {
            change();
            Assert.True(workbook.IsDirty);
            workbook.MarkClean();
            Assert.False(workbook.IsDirty);
            Assert.False(workbook.Sheets[1].IsDirty);
            Assert.False(workbook.Styles.IsDirty);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => workbook.ActiveSheet = Nth(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => workbook.ActiveSheet = SheetId.None);
    }

    [Fact]
    public void ASheetIsFoundByItsIdAndIdsAreNotReused()
    {
        var workbook = new Workbook();
        var (a, b) = (workbook.AddSheet("a"), workbook.AddSheet("b"));
        Assert.NotEqual(a.Id, b.Id);
        Assert.Same(b, workbook.Sheet(b.Id));
        Assert.False(workbook.TrySheet(new SheetId(999), out _));

        workbook.RemoveSheet(b.Id);
        Assert.False(workbook.TrySheet(b.Id, out _));
        Assert.DoesNotContain(workbook.AddSheet("b").Id, new[] { a.Id, b.Id });
    }
}
