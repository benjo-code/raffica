using System.Globalization;
using Avalonia.Threading;
using Raffica.Sheets.Dialogs;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;

namespace Raffica.Sheets;

/// <summary>Typing into the cells and the formula bar of the open files.</summary>
internal sealed partial class SheetsWindow
{
    // What the status bar says is being done, null for nothing.
    private string? _working;

    /// <summary>
    /// Ends the entry that is open in the active file and waits until everything entered is in the workbook. False when something was refused: the box is open, and the status bar
    /// says why.
    /// </summary>
    internal Task<bool> CommitEntryAsync(EntryEnd end) => Workspace.Active?.EntriesIfMade?.CommitAsync(end) ?? Task.FromResult(true);

    /// <summary>Likewise for any file. The one with an entry that was refused comes to the front.</summary>
    private async Task<bool> EndEntriesAsync(SheetsTab tab)
    {
        if (tab.EntriesIfMade is not { HasAny: true } entries || await entries.CommitAsync(EntryEnd.Stay))
        {
            return true;
        }

        Workspace.Select(tab);
        return false;
    }

    // The keyboard is in the cells afterwards, whoever asked.
    private void StepBack(Action<EntryController> step)
    {
        if (Workspace.Active is { } tab)
        {
            FocusDocument(evenFromAnotherPart: true);
            step(tab.Entries);
        }
    }

    /// <summary>Opens the entry of the active cell.</summary>
    /// <param name="typed">What stands in it in the language of the numbers of the file, null for the content of the cell.</param>
    private void EditCell(Func<CultureInfo, string?> typed)
    {
        if (Workspace.Active is { View.Cells.Scene: { } scene } tab)
        {
            FocusDocument(evenFromAnotherPart: true);
            tab.Entries.Begin(typed(scene.Styles.Culture), inBar: false);
        }
    }

    private void ChangeCells(string id, string? value)
    {
        if (Workspace.Active is { } tab && EditCommands.Of(tab, id, value) is { } command)
        {
            FocusDocument(evenFromAnotherPart: true);
            tab.Entries.Make(command);
        }
    }

    // A drag asks nobody before it begins, so it is told at its end why nothing comes of it.
    private static void OnDragMade(SheetsTab tab, CellDrag drag)
    {
        if (EditCommands.ReasonOf(tab, drag.Kind) is { } reason)
        {
            tab.Note(reason);
            return;
        }

        tab.Entries.Make(EditCommands.Of(tab, drag));
    }

    // The question is about what can be seen.
    private Task<bool> AskUnrecordedAsync(SheetsTab tab)
    {
        Workspace.Select(tab);
        return Dialogs.ShowAsync<bool>(done => CannotUndoCard.Create(() => done(true), () => done(false)));
    }

    // Beside the counts of a text file, which come back afterwards, and the words of the key tips, which are not touched.
    private void ShowWorking()
    {
        // Behind a save the entries wait too: that is what it is about.
        var (tab, before) = (Workspace.Active, _working);
        _working = tab is null ? null
            : tab.IsSavingSaid ? SheetsStrings.StatusSaving
            : tab.EntriesIfMade?.IsWorking == true ? SheetsStrings.StatusWorking
            : null;
        if (_working == before)
        {
            return;
        }

        var isFree = Status.Hint is null || Status.Hint == _counts || Status.Hint == before;
        if (isFree)
        {
            Status.Hint = _working ?? _counts;
            if (_working is not null)
            {
                // The status bar does not read out a hint.
                tab!.View.Cells.Announcer.Say(_working);
            }
        }
    }

    private void AttachEntries(SheetsTab tab)
    {
        tab.View.Cells.EntryRequested += typed => tab.Entries.Begin(typed, inBar: false);
        tab.View.Cells.DragMade += drag => OnDragMade(tab, drag);
        if (!_options.IsMeasuring)
        {
            // Nobody is there to answer in a measurement.
            tab.EntriesMade += () => tab.Entries.AskUnrecorded = () => AskUnrecordedAsync(tab);
        }

        tab.EntriesMade += () => tab.Entries.Changed += () =>
        {
            if (ReferenceEquals(Workspace.Active, tab))
            {
                ShowWorking();
                RefreshStateOfCell();
            }
        };
        tab.Noted += note =>
        {
            if (ReferenceEquals(Workspace.Active, tab))
            {
                // Out first, so that the same words again are read out again.
                Status.Message = null;
                Status.Message = note;
            }
        };
    }
}
