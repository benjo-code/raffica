using Raffica.Write.Documents;

namespace Raffica.Write.Panes;

/// <summary>
/// The panes of the right slot of one window: for each <see cref="RightPane"/> how its title reads and how its pane is made for a tab, and the panes made so far, one per pane kind and tab. A pane is made
/// when it is first asked for (<see cref="PaneOf"/>) and kept until the tab closes (<see cref="Forget"/>); a new pane is one <see cref="Register"/> call. A <see cref="RightPane"/> that is not registered does not exist
/// (<see cref="RightPane.Comments"/> until milestone 4.6b registers it). UI thread only.
/// </summary>
internal sealed class RightPaneRegistry
{
    private readonly Dictionary<RightPane, Slot> _slots = [];

    /// <summary>Registers a pane: its title (read when asked, so a language change shows) and how to make it for a tab. A kind is registered once.</summary>
    internal void Register<TPane>(RightPane kind, Func<string> title, Func<WriteTab, TPane> make)
        where TPane : class, IRightSlotPane
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(make);
        if (kind == RightPane.None)
        {
            throw new ArgumentException("The closed slot has no pane.", nameof(kind));
        }

        _slots.Add(kind, new Slot(title, tab => make(tab)));
    }

    /// <summary>Whether the choice can be made: the closed slot always, a pane only when it is registered.</summary>
    internal bool Exists(RightPane kind) => kind == RightPane.None || _slots.ContainsKey(kind);

    /// <summary>The title of a registered pane, null for the closed slot and for a pane that does not exist.</summary>
    internal string? TitleOf(RightPane kind) => _slots.TryGetValue(kind, out var slot) ? slot.Title() : null;

    /// <summary>The pane of a tab, made now when this is the first ask. Throws <see cref="NotSupportedException"/> for the closed slot and for a pane that is not registered, before anything is made.</summary>
    internal IRightSlotPane PaneOf(RightPane kind, WriteTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!_slots.TryGetValue(kind, out var slot))
        {
            throw new NotSupportedException("This pane does not exist yet.");
        }

        if (!slot.Panes.TryGetValue(tab, out var pane))
        {
            pane = slot.Make(tab);
            slot.Panes[tab] = pane;
        }

        return pane;
    }

    /// <summary>The pane of a tab if it was made, else null (it never makes one).</summary>
    internal IRightSlotPane? Find(RightPane kind, WriteTab tab) => _slots.TryGetValue(kind, out var slot) ? slot.Panes.GetValueOrDefault(tab) : null;

    /// <summary>The pane of a tab as its own type if it was made, else null.</summary>
    internal TPane? Find<TPane>(RightPane kind, WriteTab tab)
        where TPane : class, IRightSlotPane => Find(kind, tab) as TPane;

    /// <summary>A tab closed: every pane of it goes with it.</summary>
    internal void Forget(WriteTab tab)
    {
        foreach (var slot in _slots.Values)
        {
            if (slot.Panes.Remove(tab, out var pane))
            {
                pane.Dispose();
            }
        }
    }

    private sealed class Slot(Func<string> title, Func<WriteTab, IRightSlotPane> make)
    {
        public Func<string> Title { get; } = title;

        public Func<WriteTab, IRightSlotPane> Make { get; } = make;

        public Dictionary<WriteTab, IRightSlotPane> Panes { get; } = [];
    }
}
