using Avalonia.Threading;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;

namespace Raffica.Sheets;

/// <summary>Typing into the cells and the formula bar of the open files.</summary>
internal sealed partial class SheetsWindow
{
    /// <summary>
    /// Ends the entry that is open in the active file and waits until everything entered is in the workbook. False when something was refused: the box is open, and the status bar
    /// says why.
    /// </summary>
    internal Task<bool> CommitEntryAsync(EntryEnd end) => Workspace.Active?.EntriesIfMade?.CommitAsync(end) ?? Task.FromResult(true);

    // The keyboard is in the cells afterwards, whoever asked.
    private void StepBack(Action<EntryController> step)
    {
        if (Workspace.Active is { } tab)
        {
            FocusDocument(evenFromAnotherPart: true);
            step(tab.Entries);
        }
    }

    private void AttachEntries(SheetsTab tab)
    {
        tab.View.Cells.EntryRequested += typed => tab.Entries.Begin(typed, inBar: false);

        // After the key: the first character of an entry turns undo off, and the key that ends it turns it on again.
        var isPosted = false;
        tab.EntriesMade += () => tab.Entries.Changed += () =>
        {
            if (!isPosted)
            {
                isPosted = true;
                Dispatcher.Post(
                    () =>
                    {
                        isPosted = false;
                        if (ReferenceEquals(Workspace.Active, tab) && StateOfCell() != _shownOfCell)
                        {
                            RefreshCommandStates();
                        }
                    },
                    DispatcherPriority.Background);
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
