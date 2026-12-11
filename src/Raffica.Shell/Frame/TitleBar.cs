using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// The title bar of the app frame (B1 spec 4.3 and 5, item 1), 36 px on the board. Its parts stand in a fixed order at fixed places
/// (<see cref="TitleBarMetrics"/>), so no app can move them: the <see cref="Spine"/> label (92 px, always there), after 4 px the
/// <see cref="QuickAccess"/> buttons (Save, Undo, Redo; hidden with <see cref="ShowQuickAccess"/>), after 4 px a 1 x 18 px rule
/// (<c>PART_Rule</c>, gone with quick access), after 4 px the document chips (<see cref="Tabs"/>), the command <see cref="Search"/>
/// (280 px, giving way first down to 180 when the window gets narrow), the optional <see cref="Trailing"/> content and, on Windows and Linux,
/// the three caption buttons of 46 x 36 (<see cref="ShowCaptionButtons"/>; the close button has the same neutral hover as the others, never
/// red). On macOS the system draws the window buttons, so every part moves right by <see cref="LeadingInset"/> = 80 px, except in full
/// screen (<see cref="EffectiveInset"/>). The bar draws the window chrome itself: once it is in a window it sets <c>Window.WindowDecorations</c>
/// to <see cref="WindowDecorations.BorderOnly"/> (no system title bar, but the border with its resize grips; macOS keeps the system
/// title bar behind the content) and marks its parts with <see cref="WindowDecorationProperties.ElementRoleProperty"/>: the bar itself
/// is the drag area (<see cref="WindowDecorationsElementRole.TitleBar"/>), the spine label, the quick-access buttons, the chips and their
/// buttons and the search field are <see cref="WindowDecorationsElementRole.User"/> elements that receive input, the caption buttons carry
/// their button roles.
/// </summary>
public class TitleBar : TemplatedControl
{
    private const double MacInset = 80;
    private const double Gap = 4;
    private const double RuleHeight = 18;
    private const double SearchGap = 8;

    // The chips keep room for one chip of the minimum width with the "+" and the list button before the search field gives way.
    private const double ChipMin = TitleBarMetrics.ChipMin;
    private const double ChipButton = TitleBarMetrics.ChipButton;
    private const double ChipsRoom = ChipMin + 2 * ChipButton;
    private const double CaptionButtonWidth = 46;

    public static readonly StyledProperty<object?> TrailingProperty = AvaloniaProperty.Register<TitleBar, object?>(nameof(Trailing));
    public static readonly StyledProperty<bool> ShowCaptionButtonsProperty = AvaloniaProperty.Register<TitleBar, bool>(nameof(ShowCaptionButtons), !OperatingSystem.IsMacOS());
    public static readonly StyledProperty<double> LeadingInsetProperty = AvaloniaProperty.Register<TitleBar, double>(nameof(LeadingInset), OperatingSystem.IsMacOS() ? MacInset : 0);
    public static readonly StyledProperty<bool> ShowQuickAccessProperty = AvaloniaProperty.Register<TitleBar, bool>(nameof(ShowQuickAccess), true);

    private static readonly Geometry MaximizeGlyph = Geometry.Parse("M5 5h14v14H5z");
    private static readonly Geometry RestoreGlyph = Geometry.Parse("M8 8V4h12v12h-4 M4 8h12v12H4z");

