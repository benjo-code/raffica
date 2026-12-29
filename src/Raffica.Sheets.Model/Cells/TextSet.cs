using System.Runtime.InteropServices;

namespace Raffica.Sheets.Model;

/// <summary>Texts by their id, for a <see cref="TextIndex"/> to compare with.</summary>
internal interface ITextList
{
    ReadOnlySpan<char> SpanOf(int id);
}

/// <summary>Different texts with ids that count up from 0, for one thread that collects them and then gives them to a <see cref="StringPool"/>.</summary>
internal sealed class TextSet : ITextList
{
    private readonly TextIndex _index = new();
    private readonly List<TextPlace> _places = [];

    public int Count => _places.Count;

    public TextArena Arena { get; } = new();

    public ReadOnlySpan<TextPlace> Places => CollectionsMarshal.AsSpan(_places);

    public ReadOnlySpan<char> this[int id] => Arena[_places[id]];

    /// <summary>The id of a text, a new one for a text that is not there yet.</summary>
    public int Add(ReadOnlySpan<char> text)
    {
        var hash = TextIndex.HashOf(text);
        var id = _index.Find(this, text, hash);
        if (id < 0)
        {
            id = _places.Count;
            _places.Add(Arena.Add(text));
            _index.Add(id, hash);
        }

        return id;
    }

    ReadOnlySpan<char> ITextList.SpanOf(int id) => this[id];
}

/// <summary>Finds the id of a text without holding the text: an open-addressing table of hash and id. For the thread that writes the texts.</summary>
internal sealed class TextIndex
{
    // The length is a power of two. A slot without an entry ends a search, so some must stay free.
    private Slot[] _slots = new Slot[16];
    private int _count;

    /// <summary>The hash of a text. It has another seed in each process, so no file can be made to give equal ones.</summary>
    public static int HashOf(ReadOnlySpan<char> text) => string.GetHashCode(text);

    /// <summary>The id of an equal text, -1 for none.</summary>
    public int Find(ITextList texts, ReadOnlySpan<char> text, int hash)
    {
        var mask = _slots.Length - 1;
        for (var i = hash & mask; _slots[i].Entry != 0; i = (i + 1) & mask)
        {
            if (_slots[i].Hash == hash && texts.SpanOf(_slots[i].Entry - 1).SequenceEqual(text))
            {
                return _slots[i].Entry - 1;
            }
        }

        return -1;
    }

    /// <summary>Adds a text that <see cref="Find"/> did not find.</summary>
    public void Add(int id, int hash)
    {
        Reserve(_count + 1);
        Put(new Slot(hash, id + 1));
        _count++;
    }

    /// <summary>Makes room for so many texts, those that are there included.</summary>
    public void Reserve(int count)
    {
        var length = _slots.Length;
        while (count > length / 4 * 3)
        {
            length *= 2;
        }

        if (length == _slots.Length)
        {
            return;
        }

        var old = _slots;
        _slots = new Slot[length];
        foreach (var slot in old)
        {
            if (slot.Entry != 0)
            {
                Put(slot);
            }
        }
    }

    private void Put(Slot slot)
    {
        var mask = _slots.Length - 1;
        var i = slot.Hash & mask;
        while (_slots[i].Entry != 0)
        {
            i = (i + 1) & mask;
        }

        _slots[i] = slot;
    }

    /// <summary><paramref name="Entry"/> is the id plus 1; 0 is a free slot.</summary>
    private readonly record struct Slot(int Hash, int Entry);
}
