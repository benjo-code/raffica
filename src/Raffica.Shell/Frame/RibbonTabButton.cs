using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// An index tab of the tab row (B1 spec 5, item 3): a command tab of the ribbon, or the File tab. Its control theme (<c>Ribbon.axaml</c>) draws the
/// shared clipped outline (<see cref="IndexTabShape"/>) as a fill, an edge and the 2 px accent line along the top, and the name in the index face.
/// For assistive technology a command tab is a tab item with the selection item pattern that says whether it is the active tab; the File tab
/// (<see cref="Tab"/> null) is a plain button that is never active.
/// </summary>
internal sealed class RibbonTabButton : Button
{
    private readonly Action _select;

    public RibbonTabButton(string name, RibbonTabDefinition? tab, Action select)
    {
        Content = name;
        Tag = tab;
        _select = select;
        Classes.Add(tab is null ? "file" : "ribbon-tab");
    }

    /// <summary>The command tab, or null for the File tab.</summary>
    public RibbonTabDefinition? Tab => Tag as RibbonTabDefinition;

    public bool IsActive { get; private set; }

    protected override Type StyleKeyOverride => typeof(RibbonTabButton);

    public void Select() => _select();

    public void SetActive(bool active)
    {
        if (active == IsActive || Tab is null)
        {
            return;
        }

        IsActive = active;
        Classes.Set("active", active);
        (ControlAutomationPeer.FromElement(this) as TabAutomationPeer)?.SelectionChanged(!active, active);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => Tab is null ? base.OnCreateAutomationPeer() : new TabAutomationPeer(this);

    private sealed class TabAutomationPeer(RibbonTabButton owner) : ControlAutomationPeer(owner), ISelectionItemProvider
    {
        public bool IsSelected => owner.IsActive;

        public ISelectionProvider? SelectionContainer => null;

        public void Select() => owner.Select();

        public void AddToSelection() => Select();

        public void RemoveFromSelection()
        {
            // A ribbon always has one active tab: it cannot be deselected.
        }

        public void SelectionChanged(bool oldValue, bool newValue) =>
            RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, oldValue, newValue);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
    }
}