    private readonly ColumnDefinition _insetColumn = new(0, GridUnitType.Pixel);
    private readonly ColumnDefinition _searchColumn = new(TitleBarMetrics.SearchMax + SearchGap, GridUnitType.Pixel);
    private readonly Border _rule = new() { Name = "PART_Rule", Width = 1, Height = RuleHeight, Margin = new Thickness(Gap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly ContentPresenter _trailing = new() { Name = "PART_Trailing", VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _caption = new() { Name = "PART_Caption", Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
    private readonly Button _minimize;
    private readonly Button _maximize;
    private readonly Button _close;
    private readonly StrokeIcon _maximizeIcon = new() { Size = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Data = MaximizeGlyph };
    private Border? _host;
    private Window? _window;

    static TitleBar()
    {
        TrailingProperty.Changed.AddClassHandler<TitleBar>((bar, e) =>
        {
            bar._trailing.Content = e.NewValue;
            bar.InvalidateMeasure();
        });
        ShowCaptionButtonsProperty.Changed.AddClassHandler<TitleBar>((bar, e) =>
        {
            bar._caption.IsVisible = e.GetNewValue<bool>();
            bar.InvalidateMeasure();
        });
        LeadingInsetProperty.Changed.AddClassHandler<TitleBar>((bar, _) => bar.ApplyInset());
        ShowQuickAccessProperty.Changed.AddClassHandler<TitleBar>((bar, _) => bar.ApplyQuickAccess());
    }

    public TitleBar()
    {
        Spine = new SpineLabel { Name = "PART_Spine" };
        QuickAccess = new QuickAccessBar { Name = "PART_QuickAccess", Margin = new Thickness(Gap, 0, 0, 0) };
        Tabs = new DocumentTabs { Name = "PART_Tabs", VerticalAlignment = VerticalAlignment.Center };
        Search = new SearchField { Name = "PART_Search", VerticalAlignment = VerticalAlignment.Center };
        _rule.Classes.Add("title-bar-rule");

        _minimize = CaptionButton("PART_CaptionMinimize", RibbonButton.CreateIcon("Raffica.Icon.Minus", 16), ShellStrings.Minimize, WindowDecorationsElementRole.MinimizeButton);
        _maximize = CaptionButton("PART_CaptionMaximize", _maximizeIcon, ShellStrings.Maximize, WindowDecorationsElementRole.MaximizeButton);
        _close = CaptionButton("PART_CaptionClose", RibbonButton.CreateIcon("Raffica.Icon.X", 16), ShellStrings.Close, WindowDecorationsElementRole.CloseButton);
        _caption.Children.Add(_minimize);
        _caption.Children.Add(_maximize);
        _caption.Children.Add(_close);
        _caption.IsVisible = ShowCaptionButtons;
        _insetColumn.Width = new GridLength(CurrentInset);
        ApplyQuickAccess();

        _minimize.Click += (_, _) =>
        {
            if (_window is not null)
            {
                _window.WindowState = WindowState.Minimized;
            }
        };
        _maximize.Click += (_, _) =>
        {
            if (_window is not null)
            {
                _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }
        };
        _close.Click += (_, _) => _window?.Close();
    }

    /// <summary>
    /// Optional content between the search field and the caption buttons (an app's status button, for example). Empty by default,
    /// in which case the slot takes no room and the bar looks as it did without it.
    /// </summary>
    public object? Trailing { get => GetValue(TrailingProperty); set => SetValue(TrailingProperty, value); }

    /// <summary>Whether the minimize, maximize and close buttons are drawn: yes on Windows and Linux, no on macOS.</summary>
    public bool ShowCaptionButtons { get => GetValue(ShowCaptionButtonsProperty); set => SetValue(ShowCaptionButtonsProperty, value); }

    /// <summary>Free space at the left for the system window buttons: 80 px on macOS, none elsewhere.</summary>
    public double LeadingInset { get => GetValue(LeadingInsetProperty); set => SetValue(LeadingInsetProperty, value); }

    /// <summary>Whether the quick-access buttons and the rule after them show (true by default; Start hides them). The spine label stays, and the chips then start 4 px after it.</summary>
    public bool ShowQuickAccess { get => GetValue(ShowQuickAccessProperty); set => SetValue(ShowQuickAccessProperty, value); }

    /// <summary>The spine label at the left edge (after the inset); the app sets its word and name and handles its click.</summary>
    public SpineLabel Spine { get; }

    /// <summary>The quick-access buttons after the spine label; the app gives them their commands.</summary>
    public QuickAccessBar QuickAccess { get; }

    public DocumentTabs Tabs { get; }

    public SearchField Search { get; }

    /// <summary>Whether the bar follows the macOS rule for full screen (<see cref="EffectiveInset"/>); the platform's answer, which tests change.</summary>
    internal bool IsMacOs
    {
        get;
        set
        {
            field = value;
            ApplyInset();
        }
    } = OperatingSystem.IsMacOS();

    /// <summary>Asks the commands of the quick-access buttons again whether they are enabled (see <see cref="QuickAccessBar.RefreshStates"/>).</summary>
    public void RefreshCommandStates() => QuickAccess.RefreshStates();

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_host is not null)
        {
            _host.Child = null;
        }

        _host = e.NameScope.Find<Border>("PART_Host");
        if (_host is null)
        {
            return;
        }

        var grid = new Grid
        {
            ColumnDefinitions =
            [
                _insetColumn,
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                _searchColumn,
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            ],
        };
        Place(grid, Spine, 1);
        Place(grid, QuickAccess, 2);
        Place(grid, _rule, 3);
        Tabs.Margin = new Thickness(Gap, 0, 8, 0);
        Place(grid, Tabs, 4);
        Search.Margin = new Thickness(0, 0, SearchGap, 0);
        Place(grid, Search, 5);
        _trailing.Content = Trailing;
        Place(grid, _trailing, 6);
        Place(grid, _caption, 7);
        _host.Child = grid;
        WindowDecorationProperties.SetElementRole(_host, WindowDecorationsElementRole.TitleBar);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // The search field is flex 0 1 280 with a minimum of 180: it gives way only after the chips have kept the room of one chip of the
        // minimum width with the "+" and the list button.
        if (_host?.Child is not null && !double.IsInfinity(availableSize.Width))
        {
            var unbounded = new Size(double.PositiveInfinity, availableSize.Height);
            Spine.Measure(unbounded);
            _trailing.Measure(unbounded);
            var taken = CurrentInset + Spine.DesiredSize.Width + Tabs.Margin.Left + Tabs.Margin.Right + Search.Margin.Right + _trailing.DesiredSize.Width
                + (ShowCaptionButtons ? 3 * CaptionButtonWidth : 0);
            if (ShowQuickAccess)
            {
                QuickAccess.Measure(unbounded);
                _rule.Measure(unbounded);
                taken += QuickAccess.DesiredSize.Width + _rule.DesiredSize.Width;
            }

            var search = Math.Clamp(availableSize.Width - taken - ChipsRoom, TitleBarMetrics.SearchMin, TitleBarMetrics.SearchMax);
            _searchColumn.Width = new GridLength(search + Search.Margin.Right);
        }

        return base.MeasureOverride(availableSize);
    }

    /// <summary>
    /// Gives <paramref name="window"/> its chrome (no system title bar, the client area extended over it) before it has a size. The bar does the same when it is attached
    /// to the visual tree, which happens when the window is shown; a size set before that would be a size for the system chrome, and the window would grow by the height of
    /// the title bar that is then taken away (30 px at 100 % on Windows, on every start with a remembered size).
    /// </summary>
    public static void PrepareWindow(Window window, bool showCaptionButtons = true)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (showCaptionButtons && !OperatingSystem.IsMacOS())
        {
            window.WindowDecorations = WindowDecorations.BorderOnly;
        }

        window.ExtendClientAreaToDecorationsHint = true;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            _window = window;
            PrepareWindow(window, ShowCaptionButtons);
            window.PropertyChanged += OnWindowPropertyChanged;
            UpdateMaximizeButton();
            ApplyInset();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty)
        {
            UpdateMaximizeButton();
            ApplyInset();
        }
    }

