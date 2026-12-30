using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>A text that was entered and that no scene shows yet.</summary>
/// <param name="Ranges">Where it goes to.</param>
internal sealed record PendingEntry(int Sheet, IReadOnlyList<CellRange> Ranges, string Text);

/// <summary>The entries that the worker has not made yet, in their order. The cells show them already. It belongs to the UI thread.</summary>
internal sealed class PendingEntries
{
    private readonly List<PendingEntry> _entries = [];

    /// <summary>There is another entry, or one less.</summary>
    public event Action? Changed;

    public bool IsEmpty => _entries.Count == 0;

    public IReadOnlyList<PendingEntry> Entries => _entries;

    public PendingEntry Add(int sheet, IReadOnlyList<CellRange> ranges, string text)
    {
        var entry = new PendingEntry(sheet, ranges, text);
        _entries.Add(entry);
        Changed?.Invoke();
        return entry;
    }

    /// <summary>A scene shows this entry, or it was refused.</summary>
    public void Remove(PendingEntry entry)
    {
        var at = _entries.FindIndex(each => ReferenceEquals(each, entry));
        if (at >= 0)
        {
            _entries.RemoveAt(at);
            Changed?.Invoke();
        }
    }

    public void Clear()
    {
        if (_entries.Count > 0)
        {
            _entries.Clear();
            Changed?.Invoke();
        }
    }

    /// <summary>What was typed into a cell last, null when nothing is on its way there.</summary>
    public string? TextAt(int sheet, CellRef cell) => _entries.FindLast(each => each.Sheet == sheet && each.Ranges.Any(range => range.Contains(cell)))?.Text;
}
