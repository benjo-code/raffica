using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// The ribbon (section 6 of the design spec) as two parts for the <see cref="AppFrame"/>: <see cref="TabRow"/> (the File tab when
/// <see cref="FileTabName"/> is set, the command tabs as index tabs with the current one joined to the band, and the chevron of
/// <see cref="IsTabsOnly"/> at the right end) goes into <see cref="AppFrame.TabRow"/> and <see cref="Band"/> (the groups of the
/// active tab) into <see cref="AppFrame.Band"/>. The view itself draws nothing; it owns the two controls, builds them in code from the
/// <see cref="RibbonDefinition"/> and rebuilds the band when the tab or <see cref="IsCompact"/> changes. The frame shows the band as a sheet (B1 spec
/// 4.3); each group has its name on the left of a row at the bottom, the corner arrow of <see cref="RibbonGroupDefinition.Launcher"/> at the right end
/// of that row and a rule after it (see <c>BuildGroup</c>). Compact mode (a 40 px band, no names, no corner arrows)
/// hides the labels, turns large tiles into small buttons and moves the commands marked <see cref="CompactPlacement.Overflow"/> behind a
/// dropdown at the end of their group.
/// <para>
/// The band never hides a command. <see cref="IsCompact"/> is the user's setting and forces the compact layout at any width. Without it
/// the band switches to the compact layout by itself when the window is narrower than the full band of the active tab
/// (<see cref="IsEffectivelyCompact"/>); the width of the full band is measured once per tab (the band on screen is its own measure, a
/// compact band measures a throw-away full band) and kept until the <see cref="Definition"/> is replaced, so a tab of another language
/// is a new measure. When even the compact band is wider than the window it scrolls, with a chevron button at each end that shows only
/// while there is more in that direction; keyboard focus brings the focused button into view.
/// </para>
/// </summary>
public partial class RibbonView : TemplatedControl
{
    public static readonly StyledProperty<RibbonDefinition?> DefinitionProperty = AvaloniaProperty.Register<RibbonView, RibbonDefinition?>(nameof(Definition));
    public static readonly StyledProperty<RibbonTabDefinition?> ActiveTabProperty = AvaloniaProperty.Register<RibbonView, RibbonTabDefinition?>(nameof(ActiveTab));
    public static readonly StyledProperty<bool> IsCompactProperty = AvaloniaProperty.Register<RibbonView, bool>(nameof(IsCompact));

    /// <summary>The name of the File tab (see <see cref="FileTabName"/>).</summary>
    public static readonly StyledProperty<string?> FileTabNameProperty = AvaloniaProperty.Register<RibbonView, string?>(nameof(FileTabName));

    /// <summary>
    /// Whether the field-code badges are shown (set by <see cref="FieldCodeInput"/>): the tab letters on the tab row, and with
    /// <see cref="FieldCodeTabLetter"/> set the group digits and the command codes of the active tab.
    /// </summary>
    public static readonly StyledProperty<bool> ShowFieldCodesProperty = AvaloniaProperty.Register<RibbonView, bool>(nameof(ShowFieldCodes));

    /// <summary>The letter of the tab chosen in the field-code session, or null while the session still waits for a tab letter.</summary>
    public static readonly StyledProperty<string?> FieldCodeTabLetterProperty = AvaloniaProperty.Register<RibbonView, string?>(nameof(FieldCodeTabLetter));

    /// <summary>
    /// The menu command whose items the field-code session shows (set by <see cref="FieldCodeInput"/>), or null. While it is set the
    /// ribbon itself shows no badges: the codes sit on the items of the menu.
    /// </summary>
    public static readonly StyledProperty<CommandDefinition?> FieldCodeMenuProperty = AvaloniaProperty.Register<RibbonView, CommandDefinition?>(nameof(FieldCodeMenu));

    // A chevron slot: the 24 px chevron button and 4 px on each side. The slot keeps its width while its chevron is hidden, so the
    // viewport stays the same whichever chevron shows.
    private const double ChevronSlotWidth = 32;

    // What the band sheet takes from the width of the window: 6 px of board (Raffica.Size.SheetGap) and its 1 px edge on each side.
    private const double SheetInsets = (2 * 6) + (2 * 1);

