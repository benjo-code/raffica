using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class WorkbookComparerTests
{
    private const string Secret = "SECRET";

    private static readonly CellRef s_b3 = new(2, 1);

    /// <summary>Every kind of difference: the one line the comparer reports, and a change of <see cref="Sample"/> that causes it.</summary>
    private static readonly (string Line, Action<Workbook> Change)[] s_changes =
    [
        ("sheet 1 A1: value", w => First(w).Cells.Set(0, 0, CellValue.Num(1.0000000000000002))),
        ("sheet 1 A2: value", w => First(w).Cells.Set(1, 0, CellValue.Str(Secret + " "))),
        ("sheet 1 A3: value", w => First(w).Cells.Set(2, 0, CellValue.Bool(false))),
        ("sheet 1 A4: value", w => First(w).Cells.Set(3, 0, CellValue.Err(CellError.Ref))),
        ("sheet 1 A5: value", w => First(w).Cells.Set(4, 0, CellValue.Num(-0.0))),
        ("sheet 1 A1: kind", w => First(w).Cells.Set(0, 0, CellValue.Str("1"))),
        ("sheet 1 A3: kind", w => First(w).Cells.Set(2, 0, CellValue.Num(1))),
        ("sheet 1 A2: kind", w => First(w).Cells.Set(1, 0, default)),
        ("sheet 1 XFD1048576: kind", w => First(w).Cells.Set(CellRef.MaxRows - 1, CellRef.MaxColumns - 1, CellValue.Num(0))),
        ("sheet 1 B2: rich text", w => First(w).Cells.SetTextId(1, 1, w.Strings.AddShared(8, Secret, "<r><i/></r>"))),
        ("sheet 1 B2: rich text", w => First(w).Cells.SetTextId(1, 1, w.Strings.AddRich(Secret, "<r><i/></r>"))),
        ("sheet 1 B2: rich text", w => First(w).Cells.Set(1, 1, CellValue.Str(Secret))),
        ("sheet 1 B3: style", w => First(w).SetStyle(s_b3, 1)),
        ("sheet 1 A1: style", w => First(w).SetStyle(default, 0)),
        ("sheet 1 D2: blank cell", w => First(w).SetStyle(new CellRef(1, 3), 0)),
        ("sheet 1 C1: formula", w => SetFormula(w, 0, 2, Formula() with { Text = Secret + "+2" })),
        ("sheet 1 C1: formula", w => SetFormula(w, 0, 2, Formula() with { Kind = FormulaKind.Array })),
        ("sheet 1 C1: formula", w => SetFormula(w, 0, 2, Formula() with { Range = null })),
        ("sheet 1 C1: formula", w => SetFormula(w, 0, 2, Formula() with { Anchor = s_b3 })),
        ("sheet 1 C1: formula", w => SetFormula(w, 0, 2, Formula() with { OtherAttributes = [] })),
        ("sheet 1 C1: formula", w => First(w).Cells.SetFormula(0, 2, -1)),
        ("sheet 1 B3: formula", w => First(w).Cells.SetFormula(2, 1, 0)),
        ("sheet 1 C1: extra", w => First(w).Extras[new CellRef(0, 2)] = new CellExtra("2", null, false, null, null, null)),
        ("sheet 1 C1: extra", w => First(w).Extras.Clear()),
        ("sheet 1 B3: extra", w => First(w).Extras[s_b3] = new CellExtra(null, "1", false, null, null, null)),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { Height = 21 })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { CustomHeight = false })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { Hidden = true })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { Style = null })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { OutlineLevel = 1 })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { Collapsed = true })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { OtherAttributes = [] })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, Row() with { ChildXml = "<extLst/>" })),
        ("sheet 1 row 2: row", w => First(w).SetRow(1, null)),
        ("sheet 1 row 9: row", w => First(w).SetRow(8, Row())),
        ("sheet 1: column 1", w => First(w).Columns[0] = First(w).Columns[0] with { Width = 13 }),
        ("sheet 1: column 1", w => First(w).Columns[0] = First(w).Columns[0] with { OtherAttributes = [] }),
        ("sheet 1: column count", w => First(w).Columns.Clear()),
        ("sheet 1: merge 1", w => First(w).Merges[0] = new CellRange(s_b3, new CellRef(9, 9))),
        ("sheet 1: merge count", w => First(w).Merges.Add(default)),
        ("workbook: name 1", w => w.Names[0] = w.Names[0] with { Formula = "2" }),
        ("workbook: name 1", w => w.Names[0] = w.Names[0] with { Sheet = Nth(0) }),
        ("workbook: name 1", w => w.Names[0] = w.Names[0] with { OtherAttributes = [] }),
        ("workbook: name count", w => w.Names.Clear()),
        ("sheet 1: conditional format 1", w => ChangeRule(w, r => r with { Priority = 2 })),
        ("sheet 1: conditional format 1", w => ChangeRule(w, r => r with { Formulas = ["2"] })),
        ("sheet 1: conditional format 1", w => ChangeRule(w, r => r with { ChildXml = null })),
        ("sheet 1: conditional format 1", w => ChangeRule(w, r => r with { OtherAttributes = [] })),
        ("sheet 1: conditional format 1", w => First(w).ConditionalFormats[0] = First(w).ConditionalFormats[0] with { Rules = [] }),
        ("sheet 1: conditional format 1", w => First(w).ConditionalFormats[0] = First(w).ConditionalFormats[0] with { Ranges = [] }),
        ("sheet 1: conditional format 1", w => First(w).ConditionalFormats[0] = First(w).ConditionalFormats[0] with { OtherAttributes = [] }),
        ("sheet 1: conditional format 1", w => First(w).ConditionalFormats[0] = First(w).ConditionalFormats[0] with { ChildXml = null }),
        ("sheet 1: conditional format count", w => First(w).ConditionalFormats.Clear()),
        ("sheet 1: validation 1", w => First(w).Validations[0] = First(w).Validations[0] with { Formula1 = "\"a\"" }),
        ("sheet 1: validation 1", w => First(w).Validations[0] = First(w).Validations[0] with { Ranges = [] }),
        ("sheet 1: validation 1", w => First(w).Validations[0] = First(w).Validations[0] with { OtherAttributes = [] }),
        ("sheet 1: validation 1", w => First(w).Validations[0] = First(w).Validations[0] with { ChildXml = null }),
        ("sheet 1: validation count", w => First(w).Validations.Clear()),
        ("sheet 1: hyperlink 1", w => First(w).Hyperlinks[0] = First(w).Hyperlinks[0] with { Tooltip = null }),
        ("sheet 1: hyperlink 1", w => First(w).Hyperlinks[0] = First(w).Hyperlinks[0] with { OtherAttributes = [] }),
        ("sheet 1: hyperlink count", w => First(w).Hyperlinks.Clear()),
        ("sheet 1: table 1", w => First(w).Tables[0] = First(w).Tables[0] with { HasTotals = true }),
        ("sheet 1: table 1", w => First(w).Tables[0] = First(w).Tables[0] with { Columns = ["a"] }),
        ("sheet 1: table count", w => First(w).Tables.Clear()),
        ("sheet 1: view", w => First(w).View = First(w).View with { FrozenRows = 2 }),
        ("sheet 1: unknown element 1", w => First(w).Unknown.Elements[0] = new UnknownElement("drawing", "<drawing/>")),
        ("sheet 1: unknown element count", w => First(w).Unknown.Elements.Clear()),
        ("sheet 1: root attributes", w => First(w).Unknown.RootAttributes.RemoveAt(1)),
        ("sheet 1: root attributes", w => First(w).Unknown.RootAttributes[0] = new RawAttr("", "xmlns", "", "other")),
        ("sheet 1: loaded", w => First(w).IsLoaded = false),
        ("sheet 1: kind", w => First(w).Kind = SheetKind.Chart),
        ("sheet 1: visibility", w => First(w).Visibility = SheetVisibility.Hidden),
        ("workbook: active sheet", w => w.ActiveSheet = Nth(1)),
        ("workbook: windows", w => w.Windows = [new WindowSheets(null, Nth(1))]),
        ("workbook: windows", w => w.Windows = [default, new WindowSheets(Nth(1), null)]),
        ("workbook: date1904", w => w.Date1904 = true),
        ("workbook: truncated", w => w.IsTruncated = true),
        ("workbook: calc settings", w => w.Calc = w.Calc with { FullCalcOnLoad = true }),
        ("workbook: calc settings", w => w.Calc = w.Calc with { OtherAttributes = [] }),
        ("workbook: sheet count", w => w.AddSheet("x")),
        ("workbook: unknown element count", w => w.Unknown.Elements.Add(new UnknownElement("x", "<x/>"))),
        ("styles: cell format count", w => w.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"))),
        ("styles: font count", w => w.Styles.AddFont("<font/>")),
        ("styles: fill count", w => w.Styles.AddFill("<fill/>")),
        ("styles: border count", w => w.Styles.AddBorder("<border/>")),
        ("styles: differential count", w => w.Styles.AddDifferential("<dxf/>")),
        ("styles number format 165: code", w => w.Styles.AddNumberFormat("0")),
        ("styles: unknown element count", w => w.Styles.Unknown.Elements.Clear()),
    ];

    public static TheoryData<int, string> Changes
    {
        get
        {
            var data = new TheoryData<int, string>();
            for (var i = 0; i < s_changes.Length; i++)
            {
                data.Add(i, s_changes[i].Line);
            }

            return data;
        }
    }

    private static Worksheet First(Workbook workbook) => workbook.Sheets[0];

    private static IReadOnlyList<RawAttr> Attributes() => [new("x", "b", "urn:x", Secret), new("", "c", "", "1")];

    private static RowInfo Row() => new(20, true, false, 1, 0, false, Attributes());

    private static CellFormula Formula() => new(FormulaKind.Shared, Secret + "+1", new CellRef(0, 2), new CellRange(new CellRef(0, 2), new CellRef(1, 2)), Attributes());

    private static void SetFormula(Workbook workbook, int row, int col, CellFormula formula) =>
        First(workbook).Cells.SetFormula(row, col, First(workbook).Formulas.Add(formula));

    private static void ChangeRule(Workbook workbook, Func<ConditionalRule, ConditionalRule> change)
    {
        var format = First(workbook).ConditionalFormats[0];
        First(workbook).ConditionalFormats[0] = format with { Rules = [change(format.Rules[0])] };
    }

    /// <summary>A workbook with something in every part of the model, built from new objects each time.</summary>
    private static Workbook Sample(string font = "<font/>", bool otherIds = false)
    {
        var w = new Workbook();
        if (otherIds)
        {
            w.Strings.Intern("shifts the ids of all texts");
        }

        w.Styles.FillCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        w.Styles.FillCellFormat(new CellFormat(164, 0, 0, 0, 0, "<xf numFmtId=\"164\"/>"));
        w.Styles.FillFont(font);
        w.Styles.FillFill("<fill/>");
        w.Styles.FillBorder("<border/>");
        w.Styles.FillDifferential("<dxf/>");
        w.Styles.FillNumberFormat(164, "0.0");
        w.Styles.Unknown.Elements.Fill(new UnknownElement("cellStyles", "<cellStyles/>"));

        var s = w.AddSheet(Secret);
        w.AddSheet(Secret + "2").Cells.Set(0, 0, CellValue.Num(2));
        if (otherIds)
        {
            s.Formulas.Add(new CellFormula(FormulaKind.Normal, "no cell has it", default, null, []));
        }

        s.Cells.Set(0, 0, CellValue.Num(1));
        s.Cells.SetStyle(0, 0, 1);
        s.Cells.Set(1, 0, CellValue.Str(Secret));
        s.Cells.Set(2, 0, CellValue.Bool(true));
        s.Cells.Set(3, 0, CellValue.Err(CellError.NA));
        s.Cells.Set(4, 0, CellValue.Num(0));
        s.Cells.SetTextId(1, 1, w.Strings.AddShared(otherIds ? 5 : 7, Secret, "<r><b/></r>"));
        var formula = s.Formulas.Add(Formula());
        s.Cells.SetFormula(0, 2, formula);
        s.Cells.SetFormula(1, 2, formula);
        s.Extras.Add(new CellRef(0, 2), new CellExtra("1", null, false, null, null, null));
        s.SetRow(1, Row());
        s.Columns.Add(new ColumnInfo(0, 2, 12, true, false, 0, Attributes()));
        s.Merges.Add(new CellRange(new CellRef(5, 5), new CellRef(6, 6)));
        s.ConditionalFormats.Add(new ConditionalFormat(
            [new CellRange(default, s_b3)],
            [new ConditionalRule("expression", 1, 0, false, null, [Secret], Attributes(), "<extLst/>")])
        { OtherAttributes = Attributes(), ChildXml = "<extLst/>" });
        s.Validations.Add(new DataValidation([new CellRange(default, s_b3)], "list", null, Secret, null, Attributes()) { ChildXml = "<x/>" });
        s.Hyperlinks.Add(new Hyperlink(new CellRange(s_b3, s_b3), "https://example.com/" + Secret, null, Secret, Secret) { OtherAttributes = Attributes() });
        s.Tables.Add(new SheetTable(1, Secret, new CellRange(default, s_b3), true, false, [Secret, "b"], null, "<table/>"));
        s.Unknown.Elements.Add(new UnknownElement("drawing", "<drawing id=\"" + Secret + "\"/>"));
        s.Unknown.RootAttributes.Add(new RawAttr("", "xmlns", "", "urn:main"));
        s.Unknown.RootAttributes.Add(new RawAttr("xmlns", "x", "", "urn:x"));
        w.Names.Add(new DefinedName(Secret, null, Secret, false, Attributes()));
        w.Calc = new CalcSettings(false, false, Attributes());
        return w;
    }

    [Fact]
    public void WorkbooksWithTheSameContentHaveNoDifference()
    {
        Assert.Empty(WorkbookComparer.Differences(Sample(), Sample()));
    }

    [Fact]
    public void IdsOfTextsAndFormulasAndTheOrderOfAttributesDoNotCount()
    {
        var actual = Sample(otherIds: true);
        var row = actual.Sheets[0].RowInfos[1];
        First(actual).SetRow(1, row with { OtherAttributes = [.. row.OtherAttributes.Reverse()] });

        Assert.Empty(WorkbookComparer.Differences(Sample(), actual));
        Assert.Empty(WorkbookComparer.Differences(actual, Sample()));
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void TheComparerNamesEveryKindOfDifference(int change, string line)
    {
        var changed = Sample();
        s_changes[change].Change(changed);

        Assert.Equal([line], WorkbookComparer.Differences(Sample(), changed));
        Assert.Equal([line], WorkbookComparer.Differences(changed, Sample()));
    }

    [Fact]
    public void AnotherStyleEntryBehindTheSameIndexIsADifference()
    {
        Assert.Equal(["styles: font 1"], WorkbookComparer.Differences(Sample(), Sample(font: "<font><b/></font>")));
    }

    [Fact]
    public void ASharedFormulaThatDiffersIsReportedForEachOfItsCells()
    {
        var changed = Sample();
        SetFormula(changed, 0, 2, Formula() with { Text = "2" });
        First(changed).Cells.SetFormula(1, 2, 1);

        Assert.Equal(["sheet 1 C1: formula", "sheet 1 C2: formula"], WorkbookComparer.Differences(Sample(), changed));
    }

    [Fact]
    public void ASheetLoadedInNeitherWorkbookIsNotTakenForEqual()
    {
        var (expected, actual) = (Sample(), Sample());
        First(expected).IsLoaded = false;
        First(actual).IsLoaded = false;

        Assert.Equal(["sheet 1: not loaded"], WorkbookComparer.Differences(expected, actual));
    }

    [Fact]
    public void ASheetWithoutCellsIsNeverLoadedAndIsComparedByItsNameAndKind()
    {
        var (expected, actual) = (Sample(), Sample());
        foreach (var sheet in new[] { First(expected), First(actual) })
        {
            (sheet.IsLoaded, sheet.Kind) = (false, SheetKind.Chart);
        }

        Assert.Empty(WorkbookComparer.Differences(expected, actual));
        First(actual).Kind = SheetKind.Other;
        Assert.Equal(["sheet 1: kind"], WorkbookComparer.Differences(expected, actual));
    }

    [Fact]
    public void TheNamesOfTheSheetsBelongToTheWorkbook()
    {
        var (expected, actual) = (new Workbook(), new Workbook());
        expected.AddSheet("One");
        actual.AddSheet("Two");

        Assert.True(WorkbookComparer.WorkbookDiffers(expected, actual));
        Assert.Equal(["sheet 1: sheet name"], WorkbookComparer.Differences(expected, actual));
    }

    [Fact]
    public void TheListEndsAtTheLimit()
    {
        var changed = Sample();
        for (var row = 0; row < 100; row++)
        {
            First(changed).Cells.Set(row, 8, CellValue.Num(row));
        }

        Assert.Equal(20, WorkbookComparer.Differences(Sample(), changed).Count);
        Assert.Equal(["sheet 1 I1: kind", "sheet 1 I2: kind"], WorkbookComparer.Differences(Sample(), changed, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkbookComparer.Differences(changed, changed, 0));
    }

    [Fact]
    public void ComparerOutputHoldsNoCellTextOrSheetName()
    {
        // Everything of a full workbook against nothing, both ways, and against sheets of other names.
        var empty = new Workbook();
        empty.AddSheet("other");
        empty.AddSheet("third");
        var lines = new[]
        {
            WorkbookComparer.Differences(Sample(), empty, int.MaxValue),
            WorkbookComparer.Differences(empty, Sample(), int.MaxValue),
        }.SelectMany(l => l).ToList();

        Assert.Contains("sheet 1: sheet name", lines);
        Assert.Contains("sheet 2: sheet name", lines);
        Assert.Contains("sheet 1 A2: kind", lines);
        Assert.Contains("sheet 1 C1: formula", lines);
        Assert.Contains("sheet 1: table count", lines);
        Assert.Contains("workbook: name count", lines);
        Assert.All(lines, line => Assert.DoesNotContain(Secret, line, StringComparison.OrdinalIgnoreCase));
        Assert.All(s_changes, change => Assert.DoesNotContain(Secret, change.Line, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EqualCellsFormulasAndRowsAreComparedWithoutAnAllocationForEach()
    {
        const int Rows = 100_000;
        var (expected, actual) = (Filled(), Filled());
        WorkbookComparer.Differences(Sample(), Sample());

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Empty(WorkbookComparer.Differences(expected, actual));
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // The table of compared formulas takes 4 bytes for each formula; an object for each would take at least 24.
        Assert.True(bytes < 8 * Rows, bytes + " bytes for " + Rows + " rows");

        static Workbook Filled()
        {
            var workbook = new Workbook();
            var sheet = workbook.AddSheet("s");
            for (var row = 0; row < Rows; row++)
            {
                sheet.Cells.Set(row, 0, CellValue.Num(row));
                sheet.Cells.Set(row, 1, CellValue.Str(row % 2 == 0 ? "even" : "odd"));
                sheet.Cells.SetFormula(row, 2, sheet.Formulas.Add(Formula() with { Anchor = new CellRef(row, 2) }));
                sheet.FillRow(row, Row());
            }

            return workbook;
        }
    }

    [Fact]
    public void EqualTextsAreComparedWithoutAStringForEach()
    {
        const int Rows = 100_000;
        var (expected, actual) = (Filled(), Filled());
        WorkbookComparer.Differences(Sample(), Sample());

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Empty(WorkbookComparer.Differences(expected, actual));
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // The table of compared texts takes 4 bytes for each; two strings for each would take over 80.
        Assert.True(bytes < 8 * Rows, bytes + " bytes for " + Rows + " texts");

        static Workbook Filled()
        {
            var workbook = new Workbook();
            var sheet = workbook.AddSheet("s");
            for (var row = 0; row < Rows; row++)
            {
                sheet.Cells.Set(row, 0, CellValue.Str("text " + row));
            }

            return workbook;
        }
    }
}
