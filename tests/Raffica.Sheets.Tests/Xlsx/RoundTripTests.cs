using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What was saved is what a reader finds.</summary>
public sealed class RoundTripTests
{
    private const string SheetOne = FullWorkbook.Sheet;

    private static CellRef At(string a1) => CellRef.TryParse(a1, out var at) ? at : throw new ArgumentException(a1);

    private static CellRange Range(string a1) => CellRange.TryParse(a1, out var range) ? range : throw new ArgumentException(a1);

    private static XlsxFile OpenAll(XlsxBuilder builder)
    {
        var file = XlsxFile.Open(builder.Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        return file;
    }

    public static TheoryData<string> Changes => [.. s_changes.Keys];

    private static readonly Dictionary<string, Action<Workbook>> s_changes = new()
    {
        ["value"] = w =>
        {
            w.Sheets[0].SetValue(At("A1"), CellValue.Num(0.1 + 0.2));
            w.Sheets[0].SetValue(At("XFD1048576"), CellValue.Bool(false));
            w.Sheets[0].SetValue(At("B1"), CellValue.Err(CellError.NA));
            w.Sheets[0].SetValue(At("C2"), CellValue.Str("new"));
            w.Sheets[0].SetValue(At("E2"), CellValue.Str(string.Empty));
        },
        ["formula"] = w =>
        {
            w.Sheets[0].SetFormula(At("J1"), " \"a_x0041_b\"&\"\r\n\"&B1<>2 ");
            w.Sheets[0].SetValue(At("A3"), CellValue.Num(1));
        },
        ["style appended"] = w =>
        {
            var font = w.Styles.AddFont("<font><i/></font>");
            var fill = w.Styles.AddFill($"<fill xmlns=\"{XlsxBuilder.Main}\"><patternFill patternType=\"solid\"/></fill>");
            var border = w.Styles.AddBorder("<x:border xmlns:x=\"" + XlsxBuilder.Main + "\"><x:left/></x:border>");
            w.Styles.AddDifferential("<dxf/>");
            var number = w.Styles.AddNumberFormat("0.00\" \r\"");
            w.Sheets[0].SetStyle(At("A1"), w.Styles.AddCellFormat(new CellFormat(number, font, fill, border, 0, "<xf fontId=\"0\" applyFont=\"1\"/>")));
        },
        ["row height"] = w =>
        {
            w.Sheets[0].SetRow(8, new RowInfo(22.5, true, false, null, 0, false, []));
            w.Sheets[0].SetRow(0, null);
        },
        ["row style"] = w => w.Sheets[0].SetRow(2, w.Sheets[0].RowInfos[2] with { Style = 1 }),
        ["row style removed"] = w => w.Sheets[0].SetRow(1, null),
        ["default row"] = w => w.Sheets[0].SetRow(77, new RowInfo(null, false, false, null, 0, false, [])),
        ["default row style"] = w => w.Sheets[0].SetRow(9, new RowInfo(null, false, false, 0, 0, false, [])),
        ["column width"] = w => w.Sheets[0].Columns.Add(new ColumnInfo(1, 1, 33.25, true, false, 2, [])),
        ["merge"] = w => w.Sheets[0].Merges.Add(Range("A20:C22")),
        ["no merges"] = w => w.Sheets[0].Merges.Clear(),
        ["name"] = w =>
        {
            w.Names.Add(new DefinedName("Neu", Nth(0), " A1 ", false, []));
            w.Names.RemoveAt(0);
        },
        ["conditional format"] = w => w.Sheets[0].ConditionalFormats.Add(new ConditionalFormat([Range("A1:A9"), Range("C1")], [new ConditionalRule("expression", 9, 0, false, null, ["A1=\"_x0041_\r\""], [], null)])),
        ["empty conditional format"] = w => w.Sheets[0].ConditionalFormats[0] = w.Sheets[0].ConditionalFormats[0] with { Rules = [] },
        ["conditional format without ranges"] = w => w.Sheets[0].ConditionalFormats[0] = w.Sheets[0].ConditionalFormats[0] with { Ranges = [] },
        ["validation without ranges"] = w => w.Sheets[0].Validations[0] = w.Sheets[0].Validations[0] with { Ranges = [] },
        ["validation"] = w => w.Sheets[0].Validations.Add(new DataValidation([Range("H1:H5")], "decimal", "greaterThan", " 1", null, [])),
        ["no validations"] = w => w.Sheets[0].Validations.Clear(),
        ["hyperlink"] = w =>
        {
            w.Sheets[0].Hyperlinks.Add(new Hyperlink(Range("B9"), "https://c.example/?a=1&b=2", null, " show\r", "tip\nof"));
            w.Sheets[1].Hyperlinks.Add(new Hyperlink(Range("B9:C9"), "mailto:a@b.example", "place", null, null));
            w.Sheets[2].Hyperlinks.Add(new Hyperlink(Range("B9"), null, "Second!A1", null, null));
        },
        ["no hyperlinks"] = w => w.Sheets[0].Hyperlinks.Clear(),
        ["active sheet"] = w => w.ActiveSheet = Nth(0),
        ["calculation"] = w => w.Calc = w.Calc with { Manual = true },
        ["view"] = w => w.Sheets[0].View = w.Sheets[0].View with { FrozenRows = 0, FrozenColumns = 0, ZoomPercent = 75, ShowGridLines = true, RightToLeft = true },
        ["frozen rows"] = w =>
        {
            w.Sheets[0].View = w.Sheets[0].View with { FrozenRows = 5, FrozenColumns = 0 };
            w.Sheets[1].View = w.Sheets[1].View with { FrozenColumns = 3 };
        },
        ["table"] = w =>
        {
            w.Sheets[0].Tables[0] = w.Sheets[0].Tables[0] with { Name = "Sales", Range = Range("K1:M6"), HasTotals = true, Columns = ["two", "one", "a\nb"], StyleName = null };
            w.Sheets[0].SetValue(At("K1"), CellValue.Str("two"));
            w.Sheets[0].SetValue(At("L1"), CellValue.Str("one"));
            w.Sheets[0].SetValue(At("M1"), CellValue.Str("a\nb"));
        },
        ["table without header"] = w => w.Sheets[0].Tables[0] = w.Sheets[0].Tables[0] with { HasHeader = false, Columns = ["one", "zwei"] },
        ["no table"] = w => w.Sheets[0].Tables.Clear(),
        ["extra"] = w =>
        {
            w.Sheets[0].Extras[At("Z50")] = new CellExtra(null, null, true, null, null, null);
            w.Sheets[0].Extras[At("Z51")] = new CellExtra(null, null, false, "b", null, null);
        },
    };

    [Fact]
    public async Task RewriteAllGivesAnEqualModel()
    {
        using var original = OpenAll(FullWorkbook.Builder());
        using var file = XlsxFile.Open(FullWorkbook.Builder().Build());

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        // Against the file as it was, so a change the save itself makes to the model shows.
        saved.AssertHolds(original.Workbook);
        saved.AssertHolds(file.Workbook);
        Assert.Equal(["xl/styles.xml", "xl/workbook.xml", SheetOne, "xl/worksheets/sheet2.xml", "xl/worksheets/sheet3.xml"], saved.Report!.Rewritten.Order(StringComparer.Ordinal));
        Assert.Empty(saved.Report.Removed);
        Assert.False(saved.Report.FullCalcOnLoad);

        // The second one writes the same bytes.
        using var again = XlsxFile.Open(saved.Bytes);
        Assert.Empty((await SavedPackage.SaveAsync(again, new XlsxSaveOptions(RewriteAll: true))).ChangedSince(saved.Bytes));
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task EveryModelChangeSurvivesSaveAndReopen(string change)
    {
        using var file = OpenAll(FullWorkbook.Builder());
        s_changes[change](file.Workbook);

        var saved = await SavedPackage.SaveAsync(file);

        saved.AssertHolds(file.Workbook);
        foreach (var name in saved.Report!.Rewritten)
        {
            saved.Load(name);
        }

        // And the change is there at all: the file differs from the opened one, except for what means nothing in a file.
        using var original = OpenAll(FullWorkbook.Builder());
        using var reopened = saved.Open();
        Assert.Equal(change is "default row", WorkbookComparer.Differences(original.Workbook, reopened.Workbook).Count == 0);
    }

    [Fact]
    public async Task PanesFrozenWhileScrolledKeepTheirPlaceWhenSomethingElseChanges()
    {
        const string views = "<sheetViews><sheetView topLeftCell=\"C5\" workbookViewId=\"0\"><pane xSplit=\"1\" ySplit=\"3\" topLeftCell=\"H20\" activePane=\"bottomRight\" state=\"frozen\"/><selection pane=\"bottomRight\" activeCell=\"I30\" sqref=\"I30\"/></sheetView></sheetViews>";
        using var file = OpenAll(new XlsxBuilder().Sheet(before: views));
        var sheet = file.Workbook.Sheets[0];
        sheet.SetValue(At("A1"), CellValue.Num(1));
        var xml = sheet.View.Xml;

        var cellOnly = await SavedPackage.SaveAsync(file);
        Assert.Equal(xml, sheet.View.Xml);
        sheet.View = sheet.View with { ZoomPercent = 75 };
        var zoomed = await SavedPackage.SaveAsync(file);

        foreach (var saved in new[] { cellOnly, zoomed })
        {
            using var reopened = saved.Open();
            var view = reopened.Workbook.Sheets[0].View;
            Assert.Equal((At("C5"), At("H20"), At("I30")), (view.FrozenFrom, view.ScrollStart, view.ActiveCell));
        }

        zoomed.AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task TextWithCrControlCharactersAndLiteralEscapesComesBack()
    {
        string[] texts = ["a\r\nb", "\u0001", "_x000D_", "  both  ", "\ttab\t", "\nline\n", "<&>\"'", "]]>", "\uD800", "\uFFFF", "😀", "_x005F_x000D_", string.Empty, " "];
        using var file = OpenAll(new XlsxBuilder().Sheet());
        var sheet = file.Workbook.Sheets[0];
        for (var i = 0; i < texts.Length; i++)
        {
            sheet.SetValue(new CellRef(i, 0), CellValue.Str(texts[i]));

            // As the result of a formula, which stands in another element.
            sheet.SetFormula(new CellRef(i, 1), "\"" + texts[i] + "\"");
            sheet.Cells.Set(i, 1, CellValue.Str(texts[i]));
        }

        var saved = await SavedPackage.SaveAsync(file);

        saved.AssertHolds(file.Workbook);
        using var reopened = saved.Open();
        Assert.Equal(texts, texts.Select((_, i) => reopened.Workbook.Sheets[0].Cells.Get(i, 0).Text));
        Assert.Equal(texts, texts.Select((_, i) => reopened.Workbook.Sheets[0].Cells.Get(i, 1).Text));
        Assert.Equal(texts.Select(t => "\"" + t + "\""), texts.Select((_, i) => reopened.Workbook.Sheets[0].FormulaText(new CellRef(i, 1))));
        saved.Load(SheetOne);
    }

    [Fact]
    public async Task NumbersComeBackToTheLastBit()
    {
        double[] numbers = [0, -0.0, 0.1, 1.0 / 3, 1e15, 1e16, 123456789012345678, double.MaxValue, double.Epsilon, -1e-7, 1e21];
        using var file = OpenAll(new XlsxBuilder().Sheet());
        for (var i = 0; i < numbers.Length; i++)
        {
            file.Workbook.Sheets[0].SetValue(new CellRef(i, i), CellValue.Num(numbers[i]));
        }

        (await SavedPackage.SaveAsync(file)).AssertHolds(file.Workbook);
    }

    [Fact]
    public async Task AFileWhoseElementsHaveAPrefixStaysReadable()
    {
        const string Ns = $"xmlns:x=\"{XlsxBuilder.Main}\" xmlns:r=\"{XlsxBuilder.Rel}\"";
        var builder = new XlsxBuilder().Sheet().Sheet()
            .Part(SheetOne, $"<x:worksheet {Ns}><x:cols><x:col min=\"1\" max=\"1\" width=\"3\"/><x:extLst/></x:cols><x:sheetData><x:row r=\"1\"><x:c r=\"A1\" t=\"inlineStr\"><x:is><x:r><x:t>a</x:t></x:r></x:is></x:c></x:row></x:sheetData><x:mergeCells><x:mergeCell ref=\"A1:B1\"/></x:mergeCells><x:pageMargins left=\"1\"/></x:worksheet>")
            .Styles($"<x:styleSheet {Ns}><x:fonts><x:font/></x:fonts><x:cellXfs><x:xf/></x:cellXfs></x:styleSheet>");
        using var file = OpenAll(builder);
        file.Workbook.Styles.AddFont("<font><b/></font>");
        file.Workbook.ActiveSheet = Nth(1);

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        saved.AssertHolds(file.Workbook);
        Assert.Equal(["dimension", "cols", "sheetData", "mergeCells", "pageMargins"], saved.Children(SheetOne));
        Assert.Contains("<x:c r=\"A1\"", saved.Text(SheetOne), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASharedFormulaWhoseCellsAreOutOfOrderKeepsItsFormulas()
    {
        // The group comes first in the file and last in the sheet; a second one has no range, which Excel refuses.
        using var file = OpenAll(new XlsxBuilder().Sheet(
            "<row r=\"5\"><c r=\"A5\"><f t=\"shared\" ref=\"A1:A5\" si=\"0\">B5+1</f></c></row><row r=\"1\"><c r=\"A1\"><f t=\"shared\" si=\"0\"/></c><c r=\"D1\"><f t=\"shared\" si=\"1\">E1</f></c></row><row r=\"2\"><c r=\"D2\"><f t=\"shared\" si=\"1\"/></c></row>"));
        var sheet = file.Workbook.Sheets[0];
        CellRef[] cells = [At("A5"), At("A1"), At("D1"), At("D2")];
        var before = cells.Select(sheet.FormulaText).ToArray();
        Assert.Equal(["B5+1", "B1+1", "E1", "E2"], before);

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(RewriteAll: true));

        saved.AssertHolds(file.Workbook);
        using var reopened = saved.Open();
        Assert.Equal(before, cells.Select(reopened.Workbook.Sheets[0].FormulaText));
    }
}
