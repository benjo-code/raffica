using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.History;

/// <summary>The steps that can be undone and those that can be redone, within <see cref="EditOptions.MaxSteps"/> and <see cref="EditOptions.MaxBytes"/>.</summary>
internal sealed class EditHistory
{
    // The next one to undo and the next one to redo are the last ones.
    private readonly List<EditStep> _undo = [];
    private readonly List<EditStep> _redo = [];

    public EditStep? Undo => _undo.Count > 0 ? _undo[^1] : null;

    public EditStep? Redo => _redo.Count > 0 ? _redo[^1] : null;

    public int Steps => _undo.Count + _redo.Count;

    public long Bytes { get; private set; }

    /// <summary>The <see cref="EditStep.Formulas"/> of all steps that went without being undone or redone.</summary>
    public long DroppedFormulas { get; private set; }

    /// <summary>Every step there is.</summary>
    public IEnumerable<EditStep> All => _undo.Concat(_redo);

    /// <summary>Whether a step can be kept at all.</summary>
    public static bool Fits(EditStep step, EditOptions options) => options.MaxSteps > 0 && step.Bytes <= options.MaxBytes;

    /// <summary>Takes a new edit in, which must fit. What could be redone goes, and the oldest steps when there are too many.</summary>
    public void Record(EditStep step, EditOptions options)
    {
        Bytes -= _redo.Sum(redo => redo.Bytes);
        DroppedFormulas += _redo.Sum(redo => redo.Formulas);
        _redo.Clear();
        Add(_undo, step);
        DropFirst(_undo, options);
    }

    /// <summary>
    /// Lets go of the oldest steps for as long as the removed sheets that the steps hold have more cells together than there may be. They do not count as memory of a
    /// step, because they took it before, but a user who adds and deletes large sheets would fill it without an end. The newest step stays: its undo needs no more than
    /// there was.
    /// </summary>
    public void DropRemoved((long Cells, long Blocks) most)
    {
        var sizes = new Dictionary<Worksheet, (long Cells, long Blocks)>(ReferenceEqualityComparer.Instance);
        while (_undo.Count > 1 && Exceeds())
        {
            DropFirst(_undo);
        }

        bool Exceeds()
        {
            var (cells, blocks) = (0L, 0L);
            foreach (var sheet in All.SelectMany(step => step.Names?.HeldSheets ?? []).Where(sheet => sheet.Index < 0).Distinct(ReferenceEqualityComparer.Instance).Cast<Worksheet>())
            {
                if (!sizes.TryGetValue(sheet, out var size))
                {
                    var used = sheet.Cells.CountUsed();
                    sizes[sheet] = size = (used.Cells + sheet.RowInfos.Count, used.Blocks);
                }

                (cells, blocks) = (cells + size.Cells, blocks + size.Blocks);
            }

            return cells > most.Cells || blocks > most.Blocks;
        }
    }

    /// <summary>
    /// Replaces the step that was undone by the one that does it again. When there is no room, those that would be redone last go first; without room for this one
    /// nothing can be redone.
    /// </summary>
    public void Undone(EditStep redo, EditOptions options)
    {
        Remove(_undo, _undo.Count - 1);
        Add(_redo, redo);
        DropFirst(_redo, options);
    }

    /// <summary>Replaces the step that was redone by the one that undoes it, which must fit.</summary>
    public void Redone(EditStep undo, EditOptions options)
    {
        Remove(_redo, _redo.Count - 1);
        Add(_undo, undo);
        DropFirst(_undo, options);
    }

    /// <summary>Lets go of every step, and of one that has no place among them.</summary>
    public void ClearWith(EditStep unrecorded)
    {
        DroppedFormulas += unrecorded.Formulas + All.Sum(step => step.Formulas);
        _undo.Clear();
        _redo.Clear();
        Bytes = 0;
    }

    private void Add(List<EditStep> steps, EditStep step)
    {
        steps.Add(step);
        Bytes += step.Bytes;
    }

    private void Remove(List<EditStep> steps, int index)
    {
        Bytes -= steps[index].Bytes;
        steps.RemoveAt(index);
    }

    private void DropFirst(List<EditStep> steps, EditOptions options)
    {
        while (steps.Count > 0 && (Steps > options.MaxSteps || Bytes > options.MaxBytes))
        {
            DropFirst(steps);
        }
    }

    private void DropFirst(List<EditStep> steps)
    {
        DroppedFormulas += steps[0].Formulas;
        Remove(steps, 0);
    }
}
