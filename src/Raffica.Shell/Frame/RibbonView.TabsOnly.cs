using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// "Tabs only" (B1 spec 5, item 3, and call 8 of milestone 1.3.2): the chevron at the right end of the tab row hides the band, and no tab
/// looks current then (the active one keeps its accent text). A click on a tab (or Alt and its letter, through <see cref="FieldCodeInput"/>)
/// lets the band <em>peek</em>: it lies over the top of the document row (the frame moves its row there, <see cref="AppFrame.IsBandPeeking"/>)
/// without moving the document, and its tab is joined to it again. The peek ends when a command runs, on Esc, on a click outside the band
/// and the tab row, when the focus leaves them, when the window changes its size, and with a change of the compact setting or the
/// definition (a language switch). Nothing of the peek exists before the first one: its handlers are attached for the time it lasts.
/// </summary>
public partial class RibbonView
{
    /// <summary>Whether only the tab row shows (see <see cref="IsTabsOnly"/>).</summary>
    public static readonly StyledProperty<bool> IsTabsOnlyProperty = AvaloniaProperty.Register<RibbonView, bool>(nameof(IsTabsOnly));

    private readonly Button _tabsOnlyButton;
    private bool _peeking;
    private TopLevel? _peekRoot;

    // How the user acted last while the band peeks: a focus that the end of the peek moves back to the tab comes the same way (no keyboard ring after a click).
    private NavigationMethod _peekInput;

    /// <summary>
    /// Raised when the chevron switched <see cref="IsTabsOnly"/>, with the new value (the app saves it as <see cref="ShellSettings.TabsOnly"/>).
    /// Setting the property from code raises nothing.
    /// </summary>
    public event Action<bool>? TabsOnlyChanged;

    /// <summary>Whether only the tab row shows and the band waits for a tab to peek (the user's setting, <see cref="ShellSettings.TabsOnly"/>).</summary>
    public bool IsTabsOnly { get => GetValue(IsTabsOnlyProperty); set => SetValue(IsTabsOnlyProperty, value); }

    /// <summary>Whether the band peeks over the document (only with <see cref="IsTabsOnly"/>).</summary>
    public bool IsPeeking => _peeking;

    // The band is out of the window because of tabs only (its own bounds are stale then).
    private bool IsBandHiddenByTabsOnly => IsTabsOnly && !_peeking;

