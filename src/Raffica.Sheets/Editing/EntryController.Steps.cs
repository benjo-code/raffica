using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Editing;

// Undo and redo. They are made behind the entries that were sent before, and nobody waits for them either.
internal sealed partial class EntryController
{
    // The undos and redos on their way.
    private int _undos;
    private int _redos;

    // Where the user was at the last of them, or where one of them has led since. He did something else when he is not there any more.
    private Moment? _place;

    /// <summary>Whether the worker has something of the user that is not done, or not shown, yet.</summary>
    public bool IsUnderWay => !Pending.IsEmpty || _undos + _redos > 0;

    /// <summary>Why nothing can be taken back or made again now, null when it can. What is still on its way counts.</summary>
    /// <param name="id">Of the command.</param>
    public static string? ReasonOf(SheetsTab tab, string id)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var (entries, status) = (tab.EntriesIfMade, tab.Session.Status);
        return entries?.Edit is not null ? SheetsStrings.ReasonEntryOpen
            : id == SheetsCommandIds.Undo ? (status.CanUndo || entries is { Pending.IsEmpty: false } or { _redos: > 0 } ? null : SheetsStrings.ReasonNothingToUndo)
            : status.CanRedo || entries is { _undos: > 0 } ? null : SheetsStrings.ReasonNothingToRedo;
    }

    /// <summary>Takes back the last change, and goes to it.</summary>
    public void Undo() => Step(isUndo: true);

    /// <summary>Makes the change again that was taken back last, and goes to it.</summary>
    public void Redo() => Step(isUndo: false);

    private void Step(bool isUndo)
    {
        if (_edit is not null)
        {
            return;
        }

        // Without this the undo of an entry that is refused would take back the change before it.
        var entry = isUndo ? Pending.TakeLast() : null;
        _untold = null;
        _tab.View.Cells.HideNote();
        SayStanding();
        _place = new Moment(Now());
        _isShiftSlow &= IsShifting;
        _ = isUndo ? _undos++ : _redos++;
        Run(StepAsync(isUndo, entry));
        Changed?.Invoke();
    }

    private async Task StepAsync(bool isUndo, PendingEntry? entry)
    {
        var session = _tab.Session;
        EditReply? reply = null;
        using var watch = new Watch(this);
        try
        {
            reply = await InLineAsync(() => session.EditAsync(editor =>
                entry is { IsMade: false } ? new EditOutcome(EditRefusal.Nothing, []) : isUndo ? editor.Undo() : editor.Redo()));
        }
        catch (OperationCanceledException)
        {
            // The workbook is closed.
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // It has a fault, and the workbook is as it was.
        }
        finally
        {
            _ = isUndo ? _undos-- : _redos--;
        }

        if (!ReferenceEquals(session, _tab.Session))
        {
            return;
        }

        _tab.Refresh();
        if (reply is { Outcome: { IsDone: true, Sheet: not null } outcome })
        {
            // Of a change of the sheets: it goes to the sheet, whatever was written anew in the cells of others.
            if (Now() == _place!.Place)
            {
                Visit(outcome, _place);
                _place = new Moment(Now());
            }
        }
        else if (reply is { Outcome: { IsDone: true, Changed: var changed } })
        {
            _tab.View.Cells.HideNote();
            if (changed.Count > 0 && Now() == _place!.Place)
            {
                GoTo(changed);
                _place = new Moment(Now());
            }
        }
        else if (reply?.Outcome.Refusal != EditRefusal.Nothing)
        {
            Say(reply is null ? SheetsStrings.RefusedOther : RefusalText.Of(reply.Outcome));
        }

        // Nothing was opened at a cell to which the user came while cells were moved.
        OpenHere();
        Changed?.Invoke();
    }

    private void GoTo(IReadOnlyList<(SheetId Sheet, CellRange Range)> changed)
    {
        var (cells, sheet) = (_tab.View.Cells, changed[^1].Sheet);
        _tab.GoTo(sheet, changed[^1].Range);
        List<CellRange> others = [.. changed.SkipLast(1).Where(each => each.Sheet == sheet).Select(each => each.Range)];
        if (others.Count > 0 && _tab.ActiveSheet == sheet && _edit is null)
        {
            cells.Restore(cells.Position.Selection with { Others = others });
        }
    }
}
