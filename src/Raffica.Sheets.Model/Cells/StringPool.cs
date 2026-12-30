namespace Raffica.Sheets.Model;

/// <summary>A text of the pool. <paramref name="RichXml"/> keeps the runs of a formatted text (what is inside its <c>si</c> or <c>is</c> element); <paramref name="SharedIndex"/> is its place in the shared strings of the file, -1 for a text that did not come from there.</summary>
public readonly record struct PooledText(string Text, string? RichXml, int SharedIndex);

/// <summary>
/// The texts of a workbook; a cell holds the id of one. Ids count up from 0 and never change, entries are never removed.
/// The characters lie in large buffers, because one object for each of millions of texts costs more than the texts; a string is made when one is asked for.
/// One thread writes; any number of threads read the entries below <see cref="Count"/> meanwhile.
/// </summary>
public sealed class StringPool : ITextList
{
    /// <summary>So many texts asked for last keep their string at least (<see cref="TextOf"/>).</summary>
    public const int KeptTexts = 32_768;

    // 2,048 entries of 8 bytes, and their side arrays, stay below the large object heap.
    private const int ChunkShift = 11;
    private const int ChunkSize = 1 << ChunkShift;

    // So many new texts find room in the index, which would have to put every text into its place again otherwise.
    private const int IndexRoom = 65_536;

    private readonly TextArena _arena = new();
    private readonly RecentTexts _recent = new();

    // Plain texts only: a formatted text must never stand in for an unformatted one. Used by the writer alone.
    // IndexTexts fills it up to _indexed; what Intern adds is in it at once. So who only looks at a file pays nothing for the texts that a reader adds.
    private readonly TextIndex _plain = new();
    private int _indexed;

    // A chunk stays where it is; only this list of chunks is replaced by a longer copy, so a reader with the older list reads the same entries.
    private Chunk?[] _chunks = new Chunk?[4];
    private int _count;

    public int Count => Volatile.Read(ref _count);

    /// <summary>An entry with its text as a string, which is made unless it was asked for lately; to walk many texts, use <see cref="SpanOf"/>.</summary>
    public PooledText this[int id]
    {
        get
        {
            var chunk = ChunkOf(id);
            return new PooledText(TextOf(id), chunk.RichXmlAt(id & (ChunkSize - 1)), chunk.SharedIndexAt(id & (ChunkSize - 1)));
        }
    }

    /// <summary>
    /// The text of an entry. Whoever asks again gets the same instance as long as fewer than <see cref="KeptTexts"/> other texts were asked for since then, on any thread:
    /// caches of what was made of a text may compare by it. To read many texts once, use <see cref="SpanOf"/>.
    /// </summary>
    public string TextOf(int id)
    {
        var chunk = ChunkOf(id);
        return _recent.Find(id) ?? _recent.GetOrMake(id, _arena, chunk.Places[id & (ChunkSize - 1)]);
    }

    /// <summary>The characters of an entry. Nothing is allocated, and they never change.</summary>
    public ReadOnlySpan<char> SpanOf(int id) => _arena[ChunkOf(id).Places[id & (ChunkSize - 1)]];

    /// <summary>The runs of an entry (<see cref="PooledText.RichXml"/>), null for a plain text.</summary>
    public string? RichXmlOf(int id) => ChunkOf(id).RichXmlAt(id & (ChunkSize - 1));

    /// <summary><see cref="PooledText.SharedIndex"/> of an entry. As <see cref="SpanOf"/>, for any thread and without an allocation.</summary>
    internal int SharedIndexOf(int id) => ChunkOf(id).SharedIndexAt(id & (ChunkSize - 1));

    /// <summary>Whether <see cref="Intern(string)"/> knows every text; otherwise it can add one that is there already.</summary>
    public bool IsIndexed => _indexed == _count;

    /// <summary>
    /// Makes the texts known to <see cref="Intern(string)"/>, for a workbook that is edited, as it costs 10 to 22 bytes for each of them. When <paramref name="pause"/> gives true it
    /// stops and goes on there the next time; true at the end. For the writer.
    /// </summary>
    public bool IndexTexts(Func<bool> pause)
    {
        ArgumentNullException.ThrowIfNull(pause);
        while (!IsIndexed)
        {
            if (pause())
            {
                return false;
            }

            // At once for all, because each time the table grows every text in it is put into its place again.
            _plain.Reserve(_count + Math.Min(_count, IndexRoom));
            IndexPlainTexts(Math.Min(_count, _indexed + ChunkSize));
        }

        return true;
    }

