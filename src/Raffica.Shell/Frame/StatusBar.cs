using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// The status bar of an app, left to right: the <see cref="Leading"/> items, a note, the <see cref="Trailing"/> items and the zoom cluster (minus, slider,
/// plus and the value). The app fills the two live lists, usually with <see cref="StatusItem"/>s; the bar sets the separators between them. An item always
/// has the width it asks for; the note takes the free room, shrinks first and then ends in an ellipsis. It shows <see cref="Message"/>, else <see cref="Hint"/>, else
/// <see cref="FocusPane"/>, else <see cref="Context"/>. The value opens a menu of the <see cref="ZoomCommands"/>. The bar is one stop of the F6 ring while
/// it is on screen; inside it Tab and the left and right arrow keys move between the buttons.
/// </summary>
public class StatusBar : TemplatedControl, IPaneStop
{
    private const double ZoomMinimum = 10;
    private const double ZoomMaximum = 800;
    private const double ZoomStep = 10;

    /// <summary>What the app says about the place of the caret, for example the header or footer it is in; the note while nothing more urgent is shown.</summary>
    public static readonly StyledProperty<string?> ContextProperty = AvaloniaProperty.Register<StatusBar, string?>(nameof(Context));

    /// <summary>The stop of the F6 navigation, for example "Focus: Comments"; set only while pane navigation is active.</summary>
    public static readonly StyledProperty<string?> FocusPaneProperty = AvaloniaProperty.Register<StatusBar, string?>(nameof(FocusPane));

    /// <summary>Why something the user did in the bar was refused, for example a page number that does not exist; the most urgent note, drawn in the danger colour and read out by a screen reader.</summary>
    public static readonly StyledProperty<string?> MessageProperty = AvaloniaProperty.Register<StatusBar, string?>(nameof(Message));

    /// <summary>The hint of the field codes while Alt mode is on, or one of the app.</summary>
    public static readonly StyledProperty<string?> HintProperty = AvaloniaProperty.Register<StatusBar, string?>(nameof(Hint));

    /// <summary>The zoom value as text, for example "100%".</summary>
    public static readonly StyledProperty<string?> ZoomTextProperty = AvaloniaProperty.Register<StatusBar, string?>(nameof(ZoomText));

    /// <summary>The zoom in percent (10 to 800, the range of the viewer).</summary>
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<StatusBar, double>(nameof(Zoom), 100, coerce: (bar, v) => Math.Clamp(v, ZoomMinimum, ((StatusBar)bar).LargestZoom));

    /// <summary>Whether <see cref="Hint"/> is on show: it is set and <see cref="Message"/> is not.</summary>
    public static readonly DirectProperty<StatusBar, bool> IsHintShownProperty =
        AvaloniaProperty.RegisterDirect<StatusBar, bool>(nameof(IsHintShown), b => b._isHintShown);

    /// <summary>
    /// Whether the focus text is on show: <see cref="FocusPane"/> is set, <see cref="Hint"/> and <see cref="Message"/> are not. They share one slot, and
    /// when F6 navigation and the field-code hint coexist briefly the hint wins (it is the more transient and more urgent one).
    /// </summary>
    public static readonly DirectProperty<StatusBar, bool> IsFocusTextShownProperty =
        AvaloniaProperty.RegisterDirect<StatusBar, bool>(nameof(IsFocusTextShown), b => b._isFocusTextShown);

    /// <summary>Whether <see cref="Context"/> is on show: nothing else wants the slot.</summary>
    public static readonly DirectProperty<StatusBar, bool> IsContextShownProperty =
        AvaloniaProperty.RegisterDirect<StatusBar, bool>(nameof(IsContextShown), b => b._isContextShown);

    private static readonly string[] Notes = ["PART_HintText", "PART_FocusText", "PART_ContextText"];

    private readonly StatusItemRow _leading = new();
    private readonly StatusItemRow _trailing = new() { SeparatorAtEnd = true };
    private Border? _leadingHost;
    private Border? _trailingHost;
    private StatusItem? _zoomValue;
    private IReadOnlyList<CommandDefinition> _zoomCommands = [];
    private bool _isHintShown;
    private bool _isContextShown;
    private Slider? _slider;
    private bool _syncing;
    private bool _isFocusTextShown;

    // Whether the user used the bar with the pointer last, not with a key, and whether the part that was pressed does its work in place.
    private bool _byPointer;
    private bool _pressedInPlace;

    // The window that is asked for presses while the zoom menu is open.
    private TopLevel? _menuWindow;

