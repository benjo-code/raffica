using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Controls;

namespace Raffica.Sheets.Bars;

/// <summary>What a tab shows.</summary>
/// <param name="Sheet">The sheet it is the tab of.</param>
/// <param name="Name">In one line and never longer than a tooltip can take.</param>
internal sealed record SheetTabModel(SheetId Sheet, string Name);

/// <summary>
/// The tabs of the visible sheets under the cells, in the order of the file. Only those in view exist, so a workbook can have thousands. When they do not fit two buttons at the left scroll them.
/// </summary>
internal sealed class SheetTabStrip : UserControl
{
    private readonly StackPanel _buttons;
    private IReadOnlyList<SheetEntry>? _sheets;
    private List<SheetTabModel> _tabs = [];
    private int _current = -1;
    private bool _isShowing;
    private bool _isBringingCurrent;

    public SheetTabStrip()
    {
        List = new SheetTabList();
        AutomationProperties.SetName(List, SheetsStrings.SheetTabsName);
        List.SelectionChanged += (_, _) => Choose(List.SelectedIndex);
        List.CurrentClicked += Choose;
        List.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => ShowButtons());
        List.RoomChanging += KeepCurrentInView;
        Back = ScrollButton("ChevronLeft", SheetsStrings.ScrollSheetTabsLeft, () => ScrollTo(isForward: false));
        Forward = ScrollButton("ChevronRight", SheetsStrings.ScrollSheetTabsRight, () => ScrollTo(isForward: true));
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, IsVisible = false, Children = { Back, Forward } };
        DockPanel.SetDock(_buttons, Dock.Left);
        var row = new DockPanel { Height = 30, Children = { _buttons, List } };
        var frame = new Border { Padding = new Thickness(4, 0, 0, 0), Child = row };
        frame.Bind(Border.BackgroundProperty, this.GetResourceObservable("Raffica.Brush.Surface.Desk"));
        Content = frame;
    }

    /// <summary>The user chose this sheet, also when it is the one on screen.</summary>
    public event Action<SheetId>? SheetChosen;

    internal SheetTabList List { get; }

    internal RepeatButton Back { get; }

    internal RepeatButton Forward { get; }

    /// <summary>How often the tabs were made.</summary>
    internal int BuildCount { get; private set; }

    /// <summary>Shows the sheets that have a tab. The same ones again change nothing; another active one is brought into view.</summary>
    /// <param name="sheets">All sheets of the workbook.</param>
    /// <param name="active">The sheet on screen, <see cref="SheetId.None"/> for none.</param>
    public void Show(IReadOnlyList<SheetEntry> sheets, SheetId active)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        _isShowing = true;
        try
        {
            if (!ReferenceEquals(sheets, _sheets))
            {
                _sheets = sheets;
                List<SheetTabModel> tabs = [.. sheets.Where(s => s.Visibility == SheetVisibility.Visible).Select(s => new SheetTabModel(s.Id, SheetWording.NameOf(s)))];
                if (!tabs.SequenceEqual(_tabs))
                {
                    _tabs = tabs;
                    List.ItemsSource = tabs;
                    BuildCount++;
                }
            }

            // The list brings a tab that becomes the selected one into view itself.
            _current = _tabs.FindIndex(t => t.Sheet == active);
            List.SelectedIndex = _current;
        }
        finally
        {
            _isShowing = false;
        }
    }

    /// <summary>Brings the tab of a sheet into view and gives it the keyboard, for a new name. Nothing happens for a sheet without a tab.</summary>
    public void BeginRename(SheetId sheet) => Dispatcher.Post(
        () =>
        {
            // After the layout: behind Start the strip has none yet.
            if (_tabs.FindIndex(tab => tab.Sheet == sheet) is >= 0 and var at)
            {
                List.ScrollIntoView(at);
                List.ContainerFromIndex(at)?.Focus(NavigationMethod.Directional);
            }
        },
        DispatcherPriority.Loaded);

    private static ScrollTabsButton ScrollButton(string icon, string name, Action scroll)
    {
        var shape = new StrokeIcon { Size = 14 };
        shape.Bind(StrokeIcon.DataProperty, shape.GetResourceObservable("Raffica.Icon." + icon));

        // The keyboard has the arrow keys on the tabs.
        var button = new ScrollTabsButton { Classes = { "quiet" }, Content = shape, Width = 22, Height = 24, MinWidth = 0, MinHeight = 0, Padding = default, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => scroll();
        return button;
    }

    private void Choose(int index)
    {
        if (_isShowing)
        {
            return;
        }

        if (index >= 0)
        {
            SheetChosen?.Invoke(_tabs[index].Sheet);
            return;
        }

        // A list takes the selection away on a click with Ctrl, but the sheet is still on screen.
        _isShowing = true;
        List.SelectedIndex = _current;
        _isShowing = false;
    }

    // The next tab that is not wholly in view.
    private void ScrollTo(bool isForward)
    {
        if (List.Scroll is not { } scroll)
        {
            return;
        }

        var hidden = List.GetRealizedContainers()
            .Select(tab => (Index: List.IndexFromContainer(tab), Left: tab.Bounds.X - scroll.Offset.X, Right: tab.Bounds.Right - scroll.Offset.X))
            .Where(tab => isForward ? tab.Right > scroll.Viewport.Width + 0.5 : tab.Left < -0.5)
            .Select(tab => tab.Index)
            .ToList();
        if (hidden.Count > 0)
        {
            List.ScrollIntoView(isForward ? hidden.Min() : hidden.Max());
        }
        else if (isForward && _tabs.Count > 0)
        {
            // The last one in view ends exactly at the edge.
            List.ScrollIntoView(Math.Min(List.GetRealizedContainers().Max(List.IndexFromContainer) + 1, _tabs.Count - 1));
        }
        else if (!isForward && _tabs.Count > 0)
        {
            List.ScrollIntoView(Math.Max(List.GetRealizedContainers().Min(List.IndexFromContainer) - 1, 0));
        }
    }

    // A window or a pane takes room, and the current tab was in view: it is brought back, but not one the user had scrolled away.
    private void KeepCurrentInView()
    {
        if (_isBringingCurrent || !IsInView(_current))
        {
            return;
        }

        // Once, after the layout: to scroll is a layout too, so it never begins inside of one or of a scroll event.
        _isBringingCurrent = true;
        Dispatcher.Post(
            () =>
            {
                _isBringingCurrent = false;
                List.ScrollIntoView(_current);
            },
            DispatcherPriority.Loaded);
    }

    // A tab that is wider than the strip is in view when it fills it.
    private bool IsInView(int index)
    {
        if (List.Scroll is not { } scroll)
        {
            return false;
        }

        if (List.ContainerFromIndex(index) is not { } tab)
        {
            // With no room (a pixel is what rounding leaves) the list keeps any tab, and nobody scrolled this one away.
            return scroll.Viewport.Width <= 1;
        }

        var left = tab.Bounds.X - scroll.Offset.X;
        var shown = Math.Min(left + tab.Bounds.Width, scroll.Viewport.Width) - Math.Max(left, 0);
        return shown > Math.Min(tab.Bounds.Width, scroll.Viewport.Width) - 0.5;
    }

    // The length of all tabs is a guess of the list as long as not all of them exist, and then they do not fit.
    private void ShowButtons()
    {
        if (List.Scroll is not { } scroll)
        {
            return;
        }

        var room = List.Bounds.Width + (_buttons.IsVisible ? _buttons.Bounds.Width : 0);
        _buttons.IsVisible = _tabs.Count > 0 && (List.GetRealizedContainers().Count() < _tabs.Count || scroll.Extent.Width > room + 0.5);
        Back.IsEnabled = scroll.Offset.X > 0.5;
        Forward.IsEnabled = scroll.Offset.X + scroll.Viewport.Width < scroll.Extent.Width - 0.5;
    }

    // Goes on while it is held down, and looks like every other button.
    private sealed class ScrollTabsButton : RepeatButton
    {
        protected override Type StyleKeyOverride => typeof(Button);
    }
}

