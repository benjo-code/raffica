using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

public sealed partial class WorkbookEditor
{
    private long _released;

    /// <summary>
    /// How many formulas have to be out of use, at the most that they can be, before they are looked for. An edit that moves cells writes nearly every formula of a workbook
    /// anew, and the former ones take memory until their step is gone.
    /// </summary>
    internal long ReleaseFrom { get; set; } = 100_000;

    /// <summary>Called before formulas are let go of. A test puts a failing one here.</summary>
    internal Action? Releasing { get; set; }

    /// <summary>The formulas that were let go of.</summary>
    internal long ReleasedFormulas { get; private set; }

    /// <summary>
    /// Lets go of the formulas that nothing refers to any more, when enough of them can have come together. What refers to one by its id are the cells and the steps of the
    /// history, and the array formulas that the calculator still has to look at. Whoever else has formulas, as a snapshot or a frozen workbook, has them on its own.
    /// </summary>
    private void ReleaseFormulas()
    {
        try
        {
            TryReleaseFormulas();
        }
        catch (Exception)
        {
            // The edit is made and recorded by now. The formulas only take memory until the next look for them.
            Failures++;
        }
    }

    private void TryReleaseFormulas()
    {
        if (_history.DroppedFormulas - _released < ReleaseFrom)
        {
            return;
        }

        _released = _history.DroppedFormulas;
        Releasing?.Invoke();
        var used = new Dictionary<SheetId, bool[]>();
        foreach (var sheet in workbook.Sheets)
        {
            var chunks = used[sheet.Id] = new bool[(sheet.Formulas.Count >> FormulaTable.Shift) + 1];
            for (var top = 0; top < sheet.Cells.RowCount; top += CellBlock.Rows)
            {
                for (var col = 0; col < sheet.Cells.ColumnCount; col++)
                {
                    if (sheet.Cells.BlockAt(top, col) is { Formulas: not null } block)
                    {
                        for (var i = 0; i < CellBlock.Rows; i++)
                        {
                            Use(chunks, block.FormulaAt(i));
                        }
                    }
                }
            }

            // It asks for those that are gone from their cells to know which results they have left behind.
            if (!calculator.IsPrepared)
            {
                foreach (var id in sheet.Formulas.Ranged)
                {
                    Use(chunks, id);
                }
            }
        }

        foreach (var state in _history.All.SelectMany(step => step.States))
        {
            // A sheet that a later step has removed keeps all its formulas: nothing of it is let go of below.
            if (!used.TryGetValue(state.Sheet, out var chunks))
            {
                continue;
            }

            foreach (var patch in state.Cells)
            {
                for (var i = 0; i < patch.Formulas?.Count; i++)
                {
                    Use(chunks, patch.Formulas[i] - 1);
                }
            }

            foreach (var id in state.Arrays.Keys)
            {
                Use(chunks, id);
            }
        }

        // The reader of a sheet that is not read to its end knows formulas whose cells are still to come.
        foreach (var sheet in workbook.Sheets.Where(sheet => sheet.IsLoaded))
        {
            var chunks = used[sheet.Id];
            ReleasedFormulas += sheet.Formulas.Release(id => chunks[id >> FormulaTable.Shift]);
        }

        static void Use(bool[] chunks, int id)
        {
            if (id >= 0)
            {
                chunks[id >> FormulaTable.Shift] = true;
            }
        }
    }
}