    private readonly Grid _tabRow = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
    private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 1, HorizontalAlignment = HorizontalAlignment.Left };
    private RibbonTabButton? _fileTab;
    private readonly Border _band = new() { ClipToBounds = true };
    private readonly Grid _host = new();
    private readonly ScrollViewer _scroller;
    private readonly Button _scrollLeft;
    private readonly Button _scrollRight;
    private readonly Border _leftSlot = new() { IsVisible = false, Width = ChevronSlotWidth, Padding = new Thickness(4, 0) };
    private readonly Border _rightSlot = new() { IsVisible = false, Width = ChevronSlotWidth, Padding = new Thickness(4, 0) };
    private readonly StackPanel _groups = CreateGroupsPanel();
    private readonly Dictionary<RibbonTabDefinition, double> _fullWidths = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Control Target, string Digit)> _groupAnchors = [];
    private readonly List<FieldCodeBadge> _badges = [];
    private bool _settingDefinition;
    private bool _bandHeld;
    private bool _effectivelyCompact;
    private bool _builtCompact;
    private RibbonTabDefinition? _builtTab;
    private double _lastWidth;
    private AppFrame? _frame;

    static RibbonView()
    {
        DefinitionProperty.Changed.AddClassHandler<RibbonView>((view, e) => view.OnDefinitionChanged(e.NewValue as RibbonDefinition));
        ActiveTabProperty.Changed.AddClassHandler<RibbonView>((view, _) => view.OnActiveTabChanged());
        IsCompactProperty.Changed.AddClassHandler<RibbonView>((view, _) =>
        {
            // Compact on or off while the band peeks: the peek ends (its size and place were chosen for the other layout).
            view.EndPeek();
            view.RebuildBand();
        });
        FileTabNameProperty.Changed.AddClassHandler<RibbonView>((view, _) => view.RebuildFileTab());
        IsTabsOnlyProperty.Changed.AddClassHandler<RibbonView>((view, _) => view.OnTabsOnlyChanged());
        ShowFieldCodesProperty.Changed.AddClassHandler<RibbonView>((view, _) => view.OnShowFieldCodesChanged());
        FieldCodeTabLetterProperty.Changed.AddClassHandler<RibbonView>((view, _) => view.RefreshBadges());
        FieldCodeMenuProperty.Changed.AddClassHandler<RibbonView>((view, _) => view.RefreshBadges());
    }

    public RibbonView()
    {
        // The tab row: File (column 0, only with a FileTabName), the command tabs, room, the chevron of "tabs only".
        _tabRow.Classes.Add("ribbon-tabrow");
        Grid.SetColumn(_tabStrip, 1);
        _tabRow.Children.Add(_tabStrip);
        _tabsOnlyButton = CreateTabsOnlyButton();
        UpdateTabsOnlyButton();
        Grid.SetColumn(_tabsOnlyButton, 3);
        _tabRow.Children.Add(_tabsOnlyButton);
        _tabRow.SizeChanged += OnTabRowSizeChanged;
        _band.Classes.Add("ribbon-band");

        // The band is a scroll viewer between two slots for the chevrons. The slots take room only while the band is wider than the window and
        // then at both ends, so the viewport does not change when a chevron shows or hides (a button that was scrolled into view stays in view).
        _host.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
        _scroller = new ScrollViewer
        {
            Name = "PART_BandScroll",
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _groups,
        };
        Grid.SetColumn(_scroller, 1);
        _scrollLeft = CreateChevron("PART_ScrollLeft", "Raffica.Icon.ChevronLeft", ShellStrings.RibbonScrollLeft);
        _scrollRight = CreateChevron("PART_ScrollRight", "Raffica.Icon.ChevronRight", ShellStrings.RibbonScrollRight);
        Grid.SetColumn(_rightSlot, 2);
        _leftSlot.Child = _scrollLeft;
        _rightSlot.Child = _scrollRight;
        _scrollLeft.Click += (_, _) => ScrollBy(-1);
        _scrollRight.Click += (_, _) => ScrollBy(1);
        _host.Children.Add(_leftSlot);
        _host.Children.Add(_scroller);
        _host.Children.Add(_rightSlot);
        _band.Child = _host;

        _scroller.ScrollChanged += (_, _) => UpdateChevrons();
        _scroller.PointerWheelChanged += OnBandWheel;
        _groups.AddHandler(GotFocusEvent, OnGroupsGotFocus);
        _band.SizeChanged += OnBandSizeChanged;
        _band.AttachedToVisualTree += OnBandAttached;
        _band.DetachedFromVisualTree += OnBandDetached;
    }

    /// <summary>Raised after a command ran (its <see cref="CommandDefinition.Run"/> has been called), also for items of a menu command and of the overflow menu.</summary>
    public event Action<CommandDefinition>? CommandInvoked;

    /// <summary>Raised when the File tab is clicked (the app shows Start).</summary>
    public event Action? FileRequested;

    public RibbonDefinition? Definition { get => GetValue(DefinitionProperty); set => SetValue(DefinitionProperty, value); }

    public RibbonTabDefinition? ActiveTab { get => GetValue(ActiveTabProperty); set => SetValue(ActiveTabProperty, value); }

    public bool IsCompact { get => GetValue(IsCompactProperty); set => SetValue(IsCompactProperty, value); }

    /// <summary>
    /// Whether the band is in the compact layout: <see cref="IsCompact"/> (the user's setting) or the window is narrower than the full band
    /// of the active tab. Changes only with the width, the tab, the definition or <see cref="IsCompact"/>, never with the layout it picks.
    /// </summary>
    public bool IsEffectivelyCompact => _effectivelyCompact;

    /// <summary>How often the band was built (a test reads it to see that a settled layout does not rebuild).</summary>
    internal int BandBuildCount { get; private set; }

    /// <summary>How often a throw-away full band was built only to measure it (a test reads it to see that a measure is kept).</summary>
    internal int FullMeasureCount { get; private set; }

    public bool ShowFieldCodes { get => GetValue(ShowFieldCodesProperty); set => SetValue(ShowFieldCodesProperty, value); }

    public string? FieldCodeTabLetter { get => GetValue(FieldCodeTabLetterProperty); set => SetValue(FieldCodeTabLetterProperty, value); }

    public CommandDefinition? FieldCodeMenu { get => GetValue(FieldCodeMenuProperty); set => SetValue(FieldCodeMenuProperty, value); }

    /// <summary>The name of the File tab, the first tab of the row; null (the default) shows no File tab. A click raises <see cref="FileRequested"/>.</summary>
    public string? FileTabName { get => GetValue(FileTabNameProperty); set => SetValue(FileTabNameProperty, value); }

    /// <summary>The File tab, or null (the app sets its <see cref="FieldCodeBadge.CodeProperty"/> code).</summary>
    public Button? FileTab => _fileTab;

    /// <summary>The tab row, for <see cref="AppFrame.TabRow"/>.</summary>
    public Control TabRow => _tabRow;

    /// <summary>The band with the groups of the active tab, for <see cref="AppFrame.Band"/>.</summary>
    public Control Band => _band;

    private void OnDefinitionChanged(RibbonDefinition? definition)
    {
        // One rebuild: the tab strip is built here, the band once after the active tab is settled. A new definition is new measures
        // (its names may be in another language). A peek ends: its band was of the old definition.
        EndPeek();
        _fullWidths.Clear();
        _settingDefinition = true;
        try
        {
            var tabs = definition?.Tabs;
            if (ActiveTab is null || tabs is null || !tabs.Contains(ActiveTab))
            {
                SetCurrentValue(ActiveTabProperty, tabs is { Count: > 0 } ? tabs[0] : null);
            }
        }
        finally
        {
            _settingDefinition = false;
        }

        RebuildTabs();
        RebuildBand();
    }

    private void OnActiveTabChanged()
    {
        if (_settingDefinition)
        {
            return;
        }

        // The tab buttons stay (and keep their keyboard focus); only the active mark moves.
        for (var i = 0; i < _tabStrip.Children.Count && Definition is not null; i++)
        {
            ((RibbonTabButton)_tabStrip.Children[i]).SetActive(ReferenceEquals(Definition.Tabs[i], ActiveTab));
        }

        UpdateCurrentTab();
        RebuildBand();
    }

    /// <summary>Whether the content of the band is held back (see <see cref="HoldBand"/>).</summary>
    public bool IsBandHeld => _bandHeld;

    /// <summary>
    /// Keeps the content of the band out of the window until <see cref="ReleaseBand"/>: the band stays in its slot (an empty strip of the final height), but its buttons and pickers are laid out and
    /// templated only when they are released. An app that wants its first page on screen before its ribbon calls this once, before the band is shown, and releases the band after the first
    /// frames. The band is built as usual and every method that needs it on screen (the field codes, <see cref="OpenPicker"/>) releases it first.
    /// </summary>
    public void HoldBand()
    {
        if (_bandHeld)
        {
            return;
        }

        _bandHeld = true;
        _band.Child = null;
    }

    /// <summary>Puts the held content into the band. The choice between the full and the compact band is made again once the content has been laid out (the size of the band does not change when its content arrives).</summary>
    public void ReleaseBand()
    {
        if (!_bandHeld)
        {
            return;
        }

        _bandHeld = false;
        _band.Child = _host;
        _host.LayoutUpdated += OnFirstLayoutAfterRelease;
    }

    private void OnFirstLayoutAfterRelease(object? sender, EventArgs e)
    {
        _host.LayoutUpdated -= OnFirstLayoutAfterRelease;
        if (WantsCompact() != _effectivelyCompact)
        {
            RebuildBand();
        }
    }

    private void OnShowFieldCodesChanged()
    {
        if (ShowFieldCodes && _bandHeld)
        {
            // The key tips stand on the buttons: they must be on screen and laid out.
            ReleaseBand();
            (TopLevel.GetTopLevel(_band) as Layoutable)?.UpdateLayout();
        }

        RefreshBadges();
    }

    /// <summary>The button of a menu command in the band, or null when the command has no button there (for example in the overflow menu of the compact band).</summary>
    internal RibbonButton? FindMenuButton(CommandDefinition command) =>
        _groups.GetVisualDescendants().OfType<RibbonButton>().FirstOrDefault(b => ReferenceEquals(b.Definition, command) && b.Flyout is MenuFlyout);

    /// <summary>
    /// Opens a picker command: its list drops down (the size box takes the focus, ready to be overtyped). The command search uses it for a picker, which has nothing to run. Does nothing for a
    /// command that is not a picker or is disabled; a picker of another tab shows its tab first, and one that sits in the overflow menu of the compact band opens that submenu.
    /// </summary>
    public void OpenPicker(CommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ReleaseBand();
        if (command.Picker is null || !command.IsEnabled || Definition is null)
        {
            return;
        }

        var tab = Definition.Tabs.FirstOrDefault(t => t.Groups.Any(g => g.Commands.Contains(command)));
        if (tab is not null && !ReferenceEquals(tab, ActiveTab))
        {
            ActiveTab = tab;
        }

        if (_groups.GetVisualDescendants().OfType<RibbonPicker>().FirstOrDefault(p => ReferenceEquals(p.Command, command)) is { } picker)
        {
            picker.Open();
        }
        else
        {
            OpenOverflowSubmenu(command);
        }
    }

    /// <summary>Raises <see cref="CommandInvoked"/> for a command the field-code session ran (the session calls <c>Run</c> itself).</summary>
    internal void NotifyInvoked(CommandDefinition command)
    {
        if (command.Picker is not null)
        {
            // A picker has nothing to run: its field code opens it (the list, or the box of the size) and a choice raises the event.
            OpenPicker(command);
            return;
        }

        EndPeek();
        CommandInvoked?.Invoke(command);
    }

    /// <summary>
    /// Asks every command of the band again whether it is enabled (see <see cref="CommandDefinition.EnabledWhen"/>) and updates the
    /// buttons, the items of the menus and the tooltip reasons in place; focus and open menus stay. The app calls this when what the
    /// conditions look at has changed.
    /// </summary>
    public void RefreshCommandStates() => RefreshIn(_groups);

    // An app asks behind every edit, so this is one walk that goes into no button and makes next to no garbage.
    private static void RefreshIn(Visual parent)
    {
        foreach (var child in parent.GetVisualChildren())
        {
            switch (child)
            {
                case RibbonButton button:
                    button.RefreshState();
                    break;
                case RibbonPicker picker:
                    picker.RefreshState();
                    break;
                case RibbonLauncher launcher:
                    launcher.RefreshState();
                    break;
                case Button more:
                    if (more.Flyout is MenuFlyout flyout)
                    {
                        RibbonButton.RefreshItems(flyout.Items);
                    }

                    break;
                default:
                    RefreshIn(child);
                    break;
            }
        }
    }

    // A picker that sits in the overflow menu of a compact group: show that menu and open the submenu of the picker.
    private void OpenOverflowSubmenu(CommandDefinition command)
    {
        foreach (var more in _groups.GetVisualDescendants().OfType<Button>())
        {
            if (more is RibbonButton || more.Flyout is not MenuFlyout flyout)
            {
                continue;
            }

            var item = flyout.Items.OfType<MenuItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, command));
            if (item is null || !item.IsEnabled)
            {
                continue;
            }

            flyout.ShowAt(more);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                item.Focus(NavigationMethod.Directional);
                item.Open();
            });
            return;
        }
    }

    private void Invoke(CommandDefinition command)
    {
        if (!command.IsEnabled)
        {
            return;
        }

        command.Run?.Invoke();
        EndPeek();
        CommandInvoked?.Invoke(command);
    }

    private void RebuildTabs()
    {
        _tabStrip.Children.Clear();
        if (Definition is null)
        {
            return;
        }

        foreach (var tab in Definition.Tabs)
        {
            var button = new RibbonTabButton(tab.Name, tab, () => SetCurrentValue(ActiveTabProperty, tab));
            button.SetActive(ReferenceEquals(tab, ActiveTab));
            AutomationProperties.SetName(button, tab.Name);
            button.Click += (_, _) => OnTabClicked(button);
            _tabStrip.Children.Add(button);
        }

        UpdateCurrentTab();
        UpdateTabsOnlyButton();
        RefreshBadges();
    }

    // File is the first tab of the row while the app gives it a name; the button stays when only its name changes, so the app's field code stays on it.
    private void RebuildFileTab()
    {
        if (FileTabName is not { } name)
        {
            if (_fileTab is not null)
            {
                _tabRow.Children.Remove(_fileTab);
                _fileTab = null;
            }

            return;
        }

        if (_fileTab is null)
        {
            _fileTab = new RibbonTabButton(name, null, () => { }) { Margin = new Thickness(0, 0, 1, -1) };
            _fileTab.Click += (_, _) =>
            {
                EndPeek();
                FileRequested?.Invoke();
            };
            _tabRow.Children.Insert(0, _fileTab); // first in child order: the first Tab stop and the first automation child
        }

        _fileTab.Content = name;
        AutomationProperties.SetName(_fileTab, name);
    }

    private void RebuildBand()
    {
        var compact = WantsCompact();
        _groups.Children.Clear();
        _groupAnchors.Clear();
        _scroller.Offset = default;
        _band.Classes.Set("compact", compact);
        SetEffectivelyCompact(compact);
        _builtTab = ActiveTab;
        _builtCompact = compact;
        BandBuildCount++;
        if (ActiveTab is null)
        {
            RefreshBadges();
            return;
        }

        AddGroups(_groups, ActiveTab, compact, _groupAnchors);
        RefreshBadges();
    }

    private void AddGroups(StackPanel panel, RibbonTabDefinition tab, bool compact, List<(Control Target, string Digit)>? anchors)
    {
        // A 1 px rule follows every group, as high as the band (call 10: no extra rule before a destructive group; Destructive stays as data).
        foreach (var group in tab.Groups)
        {
            panel.Children.Add(compact ? BuildCompactGroup(group) : BuildGroup(group, anchors));
            panel.Children.Add(new Border { Classes = { "ribbon-rule" }, Width = 1, IsHitTestVisible = false });
        }
    }

    // The row of groups: the band on screen and the throw-away full band that FullWidthOf measures are made here, so the measure is the band's.
    private static StackPanel CreateGroupsPanel() => new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };

    private void SetEffectivelyCompact(bool compact)
    {
        _effectivelyCompact = compact;
        _frame?.SetCurrentValue(AppFrame.IsAutoCompactProperty, compact);
    }

    /// <summary>
    /// Whether the band should be compact now: the setting, or a window narrower than the full band of the active tab (not known yet: no). A tab that says how wide it certainly is
    /// (<see cref="RibbonTabDefinition.FullWidthAtLeast"/>) decides without a measure; <paramref name="measure"/> false never measures (the decision at attach, before the first layout).
    /// </summary>
    private bool WantsCompact(bool measure = true)
    {
        if (IsCompact)
        {
            return true;
        }

        var width = AvailableWidth();
        if (ActiveTab is not { } tab || width <= 0)
        {
            return false;
        }

        // A tab that is certainly wider than the window needs no measure of its full band (see RibbonTabDefinition.FullWidthAtLeast).
        if (tab.FullWidthAtLeast > 0 && width + 0.5 < tab.FullWidthAtLeast)
        {
            return true;
        }

        return measure && FullWidthOf(tab) is { } full && full > width + 0.5;
    }

    /// <summary>
    /// The width the full band of a tab needs, or null while it cannot be measured yet (the band is not in a window). It is taken once
    /// and kept: from the band on screen when that is the full band of the tab, else from a throw-away full band that is measured inside the
    /// band (the styles apply only there) and removed again. The result never depends on the layout that is showing.
    /// </summary>
    private double? FullWidthOf(RibbonTabDefinition tab)
    {
        if (_fullWidths.TryGetValue(tab, out var known))
        {
            return known;
        }

        if (!_builtCompact && ReferenceEquals(_builtTab, tab) && _groups.IsMeasureValid && _groups.DesiredSize.Width > 0)
        {
            return _fullWidths[tab] = _groups.DesiredSize.Width;
        }

        if (!_band.IsAttachedToVisualTree() || _bandHeld)
        {
            // Not in a window, or not on screen yet (a held band is measured after its release, where the styles apply).
            return null;
        }

        var probe = CreateGroupsPanel();
        probe.IsHitTestVisible = false;
        probe.Opacity = 0;
        Grid.SetColumnSpan(probe, 3);
        AddGroups(probe, tab, compact: false, anchors: null);
        _host.Children.Add(probe);
        try
        {
            probe.Measure(Size.Infinity);
            FullMeasureCount++;
            return _fullWidths[tab] = probe.DesiredSize.Width;
        }
        finally
        {
            _host.Children.Remove(probe);
        }
    }

    private void OnBandSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // Only the width decides; the height changes with the layout the decision picks and must not start the next decision.
        var width = e.NewSize.Width;
        if (Math.Abs(width - _lastWidth) < 0.5)
        {
            return;
        }

        _lastWidth = width;
        if (WantsCompact() != _effectivelyCompact)
        {
            RebuildBand();
        }
    }

    // The width the band has: its own once it is laid out (inside the sheet), else the width of the window it was just put into less the sheet's
    // insets (the sheet spans the window 6 px in from each edge). While tabs only hides the band its own width is stale, so the tab row's is taken
    // with its margins, less the same insets (both span the frame; the tab row is laid out, the frame's own size may not be updated yet when the
    // tab row reports its new width).
    private double AvailableWidth()
    {
        if (IsBandHiddenByTabsOnly && _tabRow.Bounds.Width > 0)
        {
            return _tabRow.Bounds.Width + _tabRow.Margin.Left + _tabRow.Margin.Right - SheetInsets;
        }

        if (_band.Bounds.Width > 0)
        {
            return _band.Bounds.Width;
        }

        return TopLevel.GetTopLevel(_band) is { } top ? Math.Max(0, top.ClientSize.Width - SheetInsets) : 0;
    }

    private void OnBandAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _frame = _band.FindAncestorOfType<AppFrame>();
        if (!_effectivelyCompact && ActiveTab is not null && WantsCompact(measure: false))
        {
            // The window is certainly too narrow for the full band: build the compact one before the first layout, so the full band is never measured and the band row never shows its full height first.
            RebuildBand();
        }

        _frame?.SetCurrentValue(AppFrame.IsAutoCompactProperty, _effectivelyCompact);
        _frame?.SetCurrentValue(AppFrame.IsTabsOnlyProperty, IsTabsOnly);
    }

    private void OnBandDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        EndPeek();
        _frame?.SetCurrentValue(AppFrame.IsAutoCompactProperty, false);
        _frame?.SetCurrentValue(AppFrame.IsTabsOnlyProperty, false);
        _frame = null;
        _lastWidth = 0;
    }

    private static Button CreateChevron(string name, string iconKey, string label)
    {
        var chevron = new Button { Name = name, Content = RibbonButton.CreateIcon(iconKey, 16), IsVisible = false, IsTabStop = false, Focusable = false };
        chevron.Classes.Add("ribbon-chevron");
        AutomationProperties.SetName(chevron, label);
        ToolTip.SetTip(chevron, new TooltipContent { Title = label });
        return chevron;
    }

    private void UpdateChevrons()
    {
        // The slots follow the extent and the width of the band (not the viewport, which they change themselves), so this cannot loop.
        var overflowing = _host.Bounds.Width > 0 && _scroller.Extent.Width > _host.Bounds.Width + 0.5;
        _leftSlot.IsVisible = overflowing;
        _rightSlot.IsVisible = overflowing;
        var offset = _scroller.Offset.X;
        _scrollLeft.IsVisible = overflowing && offset > 0.5;
        _scrollRight.IsVisible = overflowing && offset + _scroller.Viewport.Width < _scroller.Extent.Width - 0.5;
    }

    private void ScrollBy(int direction)
    {
        // 60 % of the viewport: the 40 % that stays in view is the overlap of two steps, so a button that fits the viewport is whole in view after some
        // step. A fixed least step of 96 px left a narrow viewport (the band sheet of a 190 px window) less overlap than one button is wide.
        var step = Math.Max(48, _scroller.Viewport.Width * 0.6);
        var max = Math.Max(0, _scroller.Extent.Width - _scroller.Viewport.Width);
        _scroller.Offset = new Vector(Math.Clamp(_scroller.Offset.X + (direction * step), 0, max), 0);
    }

    private void OnBandWheel(object? sender, PointerWheelEventArgs e)
    {
        // A horizontal wheel (a tilt wheel, a trackpad) scrolls as it is; the vertical wheel scrolls the band sideways.
        var delta = e.Delta.X != 0 ? e.Delta.X : e.Delta.Y;
        if (_scroller.Extent.Width <= _scroller.Viewport.Width + 0.5 || delta == 0)
        {
            return;
        }

        var max = _scroller.Extent.Width - _scroller.Viewport.Width;
        _scroller.Offset = new Vector(Math.Clamp(_scroller.Offset.X - (delta * 48), 0, max), 0);
        e.Handled = true;
    }

    // Keyboard focus (Tab, arrows, a program) shows the button; a click does not move the band under the pointer.
    private void OnGroupsGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.NavigationMethod != NavigationMethod.Pointer && e.Source is Control control)
        {
            control.BringIntoView();
        }
    }

    /// <summary>
    /// Rebuilds the badges from the state: nothing at rest; tab letters while the mode is on; plus group digits and command codes once a tab is chosen.
    /// The corner arrows give their slot to the group digits: they hide while the key tips show.
    /// </summary>
    private void RefreshBadges()
    {
        FieldCodeBadge.RemoveAll(_badges);
        foreach (var launcher in _groups.GetVisualDescendants().OfType<RibbonLauncher>())
        {
            launcher.IsVisible = !ShowFieldCodes;
        }

        if (!ShowFieldCodes || FieldCodeMenu is not null)
        {
            return;
        }

        foreach (var child in _tabStrip.Children)
        {
            if (child is Button { Tag: RibbonTabDefinition tab } button)
            {
                Add(button, tab.Letter);
            }
        }

        if (FieldCodeTabLetter is null)
        {
            return;
        }

        foreach (var (target, digit) in _groupAnchors)
        {
            Add(target, digit, BadgePlacement.GroupLabel);
        }

        foreach (var button in _groups.GetVisualDescendants().OfType<RibbonButton>())
        {
            Add(button, button.Definition.FieldCode, button.Kind switch
            {
                RibbonButtonKind.Tile => BadgePlacement.TileCorner,
                RibbonButtonKind.IconOnly => BadgePlacement.BesideIcon,
                _ => PickerFollows(button) ? BadgePlacement.OverIcon : BadgePlacement.BesideRight,
            });
        }

        foreach (var picker in _groups.GetVisualDescendants().OfType<RibbonPicker>())
        {
            Add(picker, picker.Command.FieldCode, BadgePlacement.OverPicker);
        }

        void Add(Control target, string text, BadgePlacement placement = BadgePlacement.BottomRight)
        {
            if (FieldCodeBadge.Show(target, text, placement) is { } badge)
            {
                _badges.Add(badge);
            }
        }
    }

    // Whether a picker stands right of the button (next in its row): a picker starts its text 8 px in, 2 px from the button, so a badge beside the button (up to 16 px beyond its edge) would cover it. The structure
    // of the band says it (a column of at most two small commands, in a row of columns), so nothing is measured while the tab is still being built.
    private static bool PickerFollows(RibbonButton button)
    {
        if (button.Parent is not StackPanel parent)
        {
            return false;
        }

        if (parent.Orientation == Orientation.Horizontal)
        {
            var at = parent.Children.IndexOf(button);
            return at >= 0 && at + 1 < parent.Children.Count && parent.Children[at + 1] is RibbonPicker;
        }

        if (parent.Parent is not StackPanel { Orientation: Orientation.Horizontal } row)
        {
            return false;
        }

        var column = row.Children.IndexOf(parent);
        var line = parent.Children.IndexOf(button);
        return column >= 0 && column + 1 < row.Children.Count && row.Children[column + 1] is StackPanel next && line < next.Children.Count && next.Children[line] is RibbonPicker;
    }

    // A group of the full band (B1 spec 5, item 4; Ribbon.axaml has the sizes): 8 px in from the top and 12 px from its sides (class ribbon-group), the
    // commands in a row as high as a tile (ribbon-group-commands, Raffica.Size.TileLarge), and below them the 22 px name row (ribbon-group-name): the
    // name on the left and, 4 px or more after it, the 20 px slot (ribbon-group-slot) that holds the corner arrow of the group, if it has one, and the
    // group's digit while the key tips show. The row is as wide as name, gap and slot, so a group is never narrower than its name needs.
    private Border BuildGroup(RibbonGroupDefinition group, List<(Control Target, string Digit)>? anchors)
    {
        // As high as a tile whatever the group holds, so the names of all groups sit on one row.
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Top };
        commands.Classes.Add("ribbon-group-commands");
        foreach (var command in group.Commands.Where(c => c.Size == CommandSize.Large))
        {
            commands.Children.Add(CreateItem(command, RibbonButtonKind.Tile));
        }

        // The small commands stack two high next to the large ones (2 x 28 px + 4 px gap = the 60 px of a tile).
        StackPanel? column = null;
        foreach (var command in group.Commands.Where(c => c.Size != CommandSize.Large))
        {
            if (column is null || column.Children.Count == 2)
            {
                column = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                commands.Children.Add(column);
            }

            column.Children.Add(CreateItem(command, command.IconOnly ? RibbonButtonKind.IconOnly : RibbonButtonKind.Small));
        }

        var label = new TextBlock { Text = group.Label, VerticalAlignment = VerticalAlignment.Center };
        label.Classes.Add("ribbon-group-label");

        var slot = new Border();
        slot.Classes.Add("ribbon-group-slot");
        Grid.SetColumn(slot, 2);
        if (group.Launcher is { } launcher)
        {
            slot.Child = new RibbonLauncher(launcher, Invoke);
        }

        var nameRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        nameRow.Classes.Add("ribbon-group-name");
        nameRow.Children.Add(label);
        nameRow.Children.Add(slot);
        anchors?.Add((slot, group.Digit));

        var stack = new StackPanel();
        stack.Children.Add(commands);
        stack.Children.Add(nameRow);
        var box = new Border { Child = stack };
        box.Classes.Add("ribbon-group");
        return box;
    }

    // A picker stays a picker (a compact band is 40 px high, a picker 28); a command is a button of the given kind.
    private Control CreateItem(CommandDefinition command, RibbonButtonKind kind) =>
        command.Picker is not null ? new RibbonPicker(command, Invoke) : new RibbonButton(command, kind, Invoke);

    private StackPanel BuildCompactGroup(RibbonGroupDefinition group)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
        foreach (var command in group.Commands.Where(c => c.Compact == CompactPlacement.Inline))
        {
            row.Children.Add(CreateItem(command, RibbonButtonKind.IconOnly));
        }

        var overflow = group.Commands.Where(c => c.Compact == CompactPlacement.Overflow).ToList();
        if (overflow.Count > 0)
        {
            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var command in overflow)
            {
                flyout.Items.Add(RibbonButton.CreateMenuItem(command, Invoke));
            }

            var more = new Button { Content = RibbonButton.CreateIcon("Raffica.Icon.ChevronDown", 16), Flyout = flyout };
            more.Classes.Add("ribbon-more");
            AutomationProperties.SetName(more, ShellStrings.RibbonGroupMore(group.Label));
            ToolTip.SetTip(more, new TooltipContent { Title = ShellStrings.RibbonMore });
            row.Children.Add(more);
        }

        return row;
    }
}
