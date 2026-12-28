using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.History;

/// <summary>What one edit has replaced, in every sheet it changed, and the ranges the user edited.</summary>
internal sealed class EditStep
{
    private readonly List<SheetState> _states;

    /// <param name="changed">The ranges the user edited.</param>
    /// <param name="states">The states of the sheets, shrunk.</param>
    public EditStep(IReadOnlyList<(int Sheet, CellRange Range)> changed, IEnumerable<SheetState> states)
    {
        Changed = changed;
        _states = [.. states.Where(state => !state.IsEmpty)];
        Bytes = 128 + (changed.Count * 24L) + _states.Sum(state => state.Bytes);
    }

    public IReadOnlyList<(int Sheet, CellRange Range)> Changed { get; }

    public IReadOnlyList<SheetState> States => _states;

    /// <summary>About the memory this takes.</summary>
    public long Bytes { get; }

    /// <summary>Whether nothing was changed.</summary>
    public bool IsEmpty => _states.Count == 0;
}
