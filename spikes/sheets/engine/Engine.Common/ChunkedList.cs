using System.Collections;

namespace Engine.Common;

/// <summary>An append-only list in chunks of 65,536, so 17 million cells never need one huge array or a copy when it grows.</summary>
public sealed class ChunkedList<T> : IReadOnlyList<T>
{
    const int Shift = 16, Size = 1 << Shift, Mask = Size - 1;
    readonly List<T[]> _chunks = [];
    int _count;

    public int Count => _count;

    public void Add(in T item)
    {
        int c = _count >> Shift;
        if (c == _chunks.Count) _chunks.Add(new T[Size]);
        _chunks[c][_count & Mask] = item;
        _count++;
    }

    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(index));
            return _chunks[index >> Shift][index & Mask];
        }
    }

    public IEnumerator<T> GetEnumerator()
    {
        for (int i = 0; i < _count; i++) yield return _chunks[i >> Shift][i & Mask];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
