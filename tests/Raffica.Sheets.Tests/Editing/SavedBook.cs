using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>What a save makes of an edited workbook, read again: a picture of the workbook at that moment, and another way to its results.</summary>
internal static class SavedBook
{
    /// <summary>The workbook as a save writes it. No save is refused: what could not be saved is not done.</summary>
    public static Workbook Of(XlsxFile file, string? keptAs = null)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "copy.xlsx");
        file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent)).GetAwaiter().GetResult();
        var saved = File.ReadAllBytes(path);
        if (keptAs is not null)
        {
            EditBook.KeepForExcel(keptAs, saved);
        }

        using var copy = XlsxFile.Open(saved.AsMemory());
        copy.ReadAll();
        return copy.Workbook;
    }

    public static void AssertSame(Workbook expected, Workbook actual, string label)
    {
        // A save of a changed workbook asks for a calculation.
        var differences = WorkbookComparer.Differences(expected, actual, limit: 100_000).Where(each => each != "workbook: calc settings").ToList();
        Assert.True(differences.Count == 0, label + ": " + string.Join("; ", differences.Take(4)));
    }

    /// <summary>Compares a workbook with a copy of it that is calculated whole by a calculator of its own.</summary>
    /// <param name="book">The workbook.</param>
    /// <param name="file">Its file, from which a second copy can be had; null when the copy never was in a file and can be calculated twice.</param>
    /// <param name="saved">The copy, which is calculated.</param>
    /// <param name="label">What was done.</param>
    public static long AssertEqualToFull(EditBook book, XlsxFile? file, Workbook saved, string label)
    {
        // A file that asks for a calculation says that the values of formulas that cannot be calculated belong to nothing. It says so of all of them when one is stale,
        // so a cell whose value stands on another of them is compared with a calculation that trusts the file.
        var asksForAll = !book.Calculator.CachedValuesAreCurrent;
        var calculator = Calculated(saved, asksForAll);
        (Workbook Workbook, Calculator Calculator)? trusting = null;
        var compared = 0L;
        foreach (var (sheet, full) in book.Workbook.Sheets.Zip(saved.Sheets))
        {
            Assert.Equal(sheet.Cells.CellsInRowOrder().Where(at => !IsEmpty(sheet, at)), full.Cells.CellsInRowOrder().Where(at => !IsEmpty(full, at)));
            foreach (var at in sheet.Cells.CellsInRowOrder())
            {
                var (state, fullState, other) = (book.Calculator.StateOf(sheet.Id, at), calculator.StateOf(full.Id, at), full);
                Assert.Equal(sheet.FormulaText(at), full.FormulaText(at));
                if (state != CellState.Stale && fullState == CellState.Stale && asksForAll)
                {
                    if (trusting is null)
                    {
                        var second = file is null ? saved : Of(file);
                        trusting = (second, Calculated(second, fullCalcOnLoad: false));
                    }

                    (fullState, other) = (trusting.Value.Calculator.StateOf(full.Id, at), trusting.Value.Workbook.Sheets[full.Index]);
                }

                Assert.True(state == fullState, $"{label}: sheet {sheet.Index + 1} {at} is {state}, a full calculation says {fullState}");
                if (state == CellState.Current)
                {
                    compared++;
                    var value = sheet.Cells.Get(at.Row, at.Col);

                    // A file has no name for #SPILL! and #CALC! and gets #VALUE! for them. A formula calculates its error again; one that was pasted as a value stays #VALUE!.
                    if (file is not null && value.Kind == CellKind.Error && value.Error.IsWithoutName() && sheet.Cells.Formula(at.Row, at.Col) < 0)
                    {
                        value = CellValue.Err(CellError.Value);
                    }

                    Assert.True(value == other.Cells.Get(at.Row, at.Col), $"{label}: sheet {sheet.Index + 1} {at} has another value than after a full calculation");
                }
            }
        }

        return compared;

        static Calculator Calculated(Workbook workbook, bool fullCalcOnLoad)
        {
            workbook.Calc = workbook.Calc with { FullCalcOnLoad = fullCalcOnLoad };
            var calculator = CalculationOracle.NewCalculator(workbook);
            calculator.MarkAll();
            CalculationOracle.Run(calculator);
            return calculator;
        }

        static bool IsEmpty(Worksheet sheet, CellRef at) => sheet.Cells.Get(at.Row, at.Col).Kind == CellKind.Empty && sheet.Cells.Formula(at.Row, at.Col) < 0;
    }
}