    /// <summary>
    /// Lets the band of the active tab peek over the document. Does nothing without <see cref="IsTabsOnly"/>, without an active tab, while the band
    /// is in no window or while it already peeks. A held band (<see cref="HoldBand"/>) is released first.
    /// </summary>
    public void Peek()
    {
        if (!IsTabsOnly || _peeking || ActiveTab is null || TopLevel.GetTopLevel(_band) is not { } root)
        {
            return;
        }

        ReleaseBand();
        _peeking = true;
        _peekRoot = root;
        _peekInput = NavigationMethod.Tab;
        root.AddHandler(KeyDownEvent, OnPeekKeyDown);
        root.AddHandler(KeyDownEvent, OnPeekKeyInput, RoutingStrategies.Tunnel, handledEventsToo: true);
        root.AddHandler(PointerPressedEvent, OnPeekPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        root.AddHandler(GotFocusEvent, OnPeekGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        root.SizeChanged += OnPeekRootSizeChanged;
        _frame?.SetCurrentValue(AppFrame.IsBandPeekingProperty, true);
        UpdateCurrentTab();

        // The key tips stand on the buttons of the band, which are on screen only now.
        root.UpdateLayout();
        RefreshBadges();
    }

    /// <summary>Ends the peek: the band leaves the document again. A keyboard focus inside the band goes to the active tab, by the way the user acted last during the peek (a click gives no keyboard ring). Does nothing while the band does not peek.</summary>
    public void EndPeek()
    {
        if (!_peeking)
        {
            return;
        }

        var focusInBand = IsInBand(_peekRoot?.FocusManager?.GetFocusedElement());
        _peeking = false;
        if (_peekRoot is { } root)
        {
            root.RemoveHandler(KeyDownEvent, OnPeekKeyDown);
            root.RemoveHandler(KeyDownEvent, OnPeekKeyInput);
            root.RemoveHandler(PointerPressedEvent, OnPeekPointerPressed);
            root.RemoveHandler(GotFocusEvent, OnPeekGotFocus);
            root.SizeChanged -= OnPeekRootSizeChanged;
            _peekRoot = null;
        }

        _frame?.SetCurrentValue(AppFrame.IsBandPeekingProperty, false);
        UpdateCurrentTab();
        if (focusInBand)
        {
            ActiveTabButton()?.Focus(_peekInput);
        }
    }

    private Button CreateTabsOnlyButton()
    {
        var button = new Button { Name = "PART_TabsOnly" };
        button.Classes.Add("ribbon-tabs-only");
        button.Click += (_, _) =>
        {
            var on = !IsTabsOnly;
            SetCurrentValue(IsTabsOnlyProperty, on);
            TabsOnlyChanged?.Invoke(on);
        };
        return button;
    }

    // The chevron says what it does: up hides the band ("Show the tabs only"), down shows it again.
    private void UpdateTabsOnlyButton()
    {
        var label = IsTabsOnly ? ShellStrings.RibbonShowBand : ShellStrings.RibbonTabsOnly;
        _tabsOnlyButton.Content = RibbonButton.CreateIcon(IsTabsOnly ? "Raffica.Icon.ChevronDown" : "Raffica.Icon.ChevronUp", 16);
        AutomationProperties.SetName(_tabsOnlyButton, label);
        ToolTip.SetTip(_tabsOnlyButton, new TooltipContent { Title = label });
    }

    private void OnTabsOnlyChanged()
    {
        if (!IsTabsOnly)
        {
            EndPeek();
        }
        else if (IsInBand(TopLevel.GetTopLevel(_band)?.FocusManager?.GetFocusedElement()))
        {
            // The band leaves the window: a keyboard focus in it would be lost.
            ActiveTabButton()?.Focus(NavigationMethod.Tab);
        }

        _frame?.SetCurrentValue(AppFrame.IsTabsOnlyProperty, IsTabsOnly);
        UpdateTabsOnlyButton();
        UpdateCurrentTab();
    }

    // A click on a tab with tabs only lets its band peek; a click on the tab whose band peeks ends the peek.
    private void OnTabClicked(RibbonTabButton button)
    {
        var peekedTab = _peeking && ReferenceEquals(button.Tab, ActiveTab);
        button.Select();
        if (!IsTabsOnly)
        {
            return;
        }

        if (peekedTab)
        {
            EndPeek();
        }
        else
        {
            Peek();
        }
    }

    // The active tab looks current (the sheet joined to the band) only while the band shows.
    private void UpdateCurrentTab()
    {
        var current = !IsTabsOnly || _peeking;
        foreach (var child in _tabStrip.Children)
        {
            if (child is RibbonTabButton tab)
            {
                tab.Classes.Set("current", current && tab.IsActive);
            }
        }
    }

    private RibbonTabButton? ActiveTabButton() =>
        _tabStrip.Children.OfType<RibbonTabButton>().FirstOrDefault(t => ReferenceEquals(t.Tab, ActiveTab));

    private bool IsInBand(object? element) => PopupOwners.SelfAndOwners(element).Any(e => ReferenceEquals(e, _band));

    private bool IsInBandOrTabRow(object? element) =>
        PopupOwners.SelfAndOwners(element).Any(e => ReferenceEquals(e, _band) || ReferenceEquals(e, _tabRow));

    private void OnPeekKeyDown(object? sender, KeyEventArgs e)
    {
        // A bubbling Esc that nothing took (an open list or the field codes take theirs first).
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            EndPeek();
            e.Handled = true;
        }
    }

    // A key while the band peeks: a focus the end of the peek moves goes as by the keyboard.
    private void OnPeekKeyInput(object? sender, KeyEventArgs e) => _peekInput = NavigationMethod.Tab;

    private void OnPeekPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _peekInput = NavigationMethod.Pointer;
        if (!IsInBandOrTabRow(e.Source))
        {
            EndPeek();
        }
    }

    private void OnPeekGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!IsInBandOrTabRow(e.Source))
        {
            EndPeek();
        }
    }

    private void OnPeekRootSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged || e.HeightChanged)
        {
            EndPeek();
        }
    }

    // While tabs only hides the band, the tab row (which spans the window as the band does) carries the width decision, so the band is right when it peeks.
    private void OnTabRowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && IsBandHiddenByTabsOnly && _frame is not null && WantsCompact() != _effectivelyCompact)
        {
            RebuildBand();
        }
    }
}
