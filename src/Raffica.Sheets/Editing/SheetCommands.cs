using System.Globalization;
using Raffica.Sheets.Commands;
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

    /// <summary>Whether a command changes the sheets.</summary>
    public static bool ChangesSheets(string id) => id is SheetsCommandIds.AddSheet or SheetsCommandIds.RenameSheet or SheetsCommandIds.DeleteSheet
        or SheetsCommandIds.MoveSheetLeft or SheetsCommandIds.MoveSheetRight;

    /// <summary>Why the sheets cannot be changed now, or null. Whether a certain change is possible is what <see cref="ReasonOf(SheetsTab, string, SheetId)"/> says.</summary>
    public static string? ReasonOf(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);

        // First what does not pass.
        return tab.Outline.SheetsLock is var locked and not EditRefusal.None ? RefusalText.Of(locked)
            : tab.IsReading ? SheetsStrings.ReasonSheetsLoading
            : EditCommands.ReasonOfAllSheets(tab);
    }

    /// <summary>Why a command cannot change this sheet now, or null. It goes by the sheets on screen.</summary>
    /// <param name="sheet">The sheet; for a new one it is the one that it comes in front of, which need not be there.</param>
    public static string? ReasonOf(SheetsTab tab, string id, SheetId sheet)
    {
        if (ReasonOf(tab) is { } reason)
        {
            return reason;
        }

        var outline = tab.Outline;
        return id == SheetsCommandIds.AddSheet ? null
            : !outline.TrySheet(sheet, out var entry) ? SheetsStrings.NoSheetOfCells
            : id switch
            {
                SheetsCommandIds.DeleteSheet => IsLast(outline, entry) ? RefusalText.Of(EditRefusal.LastSheet) : null,
                SheetsCommandIds.MoveSheetLeft => outline.NeighborOf(sheet, -1) == SheetId.None ? SheetsStrings.ReasonFirstSheet : null,
                SheetsCommandIds.MoveSheetRight => outline.NeighborOf(sheet, 1) == SheetId.None ? SheetsStrings.ReasonLastSheet : null,
                _ => null,
            };
    }

    /// <summary>What a command does with a sheet; null for one that needs more than the sheet, which is the name of it, or that is none of these.</summary>
    /// <param name="sheet">The sheet; a new one comes in front of it.</param>
    public static CellCommand? Of(SheetsTab tab, string id, SheetId sheet) => id switch
    {
        SheetsCommandIds.AddSheet => Add(tab, sheet, isBehind: false),
        SheetsCommandIds.DeleteSheet => Delete(tab, sheet),
        SheetsCommandIds.MoveSheetLeft => Step(tab, sheet, -1),
        SheetsCommandIds.MoveSheetRight => Step(tab, sheet, 1),
        _ => null,
    };

    /// <summary>
    /// Adds an empty sheet directly beside the one on screen. Its name is the word for a sheet with the lowest number that no sheet has, a hidden one included, and that no
    /// formula waits for.
    /// </summary>
    /// <param name="isBehind">Whether it comes behind that sheet and not in front of it.</param>
    public static CellCommand Add(SheetsTab tab, bool isBehind)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return Add(tab, tab.ActiveSheet, isBehind);
    }

    private static CellCommand Add(SheetsTab tab, SheetId beside, bool isBehind)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var (session, pattern) = (tab.Session, SheetsStrings.DefaultSheetName);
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

    /// <summary>
    /// What is wrong with a name for a sheet, as far as the sheets on screen tell, or null. What only the formulas tell is refused by the edit, and while another one is on its way nobody
    /// knows which names there will be.
    /// </summary>
    public static string? ReasonAgainst(SheetsTab tab, SheetId sheet, string name)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return tab.EntriesIfMade?.IsUnderWay != true
            && SheetNameRules.Check(name, tab.Outline.Sheets.Where(other => other.Id != sheet).Select(other => other.Name)) is var problem and not SheetNameProblem.None
            ? RefusalText.Of(problem)
            : null;
    }

    public static CellCommand Delete(SheetsTab tab, SheetId sheet) => Of(tab, sheet, (editor, _) => editor.DeleteSheet(sheet));

    /// <summary>Moves a sheet directly beside another one, wherever that is by then. Nothing changes when it is gone.</summary>
    /// <param name="isBehind">Whether it comes behind that sheet and not in front of it.</param>
    public static CellCommand Move(SheetsTab tab, SheetId sheet, SheetId beside, bool isBehind) => Of(tab, sheet, (editor, outline) =>
    {
        if (outline.PlaceOf(beside) is not (>= 0 and var place))
        {
            return new EditOutcome(EditRefusal.Nothing, []);
        }

        // The edit counts without the sheet itself.
        var to = place + (isBehind ? 1 : 0);
        return editor.MoveSheet(sheet, outline.PlaceOf(sheet) < to ? to - 1 : to);
    });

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

    // As the editor decides it: a chart sheet goes as long as any other sheet is shown, one of cells only when another one of cells is.
    private static bool IsLast(WorkbookOutline outline, SheetEntry sheet) =>
        sheet.Visibility == SheetVisibility.Visible
        && !outline.Sheets.Any(other => other.Id != sheet.Id && other.Visibility == SheetVisibility.Visible && (sheet.Kind != SheetKind.Cells || other.Kind == SheetKind.Cells));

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
