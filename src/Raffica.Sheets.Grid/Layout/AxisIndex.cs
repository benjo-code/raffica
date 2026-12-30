namespace Raffica.Sheets.Grid;

/// <summary>
/// The places of the rows or columns of a sheet: every item has the default size except the ones named, so a million rows cost only what differs.
/// Immutable.
/// </summary>
public sealed class AxisIndex
{
    private readonly double _default;

    // Of an axis that was made shorter, or is to grow, there can be items behind its end.
    private readonly int[] _indices;
    private readonly double[] _sizes;

    // _before[k] is what the first k exceptions take together.
    private readonly double[] _before;

    /// <summary>The <paramref name="exceptions"/> are in ascending order of their index, each inside the axis and once.</summary>
    public AxisIndex(int count, double defaultSize, IReadOnlyList<(int Index, double Size)> exceptions)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        CheckSize(defaultSize, nameof(defaultSize));
        ArgumentNullException.ThrowIfNull(exceptions);
        Count = count;
        _default = defaultSize;
        _indices = new int[exceptions.Count];
        _sizes = new double[exceptions.Count];
        _before = new double[exceptions.Count + 1];
        for (var k = 0; k < exceptions.Count; k++)
        {
            var (index, size) = exceptions[k];
            if (index >= count || index <= (k == 0 ? -1 : _indices[k - 1]))
            {
                throw new ArgumentException("The exceptions must be in ascending order inside the axis.", nameof(exceptions));
            }

            CheckSize(size, nameof(exceptions));
            (_indices[k], _sizes[k]) = (index, size);
            _before[k + 1] = _before[k] + size;
        }

        Total = Offset(count);
    }

    private AxisIndex(int count, AxisIndex other)
    {
        (Count, _default, _indices, _sizes, _before) = (count, other._default, other._indices, other._sizes, other._before);
        Total = Offset(count);
    }

    public int Count { get; }

    public double Total { get; }

    /// <summary>The same sizes for another number of items. Nothing is copied, so it costs the same however many differ. The items behind the end are the caller's to know.</summary>
    internal AxisIndex WithCount(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return count == Count ? this : new AxisIndex(count, this);
    }

    /// <summary>Where an item starts; <see cref="Count"/> gives <see cref="Total"/>.</summary>
    public double Offset(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)index, (uint)Count, nameof(index));
        var found = Array.BinarySearch(_indices, index);
        var before = found >= 0 ? found : ~found;

        // Counted and not added up item by item, so that items without a size stand at exactly the same place.
        return ((index - before) * _default) + _before[before];
    }

    public double Size(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count, nameof(index));
        var found = Array.BinarySearch(_indices, index);
        return found >= 0 ? _sizes[found] : _default;
    }

    /// <summary>
    /// The item at a place, never one without a size: in front of the axis the first visible one, behind it the last one. -1 when no item has a size.
    /// </summary>
    public int IndexAt(double offset)
    {
        if (Total <= 0)
        {
            return -1;
        }

        var (low, high) = (0, Count - 1);
        if (offset >= Total)
        {
            // The first item that ends where the axis ends is the last one with a size.
            while (low < high)
            {
                var middle = low + ((high - low) / 2);
                if (Offset(middle + 1) >= Total)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            return low;
        }

        // The last item that starts at or before the place; an item without a size starts where the next one does, so it is never the last.
        var at = offset > 0 ? offset : 0;
        while (low < high)
        {
            var middle = low + ((high - low + 1) / 2);
            if (Offset(middle) <= at)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>The stretches of items with a size, in order. They cost what differs from the default and not the length of the axis.</summary>
    public IEnumerable<(int First, int Last)> Shown()
    {
        var first = -1;
        for (int k = 0, index = 0; index < Count; k++)
        {
            // The items up to the next exception have the default size.
            var next = k < _indices.Length ? Math.Min(_indices[k], Count) : Count;
            if (_default > 0 && first < 0 && index < next)
            {
                first = index;
            }
            else if (_default <= 0 && first >= 0 && index < next)
            {
                yield return (first, index - 1);
                first = -1;
            }

            if (next < Count)
            {
                if (_sizes[k] > 0)
                {
                    first = first < 0 ? next : first;
                }
                else if (first >= 0)
                {
                    yield return (first, next - 1);
                    first = -1;
                }
            }

            index = next + 1;
        }

        if (first >= 0)
        {
            yield return (first, Count - 1);
        }
    }

    private static void CheckSize(double size, string name)
    {
        if (!double.IsFinite(size) || size < 0)
        {
            throw new ArgumentOutOfRangeException(name, "A size is a number of zero or more.");
        }
    }
}
