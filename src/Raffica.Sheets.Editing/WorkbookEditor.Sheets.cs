using System.Xml;
using Raffica.Sheets.Editing.History;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>
/// Adds, renames, deletes and moves sheets, as Excel does (probed, testdata/sheets-manage). Every one of these needs all sheets of cells read, no formula lost in reading,
/// and a workbook whose structure may be changed.
/// </summary>
public sealed partial class WorkbookEditor
{
    /// <summary>
    /// The most cells and blocks of cells that removed sheets may have together while the history holds them: as many as the workbook itself may have. A test takes fewer.
    /// </summary>
    internal (long Cells, long Blocks) MostRemoved { get; set; } = (SheetLimits.MaxCells, SheetLimits.MaxCellBlocks);

    /// <summary>Adds an empty sheet, which is the active one then.</summary>
    /// <param name="at">Its place.</param>
    /// <param name="name">Its name, which <see cref="SheetNameRules"/> must allow and no formula may hold already.</param>
    public EditOutcome AddSheet(int at, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(at, workbook.Sheets.Count);
        if (CheckSheets() is { IsRefused: true } refusal)
        {
            return EditOutcome.Refused(refusal);
        }

        if (SheetNameRules.Check(name, workbook, null) is var problem and not SheetNameProblem.None)
        {
            return EditOutcome.Refused(problem);
        }

        if (workbook.Sheets.Count >= SheetLimits.MaxSheets)
        {
            return EditOutcome.Refused(EditRefusal.TooLarge);
        }

        if (new SheetListPlan(workbook, null, SheetFollower.OfAdd(workbook, name)).Make() is { IsRefused: true } reason)
        {
            return EditOutcome.Refused(reason);
        }

        return EditSheets(workbook.NextId, null, () => workbook.ActiveSheet = workbook.InsertSheet(at, name).Id);
    }

    /// <summary>Gives a sheet another name, everywhere. The active sheet stays.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="name">The name, which <see cref="SheetNameRules"/> must allow. It may be the former one in another case.</param>
    public EditOutcome RenameSheet(SheetId sheet, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var renamed = workbook.Sheet(sheet);
        if (CheckSheets() is { IsRefused: true } refusal)
        {
            return EditOutcome.Refused(refusal);
        }

        if (string.Equals(renamed.Name, name, StringComparison.Ordinal))
        {
            return EditOutcome.Refused(EditRefusal.Nothing);
        }

        if (SheetNameRules.Check(name, workbook, sheet) is var problem and not SheetNameProblem.None)
        {
            return EditOutcome.Refused(problem);
        }

        var plan = new SheetListPlan(workbook, renamed, SheetFollower.OfRename(workbook, renamed, name));
        var (done, back) = SheetRecords.OfRename(workbook, renamed, name);
        return Refused(plan, done) ?? EditSheets(sheet, plan, () => workbook.RenameSheet(sheet, name), done, back);
    }

    /// <summary>
    /// Deletes a sheet. What refers to it says "#REF!" then. When it was active, the next visible one to its right is, or the next one to its left.
    /// </summary>
    public EditOutcome DeleteSheet(SheetId sheet)
    {
        var deleted = workbook.Sheet(sheet);
        if (CheckSheets() is { IsRefused: true } refusal)
        {
            return EditOutcome.Refused(refusal);
        }

        var left = workbook.Sheets.Where(other => other != deleted && other.Visibility == SheetVisibility.Visible).ToList();
        if (deleted.Visibility == SheetVisibility.Visible && !left.Exists(other => deleted.Kind != SheetKind.Cells || other.Kind == SheetKind.Cells))
        {
            return EditOutcome.Refused(EditRefusal.LastSheet);
        }

        var plan = new SheetListPlan(workbook, deleted, SheetFollower.OfDelete(workbook, deleted));
        var removal = SheetRecords.OfRemoval(workbook, deleted);
        return Refused(plan, removal) ?? EditSheets(sheet, plan, () => workbook.RemoveSheet(sheet), removal, removal);
    }

    /// <summary>
    /// Moves a sheet. A visible one stands directly in front of the next visible one then, behind hidden ones that would be between them, and is active. A hidden one goes
    /// exactly where it is wanted.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="to">Its place afterwards, counted without it.</param>
    public EditOutcome MoveSheet(SheetId sheet, int to)
    {
        var moved = workbook.Sheet(sheet);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, workbook.Sheets.Count);
        if (CheckSheets() is { IsRefused: true } refusal)
        {
            return EditOutcome.Refused(refusal);
        }

        var others = workbook.Sheets.Where(other => other != moved).ToList();
        var isVisible = moved.Visibility == SheetVisibility.Visible;
        if (isVisible && others.FindIndex(to, IsVisible) is var next and >= 0)
        {
            to = next;
        }

