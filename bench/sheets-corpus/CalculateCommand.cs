using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;

namespace SheetsCorpus;

/// <summary>
/// <c>calculate</c>: calculates every formula of a workbook and compares its cells with those of another file, one that Excel has calculated. Numbers are compared as
/// they are, without a tolerance. Volatile cells and what reads them are left out, because they have another value at another time.
/// </summary>
internal static class CalculateCommand
{
    private const string Expect = "--expect";
    private const int MaxDifferences = 50;
    private const int RowsAtOnce = 1024;

    /// <summary>The options for a file of Excel: the culture of the system, as Excel has it.</summary>
    public static CalcOptions CalcOptions { get; } = new(CultureInfo.CurrentCulture, () => DateTime.Now);

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--in", Expect], [], 0, out var options, out var problem)
            || options.Value("--in") is not { } source || options.Value(Expect) is not { } target)
        {
            return Program.Fail(error, problem ?? $"calculate needs --in and {Expect}");
        }

        using var file = Program.TryRead(source, error);
        using var expected = file is null ? null : Program.TryRead(target, error);
        if (file is null || expected is null)
        {
            return 2;
        }

        if (file.Workbook.Sheets.Count != expected.Workbook.Sheets.Count)
        {
            output.WriteLine("sheets-corpus calculate: another number of sheets");
            return 1;
        }

        // No stored value counts then: whatever is not calculated is stale, also where that shows only at the values a formula meets.
        file.Workbook.Calc = file.Workbook.Calc with { FullCalcOnLoad = true };
        var calculator = new Calculator(file.Workbook, CalcOptions);
        calculator.MarkAll();
        calculator.Run(() => false);
        var comparison = new Comparison(calculator, output);
        for (var sheet = 0; sheet < file.Workbook.Sheets.Count; sheet++)
        {
            comparison.FindNotCalculated(file.Workbook.Sheets[sheet]);
        }

        // A change makes the volatile formulas and what reads them wait, and this calculation stops before the first of them.
        if (file.Workbook.Sheets.Count > 0)
        {
            var corner = new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1);
            calculator.CellsChanged(file.Workbook.Sheets[0].Id, new CellRange(corner, corner));
            calculator.Run(() => true);
        }

        for (var sheet = 0; sheet < file.Workbook.Sheets.Count; sheet++)
        {
            comparison.Compare(file.Workbook.Sheets[sheet], expected.Workbook.Sheets[sheet]);
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"sheets-corpus calculate: {comparison.Formulas} formulas, {comparison.NotCalculated} not calculated, {comparison.Volatile} volatile cells left out, {comparison.Differences} difference(s)"));
        if (calculator.Failures > 0)
        {
            // Their cells count as not calculated, but no formula may end so.
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sheets-corpus calculate: {calculator.Failures} failure(s) of the engine"));
        }

        return comparison.Differences == 0 && calculator.Failures == 0 ? 0 : 1;
    }

    private sealed class Comparison(Calculator calculator, TextWriter output)
    {
        private readonly HashSet<(SheetId Sheet, CellRef At)> _notCalculated = [];

        public long Formulas { get; private set; }

        public int NotCalculated => _notCalculated.Count;

        public long Volatile { get; private set; }

        public long Differences { get; private set; }

        /// <summary>The cells whose value is an old one, that of a circle or that of a formula that cannot be calculated.</summary>
        public void FindNotCalculated(Worksheet sheet)
        {
            if (sheet.HasLostFormulas)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sheet {sheet.Index + 1}: a formula of the file cannot be read, so none of the sheet is calculated"));
            }

            foreach (var at in sheet.Cells.CellsInRowOrder())
            {
                Formulas += sheet.Cells.Formula(at.Row, at.Col) >= 0 ? 1 : 0;
                if (calculator.StateOf(sheet.Id, at) != CellState.Current)
                {
                    _notCalculated.Add((sheet.Id, at));
                }
            }
        }

        public void Compare(Worksheet sheet, Worksheet expected)
        {
            var (actualValues, expectedValues) = (new CellValue[RowsAtOnce], new CellValue[RowsAtOnce]);
            for (var col = 0; col < Math.Max(sheet.Cells.ColumnCount, expected.Cells.ColumnCount); col++)
            {
                for (var top = 0; top < Math.Max(sheet.Cells.RowCount, expected.Cells.RowCount); top += RowsAtOnce)
                {
                    sheet.Cells.Read(top, col, RowsAtOnce, 1, actualValues);
                    expected.Cells.Read(top, col, RowsAtOnce, 1, expectedValues);
                    for (var i = 0; i < RowsAtOnce; i++)
                    {
                        CompareCell(sheet, new CellRef(top + i, col), actualValues[i], expectedValues[i], expected);
                    }
                }
            }
        }

        private void CompareCell(Worksheet sheet, CellRef at, in CellValue actual, in CellValue wanted, Worksheet expected)
        {
            if (actual.Kind == CellKind.Empty && wanted.Kind == CellKind.Empty)
            {
                return;
            }

            var isNotCalculated = _notCalculated.Contains((sheet.Id, at));
            if (!isNotCalculated && calculator.StateOf(sheet.Id, at) == CellState.Waiting)
            {
                Volatile++;
                return;
            }

            // Excel writes the newer errors as #VALUE! with a record of its own.
            if (actual == wanted || ((actual.Error is CellError.Spill or CellError.Calc) && wanted.Error == CellError.Value && expected.Extras.TryGetValue(at, out var extra) && extra.ValueMetadata is not null))
            {
                return;
            }

            if (++Differences <= MaxDifferences)
            {
                var (kind, other) = (Describe(actual), Describe(wanted));
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"sheet {sheet.Index + 1} {at}: {kind}, {(kind == other ? "another " : "")}{other} expected{(isNotCalculated ? " (not calculated)" : "")}"));
            }
        }

        private static string Describe(in CellValue value) => value.Kind switch
        {
            CellKind.Empty => "nothing",
            CellKind.Error => $"error {value.Error}",
            CellKind.Bool => "logical value",
            CellKind.Number => "number",
            _ => "text",
        };
    }
}
