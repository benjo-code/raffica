using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace SheetsBench;

/// <summary>
/// One sample of the formula engine on a workbook, from the values the file holds: the formulas are read, then cells are changed one after another. An edit is
/// <see cref="Worksheet.SetValue"/>, <see cref="Calculator.CellsChanged"/> and <see cref="Calculator.Run"/>. The large workbooks of <c>sheets-corpus generate
/// --large</c> are known by their sheets; any other one has its first number changed.
/// </summary>
internal static class Calculate
{
    // Columns of the sheet "Rules", zero-based: E is the source zone, M the hit count.
    private const int ZoneColumn = 4;
    private const int HitsColumn = 12;

    public static int Sample(string file, TextWriter output, TextWriter error)
    {
        using var book = XlsxFile.Open(file);
        book.ReadAll();
        var workbook = book.Workbook;
        if (workbook.Calc.AsksForCalculation)
        {
            // The first change would calculate everything then, which is not what first-edit means.
            error.WriteLine("sheets-bench: the file asks for a full calculation when it is opened");
            return 1;
        }

        var rules = Find(workbook, "Rules");
        var lookup = Find(workbook, "Lookup");
        var calc = Find(workbook, "Calc");

        // Lookup!E4 has ten formulas that read it, a hit count of the 1,000,000 rules has one.
        var (few, at) = lookup is not null ? (lookup, new CellRef(3, 4))
            : rules is not null ? (rules, NumberFrom(rules.Cells, rules.Cells.RowCount / 2, HitsColumn))
            : (workbook.Sheets[workbook.ActiveSheet], Samples.FirstInput(workbook.Sheets[workbook.ActiveSheet].Cells));

        var watch = Stopwatch.StartNew();
        var calculator = new Calculator(workbook, new CalcOptions(CultureInfo.InvariantCulture, () => DateTime.Now));
        calculator.Prepare(() => false);
        Samples.Say(output, $"prepare={watch.Elapsed.TotalMilliseconds:0.000}");

        Samples.Say(output, $"first-edit={Edit(calculator, few, at, Another(few, at)):0.000}");
        Samples.Say(output, $"edit-few={Edit(calculator, few, at, Another(few, at)):0.000}");
        var isFormulaBook = rules is not null && lookup is not null && calc is not null;
        if (isFormulaBook)
        {
            // The default service (E2), a hit count, the name of a service (B5) and the zone of a rule.
            Samples.Say(output, $"edit-many={Edit(calculator, lookup!, new CellRef(1, 4), CellValue.Str("none")):0.000}");
            var hits = new CellRef(4, HitsColumn);
            Samples.Say(output, $"edit-hits={Edit(calculator, rules!, hits, Another(rules!, hits)):0.000}");
            Samples.Say(output, $"edit-name={Edit(calculator, lookup!, new CellRef(4, 1), CellValue.Str("renamed")):0.000}");
            var zone = new CellRef(4, ZoneColumn);
            Samples.Say(output, $"edit-zone={Edit(calculator, rules!, zone, OtherZone(rules!, zone)):0.000}");
        }

        var shown = calc ?? rules ?? workbook.Sheets[workbook.ActiveSheet];
        Samples.Say(output, $"calc-viewport={Samples.ReadViewports(shown.Cells):0.0000}");
        if (isFormulaBook)
        {
            watch.Restart();
            calculator.MarkAll();
            calculator.Run(() => false);
            Samples.Say(output, $"full={watch.Elapsed.TotalMilliseconds:0.000}");
        }

        Samples.Say(output, $"calc-memory={Samples.WorkingSet():0.0}");
        GC.KeepAlive(calculator);
        return 0;
    }

    private static Worksheet? Find(Workbook workbook, string name) => workbook.Sheets.FirstOrDefault(sheet => sheet.Name == name);

    private static double Edit(Calculator calculator, Worksheet sheet, CellRef at, CellValue value)
    {
        var watch = Stopwatch.StartNew();
        sheet.SetValue(at, value);
        calculator.CellsChanged(sheet.Index, new CellRange(at, at));
        calculator.Run(() => false);
        return watch.Elapsed.TotalMilliseconds;
    }

    private static CellValue Another(Worksheet sheet, CellRef at) => CellValue.Num(sheet.Cells.Get(at.Row, at.Col).Number + 1);

    private static CellRef NumberFrom(CellStore cells, int first, int col)
    {
        for (var row = first; row < cells.RowCount; row++)
        {
            if (cells.Get(row, col).Kind == CellKind.Number && cells.Formula(row, col) < 0)
            {
                return new CellRef(row, col);
            }
        }

        throw new InvalidOperationException("The sheet has no number to change.");
    }

    /// <summary>A zone another rule has and this one has not.</summary>
    private static CellValue OtherZone(Worksheet rules, CellRef at)
    {
        var current = rules.Cells.Get(at.Row, at.Col).Text;
        for (var row = 1; row < rules.Cells.RowCount; row++)
        {
            if (rules.Cells.Get(row, at.Col) is { Kind: CellKind.Text } value && value.Text != current)
            {
                return CellValue.Str(value.Text!);
            }
        }

        throw new InvalidOperationException("The sheet has no other zone.");
    }
}
