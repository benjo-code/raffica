using System.Diagnostics.CodeAnalysis;

namespace Raffica.Sheets.Grid;

/// <summary>
/// Keeps what the last frames used, in two generations: when the younger one is full the older one is dropped, and what is used again moves to the younger
/// one. So nothing that a frame needs is lost while it needs no more than <see cref="Limit"/> entries.
/// </summary>
internal sealed class FrameCache<TKey, TValue>(IEqualityComparer<TKey> comparer)
    where TKey : notnull
{
    /// <summary>What a view needs besides one entry for each cell: headers, and texts that need more than one.</summary>
    private const int Spare = 8_192;
    private const int MaxEntries = 131_072;

    private Dictionary<TKey, TValue> _current = new(comparer);
    private Dictionary<TKey, TValue> _previous = new(comparer);

    public int Limit { get; set; } = Spare;

    /// <summary>The entries to keep for a view with so many cells: enough that the next frame of the same view finds them all.</summary>
    public static int LimitFor(int cells) => (int)Math.Min(MaxEntries, Spare + (long)cells);

    public bool TryGet(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (_current.TryGetValue(key, out value))
        {
            return true;
        }

        if (!_previous.TryGetValue(key, out value))
        {
            return false;
        }

        Add(key, value);
        return true;
    }

    public void Add(TKey key, TValue value)
    {
        if (_current.Count >= Limit)
        {
            (_previous, _current) = (_current, _previous);
            _current.Clear();
        }

        _current[key] = value;
    }

    public void Clear()
    {
        _current.Clear();
        _previous.Clear();
    }
}
