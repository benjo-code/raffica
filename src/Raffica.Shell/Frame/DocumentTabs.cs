using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// The document chips of the title bar (B1 spec 5, item 1, author's calls 5 to 7): a row of <see cref="DocumentTabItem"/>s with the "+"
/// button and the list button after it (the list at the end, B1 spec 5, item 2). A chip is 26 px high and between 120 and 232 px wide; with many chips they share the room down to
/// 120 px, then the chips at the far end go into the list (never the current chip, which takes the place of the last one shown). The list
/// button stays while a document is open and lists every document. A chip is one tab stop; Delete or Ctrl+W on it, its close button or a
/// middle click ask to close it, its context menu (also Shift+F10 and the Menu key) closes it or moves it one place, and a drag of more
/// than 4 DIP moves it to the gap under the pointer on release. The control only reports what the user asks for (<see cref="CloseRequested"/>,
/// <see cref="NewRequested"/>, <see cref="MoveRequested"/>); the app changes <see cref="Items"/>. The chip views are kept per item and moved,
/// never taken out and put back, so a focused chip keeps its keyboard focus when other chips come, go or move. Nothing of the list, the
/// context menu or the drag line exists before its first use.
/// </summary>
public class DocumentTabs : TemplatedControl
{
    public static readonly StyledProperty<DocumentTab?> SelectedProperty = AvaloniaProperty.Register<DocumentTabs, DocumentTab?>(nameof(Selected));

    private readonly Dictionary<DocumentTab, DocumentTabItem> _views = [];
    private readonly DocumentChipRow _row;
    private readonly Button _plus;
    private readonly Button _allTabs;
    private DocumentChipDrag? _drag;
    private MenuFlyout? _list;
    private ContextMenu? _menu;
    private DocumentTabItem? _menuTarget;
    private Border? _host;
    private string _newLabel = string.Empty;

    static DocumentTabs()
    {
        SelectedProperty.Changed.AddClassHandler<DocumentTabs>((tabs, _) => tabs.OnSelectedChanged());
    }

    public DocumentTabs()
    {
        Items.CollectionChanged += OnItemsChanged;

        _plus = TitleButton("PART_New", "Raffica.Icon.Plus");
        _plus.Classes.Add("document-tab-new");
        ApplyNewButtonLabel(ShellStrings.NewDocument);
        _plus.Click += (_, _) => NewRequested?.Invoke();

        _allTabs = TitleButton("PART_AllTabs", "Raffica.Icon.ChevronDown");
        _allTabs.Classes.Add("document-tab-list");
        _allTabs.IsVisible = false;
        AutomationProperties.SetName(_allTabs, ShellStrings.TabsAll);
        ToolTip.SetTip(_allTabs, new TooltipContent { Title = ShellStrings.TabsAll });
        _allTabs.Click += (_, _) => ShowList();

        _row = new DocumentChipRow(_plus, _allTabs, () => Selected);
    }

    /// <summary>Raised when the user closes a chip (close button, middle click, Delete, Ctrl+W or the context menu); the app removes it from <see cref="Items"/>.</summary>
    public event Action<DocumentTab>? CloseRequested;

    /// <summary>Raised when the user presses the "+" button.</summary>
    public event Action? NewRequested;

    /// <summary>
    /// Raised when the user moves a chip (a drag, or Move left and Move right of its context menu) with the index in <see cref="Items"/> the
    /// document should have after the move; the app moves its workspace and then <see cref="Items"/> (a move, not a remove and an add).
    /// </summary>
    public event Action<DocumentTab, int>? MoveRequested;

    /// <summary>The name and tooltip of the "+" button; "New document" until an app that opens files instead sets its own.</summary>
    public string NewButtonLabel
    {
        get => _newLabel;
        set => ApplyNewButtonLabel(value);
    }

    public ObservableCollection<DocumentTab> Items { get; } = [];

    /// <summary>The current document, or null while none is current (Start shows while documents are open): then no chip looks current.</summary>
    public DocumentTab? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    /// <summary>The list of every document; null until the list button is first pressed.</summary>
    internal MenuFlyout? DocumentList => _list;

    /// <summary>How often the list was filled (once per press of the list button).</summary>
    internal int ListBuildCount { get; private set; }

    /// <summary>The context menu of the chips; null until a chip first asks for it.</summary>
    internal ContextMenu? ChipMenu => _menu;

    /// <summary>Whether a chip is being dragged (the press moved 4 DIP or more and nothing cancelled it yet).</summary>
    internal bool IsDragging => _drag?.IsDragging == true;

    /// <summary>The drop line of a drag; null until the first drag.</summary>
    internal Border? DropLine => _drag?.Line;

    /// <summary>Whether the drag machine exists (it is made by the first left press on a chip).</summary>
    internal bool HasDragState => _drag is not null;

