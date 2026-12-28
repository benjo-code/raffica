using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace SheetsCorpus;

/// <summary>
/// <c>edit</c>: one change to one cell and a save, for the scripts that ask Excel. A cell is written <c>0!B7</c>, with the number of the sheet from 0 on.
/// </summary>
internal static class EditCommand
{
    private const string SetOption = "--set";
    private const string ClearOption = "--clear-formula";
    private const string KeepChain = "--keep-calc-chain";
    private const string Calculate = "--calculate";

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--in", "--out", SetOption, ClearOption], [KeepChain, Calculate], 0, out var options, out var problem)
            || options.Value("--in") is not { } source || options.Value("--out") is not { } target
            || (options.Value(SetOption) is null) == (options.Value(ClearOption) is null)
            || (options.Has(KeepChain) && options.Value(ClearOption) is null))
        {
            return Program.Fail(error, problem ?? $"edit needs --in, --out and either {SetOption} or {ClearOption}");
        }

        using var file = Program.TryRead(source, error);
        if (file is null)
        {
            return 2;
        }

        var workbook = file.Workbook;
        var calculator = options.Has(Calculate) ? new Calculator(workbook, CalculateCommand.CalcOptions) : null;
        var change = options.Value(SetOption) is { } set ? Set(workbook, set, out var sheet, out var cell) : Clear(workbook, options.Value(ClearOption)!, out sheet, out cell);
        if (change != CellChange.Changed)
        {
            error.WriteLine("sheets-corpus: " + (change is null ? "there is no such cell, formula or number" : "the cell is a part of an array formula and cannot be changed"));
            return 2;
        }

        file.KeepCalcChain = options.Has(KeepChain);
        var values = CachedValues.NotCalculated;
        if (calculator is not null)
        {
            calculator.CellsChanged(sheet.Index, new CellRange(cell, cell));
            calculator.Run(() => false);
            values = calculator.CachedValuesAreCurrent ? CachedValues.Current : CachedValues.NotCurrent;
            if (values == CachedValues.Current)
            {
                // The file has got what it may have asked for, and a save keeps the question.
                workbook.Calc = workbook.Calc with { FullCalcOnLoad = false };
            }
        }

        file.SaveAsync(target, new XlsxSaveOptions(CachedValues: values)).GetAwaiter().GetResult();
        output.WriteLine("sheets-corpus edit: written");
        if (calculator is { Failures: > 0 })
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sheets-corpus edit: {calculator.Failures} failure(s) of the engine"));
            return 1;
        }

        return 0;
    }

    private static CellChange? Set(Workbook workbook, string text, out Worksheet sheet, out CellRef cell)
    {
        var cut = text.LastIndexOf('=');
        return TryCell(workbook, text[..Math.Max(cut, 0)], out sheet, out cell)
            && double.TryParse(text.AsSpan(cut + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? sheet.SetValue(cell, CellValue.Num(number))
            : null;
    }

    /// <summary>Puts the result of a formula in its place.</summary>
    private static CellChange? Clear(Workbook workbook, string text, out Worksheet sheet, out CellRef cell) =>
        TryCell(workbook, text, out sheet, out cell) && sheet.FormulaText(cell) is not null
            ? sheet.SetValue(cell, sheet.Cells.Get(cell.Row, cell.Col))
            : null;

    private static bool TryCell(Workbook workbook, string text, out Worksheet sheet, out CellRef cell)
    {
        (sheet, cell) = (workbook.Sheets[0], default);
        var cut = text.IndexOf('!', StringComparison.Ordinal);
        if (cut < 0 || !int.TryParse(text.AsSpan(0, cut), NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= workbook.Sheets.Count)
        {
            return false;
        }

        sheet = workbook.Sheets[index];
        return CellRef.TryParse(text.AsSpan(cut + 1), out cell);
    }
}
