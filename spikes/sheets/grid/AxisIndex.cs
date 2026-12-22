namespace GridSpike;

/// <summary>
/// The positions along one axis (rows or columns, in DIPs): the offset where item <c>i</c> starts and the item at an offset.
/// An axis where every item has the default size needs no array (offset = i × size). With custom sizes it keeps prefix sums
/// (<c>prefix[i]</c> = start of item i, <c>prefix[Count]</c> = total), so <see cref="IndexAt"/> is a binary search and a million
/// rows cost 8 MB once. Immutable: a sort, a filter or a height change builds a new one.
/// </summary>
public sealed class AxisIndex
{
    readonly double[]? _prefix;
    readonly double _size;

    public int Count { get; }

    public double Total => _prefix is null ? Count * _size : _prefix[Count];

    AxisIndex(int count, double size, double[]? prefix)
    {
        Count = count;
        _size = size;
        _prefix = prefix;
    }

    /// <summary>Every item has <paramref name="size"/>.</summary>
    public static AxisIndex Uniform(int count, double size) => new(count, size, null);

    /// <summary>Item i has <paramref name="sizeOf"/>(i). Use <see cref="Uniform"/> when every size is the same.</summary>
    public static AxisIndex Build(int count, Func<int, double> sizeOf)
    {
        var p = new double[count + 1];
        double acc = 0;
        for (int i = 0; i < count; i++) { p[i] = acc; acc += sizeOf(i); }
        p[count] = acc;
        return new AxisIndex(count, 0, p);
    }

    /// <summary>
    /// Items in display order <paramref name="order"/> (display index to source index; null = identity), each with the default size
    /// unless <paramref name="custom"/> names a size for its source index. Without custom sizes the axis is uniform.
    /// </summary>
    public static AxisIndex FromSource(int count, double defaultSize, IReadOnlyDictionary<int, double>? custom, Func<int, int>? sourceOf = null)
    {
        if (custom is null || custom.Count == 0) return Uniform(count, defaultSize);
        return Build(count, i => custom.TryGetValue(sourceOf is null ? i : sourceOf(i), out var s) ? s : defaultSize);
    }

    /// <summary>Where item <paramref name="i"/> starts (i = Count gives the total).</summary>
    public double Offset(int i) => _prefix is null ? i * _size : _prefix[i];

    public double Size(int i) => _prefix is null ? _size : _prefix[i + 1] - _prefix[i];

    /// <summary>The item that covers <paramref name="offset"/>: the largest i with Offset(i) ≤ offset, clamped to [0, Count - 1]; -1 for an empty axis.</summary>
    public int IndexAt(double offset)
    {
        if (Count == 0) return -1;
        if (offset <= 0) return 0;
        if (_prefix is null)
        {
            int k = (int)Math.Floor(offset / _size);
            return Math.Min(k, Count - 1);
        }
        if (offset >= _prefix[Count]) return Count - 1;
        int lo = 0, hi = Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (_prefix[mid] <= offset) lo = mid; else hi = mid - 1;
        }
        return lo;
    }
}