    /// <summary>
    /// The width the bar keeps free on the left: <paramref name="inset"/>, except in full screen on macOS, where the system hides the window buttons and the
    /// column would be an empty gap.
    /// </summary>
    public static double EffectiveInset(double inset, WindowState state, bool macOs) =>
        macOs && state == WindowState.FullScreen ? 0 : inset;

    private double CurrentInset => EffectiveInset(LeadingInset, _window?.WindowState ?? WindowState.Normal, IsMacOs);

    private void ApplyInset()
    {
        _insetColumn.Width = new GridLength(CurrentInset);
        InvalidateMeasure();
    }

    private void ApplyQuickAccess()
    {
        QuickAccess.IsVisible = ShowQuickAccess;
        _rule.IsVisible = ShowQuickAccess;
        InvalidateMeasure();
    }

    private void UpdateMaximizeButton()
    {
        var maximized = _window?.WindowState == WindowState.Maximized;
        var name = maximized ? ShellStrings.Restore : ShellStrings.Maximize;
        _maximizeIcon.Data = maximized ? RestoreGlyph : MaximizeGlyph;
        AutomationProperties.SetName(_maximize, name);
        ToolTip.SetTip(_maximize, name);
    }

    private static void Place(Grid grid, Control child, int column)
    {
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }

    private static Button CaptionButton(string name, Control icon, string label, WindowDecorationsElementRole role)
    {
        var button = new Button { Name = name, Content = icon };
        button.Classes.Add("caption-button");
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        WindowDecorationProperties.SetElementRole(button, role);
        return button;
    }
}
