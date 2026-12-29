using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;

namespace Raffica.Sheets.Model;

/// <summary>What a tracked part belongs to: a sheet, the workbook or the style table.</summary>
internal interface IChangeOwner
{
    /// <summary>Throws <see cref="InvalidOperationException"/> when the owner cannot be changed now.</summary>
    void CheckCanChange();

    /// <summary>Raises the revision of the owner.</summary>
    void RaiseChanged();
}

/// <summary>The owner of a list that formulas can read, see <see cref="Workbook.ChangedInputs"/>.</summary>
internal sealed class InputOwner(IChangeOwner owner, Workbook workbook) : IChangeOwner
{
    public void CheckCanChange() => owner.CheckCanChange();

    public void RaiseChanged()
    {
        owner.RaiseChanged();
        workbook.ChangedInputs = true;
    }
}

/// <summary>A list that notes its items during an edit, see <see cref="Worksheet.Capture"/>.</summary>
internal interface ICapturedList
{
    void Capture();

    /// <summary>The former items when they are others now.</summary>
    ListState? EndCapture();
}

/// <summary>A list of a sheet, the workbook or the style table. Every change raises the revision of its owner and is refused while the owner cannot be changed.</summary>
public sealed class TrackedList<T> : Collection<T>, ICapturedList
{
    private readonly IChangeOwner _owner;
    private bool _isCaptured;
    private T[]? _former;
    private IReadOnlyList<T>? _snapshot;

    internal TrackedList(IChangeOwner owner) => _owner = owner;

    /// <summary>
    /// The items as they are now, for other threads too: a list that never changes. As long as nothing was changed it is the same object, so who has it can tell.
    /// </summary>
    public IReadOnlyList<T> Snapshot() => _snapshot ??= Array.AsReadOnly<T>([.. Items]);

    /// <summary>Adds an item for a reader: no check, no revision.</summary>
    internal void Fill(T item)
    {
        _snapshot = null;
        Items.Add(item);
    }

    /// <summary>Takes over the items of another list for a frozen workbook: no check, no revision. The items themselves never change.</summary>
    internal void FillFrom(TrackedList<T> other)
    {
        _snapshot = null;
        ((List<T>)Items).AddRange(other.Items);
    }

    /// <summary>Replaces all items for a save that brings the list into the form of the file: no check, no revision.</summary>
    internal void Refill(IReadOnlyList<T> items)
    {
        _snapshot = null;
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }
    }

    /// <summary>Replaces all items as one change.</summary>
    internal void Replace(IReadOnlyList<T> items)
    {
        _owner.CheckCanChange();
        KeepFormer();
        Refill([.. items]);
        _owner.RaiseChanged();
    }

    void ICapturedList.Capture() => (_isCaptured, _former) = (true, null);

    ListState? ICapturedList.EndCapture()
    {
        var former = _former;
        (_isCaptured, _former) = (false, null);
        return former is null || former.SequenceEqual(this) ? null : new State(this, former);
    }

    protected override void InsertItem(int index, T item)
    {
        _owner.CheckCanChange();
        KeepFormer();
        base.InsertItem(index, item);
        _owner.RaiseChanged();
    }

    protected override void SetItem(int index, T item)
    {
        _owner.CheckCanChange();
        KeepFormer();
        base.SetItem(index, item);
        _owner.RaiseChanged();
    }

    protected override void RemoveItem(int index)
    {
        _owner.CheckCanChange();
        KeepFormer();
        base.RemoveItem(index);
        _owner.RaiseChanged();
    }

    protected override void ClearItems()
    {
        _owner.CheckCanChange();
        if (Count > 0)
        {
            KeepFormer();
            base.ClearItems();
            _owner.RaiseChanged();
        }
    }

    // In front of every change of an item.
    private void KeepFormer()
    {
        _snapshot = null;
        _former ??= _isCaptured ? [.. this] : null;
    }

    private sealed class State : ListState
    {
        private readonly TrackedList<T> _list;
        private readonly T[] _items;

        public State(TrackedList<T> list, T[] items)
        {
            (_list, _items) = (list, items);

            // An item that is in the list still takes no memory of its own.
            var kept = new HashSet<object>(typeof(T).IsValueType ? [] : list.Cast<object>(), ReferenceEqualityComparer.Instance);
            Bytes = 64 + ((long)Unsafe.SizeOf<T>() * items.Length) + (typeof(T).IsValueType ? 0 : items.Where(item => !kept.Contains(item!)).Sum(item => SheetState.SizeOf(item)));
        }

        public override object Items => _items;

        public override bool IsReadByFormulas => _list._owner is InputOwner;

        public override void Restore() => _list.Replace(_items);

        public override void Revert() => _list.Refill(_items);
    }
}
