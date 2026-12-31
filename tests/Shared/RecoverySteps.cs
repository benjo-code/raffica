using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;

namespace Raffica.TestSupport;

/// <summary>
/// The edits of the process that is killed (<c>Raffica.Sheets.RecoveryHarness</c>), by their numbers from 1. The test makes them again in a workbook of its own and knows so what a
/// copy has to hold: D1 has the number of the last step that wrote it, and at most three came behind that one before the next.
/// </summary>
internal static class RecoverySteps
{
    public static EditOutcome Do(WorkbookEditor editor, int step) => (step % 4) switch
    {
        0 => editor.Insert(0, new CellRange(new CellRef(2, 0), new CellRef(2, 0)), ShiftKind.InsertRows),
        1 => editor.SetValues(0, new CellRef(0, 3), new[,] { { CellValue.Num(step) } }),
        2 => editor.SetValues(0, new CellRef(step, 1), new[,] { { CellValue.Str(string.Create(CultureInfo.InvariantCulture, $"step {step}")) } }),
        _ => editor.SetFormula(0, new CellRef(step, 4), string.Create(CultureInfo.InvariantCulture, $"SUM(D1:D{step})+{step}")),
    };
}
