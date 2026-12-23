namespace Raffica.Sheets.Model;

/// <summary>A text of the pool. <paramref name="RichXml"/> keeps the runs of a formatted text (what is inside its <c>si</c> or <c>is</c> element); <paramref name="SharedIndex"/> is its place in the shared strings of the file, -1 for a text that did not come from there.</summary>
public readonly record struct PooledText(string Text, string? RichXml, int SharedIndex);

/// <summary>
/// The texts of a workbook; a cell holds the id of one. Ids count up from 0 and never change, entries are never removed.
/// One thread writes; any number of threads read the entries below <see cref="Count"/> meanwhile.
/// </summary>
public sealed class StringPool
{
    // 2,048 entries of 24 bytes stay below the large object heap.
    private const int ChunkShift = 11;
    private const int ChunkSize = 1 << ChunkShift;

    // Plain texts only: a formatted text must never stand in for an unformatted one. Used by the writer alone.
    // Filled up to _indexed by the first Intern that needs it, so a reader that only adds shared texts pays nothing for it.
    private readonly Dictionary<string, int> _plain = new(StringComparer.Ordinal);
    private int _indexed;

    // A chunk stays where it is; only this list of chunks is replaced by a longer copy, so a reader with the older list reads the same entries.
    private PooledText[]?[] _chunks = new PooledText[]?[4];
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public PooledText this[int id]
    {
        get
        {
            // Reading the count first makes the chunk of every id below it visible.
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
            return _chunks[id >> ChunkShift]![id & (ChunkSize - 1)];
        }
    }

    /// <summary>The id of an unformatted text; an equal unformatted text of the file is reused.</summary>
    public int Intern(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        IndexPlainTexts();
        return _plain.TryGetValue(text, out var id) ? id : Add(new PooledText(text, null, -1));
    }

    /// <summary><see cref="Intern(string)"/> of characters in a buffer: a string is made only for a new text.</summary>
    internal int Intern(ReadOnlySpan<char> text)
    {
        IndexPlainTexts();
        return _plain.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(text, out var id) ? id : Add(new PooledText(text.ToString(), null, -1));
    }

    /// <summary>Adds an entry of the file's shared strings. Every call gives a new id, also for an equal text, because each entry keeps its own index.</summary>
    public int AddShared(int sharedIndex, string text, string? richXml)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sharedIndex);
        ArgumentNullException.ThrowIfNull(text);
        return Add(new PooledText(text, richXml, sharedIndex));
    }

    /// <summary>Adds a formatted text that stands in its cell and not in the shared strings. Every call gives a new id.</summary>
    internal int AddRich(string text, string richXml)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(richXml);
        return Add(new PooledText(text, richXml, -1));
    }

    /// <summary>Adds an unformatted text without looking for an equal one, for a reader that brings each of its texts once. The first <see cref="Intern(string)"/> pays for the index.</summary>
    internal int AddPlain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Add(new PooledText(text, null, -1));
    }

    private void IndexPlainTexts()
    {
        for (; _indexed < _count; _indexed++)
        {
            ref readonly var entry = ref _chunks[_indexed >> ChunkShift]![_indexed & (ChunkSize - 1)];
            if (entry.RichXml is null)
            {
                _plain.TryAdd(entry.Text, _indexed);
            }
        }
    }

    private int Add(in PooledText entry)
    {
        var id = _count;
        var chunk = id >> ChunkShift;
        if (chunk == _chunks.Length)
        {
            var longer = new PooledText[]?[_chunks.Length * 2];
            _chunks.CopyTo(longer, 0);
            _chunks = longer;
        }

        (_chunks[chunk] ??= new PooledText[ChunkSize])[id & (ChunkSize - 1)] = entry;
        Volatile.Write(ref _count, id + 1);
        return id;
    }
}