    static StatusBar()
    {
        ZoomProperty.Changed.AddClassHandler<StatusBar>((bar, _) => bar.SyncSlider());
        ZoomTextProperty.Changed.AddClassHandler<StatusBar>((bar, _) => bar.UpdateZoomValue());
        FocusPaneProperty.Changed.AddClassHandler<StatusBar>((bar, _) => bar.UpdateNote());
        MessageProperty.Changed.AddClassHandler<StatusBar>((bar, _) => bar.UpdateNote());
        HintProperty.Changed.AddClassHandler<StatusBar>((bar, _) => bar.UpdateNote());
        ContextProperty.Changed.AddClassHandler<StatusBar>((bar, _) => bar.UpdateNote());
    }

    public StatusBar()
    {
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => _byPointer = false, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => OnReleased(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// Raised when the pointer is done in the bar and left the keyboard focus there: after a click on a part that does its work in place (the slider, an item of the class <c>switch</c> or
    /// <c>step</c>) and after a press that closed the zoom menu, on an entry or beside it. The app gives the focus to its document, or the next keys would go to a button. An item that
    /// opens something, the number of the page field, a menu that a key closed and a focus that came by a key keep it.
    /// </summary>
    public event Action? FocusReleased;

    /// <summary>Raised when the user changes the zoom with the slider or the buttons (not when the app sets <see cref="Zoom"/>).</summary>
    public event EventHandler<double>? ZoomChanged;

    /// <summary>Raised after an item of the bar or an entry of the zoom menu ran its command.</summary>
    public event Action<CommandDefinition>? CommandInvoked;

    /// <summary>The items at the left edge, in order; a live list.</summary>
    public AvaloniaList<Control> Leading => _leading.Children;

    /// <summary>The items in front of the zoom cluster, in order; a live list.</summary>
    public AvaloniaList<Control> Trailing => _trailing.Children;

    public string? Context { get => GetValue(ContextProperty); set => SetValue(ContextProperty, value); }

    public string? FocusPane { get => GetValue(FocusPaneProperty); set => SetValue(FocusPaneProperty, value); }

    public string? Message { get => GetValue(MessageProperty); set => SetValue(MessageProperty, value); }

    public string? Hint { get => GetValue(HintProperty); set => SetValue(HintProperty, value); }

    public bool IsHintShown => _isHintShown;

    public bool IsFocusTextShown => _isFocusTextShown;

    public bool IsContextShown => _isContextShown;

    /// <summary>The commands of the menu the zoom value opens. The menu is made when it first opens; without commands the value is plain text.</summary>
    public IReadOnlyList<CommandDefinition> ZoomCommands
    {
        get => _zoomCommands;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _zoomCommands = value;
            ZoomMenu?.Hide();
            ZoomMenu = null;
            UpdateZoomValue();
        }
    }

    public string? ZoomText { get => GetValue(ZoomTextProperty); set => SetValue(ZoomTextProperty, value); }

    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

    /// <summary>The largest zoom the user can choose, in percent; 800 unless the app has another one.</summary>
    public double LargestZoom
    {
        get;
        set
        {
            field = value;
            CoerceValue(ZoomProperty);
            if (_slider is not null)
            {
                _slider.Maximum = value;
            }
        }
    } = ZoomMaximum;

    /// <summary>
    /// The zoom that the plus button (true) and the minus button (false) go to from the one that is shown; null for steps of 10. The slider goes in steps of 10 always.
    /// </summary>
    public Func<double, bool, double>? NextZoom { get; set; }

    /// <inheritdoc />
    string IPaneItem.Name => ShellStrings.PaneStatusBar;

    /// <inheritdoc />
    bool IPaneItem.IsAvailable => PaneFocus.IsOnScreen(this);

    /// <inheritdoc />
    public bool IsPaneFocused { get; set; }

    /// <inheritdoc />
    public bool FocusFirst() => PaneFocus.FirstFocusable(this)?.Focus(NavigationMethod.Tab) ?? false;

    /// <summary>The menu of the zoom value, or null while it was never opened.</summary>
    internal MenuFlyout? ZoomMenu { get; private set; }

    /// <summary>How often the menu of the zoom value was made (it does not exist before it is first opened).</summary>
    internal int ZoomMenuBuildCount { get; private set; }

    /// <summary>Asks the commands of all items for their enabled and checked states again.</summary>
    public void RefreshStates()
    {
        foreach (var item in Leading.Concat(Trailing))
        {
            switch (item)
            {
                case StatusItem button:
                    button.RefreshState();
                    break;
                case StatusPageField page:
                    page.RefreshStates();
                    break;
            }
        }

        if (ZoomMenu is { IsOpen: true })
        {
            RefreshZoomMenu();
        }
    }

    /// <summary>
    /// Opens the menu of the <see cref="ZoomCommands"/> at <paramref name="at"/>, an item of the app that names the zoom; a click on the zoom value opens it there. The menu is made when it first
    /// opens; without commands nothing happens.
    /// </summary>
    public void OpenZoomMenu(Control at)
    {
        ArgumentNullException.ThrowIfNull(at);
        if (_zoomCommands.Count == 0)
        {
            return;
        }

        if (ZoomMenu is null)
        {
            ZoomMenu = new InputMenu(byPointer => _byPointer = byPointer) { Placement = PlacementMode.TopEdgeAlignedRight };
            ZoomMenu.Opened += (_, _) => WatchPresses(true);
            ZoomMenu.Closed += (_, _) => OnZoomMenuClosed();
            foreach (var command in _zoomCommands)
            {
                ZoomMenu.Items.Add(RibbonButton.CreateMenuItem(command, RunZoomCommand));
            }

            ZoomMenuBuildCount++;
        }

        RefreshZoomMenu();
        ZoomMenu.ShowAt(at);
    }

    /// <summary>Raises <see cref="CommandInvoked"/> for a command an item of the bar ran.</summary>
    internal void NotifyInvoked(CommandDefinition command) => CommandInvoked?.Invoke(command);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // The slider and the page number keep the arrow keys; a menu of the bar sends its keys here too and is not below it.
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right) || e.Source is not Button source || !this.IsVisualAncestorOf(source))
        {
            return;
        }

        var buttons = this.GetVisualDescendants().OfType<Button>().Where(b => b.Focusable && b.IsEffectivelyVisible && b.IsEffectivelyEnabled).ToList();
        var next = buttons.IndexOf(source) + (e.Key == Key.Right ? 1 : -1);
        if (next >= 0 && next < buttons.Count)
        {
            buttons[next].Focus(NavigationMethod.Directional);
        }

        e.Handled = true;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        if (_slider is not null)
        {
            _slider.ValueChanged -= OnSliderChanged;
        }

        _slider = e.NameScope.Find<Slider>("PART_ZoomSlider");
        if (_slider is not null)
        {
            _slider.Minimum = ZoomMinimum;
            _slider.Maximum = LargestZoom;
            _slider.TickFrequency = ZoomStep;
            _slider.IsSnapToTickEnabled = true;
            _slider.SmallChange = ZoomStep;
            _slider.LargeChange = ZoomStep;
            _slider.Value = Zoom;
            _slider.ValueChanged += OnSliderChanged;
            AutomationProperties.SetName(_slider, ShellStrings.ZoomLevel);
            ToolTip.SetTip(_slider, new TooltipContent { Title = ShellStrings.ZoomLevel });
        }

        foreach (var name in Notes)
        {
            if (e.NameScope.Find<TextBlock>(name) is { } note)
            {
                ExposeToAssistiveTechnology(note);
            }
        }

        Place(_leading, ref _leadingHost, e.NameScope.Find<Border>("PART_Leading"));
        Place(_trailing, ref _trailingHost, e.NameScope.Find<Border>("PART_Trailing"));

        if (_zoomValue is not null)
        {
            _zoomValue.Click -= OnZoomValueClick;
        }

        _zoomValue = e.NameScope.Find<StatusItem>("PART_ZoomValue");
        if (_zoomValue is not null)
        {
            _zoomValue.Click += OnZoomValueClick;
        }

        UpdateZoomValue();

        Hook(e, "PART_ZoomOut", ShellStrings.ZoomOut, isUp: false);
        Hook(e, "PART_ZoomIn", ShellStrings.ZoomIn, isUp: true);
    }

    // A TextBlock is plain text for assistive technology and left out of the control view. A note with a text is a control element named by that text
    // (the peer of a TextBlock names it by its text), so a screen reader finds it; an empty one is left out again. The notes change in place and are not
    // live regions: nothing is read out on its own while the user moves about.
    private static void ExposeToAssistiveTechnology(TextBlock note)
    {
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Off);
        Sync();
        note.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBlock.TextProperty)
            {
                Sync();
            }
        };

        void Sync() => AutomationProperties.SetAccessibilityView(note, string.IsNullOrEmpty(note.Text) ? AccessibilityView.Raw : AccessibilityView.Control);
    }

    private static void Place(StatusItemRow row, ref Border? host, Border? next)
    {
        if (host is not null)
        {
            host.Child = null;
        }

        host = next;
        if (host is not null)
        {
            host.Child = row;
        }
    }

    private void Hook(TemplateAppliedEventArgs e, string name, string label, bool isUp)
    {
        if (e.NameScope.Find<Button>(name) is not { } button)
        {
            return;
        }

        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, new TooltipContent { Title = label });
        button.Click += (_, _) =>
        {
            if (NextZoom is { } next)
            {
                ApplyUserZoom(next(Zoom, isUp));
            }
            else
            {
                UserZoom(Zoom + (isUp ? ZoomStep : -ZoomStep));
            }
        };
    }

    private void OnSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_syncing)
        {
            UserZoom(e.NewValue);
        }
    }

    // The user zooms in steps of 10: the slider snaps on a click or a key, a value set in code snaps here.
    private void UserZoom(double value) => ApplyUserZoom(Math.Round(value / ZoomStep, MidpointRounding.AwayFromZero) * ZoomStep);

    private void ApplyUserZoom(double value)
    {
        var clamped = Math.Clamp(value, ZoomMinimum, LargestZoom);
        SetCurrentValue(ZoomProperty, clamped);
        ZoomChanged?.Invoke(this, clamped);
    }

    private void UpdateNote()
    {
        var message = !string.IsNullOrEmpty(Message);
        var hint = !message && !string.IsNullOrEmpty(Hint);
        var focus = !message && !hint && !string.IsNullOrEmpty(FocusPane);
        SetAndRaise(IsHintShownProperty, ref _isHintShown, hint);
        SetAndRaise(IsFocusTextShownProperty, ref _isFocusTextShown, focus);
        SetAndRaise(IsContextShownProperty, ref _isContextShown, !message && !hint && !focus && !string.IsNullOrEmpty(Context));
    }

    // The value is a button only while it has a menu to open.
    private void UpdateZoomValue()
    {
        if (_zoomValue is not null)
        {
            AutomationProperties.SetName(_zoomValue, string.IsNullOrEmpty(ZoomText) ? ShellStrings.ZoomLevel : ShellStrings.ZoomMenu(ZoomText));
            _zoomValue.Focusable = _zoomCommands.Count > 0;
            _zoomValue.IsHitTestVisible = _zoomCommands.Count > 0;
        }
    }

    private void OnZoomValueClick(object? sender, RoutedEventArgs e)
    {
        if (_zoomValue is not null)
        {
            OpenZoomMenu(_zoomValue);
        }
    }

    // What is pressed decides, not what has the focus afterwards: a button that its own click turns off has handed the focus on by then.
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _byPointer = true;
        _pressedInPlace = false;
        foreach (var part in (e.Source as Visual)?.GetSelfAndVisualAncestors().TakeWhile(v => !ReferenceEquals(v, this)) ?? [])
        {
            if (part is Slider || (part is StatusItem item && (item.Classes.Contains("switch") || item.Classes.Contains("step"))))
            {
                _pressedInPlace = true;
                return;
            }
        }
    }

    private void OnReleased()
    {
        if (_pressedInPlace)
        {
            _pressedInPlace = false;
            Dispatcher.Post(ReleaseFocus, DispatcherPriority.Input);
        }
    }

    private void ReleaseFocus()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused && this.IsVisualAncestorOf(focused))
        {
            FocusReleased?.Invoke();
        }
    }

    private void RefreshZoomMenu()
    {
        RibbonButton.RefreshItems(ZoomMenu!.Items);
        foreach (var item in ZoomMenu.Items.OfType<MenuItem>())
        {
            if (item.Tag is CommandDefinition command)
            {
                DisabledReason.ApplyTitled(item, command, command.Name);
            }
        }
    }

    private void RunZoomCommand(CommandDefinition command)
    {
        if (command.IsEnabled)
        {
            command.Run?.Invoke();
            NotifyInvoked(command);
        }
    }

    // A press beside the open menu closes it and does not reach the bar: the window says that it was one.
    private void WatchPresses(bool watch)
    {
        _menuWindow?.RemoveHandler(PointerPressedEvent, OnPressedWithMenu);
        _menuWindow = watch ? TopLevel.GetTopLevel(this) : null;
        _menuWindow?.AddHandler(PointerPressedEvent, OnPressedWithMenu, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnPressedWithMenu(object? sender, PointerPressedEventArgs e) => _byPointer = true;

    private void OnZoomMenuClosed()
    {
        WatchPresses(false);
        if (_byPointer)
        {
            // The menu gives the focus back to the item it was opened from, which is done now.
            Dispatcher.Post(ReleaseFocus, DispatcherPriority.Input);
        }
    }

    private void SyncSlider()
    {
        if (_slider is null || _slider.Value == Zoom)
        {
            return;
        }

        _syncing = true;
        _slider.Value = Zoom;
        _syncing = false;
    }

    // A menu that says how the user acts in it: it stands in a window of its own, so its keys and presses do not reach the bar.
    private sealed class InputMenu(Action<bool> acted) : MenuFlyout
    {
        protected override Control CreatePresenter()
        {
            var presenter = base.CreatePresenter();
            presenter.AddHandler(PointerPressedEvent, (_, _) => acted(true), RoutingStrategies.Tunnel, handledEventsToo: true);
            presenter.AddHandler(KeyDownEvent, (_, _) => acted(false), RoutingStrategies.Tunnel, handledEventsToo: true);
            return presenter;
        }
    }
}