        // Users see the order of the visible sheets only, so one that is the same is no change to them.
        if (isVisible ? others.Take(to).Count(IsVisible) == workbook.Sheets.Take(moved.Index).Count(IsVisible) : to == moved.Index)
        {
            return EditOutcome.Refused(EditRefusal.Nothing);
        }

        if (new SheetListPlan(workbook, moved, SheetFollower.OfMove(workbook, moved)).Make() is { IsRefused: true } reason)
        {
            return EditOutcome.Refused(reason);
        }

        var active = isVisible ? moved : others.Skip(to).FirstOrDefault(IsVisible) ?? others.Take(to).LastOrDefault(IsVisible) ?? workbook.Sheet(workbook.ActiveSheet);
        return EditSheets(sheet, null, () =>
        {
            workbook.MoveSheet(sheet, to);
            workbook.ActiveSheet = active.Id;
        });

        static bool IsVisible(Worksheet other) => other.Visibility == SheetVisibility.Visible;
    }

    /// <summary>
    /// Makes a change of the sheets with another sheet as the active one: that on screen, which the workbook need not know of. It is so only when the change is made, and its undo leads back
    /// there. A change that is refused, or ends in an exception, leaves the workbook as it was, its revision included.
    /// </summary>
    /// <param name="active">The sheet. The active one stays when the workbook does not have it.</param>
    /// <param name="edit">One of the changes of the sheets.</param>
    public EditOutcome EditFrom(SheetId active, Func<WorkbookEditor, EditOutcome> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var (before, isDone) = (workbook.ActiveSheet, false);
        if (workbook.TrySheet(active, out _))
        {
            // No change by itself: that is what the edit is.
            workbook.FillActiveSheet(active);
        }

        try
        {
            var outcome = edit(this);
            isDone = outcome.IsDone;
            return outcome;
        }
        finally
        {
            if (!isDone)
            {
                workbook.FillActiveSheet(before);
            }
        }
    }

    private EditOutcome EditSheets(SheetId sheet, SheetListPlan? plan, Action change, RecordedChange? done = null, RecordedChange? back = null)
    {
        var outcome = Edit(
            [],
            plan?.Sheets ?? [],
            () =>
            {
                plan?.Apply();
                change();
            },
            edited: new SheetEdit(sheet, plan?.Told ?? [], done, back));
        return outcome.Refusal == EditRefusal.None ? outcome with { Sheet = workbook.SheetToShow(), EditedSheet = sheet } : outcome;
    }

    /// <summary>The sheet of an undo or redo when it is there and visible, else the one that is shown.</summary>
    private SheetId ShownAfter(SheetId sheet) =>
        workbook.TrySheet(sheet, out var edited) && edited.Visibility == SheetVisibility.Visible ? sheet : workbook.SheetToShow();

    /// <summary>
    /// What refuses every change of the sheets of a workbook for good: <see cref="EditRefusal.StructureProtected"/>, <see cref="EditRefusal.SharedWorkbook"/> or
    /// <see cref="EditRefusal.None"/>. No edit changes it, and no sheet has to be read for it.
    /// </summary>
    public static EditRefusal LockOfSheets(Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        return workbook.Unknown.Elements.Any(LocksStructure) ? EditRefusal.StructureProtected
            : workbook.IsShared ? EditRefusal.SharedWorkbook
            : EditRefusal.None;
    }

    /// <summary>What refuses every change of the sheets now.</summary>
    private Reason CheckSheets()
    {
        if (LockOfSheets(workbook) is var locked and not EditRefusal.None)
        {
            return locked;
        }

        var sheets = workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).ToList();
        return sheets.Exists(sheet => !sheet.IsLoaded) ? EditRefusal.SheetNotLoaded
            : sheets.Exists(sheet => sheet.HasLostFormulas) ? EditRefusal.LostFormulas
            : EditRefusal.None;
    }

    // What cannot be read may say so.
    private static bool LocksStructure(UnknownElement element)
    {
        if (element.LocalName != "workbookProtection")
        {
            return false;
        }

        try
        {
            using var reader = UnknownXml.Open(element);
            return reader.GetAttribute("lockStructure")?.Trim() is not (null or "0" or "false");
        }
        catch (XmlException)
        {
            return true;
        }
    }

    /// <summary>Makes the plan of a rename or delete, and asks what the model does not hold. Null when it can be done.</summary>
    private EditOutcome? Refused(SheetListPlan plan, RecordedChange change)
    {
        var reason = plan.Make();
        if (!reason.IsRefused)
        {
            try
            {
                reason = Reason.OfSheet(workbook.ObstacleToSheetChange?.Invoke(change) ?? MoveObstacle.None);
            }
            catch (IOException)
            {
                reason = EditRefusal.FileNotReadable;
            }
        }

        return reason.IsRefused ? EditOutcome.Refused(reason) : null;
    }
}
