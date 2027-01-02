using System.Diagnostics;
using Avalonia.Threading;
using Raffica.Core.Text;
using Raffica.Hosting;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;

namespace Raffica.Sheets;

/// <summary>
/// The commands that act on the cells, the name box and the links. What a link says comes from the file: an address is shown in full and opened only after "Open", a place in the
/// workbook is shown at once, and everything else is refused in the status bar.
/// </summary>
internal sealed partial class SheetsWindow
{
    private bool _isConfirmingLink;
    private bool _isStateOfCellPosted;

    // What the shown buttons and lists say about the active cell.
    private (string? Link, string? Type, string? TypeReason, string? Undo, string? Redo, string? Edit, string? Fill, string? Insert, string? Sheets, string? Paste, string? Save) _shownOfCell;

    private void AttachCells(SheetsTab tab)
    {
        tab.View.Cells.LinkRequested += link => FollowLink(tab, link);
        tab.View.Cells.SelectionChanged += () =>
        {
            if (!ReferenceEquals(Workspace.Active, tab))
            {
                return;
            }

            // A refusal is about the cell of that moment, but an entry that was refused and waits is said until it is put right.
            Status.Message = tab.EntriesIfMade?.Reason;
            RefreshStateOfCell();
        };
    }

    // After the key and its frame: an entry that opens or ends turns every command that changes cells, and a key must not wait for the buttons.
    private void RefreshStateOfCell()
    {
        if (_isStateOfCellPosted)
        {
            return;
        }

        _isStateOfCellPosted = true;
        Dispatcher.Post(
            () =>
            {
                _isStateOfCellPosted = false;
                var from = Stopwatch.GetTimestamp();
                var isAnother = StateOfCell() != _shownOfCell;
                CommandStatesMeasured?.Invoke(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
                if (isAnother)
                {
                    RefreshCommandStates();
                }
            },
            DispatcherPriority.Background);
    }

    // One for each group of commands that go on and off together.
    private (string? Link, string? Type, string? TypeReason, string? Undo, string? Redo, string? Edit, string? Fill, string? Insert, string? Sheets, string? Paste, string? Save) StateOfCell() => (
        ReasonOfCells(SheetsCommandIds.OpenLink),
        Workspace.Active?.Choices?.LabelOf(SheetsCommandIds.CsvColumnType),
        ReasonOfCells(SheetsCommandIds.CsvColumnType),
        ReasonOfCells(SheetsCommandIds.Undo),
        ReasonOfCells(SheetsCommandIds.Redo),
        ReasonOfCells(SheetsCommandIds.EditCell),
        ReasonOfCells(SheetsCommandIds.FillDown),
        ReasonOfCells(SheetsCommandIds.InsertCells),
        ReasonOfCells(SheetsCommandIds.AddSheet),
        ReasonOfCells(SheetsCommandIds.Paste),
        ReasonOfCells(SheetsCommandIds.Save));

    private void SelectAllCells()
    {
        Workspace.Active?.View.Cells.SelectAll();
        FocusDocument(evenFromAnotherPart: true);
    }

    private void OpenLinkOfCell()
    {
        if (Workspace.Active is { } tab && LinkOfCell(tab) is { } link)
        {
            FocusDocument(evenFromAnotherPart: true);
            FollowLink(tab, link);
        }
    }

    private static Hyperlink? LinkOfCell(SheetsTab tab) => tab.View.Cells.LinkAt(tab.View.Cells.Position.Selection.Input);

    /// <summary>Why a command that acts on the cells cannot do anything with those of the active file, or null.</summary>
    private string? ReasonOfCells(string id) => Workspace.Active is not { } tab ? null : id switch
    {
        SheetsCommandIds.Save or SheetsCommandIds.SaveAs => ReasonOfSave(tab, id),
        SheetsCommandIds.Undo or SheetsCommandIds.Redo => EntryController.ReasonOf(tab, id),
        SheetsCommandIds.Paste => EditCommands.ReasonOf(tab, id) ?? (Clips?.WouldMove(tab) == true ? EditCommands.ReasonOfMove(tab) : null),
        _ when EditCommands.ChangesCells(id) => EditCommands.ReasonOf(tab, id),
        _ when SheetCommands.ChangesSheets(id) => SheetCommands.ReasonOf(tab, id, tab.ActiveSheet),
        SheetsCommandIds.GoTo => tab.ActiveSheet == SheetId.None ? SheetsStrings.NoSheetOfCells : null,
        SheetsCommandIds.PreviousSheet or SheetsCommandIds.NextSheet => ReasonOfStep(tab, id),
        SheetsCommandIds.ZoomIn or SheetsCommandIds.ZoomOut or SheetsCommandIds.ZoomReset => ReasonOfZoom(tab, id),
        SheetsCommandIds.SelectAll or SheetsCommandIds.OpenLink => ReasonOfSelection(tab, id),
        SheetsCommandIds.CalculateNow or SheetsCommandIds.CalculateManually => ReasonOfCalculation(tab, id),
        SheetsCommandIds.CsvSeparator or SheetsCommandIds.CsvDecimalMark or SheetsCommandIds.CsvColumnType or SheetsCommandIds.CsvBar =>
            tab.Choices is { } choices ? choices.ReasonOf(id) : SheetsStrings.ReasonNoTextFile,
        _ => null,
    };

    private static string? ReasonOfSelection(SheetsTab tab, string id)
    {
        if (tab.View.Cells.Scene is not { } scene)
        {
            return tab.View.Statement ?? SheetsStrings.SheetLoading;
        }

        if (id == SheetsCommandIds.SelectAll || LinkOfCell(tab) is not null)
        {
            return null;
        }

        return scene.Sheet.IsComplete ? SheetsStrings.ReasonNoLink
            : tab.Session.FailureOf(tab.ActiveSheet) is null ? SheetsStrings.ReasonLinksLoading
            : SheetsStrings.ReasonLinksNotRead;
    }

    // ---- the name box ----

    private void FocusNameBox() => (Workspace.Active?.View.FormulaBar as FormulaBar)?.FocusNameBox(_paneFocus.LastInput);

    private bool GoToTyped(SheetsTab tab, string place)
    {
        // Out first, so that the same words again are read out again.
        Status.Message = null;
        Status.Message = GoToPlace(tab, place, SheetsStrings.NoteNoSuchPlace);
        return Status.Message is null;
    }

    private void LeaveBar(SheetsTab tab)
    {
        Status.Message = tab.EntriesIfMade?.Reason;
        tab.View.Cells.Focus(_paneFocus.LastInput);
    }

    // ---- links ----

    private void FollowLink(SheetsTab tab, Hyperlink link)
    {
        // Out first, so that the same words again are read out again.
        Status.Message = null;
        if (link.Target is { Length: > 0 } target && !target.StartsWith('#'))
        {
            if (AddressOf(target, link.Location) is { } address)
            {
                _ = GuardAsync(() => OpenAddressAsync(address));
            }
            else
            {
                Status.Message = SheetsStrings.NoteLinkNotOpened;
            }

            return;
        }

        var place = link.Target is { Length: > 1 } inside ? inside[1..] : link.Location;
        Status.Message = string.IsNullOrEmpty(place) ? SheetsStrings.NoteLinkNotOpened : GoToPlace(tab, place, SheetsStrings.NotePlaceNotFound);
    }

    /// <summary>The address with the place in the page that the file keeps apart from it, or without one that no address can have.</summary>
    private static ExternalLink? AddressOf(string target, string? location)
    {
        if (!string.IsNullOrEmpty(location) && !target.Contains('#', StringComparison.Ordinal) && ExternalLink.TryParse($"{target}#{location}", out var whole))
        {
            return whole;
        }

        return ExternalLink.TryParse(target, out var link) ? link : null;
    }

    private async Task OpenAddressAsync(ExternalLink address)
    {
        if (_isConfirmingLink)
        {
            return;
        }

        _isConfirmingLink = true;
        try
        {
            if (await Dialogs.ShowAsync<bool>(done => LinkCard.Create(address, () => done(true), () => done(false))))
            {
                AddressLauncher(new Uri(address.Url));
            }
        }
        finally
        {
            _isConfirmingLink = false;
        }
    }

    /// <summary>Goes to a place of the workbook, or says why not.</summary>
    /// <param name="unknown">What is said of a place that is not there.</param>
    private static string? GoToPlace(SheetsTab tab, string place, string unknown)
    {
        var outline = tab.Outline;
        if (NameBoxTarget.Parse(place, outline, tab.ActiveSheet) is not { } target)
        {
            return unknown;
        }

        if (SheetWording.RefusalOf(outline.Sheet(target.Sheet)) is { } refusal)
        {
            return refusal;
        }

        tab.GoTo(target.Sheet, target.Range);
        return null;
    }
}
