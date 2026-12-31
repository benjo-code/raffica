using System.Collections.Specialized;
using Raffica.Core.Saving;
using Raffica.Core.Viewing;

namespace Raffica.Sheets.Documents;

/// <summary>The open files of a window over Core's <see cref="TabList{T}"/>. UI thread only.</summary>
internal sealed class SheetsWorkspace : IDisposable
{
    private readonly TabList<SheetsTab> _tabs = [];
    private readonly CancellationTokenSource _closed = new();

    public SheetsWorkspace()
    {
        Closed = _closed.Token;
        _tabs.ActiveChanged += () => ActiveChanged?.Invoke();
        _tabs.CollectionChanged += (_, e) => TabsChanged?.Invoke(e);
    }

    /// <summary>Raised after a tab was added, removed or moved; <see cref="Active"/> is already the new one.</summary>
    public event Action<NotifyCollectionChangedEventArgs>? TabsChanged;

    public event Action? ActiveChanged;

    /// <summary>Raised when a tab was chosen through <see cref="Select"/>, also when it was the active one already: the window leaves Start for it.</summary>
    public event Action? Selected;

    /// <summary>Cancelled once the window is gone.</summary>
    public CancellationToken Closed { get; }

    public IReadOnlyList<SheetsTab> Tabs => _tabs;

    public SheetsTab? Active => _tabs.Active;

    /// <summary>The tab of a file by the spelling of its path, or null.</summary>
    /// <param name="fullPath">A full path.</param>
    public SheetsTab? Find(string fullPath) => _tabs.FirstOrDefault(t => t.Path is { } path && PathRules.AreEqual(path, fullPath));

    /// <summary>Adds a tab next to the active one and makes it the active one. False, and nothing added, after <see cref="Dispose"/>.</summary>
    public bool TryAdd(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (Closed.IsCancellationRequested)
        {
            return false;
        }

        _tabs.Add(tab);
        return true;
    }

    public void Select(SheetsTab tab)
    {
        if (_tabs.Activate(tab))
        {
            Selected?.Invoke();
        }
    }

    /// <summary>Selects the tab on the right of the active one, or on its left; behind the last comes the first.</summary>
    public void SelectNeighbor(bool previous)
    {
        if (previous)
        {
            _tabs.ActivatePrevious();
        }
        else
        {
            _tabs.ActivateNext();
        }
    }

    /// <summary>Moves a tab to the index it has afterwards, limited to the list.</summary>
    public void Move(SheetsTab tab, int index) => _tabs.Move(tab, index);

    /// <summary>Removes a tab and ends its read.</summary>
    public void Close(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_tabs.Contains(tab))
        {
            _tabs.Close(tab);
            tab.Dispose();
        }
    }

    /// <summary>The window is gone: ends every open and the read of every tab, and refuses each tab that comes later.</summary>
    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
        foreach (var tab in _tabs)
        {
            tab.Dispose();
        }
    }
}