    // The machine is made by the first left press on a chip; until then the chips only forward to nothing.
    private void AttachDrag(DocumentTabItem chip)
    {
        chip.PointerPressed += (sender, e) =>
        {
            if (!e.Handled && e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
            {
                _drag ??= new DocumentChipDrag(_row, (tab, index) => MoveRequested?.Invoke(tab, index));
                _drag.Press(chip, e);
            }
        };
        chip.PointerMoved += (_, e) => _drag?.Move(e);
        chip.PointerReleased += (_, e) => _drag?.Release(e);
        chip.PointerCaptureLost += (_, _) => _drag?.Cancel();
    }

    private static Button TitleButton(string name, string icon)
    {
        var button = new Button { Name = name, Content = RibbonButton.CreateIcon(icon, 16) };
        button.Classes.Add("quick-access");
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        return button;
    }

    // The items are in the menu before it is shown: the names are the titles of the open documents now, the selected one is marked. Filling the menu from its Opening event
    // left the menu empty in the Native AOT build (the presenter was measured without items), so the button does not own the flyout: its click builds the list and shows it.
    private void ShowList()
    {
        _list ??= new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        _list.Items.Clear();
        foreach (var tab in Items)
        {
            var item = new MenuItem
            {
                Header = tab.IsDirty ? tab.Title + " •" : tab.Title,
                ToggleType = MenuItemToggleType.Radio,
                GroupName = "document-chips",
                IsChecked = ReferenceEquals(tab, Selected),
            };
            AutomationProperties.SetName(item, tab.IsDirty ? ShellStrings.TabUnsavedName(tab.Title) : tab.Title);
            var chosen = tab;
            item.Click += (_, _) => SetCurrentValue(SelectedProperty, chosen);
            _list.Items.Add(item);
        }

        ListBuildCount++;
        _list.ShowAt(_allTabs);
    }

    // One menu for every chip, made when a chip first asks for it; its items act on the chip that asked last. Asked for by a key (Shift+F10,
    // the Menu key) it stands below the chip, from its left edge; asked for by a right click it stands at the pointer.
    private void ShowMenu(DocumentTabItem chip, bool fromKey)
    {
        if (_menu is { IsOpen: true } && ReferenceEquals(_menuTarget, chip))
        {
            return;
        }

        _menu ??= CreateMenu();
        _menuTarget = chip;
        var index = Items.IndexOf(chip.Model);
        var items = _menu.Items.OfType<MenuItem>().ToList();
        items[1].IsEnabled = index > 0;
        items[2].IsEnabled = index >= 0 && index < Items.Count - 1;
        _menu.Placement = fromKey ? PlacementMode.BottomEdgeAlignedLeft : PlacementMode.Pointer;
        _menu.PlacementTarget = chip;
        _menu.Open(chip);
    }

    private ContextMenu CreateMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuEntry("PART_ChipClose", ShellStrings.ChipClose, tab => CloseRequested?.Invoke(tab)));
        menu.Items.Add(MenuEntry("PART_ChipMoveLeft", ShellStrings.ChipMoveLeft, tab => MoveBy(tab, -1)));
        menu.Items.Add(MenuEntry("PART_ChipMoveRight", ShellStrings.ChipMoveRight, tab => MoveBy(tab, 1)));
        return menu;
    }

    private MenuItem MenuEntry(string name, string header, Action<DocumentTab> act)
    {
        var item = new MenuItem { Name = name, Header = header };
        item.Click += (_, _) =>
        {
            // The chip may have gone while the menu was open: then the entry does nothing.
            if (_menuTarget is { } chip && Items.Contains(chip.Model))
            {
                act(chip.Model);
            }
        };
        return item;
    }

    private void MoveBy(DocumentTab tab, int step)
    {
        var target = Items.IndexOf(tab) + step;
        if (target >= 0 && target < Items.Count)
        {
            MoveRequested?.Invoke(tab, target);
        }
    }

    private void ApplyNewButtonLabel(string label)
    {
        _newLabel = label;
        AutomationProperties.SetName(_plus, label);
        ToolTip.SetTip(_plus, new TooltipContent { Title = label });
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_host is not null)
        {
            _host.Child = null;
        }

        _host = e.NameScope.Find<Border>("PART_Host");
        if (_host is not null)
        {
            _host.Child = _row;
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Every change of the chips makes the gaps of a running drag stale: it ends without a move.
        _drag?.Cancel();
        var selected = Selected;
        if (selected is not null && !Items.Contains(selected))
        {
            // The selected tab went away: the neighbour at the same position takes over.
            var index = e.OldStartingIndex >= 0 ? e.OldStartingIndex : 0;
            SetCurrentValue(SelectedProperty, Items.Count == 0 ? null : Items[Math.Min(index, Items.Count - 1)]);
        }

        Reconcile();
    }

    private void Reconcile()
    {
        foreach (var stale in _views.Keys.Where(k => !Items.Contains(k)).ToList())
        {
            _row.Children.Remove(_views[stale]);
            _views.Remove(stale);
        }

        for (var i = 0; i < Items.Count; i++)
        {
            if (!_views.TryGetValue(Items[i], out var view))
            {
                view = new DocumentTabItem(Items[i], SelectTab, tab => CloseRequested?.Invoke(tab), ShowMenu);
                WindowDecorationProperties.SetElementRole(view, WindowDecorationsElementRole.User);
                AttachDrag(view);
                _views[Items[i]] = view;
                _row.Children.Insert(i, view);
                continue;
            }

            var at = _row.Children.IndexOf(view);
            if (at != i)
            {
                // A move keeps the view in the tree, so its keyboard focus stays.
                _row.Children.Move(at, i);
            }
        }

        _allTabs.IsVisible = Items.Count > 0;
        UpdateSelection();
        _row.InvalidateMeasure();
    }

    private void SelectTab(DocumentTab tab) => SetCurrentValue(SelectedProperty, tab);

    private void OnSelectedChanged()
    {
        UpdateSelection();

        // The current chip is always shown, so the row may have to show another set of chips.
        _row.InvalidateMeasure();
    }

    private void UpdateSelection()
    {
        foreach (var (tab, view) in _views)
        {
            view.IsSelected = ReferenceEquals(tab, Selected);
        }
    }
}
