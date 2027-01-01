using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>A text that was entered, or what a command does, and that no scene shows yet.</summary>
/// <param name="Ranges">Where the text goes to; for a command the cells that it empties, which show nothing already.</param>
internal sealed record PendingEntry(SheetId Sheet, IReadOnlyList<CellRange> Ranges, string Text)
{
    /// <summary>Whether nobody typed it: when it is refused there is nothing to be put right.</summary>
    public bool IsCommand { get; init; }

    /// <summary>Whether it was not even tried, because something before it was refused. It belongs to the worker.</summary>
    public bool IsSkipped { get; set; }

    /// <summary>Whether it is in the workbook. It belongs to the worker.</summary>
    public bool IsMade { get; set; }

    /// <summary>Whether an undo was sent behind it that takes it back.</summary>
    public bool IsTaken { get; set; }
}

/// <summary>The entries that the worker has not made yet, in their order. The cells show them already. It belongs to the UI thread.</summary>
internal sealed class PendingEntries
{
    private readonly List<PendingEntry> _entries = [];

    /// <summary>There is another entry, or one less.</summary>
    public event Action? Changed;

    public bool IsEmpty => _entries.Count == 0;

    public IReadOnlyList<PendingEntry> Entries => _entries;

    public PendingEntry Add(SheetId sheet, IReadOnlyList<CellRange> ranges, string text, bool isCommand = false)
    {
        var entry = new PendingEntry(sheet, ranges, text) { IsCommand = isCommand };
        _entries.Add(entry);
        Changed?.Invoke();
        return entry;
    }

    /// <summary>The last entry that no undo takes back yet: the next one does. Null when there is none.</summary>
    public PendingEntry? TakeLast()
    {
        var entry = _entries.FindLast(static each => !each.IsTaken);
        _ = entry?.IsTaken = true;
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
    public string? TextAt(SheetId sheet, CellRef cell) => _entries.FindLast(each => each.Sheet == sheet && each.Ranges.Any(range => range.Contains(cell)))?.Text;
}
