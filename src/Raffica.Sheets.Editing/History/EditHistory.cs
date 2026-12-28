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

    /// <summary>Whether a step can be kept at all.</summary>
    public static bool Fits(EditStep step, EditOptions options) => options.MaxSteps > 0 && step.Bytes <= options.MaxBytes;

    /// <summary>Takes a new edit in, which must fit. What could be redone goes, and the oldest steps when there are too many.</summary>
    public void Record(EditStep step, EditOptions options)
    {
        Bytes -= _redo.Sum(redo => redo.Bytes);
        _redo.Clear();
        Add(_undo, step);
        DropFirst(_undo, options);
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

    public void Clear()
    {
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
            Remove(steps, 0);
        }
    }
}