/// <summary>The tabs as a list: one stop of the Tab key. The arrow keys, Home and End move the keyboard between them; Enter, Space and a click choose.</summary>
internal sealed class SheetTabList : ListBox
{
    private double _room;

    public SheetTabList()
    {
        SelectionMode = SelectionMode.Single;
        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel { Orientation = Orientation.Horizontal });
        ItemTemplate = new FuncDataTemplate<SheetTabModel>(static (model, _) => new TextBlock
        {
            Classes = { "index-side" },
            Text = model?.Name,
            MaxWidth = 240,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });
    }

    /// <summary>A click on the tab that is selected already.</summary>
    public event Action<int>? CurrentClicked;

    /// <summary>The list gets another width. The tabs still stand where the last layout left them.</summary>
    public event Action? RoomChanging;

    protected override Type StyleKeyOverride => typeof(SheetTabList);

    public override bool UpdateSelectionFromEvent(Control container, RoutedEventArgs eventArgs)
    {
        var isCurrent = container is SheetTab { IsSelected: true };
        var isTaken = base.UpdateSelectionFromEvent(container, eventArgs);
        if (isTaken && isCurrent)
        {
            CurrentClicked?.Invoke(IndexFromContainer(container));
        }

        return isTaken;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (availableSize.Width != _room)
        {
            _room = availableSize.Width;
            RoomChanging?.Invoke();
        }

        return base.MeasureOverride(availableSize);
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new SheetTab();

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) => NeedsContainer<SheetTab>(item, out recycleKey);

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        if (container is SheetTab tab && item is SheetTabModel model)
        {
            tab.Show(model);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End))
        {
            // Not the keys of the base, which select at once.
            return;
        }

        var last = ItemCount - 1;

        // Not only among the tabs in view: one with the keyboard can have been scrolled away.
        var at = (e.Source as Visual)?.FindAncestorOfType<SheetTab>(includeSelf: true) is { } focused ? IndexFromContainer(focused) : SelectedIndex;
        var to = e.Key switch
        {
            Key.Left => Math.Max(at - 1, 0),
            Key.Right => Math.Min(at + 1, last),
            Key.Home => 0,
            _ => last,
        };
        e.Handled = true;
        if (to >= 0)
        {
            ScrollIntoView(to);
            ContainerFromIndex(to)?.Focus(NavigationMethod.Directional);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SheetTabList owner) : ListBoxAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;
    }
}

/// <summary>The tab of a sheet.</summary>
internal sealed class SheetTab : ListBoxItem
{
    public SheetTab()
    {
        // The name is on show already unless it was cut.
        ToolTip.AddToolTipOpeningHandler(this, (_, e) => e.Cancel = !IsCut);
    }

    internal SheetTabModel? Model { get; private set; }

    internal TextBlock? Label => this.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();

    /// <summary>Whether the tab shows only the beginning of the name.</summary>
    internal bool IsCut => Label is { } label && label.TextLayout.TextLines.Any(l => l.HasCollapsed);

    protected override Type StyleKeyOverride => typeof(SheetTab);

    public void Show(SheetTabModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Model = model;
        AutomationProperties.SetName(this, model.Name);
        ToolTip.SetTip(this, model.Name);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SheetTab owner) : ListItemAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
    }
}
