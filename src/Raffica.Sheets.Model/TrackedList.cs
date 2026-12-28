using System.Collections.ObjectModel;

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

/// <summary>A list of a sheet, the workbook or the style table. Every change raises the revision of its owner and is refused while the owner cannot be changed.</summary>
public sealed class TrackedList<T> : Collection<T>
{
    private readonly IChangeOwner _owner;

    internal TrackedList(IChangeOwner owner) => _owner = owner;

    /// <summary>Adds an item for a reader: no check, no revision.</summary>
    internal void Fill(T item) => Items.Add(item);

    /// <summary>Replaces all items for a save that brings the list into the form of the file: no check, no revision.</summary>
    internal void Refill(IReadOnlyList<T> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }
    }

    protected override void InsertItem(int index, T item)
    {
        _owner.CheckCanChange();
        base.InsertItem(index, item);
        _owner.RaiseChanged();
    }

    protected override void SetItem(int index, T item)
    {
        _owner.CheckCanChange();
        base.SetItem(index, item);
        _owner.RaiseChanged();
    }

    protected override void RemoveItem(int index)
    {
        _owner.CheckCanChange();
        base.RemoveItem(index);
        _owner.RaiseChanged();
    }

    protected override void ClearItems()
    {
        _owner.CheckCanChange();
        if (Count > 0)
        {
            base.ClearItems();
            _owner.RaiseChanged();
        }
    }
}
