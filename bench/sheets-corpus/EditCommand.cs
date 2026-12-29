using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace SheetsCorpus;

/// <summary>
/// <c>edit</c>: one change to one cell, or to whole rows, and a save, for the scripts that ask Excel. A cell is written <c>0!B7</c> and rows <c>0!3:4</c>, with the number of
/// the sheet from 0 on.
/// </summary>
internal static class EditCommand
{
    private const string SetOption = "--set";
    private const string ClearOption = "--clear-formula";
    private const string InsertOption = "--insert-rows";
    private const string DeleteOption = "--delete-rows";
    private const string KeepChain = "--keep-calc-chain";
    private const string Calculate = "--calculate";

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        string[] changes = [SetOption, ClearOption, InsertOption, DeleteOption];
        if (!Options.TryParse(args, ["--in", "--out", .. changes], [KeepChain, Calculate], 0, out var options, out var problem)
            || options.Value("--in") is not { } source || options.Value("--out") is not { } target
            || changes.Count(change => options.Value(change) is not null) != 1
            || (options.Has(KeepChain) && options.Value(ClearOption) is null))
        {
            return Program.Fail(error, problem ?? $"edit needs --in, --out and one of {string.Join(", ", changes)}");
        }

        using var file = Program.TryRead(source, error);
        if (file is null)
        {
            return 2;
        }

        var workbook = file.Workbook;
        if ((options.Value(InsertOption) ?? options.Value(DeleteOption)) is { } rows)
        {
            return Shift(file, rows, options.Value(InsertOption) is not null ? ShiftKind.InsertRows : ShiftKind.DeleteRows, target, options.Has(Calculate), output, error);
        }

        var calculator = options.Has(Calculate) ? new Calculator(workbook, CalculateCommand.CalcOptions) : null;
        var change = options.Value(SetOption) is { } set ? Set(workbook, set, out var sheet, out var cell) : Clear(workbook, options.Value(ClearOption)!, out sheet, out cell);
        if (change != CellChange.Changed)
        {
            error.WriteLine("sheets-corpus: " + (change is null ? "there is no such cell, formula or number" : "the cell is a part of an array formula and cannot be changed"));
            return 2;
        }

        file.KeepCalcChain = options.Has(KeepChain);
        calculator?.CellsChanged(sheet.Index, new CellRange(cell, cell));
        return Save(file, calculator, target, output);
    }

    /// <summary>Inserts or deletes rows as the app does, with everything that belongs to them.</summary>
    private static int Shift(XlsxFile file, string text, ShiftKind kind, string target, bool calculates, TextWriter output, TextWriter error)
    {
        if (!TrySheet(file.Workbook, text, out var sheet, out var rest) || !TryRows(rest, out var rows))
        {
            error.WriteLine("sheets-corpus: there is no such sheet or row");
            return 2;
        }

        var calculator = new Calculator(file.Workbook, CalculateCommand.CalcOptions);
        calculator.Prepare(() => false);
        var editor = new WorkbookEditor(file.Workbook, calculator, new EditOptions());
        var outcome = kind == ShiftKind.InsertRows ? editor.Insert(sheet.Index, rows, kind) : editor.Delete(sheet.Index, rows, kind);
        if (!outcome.IsDone)
        {
            output.WriteLine($"sheets-corpus edit: refused ({outcome.Refusal})");
            return 1;
        }

        return Save(file, calculates ? calculator : null, target, output);
    }

    private static int Save(XlsxFile file, Calculator? calculator, string target, TextWriter output)
    {
        var workbook = file.Workbook;
        var values = CachedValues.NotCalculated;
        if (calculator is not null)
        {
            calculator.Run(() => false);
            values = calculator.CachedValuesAreCurrent ? CachedValues.Current : CachedValues.NotCurrent;
            if (values == CachedValues.Current)
            {
                // The file has got what it may have asked for, and a save keeps the question.
                workbook.Calc = workbook.Calc with { FullCalcOnLoad = false };
            }
        }

        try
        {
            file.SaveAsync(target, new XlsxSaveOptions(CachedValues: values)).GetAwaiter().GetResult();
        }
        catch (XlsxSaveException ex)
        {
            output.WriteLine($"sheets-corpus edit: not saved ({ex.Problem})");
            return 1;
        }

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
        cell = default;
        return TrySheet(workbook, text, out sheet, out var rest) && CellRef.TryParse(rest, out cell);
    }

    private static bool TrySheet(Workbook workbook, string text, out Worksheet sheet, out string rest)
    {
        (sheet, rest) = (workbook.Sheets[0], string.Empty);
        var cut = text.IndexOf('!', StringComparison.Ordinal);
        if (cut < 0 || !int.TryParse(text.AsSpan(0, cut), NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= workbook.Sheets.Count)
        {
            return false;
        }

        sheet = workbook.Sheets[index];
        rest = text[(cut + 1)..];
        return true;
    }

    private static bool TryRows(string text, out CellRange rows)
    {
        var parts = text.Split(':');
        var isRead = int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first) & int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var last);
        rows = new CellRange(new CellRef(first - 1, 0), new CellRef(last - 1, 0));
        return isRead && parts.Length <= 2 && first >= 1 && first <= last && last <= CellRef.MaxRows;
    }
}