    /// <summary>
    /// The id of an unformatted text: that of an equal one which came from here before or was reached by <see cref="IndexTexts"/>, else a new one. It never looks through
    /// the others, so equal texts can have different ids, as they can in a file: compare the texts and not the ids.
    /// </summary>
    public int Intern(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Intern(text.AsSpan());
    }

    /// <summary><see cref="Intern(string)"/> of characters in a buffer.</summary>
    internal int Intern(ReadOnlySpan<char> text)
    {
        var hash = TextIndex.HashOf(text);
        var id = _plain.Find(this, text, hash);
        if (id < 0)
        {
            id = Add(text, null, -1);
            _plain.Add(id, hash);
            _indexed += _indexed == id ? 1 : 0;
        }

        return id;
    }

    /// <summary>Adds an entry of the file's shared strings. Every call gives a new id, also for an equal text, because each entry keeps its own index.</summary>
    public int AddShared(int sharedIndex, string text, string? richXml)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sharedIndex);
        ArgumentNullException.ThrowIfNull(text);
        return Add(text, richXml, sharedIndex);
    }

    /// <summary>Adds a formatted text that stands in its cell and not in the shared strings. Every call gives a new id.</summary>
    internal int AddRich(string text, string richXml)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(richXml);
        return Add(text, richXml, -1);
    }

    /// <summary>Adds an unformatted text without looking for an equal one, for a reader that brings each of its texts once.</summary>
    internal int AddPlain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Add(text, null, -1);
    }

    /// <summary>
    /// <see cref="AddPlain(string)"/> of all texts of a set; gives the id of the first one, and the others follow in their order. The characters are taken over
    /// and not copied, so the set must not be used again.
    /// </summary>
    internal int AddPlain(TextSet texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var first = _count;
        var firstPage = _arena.TakeOver(texts.Arena);
        var id = first;
        foreach (var place in texts.Places)
        {
            ChunkFor(id).Places[id & (ChunkSize - 1)] = place with { Page = place.Page + firstPage };
            id++;
        }

        Volatile.Write(ref _count, id);
        return first;
    }

    private void IndexPlainTexts(int end)
    {
        for (; _indexed < end; _indexed++)
        {
            if (RichXmlOf(_indexed) is null)
            {
                var text = SpanOf(_indexed);
                var hash = TextIndex.HashOf(text);
                if (_plain.Find(this, text, hash) < 0)
                {
                    _plain.Add(_indexed, hash);
                }
            }
        }
    }

    private int Add(ReadOnlySpan<char> text, string? richXml, int sharedIndex)
    {
        var id = _count;
        var index = id & (ChunkSize - 1);
        var chunk = ChunkFor(id);
        chunk.Places[index] = _arena.Add(text);
        if (richXml is not null)
        {
            (chunk.RichXml ??= new string?[ChunkSize])[index] = richXml;
        }

        if (sharedIndex >= 0)
        {
            (chunk.SharedIndexes ??= new int[ChunkSize])[index] = ~sharedIndex;
        }

        // Everything the entry needs is written before the count that shows it.
        Volatile.Write(ref _count, id + 1);
        return id;
    }

    /// <summary>The chunk of an entry that is there.</summary>
    private Chunk ChunkOf(int id)
    {
        // Reading the count first makes the chunk and the characters of every id below it visible.
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
        return _chunks[id >> ChunkShift]!;
    }

    /// <summary>The chunk of an entry that is being written.</summary>
    private Chunk ChunkFor(int id)
    {
        var chunk = id >> ChunkShift;
        if (chunk == _chunks.Length)
        {
            var longer = new Chunk?[_chunks.Length * 2];
            _chunks.CopyTo(longer, 0);
            _chunks = longer;
        }

        return _chunks[chunk] ??= new Chunk();
    }

    /// <summary>Entries of the pool. The side arrays exist only once an entry needs them, so most files pay nothing for them.</summary>
    private sealed class Chunk
    {
        public readonly TextPlace[] Places = new TextPlace[ChunkSize];
        public string?[]? RichXml;

        /// <summary>The complement of <see cref="PooledText.SharedIndex"/>, so that 0 is none.</summary>
        public int[]? SharedIndexes;

        public string? RichXmlAt(int index) => RichXml?[index];

        public int SharedIndexAt(int index) => ~(SharedIndexes?[index] ?? 0);
    }
}
