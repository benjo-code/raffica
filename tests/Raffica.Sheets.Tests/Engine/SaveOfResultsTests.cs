using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>Results that are not current are never saved as if they were: the file then asks the program that opens it to calculate.</summary>
public sealed class SaveOfResultsTests
{
    // MEDIAN cannot be calculated, so the result of the file stays and is an old one after the name changed.
    [Fact]
    public async Task AChangedNameBehindAResultThatStays()
    {
        using var file = WithName();
        var calculator = Calculated(file);

        file.Workbook.Names[0] = file.Workbook.Names[0] with { Formula = "Sheet1!$A$2" };
        calculator.Reset();
        CalculationOracle.Run(calculator);

        Assert.Equal((CellState.Stale, CellState.Stale), (State(calculator, "B1"), State(calculator, "C1")));
        await AssertAsksForCalculation(file, calculator);
    }

    // The sum over the shown rows is new and what it is added to is not.
    [Fact]
    public async Task AHiddenRowBehindAResultThatStays()
    {
        using var file = Open(
            "<row r=\"1\"><c r=\"A1\"><v>5</v></c></row><row r=\"2\"><c r=\"A2\"><v>7</v></c></row>"
            + "<row r=\"3\"><c r=\"B3\"><f>AGGREGATE(9,5,A1:A2)</f><v>12</v></c><c r=\"C3\"><f>B3+SUBTOTAL(109,A1:A2)</f><v>24</v></c></row>");
        var calculator = Calculated(file);

        HideRow(file.Workbook.Sheets[0], 1);
        calculator.CellsChanged(Nth(0), new CellRange(new CellRef(1, 0), new CellRef(1, CellRef.MaxColumns - 1)));
        CalculationOracle.Run(calculator);

        Assert.Equal(CellState.Stale, State(calculator, "B3"));
        await AssertAsksForCalculation(file, calculator);
    }

    [Fact]
    public async Task AFullCalculationOfACircle()
    {
        using var file = Open("<row r=\"1\"><c r=\"A1\"><f>B1+1</f><v>5</v></c><c r=\"B1\"><f>A1+1</f><v>6</v></c><c r=\"C1\"><f>B1*2</f><v>12</v></c></row>");
        var calculator = CalculationOracle.NewCalculator(file.Workbook);
        calculator.MarkAll();
        CalculationOracle.Run(calculator);

        Assert.False(file.Workbook.ChangedCells);
        await AssertAsksForCalculation(file, calculator);
    }

    [Fact]
    public async Task AFullCalculationThatPaused()
    {
        var isBetween = false;
        for (var pauseAt = 1; pauseAt < 50 && !isBetween; pauseAt++)
        {
            using var file = Open("<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1+1</f><v>99</v></c><c r=\"C1\"><f>B1+1</f><v>100</v></c></row>");
            var calculator = CalculationOracle.NewCalculator(file.Workbook);
            Assert.True(calculator.Prepare(() => false));
            calculator.MarkAll();
            var asked = 0;
            var isDone = calculator.Run(() => ++asked >= pauseAt);
            var cells = file.Workbook.Sheets[0].Cells;
            isBetween = !isDone && cells.Get(0, 1) == CellValue.Num(2) && cells.Get(0, 2) == CellValue.Num(100);
            if (isBetween)
            {
                await AssertAsksForCalculation(file, calculator);
            }
        }

        Assert.True(isBetween);
    }

