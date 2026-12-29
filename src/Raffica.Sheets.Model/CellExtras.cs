using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Raffica.Sheets.Model;

/// <summary>The extras of a sheet's cells, tracked like a <see cref="TrackedList{T}"/>.</summary>
internal sealed class CellExtras(IChangeOwner owner) : IDictionary<CellRef, CellExtra>
{
    private Dictionary<CellRef, CellExtra> _items = [];

    // Whether another sheet has the same dictionary, see ShareWith.
    private bool _isShared;

    /// <summary>Notes what a change replaces, during an edit.</summary>
    public SheetState? Capture { get; set; }

    /// <summary>The same cells for reading only.</summary>
    public IReadOnlyDictionary<CellRef, CellExtra> Items => _items;

    public int Count => _items.Count;

    public bool IsReadOnly => false;

    public ICollection<CellRef> Keys => _items.Keys;

    public ICollection<CellExtra> Values => _items.Values;

    public CellExtra this[CellRef key]
    {
        get => _items[key];
        set
        {
            Check(key, value);
            if (!_items.TryGetValue(key, out var old) || old != value)
            {
                Capture?.KeepExtra(key, old);
                Writable()[key] = value;
                owner.RaiseChanged();
            }
        }
    }

    /// <summary>Gives the extras to a sheet that has none. Both have the same dictionary until one of them writes, which makes a copy for itself.</summary>
    public void ShareWith(CellExtras other) => (other._items, other._isShared, _isShared) = (_items, true, true);

    /// <summary>Sets an extra for a reader, null removes it: no revision, and allowed while the sheet is not loaded.</summary>
    public void Fill(CellRef key, CellExtra? value)
    {
        Capture?.KeepExtra(key, _items.GetValueOrDefault(key));
        if (value is null)
        {
            Writable().Remove(key);
        }
        else
        {
            Writable()[key] = value;
        }
    }

    /// <summary>Removes what belongs to the value of a cell (metadata indices, a type or value the model has no form for) without raising the revision; the caller raises it.</summary>
    public bool DropValue(CellRef key)
    {
        if (!_items.TryGetValue(key, out var old))
        {
            return false;
        }

        var kept = old with { CellMetadata = null, ValueMetadata = null, RawType = null, RawValue = null };
        if (kept == old)
        {
            return false;
        }

        Capture?.KeepExtra(key, old);
        if (kept.Phonetic || kept.ChildXml is not null)
        {
            Writable()[key] = kept;
        }
        else
        {
            Writable().Remove(key);
        }

        return true;
    }

    /// <summary>
    /// Removes what belongs to the value a formula had (a type or value the model has no form for, the value metadata) without raising the revision. The cell metadata
    /// stays: it belongs to the formula.
    /// </summary>
    public void DropResult(CellRef key)
    {
        if (!_items.TryGetValue(key, out var old))
        {
            return;
        }

        var kept = old with { ValueMetadata = null, RawType = null, RawValue = null };
        if (kept == old)
        {
            return;
        }

        Capture?.KeepExtra(key, old);
        if (kept.CellMetadata is not null || kept.Phonetic || kept.ChildXml is not null)
        {
            Writable()[key] = kept;
        }
        else
        {
            Writable().Remove(key);
        }
    }

    public void Add(CellRef key, CellExtra value)
    {
        Check(key, value);
        Writable().Add(key, value);
        Capture?.KeepExtra(key, null);
        owner.RaiseChanged();
    }

    public bool Remove(CellRef key)
    {
        owner.CheckCanChange();
        if (!_items.TryGetValue(key, out var old))
        {
            return false;
        }

        Writable().Remove(key);
        Capture?.KeepExtra(key, old);
        owner.RaiseChanged();
        return true;
    }

    public void Clear()
    {
        owner.CheckCanChange();
        if (_items.Count > 0)
        {
            foreach (var (key, value) in _items)
            {
                Capture?.KeepExtra(key, value);
            }

            Writable().Clear();
            owner.RaiseChanged();
        }
    }

    public bool ContainsKey(CellRef key) => _items.ContainsKey(key);

    public bool TryGetValue(CellRef key, [MaybeNullWhen(false)] out CellExtra value) => _items.TryGetValue(key, out value);

    public IEnumerator<KeyValuePair<CellRef, CellExtra>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    void ICollection<KeyValuePair<CellRef, CellExtra>>.Add(KeyValuePair<CellRef, CellExtra> item) => Add(item.Key, item.Value);

    bool ICollection<KeyValuePair<CellRef, CellExtra>>.Contains(KeyValuePair<CellRef, CellExtra> item) => _items.Contains(item);

    void ICollection<KeyValuePair<CellRef, CellExtra>>.CopyTo(KeyValuePair<CellRef, CellExtra>[] array, int arrayIndex) =>
        ((ICollection<KeyValuePair<CellRef, CellExtra>>)_items).CopyTo(array, arrayIndex);

    bool ICollection<KeyValuePair<CellRef, CellExtra>>.Remove(KeyValuePair<CellRef, CellExtra> item)
    {
        owner.CheckCanChange();
        return _items.Contains(item) && Remove(item.Key);
    }

    private Dictionary<CellRef, CellExtra> Writable()
    {
        if (_isShared)
        {
            (_items, _isShared) = (new Dictionary<CellRef, CellExtra>(_items), false);
        }

        return _items;
    }

    private void Check(CellRef key, CellExtra value)
    {
        owner.CheckCanChange();
        CellGrid.CheckCell(key.Row, key.Col);
        ArgumentNullException.ThrowIfNull(value);
    }
}
