using System.Globalization;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Editing;

/// <summary>
/// The commands that change the selected cells, and the drags that do: what each of them is as an edit, and why one is off. Everything is asked of the scene and the entries, never of the
/// workbook, so a button costs the same in every file.
/// </summary>
internal static class EditCommands
{
    private const string Rows = "rows";
    private const string Columns = "columns";
    private const string Down = "down";
    private const string Right = "right";
    private const string Up = "up";
    private const string Left = "left";
    private const string Values = "values";
    private const string Formulas = "formulas";
    private const string Formats = "formats";
    private const string Transposed = "transposed";

    /// <summary>What time it is (tests replace it).</summary>
    public static Func<DateTime> Clock { get; set; } = static () => DateTime.Now;

    /// <summary>Whether a command changes cells, copies them or opens an entry in one.</summary>
    public static bool ChangesCells(string id) => id is SheetsCommandIds.Cut or SheetsCommandIds.Copy or SheetsCommandIds.Paste or SheetsCommandIds.PasteSpecial
        or SheetsCommandIds.EditCell or SheetsCommandIds.ClearContents or SheetsCommandIds.FillDown or SheetsCommandIds.FillRight
        or SheetsCommandIds.Today or SheetsCommandIds.TimeNow or SheetsCommandIds.InsertCells or SheetsCommandIds.DeleteCells or SheetsCommandIds.HideRows or SheetsCommandIds.ShowRows
        or SheetsCommandIds.HideColumns or SheetsCommandIds.ShowColumns;

    /// <summary>What there is to choose for inserting, deleting or pasting a part; null for every other command.</summary>
    public static IReadOnlyList<PickerItem>? ItemsOf(string id) => id switch
    {
        SheetsCommandIds.InsertCells =>
        [
            new(Rows, SheetsStrings.ChoiceRows),
            new(Columns, SheetsStrings.ChoiceColumns),
            new(Down, SheetsStrings.ChoiceCellsDown),
            new(Right, SheetsStrings.ChoiceCellsRight),
        ],
        SheetsCommandIds.DeleteCells =>
        [
            new(Rows, SheetsStrings.ChoiceRows),
            new(Columns, SheetsStrings.ChoiceColumns),
            new(Up, SheetsStrings.ChoiceCellsUp),
            new(Left, SheetsStrings.ChoiceCellsLeft),
        ],
        SheetsCommandIds.PasteSpecial =>
        [
            new(Values, SheetsStrings.ChoicePasteValues),
            new(Formulas, SheetsStrings.ChoicePasteFormulas),
            new(Formats, SheetsStrings.ChoicePasteFormats),
            new(Transposed, SheetsStrings.ChoicePasteTransposed),
        ],
        _ => null,
    };