    // The save over the opened file makes everything clean, and what was saved then is still not calculated.
    [Theory]
    [InlineData("name")]
    [InlineData("row")]
    [InlineData("merge")]
    [InlineData("cell")]
    public async Task AChangeThatWasSavedBeforeTheCalculationIsNotForgotten(string change)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, Builder(WithNameRows).Workbook(after: NameXml).Build(), Token);
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        var sheet = file.Workbook.Sheets[0];
        switch (change)
        {
            case "name":
                file.Workbook.Names[0] = file.Workbook.Names[0] with { Formula = "Sheet1!$A$2" };
                break;
            case "row":
                HideRow(sheet, 0);
                break;
            case "merge":
                sheet.Merges.Add(new CellRange(new CellRef(4, 0), new CellRef(5, 0)));
                break;
            default:
                sheet.SetValue(new CellRef(0, 0), CellValue.Num(8));
                break;
        }

        var first = await file.SaveAsync(path, token: Token);
        Assert.False(file.Workbook.IsDirty || sheet.IsDirty || sheet.ResultsChanged);
        var calculator = CalculationOracle.NewCalculator(file.Workbook);
        CalculationOracle.Run(calculator);
        var second = await file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), Token);

        Assert.True(first.FullCalcOnLoad);
        Assert.True(second.FullCalcOnLoad);
        using var read = XlsxFile.Open(path);
        Assert.True(read.Workbook.Calc.FullCalcOnLoad);
    }

    // After a save with current results, what changes next counts again.
    [Fact]
    public async Task ASaveAfterACurrentOneLooksAtWhatChangedSince()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, Builder("<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1+1</f><v>2</v></c></row>").Build(), Token);
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        var sheet = file.Workbook.Sheets[0];
        var calculator = Calculated(file);
        sheet.SetValue(new CellRef(0, 0), CellValue.Num(2));
        calculator.CellsChanged(Nth(0), new CellRange(new CellRef(0, 0), new CellRef(0, 0)));
        CalculationOracle.Run(calculator);
        Assert.False((await file.SaveAsync(path, Options(calculator), Token)).FullCalcOnLoad);

        // Nothing changed since: the same bytes again.
        var saved = await File.ReadAllBytesAsync(path, Token);
        Assert.Empty((await file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), Token)).Rewritten);
        Assert.Empty(new SavedPackage(await File.ReadAllBytesAsync(path, Token)).ChangedSince(saved));

        calculator.MarkAll();
        sheet.SetFormula(new CellRef(0, 2), "MEDIAN(A1)");
        calculator.CellsChanged(Nth(0), new CellRange(new CellRef(0, 2), new CellRef(0, 2)));
        CalculationOracle.Run(calculator);
        Assert.False(calculator.CachedValuesAreCurrent);
        Assert.True((await file.SaveAsync(path, Options(calculator), Token)).FullCalcOnLoad);
    }

    // A formula nobody here can calculate makes no file ask for a calculation, as long as nothing was changed.
    [Theory]
    [InlineData(CachedValues.NotCalculated)]
    [InlineData(CachedValues.NotCurrent)]
    [InlineData(CachedValues.Current)]
    public async Task AnUntouchedFileIsSavedUnchanged(CachedValues values)
    {
        var before = Builder(WithNameRows).Workbook(after: NameXml).Build();
        using var file = XlsxFile.Open(before);
        file.ReadAll(Token);
        Calculated(file);

        var saved = await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: values));

        Assert.False(saved.Report!.FullCalcOnLoad);
        Assert.Empty(saved.ChangedSince(before));
    }

    // Without a calculation, a change that no formula can read asks for none. With one that has not come to its end it is not worth a judgement.
    [Theory]
    [InlineData(CachedValues.NotCalculated, false)]
    [InlineData(CachedValues.NotCurrent, true)]
    [InlineData(CachedValues.Current, false)]
    public async Task AChangeOfTheLookAlone(CachedValues values, bool asks)
    {
        using var file = WithName();
        file.Workbook.Sheets[0].SetRow(0, new RowInfo(30, true, false, null, 0, false, []));

        Assert.Equal(asks, (await SavedPackage.SaveAsync(file, new XlsxSaveOptions(CachedValues: values))).Report!.FullCalcOnLoad);
    }

    private const string NameXml = "<definedNames><definedName name=\"N\">Sheet1!$A$1</definedName></definedNames>";

    private const string WithNameRows =
        "<row r=\"1\"><c r=\"A1\"><v>5</v></c><c r=\"B1\"><f>MEDIAN(N)</f><v>5</v></c><c r=\"C1\"><f>B1*2</f><v>10</v></c></row>";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static XlsxBuilder Builder(string rows) => new XlsxBuilder().Sheet(rows);

    private static XlsxFile WithName() => Open(Builder(WithNameRows).Workbook(after: NameXml));

    private static XlsxFile Open(string rows) => Open(Builder(rows));

    private static XlsxFile Open(XlsxBuilder builder)
    {
        var file = XlsxFile.Open(builder.Build());
        file.ReadAll(Token);
        return file;
    }

    private static Calculator Calculated(XlsxFile file)
    {
        var calculator = CalculationOracle.NewCalculator(file.Workbook);
        CalculationOracle.Run(calculator);
        return calculator;
    }

    private static CellState State(Calculator calculator, string cell) => calculator.StateOf(Nth(0), CalcBook.At(cell));

    private static void HideRow(Worksheet sheet, int row) => sheet.SetRow(row, new RowInfo(null, false, true, null, 0, false, []));

    private static XlsxSaveOptions Options(Calculator calculator) =>
        new(CachedValues: calculator.CachedValuesAreCurrent ? CachedValues.Current : CachedValues.NotCurrent);

    private static async Task AssertAsksForCalculation(XlsxFile file, Calculator calculator)
    {
        Assert.False(calculator.CachedValuesAreCurrent);
        var saved = await SavedPackage.SaveAsync(file, Options(calculator));
        Assert.True(saved.Report!.FullCalcOnLoad);
        using var read = saved.Open();
        Assert.True(read.Workbook.Calc.FullCalcOnLoad);
        saved.AssertHolds(file.Workbook);
    }
}
