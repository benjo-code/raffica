using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.History;

/// <summary>Cells that went to other places.</summary>
/// <param name="Done">What was done.</param>
/// <param name="Back">What takes it back.</param>
/// <param name="Told">The ranges outside of the moved cells that the calculator has to know of, one way and the other.</param>
internal sealed record MovedCells(RecordedShift Done, RecordedShift Back, IReadOnlyList<(SheetId Sheet, CellRange Range)> Told)
{
    public MovedCells Inverse => new(Back, Done, Told);
}

/// <summary>A change of the sheets themselves.</summary>
/// <param name="Sheet">The sheet it is about: added, renamed, deleted or moved.</param>
/// <param name="Told">The cells whose formulas are others now or read another name, as the calculator has to know, one way and the other.</param>
/// <param name="Done">What the parts of the file have to follow, null when the edit is nothing to them.</param>
/// <param name="Back">What takes it back.</param>
internal sealed record SheetEdit(SheetId Sheet, IReadOnlyList<(SheetId Sheet, CellRange Range)> Told, RecordedChange? Done = null, RecordedChange? Back = null)
{
    public SheetEdit Inverse => this with { Done = Back, Back = Done };
}

/// <summary>What one edit has replaced, in every sheet it changed and in the names, and the ranges the user edited.</summary>
internal sealed class EditStep
{
    private readonly List<SheetState> _states;

    /// <param name="changed">The ranges the user edited.</param>
    /// <param name="states">The states of the sheets, shrunk.</param>
    /// <param name="names">The state of the names, shrunk; null when the edit does not touch them.</param>
    /// <param name="moved">Where cells went, null when they stayed.</param>
    /// <param name="sheets">What was done to the sheets themselves, null for an edit of cells.</param>
    public EditStep(IReadOnlyList<(SheetId Sheet, CellRange Range)> changed, IEnumerable<SheetState> states, WorkbookState? names, MovedCells? moved, SheetEdit? sheets = null)
    {
        Changed = changed;
        _states = [.. states.Where(state => !state.IsEmpty)];
        Names = names is { IsEmpty: false } ? names : null;
        (Moved, Sheets) = (moved, sheets);
        Formulas = _states.Sum(state => state.Cells.Sum(patch => (long)(patch.Formulas?.Count ?? 0)));
        Bytes = 128 + (changed.Count * 24L) + _states.Sum(state => state.Bytes) + (Names?.Bytes ?? 0) + (moved is null ? 0 : 512 + (moved.Told.Count * 24L))
            + (sheets is null ? 0 : 512 + (sheets.Told.Count * 24L));
    }

    public IReadOnlyList<(SheetId Sheet, CellRange Range)> Changed { get; }

    public IReadOnlyList<SheetState> States => _states;

    /// <summary>The names or the list of sheets that were replaced, null for none.</summary>
    public WorkbookState? Names { get; }

    public MovedCells? Moved { get; }

    public SheetEdit? Sheets { get; }

    /// <summary>The <see cref="WorkbookEditor.State"/> that the workbook has when this was put back.</summary>
    public long State { get; set; }

    /// <summary>About the memory this takes.</summary>
    public long Bytes { get; }

    /// <summary>The cells whose formula or lack of one this holds: at most so many formulas are out of use once it is gone.</summary>
    public long Formulas { get; }

    /// <summary>Whether nothing was changed. Cells without anything in them that moved are a change: a picture can stand there.</summary>
    public bool IsEmpty => _states.Count == 0 && Names is null && Moved is null;
}
