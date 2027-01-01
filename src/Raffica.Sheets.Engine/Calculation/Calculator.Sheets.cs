using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

// What is known of cells is kept by the id of their sheet, which stays when sheets are moved or renamed and is never given to another one. So the states of the sheets that
// are there need no change, and those of a sheet that is gone have to go: the model does not answer for its id any more, and a cell that waits there would wait for ever.
public sealed partial class Calculator
{
    // The sheets there were when the calculator last looked, and those that were not there then: new ones, and those that an undo has brought back with the values of
    // their time. Every formula of these is calculated.
    private HashSet<SheetId> _known = [.. workbook.Sheets.Select(sheet => sheet.Id)];
    private readonly HashSet<SheetId> _returned = [];

    /// <summary>
    /// Says that sheets were added, deleted, renamed or moved, or that this was taken back, after it was done and with the formulas rewritten already. It is a
    /// <see cref="Reset"/> that counts as a change. What is known of the cells of a deleted sheet goes with it, and every formula of a sheet that is new or came back waits,
    /// because what it reads may have changed meanwhile. On the other sheets those wait that a list of sheets can give another value while their text stays: those that
    /// every change reaches (INDIRECT, CELL, a reference over several sheets), SHEET and SHEETS, and those with the name of a sheet that is another one now. For a formula
    /// with another text <see cref="CellsChanged"/> is to be called too.
    /// </summary>
    public void SheetsChanged()
    {
        Change();
        Reset();
    }

    // Part of every Reset, so that no order of calls leaves something of a sheet that is gone.
    private void FollowSheets()
    {
        var sheets = workbook.Sheets.Select(sheet => sheet.Id).ToHashSet();
        _returned.UnionWith(sheets.Where(sheet => !_known.Contains(sheet)));
        foreach (var sheet in _known.Where(sheet => !sheets.Contains(sheet)))
        {
            Forget(sheet);
        }

        _known = sheets;
    }

    private void Forget(SheetId sheet)
    {
        foreach (var cells in (ReadOnlySpan<CellBits?>)[_waiting, _unfilled, _stale, _cycles, _filledWaiting, _edited, _moved, _movedArrays, _undecided, _missedResults, _lacking, _entered])
        {
            cells?.RemoveRange(sheet, s_wholeSheet);
        }

        _returned.Remove(sheet);
        _obstacles.Remove(sheet);
        _changes.RemoveAll(change => change.Sheet == sheet);
        _enteredRanges.RemoveAll(entered => entered.Sheet == sheet);
        _missedRanges.RemoveWhere(missed => missed.Sheet == sheet);
        _lostDoubts.RemoveAll(doubt => doubt.Cell.Sheet == sheet);
        _placed.RemoveWhere(cell => cell.Sheet == sheet);
        foreach (var cell in _largeStale.Where(cell => cell.Sheet == sheet).ToList())
        {
            RemoveLargeStale(cell);
        }

        foreach (var needs in (ReadOnlySpan<Dictionary<Cell, Need>>)[_crowded, _held])
        {
            foreach (var cell in needs.Keys.Where(cell => cell.Sheet == sheet).ToList())
            {
                needs.Remove(cell);
            }
        }
    }
}
