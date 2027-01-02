using System.Globalization;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Editing;

/// <summary>
/// The changes of the sheets themselves as edits, for <see cref="EntryController.ChangeSheetsAsync"/>. Each is asked for with the ids of sheets and looks up their places when the worker makes
/// it, behind the edits before it. A sheet that is gone by then is left alone.
/// </summary>
internal static class SheetCommands
{
    // Formulas can hold the names of sheets that are not there, and each that is tried costs a look at all of them.
    private const int MostTries = 100;

    /// <summary>Why the sheets cannot be changed now, or null. Whether a certain change is possible is another question.</summary>
    public static string? ReasonOf(SheetsTab tab) => EditCommands.ReasonOfAllSheets(tab);

    /// <summary>
    /// Adds an empty sheet directly beside the one on screen. Its name is the word for a sheet with the lowest number that no sheet has, a hidden one included, and that no
    /// formula waits for.
    /// </summary>
    /// <param name="isBehind">Whether it comes behind that sheet and not in front of it.</param>
    public static CellCommand Add(SheetsTab tab, bool isBehind)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var (session, beside, pattern) = (tab.Session, tab.ActiveSheet, SheetsStrings.DefaultSheetName);
        return Of(editor => Add(editor, session.Outline, beside, isBehind, pattern));
    }

    /// <summary>Gives a sheet another name. A name that is none for a sheet is refused, and <see cref="EditOutcome.NameProblem"/> says why.</summary>
    public static CellCommand Rename(SheetsTab tab, SheetId sheet, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Of(tab, sheet, (editor, _) => IsText(name)
            ? editor.RenameSheet(sheet, name)
            : new EditOutcome(EditRefusal.SheetName, []) { NameProblem = SheetNameProblem.Character });
    }

    public static CellCommand Delete(SheetsTab tab, SheetId sheet) => Of(tab, sheet, (editor, _) => editor.DeleteSheet(sheet));

    /// <summary>Moves a sheet to a place among all sheets, the hidden ones included, counted without it.</summary>
    public static CellCommand Move(SheetsTab tab, SheetId sheet, int to) =>
        Of(tab, sheet, (editor, outline) => editor.MoveSheet(sheet, Math.Clamp(to, 0, outline.Sheets.Count - 1)));

    /// <summary>Moves a sheet past the next visible one; nothing changes when there is none.</summary>
    /// <param name="step">1 to the right, -1 to the left.</param>
    public static CellCommand Step(SheetsTab tab, SheetId sheet, int step) => Of(tab, sheet, (editor, outline) =>
    {
        // Behind the other one without the sheet itself is just its place now, and so is in front of it on the way to the left.
        var to = outline.PlaceOf(outline.NeighborOf(sheet, step));
        return to < 0 ? new EditOutcome(EditRefusal.Nothing, []) : editor.MoveSheet(sheet, to);
    });

    private static CellCommand Of(SheetsTab tab, SheetId sheet, Func<WorkbookEditor, WorkbookOutline, EditOutcome> edit)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var session = tab.Session;
        return Of(editor => session.Outline is var outline && outline.TrySheet(sheet, out _) ? edit(editor, outline) : new EditOutcome(EditRefusal.Nothing, []));
    }

    private static CellCommand Of(Func<WorkbookEditor, EditOutcome> edit) => new(SheetId.None, edit) { Needs = EditNeeds.AllSheets, Shifts = true, IsSilent = true };

    private static EditOutcome Add(WorkbookEditor editor, WorkbookOutline outline, SheetId beside, bool isBehind, string pattern)
    {
        var at = outline.PlaceOf(beside) is >= 0 and var place ? place + (isBehind ? 1 : 0) : outline.Sheets.Count;
        var names = outline.Sheets.Select(sheet => sheet.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var (number, tries) = (1, 0); ; number++)
        {
            var name = pattern.Replace("{0}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            if (!names.Contains(name) && editor.AddSheet(at, name) is var outcome
                && (outcome.NameProblem is not (SheetNameProblem.Taken or SheetNameProblem.InFormula) || ++tries == MostTries))
            {
                return outcome;
            }
        }
    }

    // Half of a character that takes two is in no file.
    private static bool IsText(string name)
    {
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsSurrogatePair(name, i))
            {
                i++;
            }
            else if (char.IsSurrogate(name[i]))
            {
                return false;
            }
        }

        return true;
    }
}