    /// <summary>Why a command cannot change the selected cells now, or null.</summary>
    public static string? ReasonOf(SheetsTab tab, string id)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var cells = tab.View.Cells;
        return cells.Scene is null ? tab.View.Statement ?? SheetsStrings.SheetLoading
            : tab.EntriesIfMade?.Edit is not null ? SheetsStrings.ReasonEntryOpen
            : ReasonOfSlowShift(tab) is { } working ? working
            : cells.Position.Selection.Others.Count > 0 && !TakesSeveralRanges(id) ? SheetsStrings.ReasonSeveralRanges
            : id is SheetsCommandIds.InsertCells or SheetsCommandIds.DeleteCells ? ReasonOfAllSheets(tab)
            : null;
    }

    /// <summary>What a command does with the selected cells; null for one that is no edit, or for a value that its list does not have.</summary>
    /// <param name="value">What was chosen in the list of the command.</param>
    public static CellCommand? Of(SheetsTab tab, string id, string? value)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var (sheet, selection) = (tab.ActiveSheet, tab.View.Cells.Position.Selection);
        var range = selection.Primary;
        switch (id)
        {
            case SheetsCommandIds.ClearContents when selection.Others.Count == 0:
                return new CellCommand(sheet, editor => editor.Clear(sheet, range, ClearWhat.Contents)) { Cleared = [range], IsSilent = true };
            case SheetsCommandIds.ClearContents:
                IReadOnlyList<CellRange> ranges = [.. selection.Others, range];
                var session = tab.Session;
                return new CellCommand(sheet, editor => ClearAll(editor, session, sheet, ranges)) { Cleared = ranges, IsSilent = true };
            case SheetsCommandIds.FillDown:
                return new CellCommand(sheet, editor => editor.FillDown(sheet, range));
            case SheetsCommandIds.FillRight:
                return new CellCommand(sheet, editor => editor.FillRight(sheet, range));
            case SheetsCommandIds.HideRows or SheetsCommandIds.ShowRows:
                return new CellCommand(sheet, editor => editor.SetHidden(sheet, range.First.Row, range.Last.Row - range.First.Row + 1, rows: true, id == SheetsCommandIds.HideRows));
            case SheetsCommandIds.HideColumns or SheetsCommandIds.ShowColumns:
                return new CellCommand(sheet, editor => editor.SetHidden(sheet, range.First.Col, range.Last.Col - range.First.Col + 1, rows: false, id == SheetsCommandIds.HideColumns));
            case SheetsCommandIds.InsertCells or SheetsCommandIds.DeleteCells when KindOf(id, value) is { } kind:
                return new CellCommand(sheet, editor => id == SheetsCommandIds.InsertCells ? editor.Insert(sheet, range, kind) : editor.Delete(sheet, range, kind))
                {
                    Needs = EditNeeds.AllSheets,
                    Shifts = true,
                };
            default:
                return null;
        }
    }

    /// <summary>What of the cells is pasted; null for a value that the list does not have.</summary>
    /// <param name="value">What was chosen in the list of <see cref="SheetsCommandIds.PasteSpecial"/>.</param>
    public static PasteWhat? WhatOf(string? value) => value switch
    {
        Values => PasteWhat.Values,
        Formulas => PasteWhat.Formulas,
        Formats => PasteWhat.Formats,
        Transposed => PasteWhat.Transposed,
        _ => null,
    };

    /// <summary>What a drag does.</summary>
    public static CellCommand Of(SheetsTab tab, CellDrag drag)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(drag);
        var (sheet, source, target) = (tab.ActiveSheet, drag.Source, drag.Target);
        var culture = tab.View.Cells.Scene!.Styles.Culture;
        return new CellCommand(sheet, drag.Kind switch
        {
            CellDragKind.Fill => editor => editor.Fill(sheet, source, target, culture),
            CellDragKind.Copy => editor => editor.Copy(sheet, source, sheet, target, PasteWhat.All),
            _ => editor => editor.Move(sheet, source, sheet, target.First),
        })
        {
            Needs = drag.Kind == CellDragKind.Move ? EditNeeds.AllSheets : EditNeeds.Sheet,
            Shifts = drag.Kind == CellDragKind.Move,
            Selects = target,
            IsSilent = true,
        };
    }

    /// <summary>Why nothing comes of a drag now, or null.</summary>
    public static string? ReasonOf(SheetsTab tab, CellDragKind kind)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return kind == CellDragKind.Move ? ReasonOfAllSheets(tab) : ReasonOfSlowShift(tab);
    }

    /// <summary>Why no cell can be changed while others are moved, or null: what is seen is not where it will be.</summary>
    public static string? ReasonOfSlowShift(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return tab.EntriesIfMade?.IsSlowlyShifting == true ? SheetsStrings.ReasonStillWorking : null;
    }

    /// <summary>Why cells that were cut cannot be pasted yet, or null. What the clipboard has can be something else by now, so a sheet that cannot be read is for the edit to say.</summary>
    public static string? ReasonOfMove(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return tab.IsReading ? SheetsStrings.ReasonAllSheets : tab.EntriesIfMade?.WaitingReason;
    }

    /// <summary>Why nothing can be changed that every sheet has to be read for, or null. An entry that waits would come back at another cell.</summary>
    public static string? ReasonOfAllSheets(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return tab.IsReading ? SheetsStrings.ReasonAllSheets
            : tab.Session.Failure is not null ? SheetsStrings.RefusedNotRead
            : tab.EntriesIfMade?.WaitingReason is { } waiting ? waiting
            : ReasonOfSlowShift(tab);
    }

    /// <summary>The date of today or the time of now, as the user would type it.</summary>
    public static string TextOf(string id, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        // Some languages put a narrow space in front of AM, which nobody types.
        return Clock().ToString(id == SheetsCommandIds.Today ? "d" : "t", culture).Replace('\u202F', ' ');
    }

    private static bool TakesSeveralRanges(string id) => id is SheetsCommandIds.ClearContents or SheetsCommandIds.EditCell or SheetsCommandIds.Today or SheetsCommandIds.TimeNow;

    private static ShiftKind? KindOf(string id, string? value) => (id, value) switch
    {
        (SheetsCommandIds.InsertCells, Rows) => ShiftKind.InsertRows,
        (SheetsCommandIds.InsertCells, Columns) => ShiftKind.InsertColumns,
        (SheetsCommandIds.InsertCells, Down) => ShiftKind.InsertCellsDown,
        (SheetsCommandIds.InsertCells, Right) => ShiftKind.InsertCellsRight,
        (SheetsCommandIds.DeleteCells, Rows) => ShiftKind.DeleteRows,
        (SheetsCommandIds.DeleteCells, Columns) => ShiftKind.DeleteColumns,
        (SheetsCommandIds.DeleteCells, Up) => ShiftKind.DeleteCellsUp,
        (SheetsCommandIds.DeleteCells, Left) => ShiftKind.DeleteCellsLeft,
        _ => null,
    };

    // Several ranges are one step of the history only as an entry of nothing, which goes through every cell: of whole columns only the part with something in it. The worker does this, behind
    // the edits before it, so the scene has what they made.
    private static EditOutcome ClearAll(WorkbookEditor editor, WorkbookSession session, SheetId sheet, IReadOnlyList<CellRange> ranges)
    {
        if (session.Scene(sheet) is not { Sheet: var used })
        {
            return new EditOutcome(EditRefusal.SheetNotLoaded, []);
        }

        List<CellRange> filled =
        [
            .. ranges.Where(range => range.First.Row < used.UsedRows && range.First.Col < used.UsedColumns)
                .Select(range => range with { Last = new CellRef(Math.Min(range.Last.Row, used.UsedRows - 1), Math.Min(range.Last.Col, used.UsedColumns - 1)) }),
        ];
        return filled.Count == 0 ? new EditOutcome(EditRefusal.Nothing, []) : editor.Enter(sheet, filled, filled[0].First, string.Empty, CultureInfo.InvariantCulture);
    }
}
