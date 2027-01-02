using Avalonia.Automation;
using Avalonia.Controls;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>What the status bar says of the calculation, at its left end, and the two commands of it. An item is made when there is something to say for the first time.</summary>
internal sealed partial class SheetsWindow
{
    // It cannot be clicked: there is nothing to do but to wait.
    private StatusItem? _calculatingItem;
    private StatusItem? _calculateItem;
    private StatusItem? _notCurrentItem;
    private StatusItem? _unshownItem;

    // What the items say.
    private ShownCalculation _shownCalculation;

    private void AttachCalculation(SheetsTab tab) => tab.Changed += () =>
    {
        if (ReferenceEquals(Workspace.Active, tab))
        {
            ShowCalculation();
        }
    };

    /// <summary>Shows where the calculation of the file in front is. It costs the same in every file, and nothing while that is what is shown.</summary>
    private void ShowCalculation()
    {
        var calculation = Workspace.Active?.Calculation ?? default;
        if (calculation == _shownCalculation)
        {
            return;
        }

        if (calculation.HasUnshown && !_shownCalculation.HasUnshown)
        {
            SayUnshown();
        }

        _shownCalculation = calculation;
        if (calculation.Phase == CalcPhase.Calculating)
        {
            _calculatingItem ??= AddItem(new StatusItem { Text = SheetsStrings.StatusCalculating, Focusable = false, IsHitTestVisible = false });
        }

        if (calculation.Phase == CalcPhase.WaitsForUser)
        {
            _calculateItem ??= AddItem(new StatusItem { Text = SheetsStrings.StatusCalculate, Command = DefinitionOf(SheetsCommandIds.CalculateNow) });
        }

        if (calculation is { NotCurrent: > 0 } or { HasUnknown: true })
        {
            if (_notCurrentItem is null)
            {
                _notCurrentItem = AddItem(new StatusItem());
                _notCurrentItem.Click += (_, _) => _ = GuardAsync(GoToNotCurrentAsync);
            }

            _notCurrentItem.Text = calculation.NotCurrent switch
            {
                0 => SheetsStrings.StatusUnknownCurrent,
                1 => SheetsStrings.StatusOneNotCurrent,
                var count => SheetsStrings.Fill(SheetsStrings.StatusNotCurrent, SheetsStrings.Count(count)),
            };
            ToolTip.SetTip(_notCurrentItem, (calculation.NotCurrent > 0, calculation.HasUnknown) switch
            {
                (true, false) => SheetsStrings.TipNotCurrent,
                (true, true) => $"{SheetsStrings.TipNotCurrent} {SheetsStrings.NoteUnknownCurrent}",
                _ => SheetsStrings.NoteUnknownCurrent,
            });
        }

        if (calculation.HasUnshown && _unshownItem is null)
        {
            _unshownItem = AddItem(new StatusItem { Text = SheetsStrings.StatusUnshown });
            ToolTip.SetTip(_unshownItem, SheetsStrings.NoteUnshown);
            _unshownItem.Click += (_, _) => SayUnshown();
        }

        Show(_calculatingItem, calculation.Phase == CalcPhase.Calculating);
        Show(_calculateItem, calculation.Phase == CalcPhase.WaitsForUser);
        Show(_notCurrentItem, calculation is { NotCurrent: > 0 } or { HasUnknown: true });
        Show(_unshownItem, calculation.HasUnshown);
        _figures.Fit();

        StatusItem AddItem(StatusItem item)
        {
            Status.Leading.Add(item);
            return item;
        }

        static void Show(StatusItem? item, bool isShown)
        {
            if (item is not null)
            {
                item.IsVisible = isShown;
            }
        }
    }

    private void SayUnshown()
    {
        // Out first, so that the same words again are read out again.
        Status.Message = null;
        Status.Message = SheetsStrings.NoteUnshown;
    }

    // The worker knows where they are, on whatever sheet.
    private async Task GoToNotCurrentAsync()
    {
        if (Workspace.Active is not { } tab || tab.ActiveSheet == SheetId.None)
        {
            return;
        }

        // Out first, so that the same words again are read out again.
        Status.Message = null;
        if (tab.Calculation.NotCurrent == 0)
        {
            Status.Message = SheetsStrings.NoteUnknownCurrent;
            return;
        }

        var session = tab.Session;
        var next = await session.NextNotCurrentAsync(tab.ActiveSheet, tab.View.Cells.Position.Selection.Input);
        if (!ReferenceEquals(Workspace.Active, tab) || !ReferenceEquals(tab.Session, session))
        {
            return;
        }

        if (next is not { } found)
        {
            Status.Message = SheetsStrings.NoteNotCurrentNotShown;
            return;
        }

        FocusDocument(evenFromAnotherPart: true);
        tab.GoTo(found.Sheet, new Model.CellRange(found.Cell, found.Cell));
    }

    private void CalculateNow()
    {
        if (Workspace.Active is { } tab)
        {
            _ = GuardAsync(tab.Session.CalculateNowAsync);
        }
    }

    private void SwitchCalculation()
    {
        if (Workspace.Active is { } tab)
        {
            _ = GuardAsync(() => tab.Session.SetManualAsync(!tab.Calculation.IsManual));
        }
    }

    /// <summary>Why a file is not calculated, or not now; null when it is.</summary>
    private static string? ReasonOfCalculation(SheetsTab tab, string id) =>
        tab.ActiveSheet == SheetId.None ? SheetsStrings.NoSheetOfCells
        : tab.Session.Csv is { RowsNotLoaded: > 0 } ? SheetsStrings.ReasonPartNotCalculated
        : id == SheetsCommandIds.CalculateManually ? null
        : tab.EntriesIfMade?.Edit is not null ? SheetsStrings.ReasonEntryOpen
        : EditCommands.ReasonOfSlowShift(tab);
}
