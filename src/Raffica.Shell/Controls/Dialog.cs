using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Controls;

/// <summary>
/// A modal dialog (section 6 of the design spec): a header with the title and a close button, the body (the content) and a
/// footer on the band surface with the action buttons (build it with <see cref="CardFooter"/>). Show it in a <see cref="DialogHost"/>. The dialog never closes itself:
/// Esc and the close button raise <see cref="CancelRequested"/>, and the app decides. Tab and Shift+Tab cycle inside the dialog.
/// </summary>
public class Dialog : ContentControl
{
    /// <summary>The title in the header (15 px, 600).</summary>
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<Dialog, string?>(nameof(Title));

    /// <summary>The action buttons in the footer, build it with <see cref="CardFooter.Build"/> (primary first, cancel last, right-aligned). Null hides the footer.</summary>
    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<Dialog, object?>(nameof(Footer));

    private Button? _close;
    private Control? _footerBar;
    private readonly HashSet<Key> _down = [];

    public Dialog()
    {
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => _down.Remove(e.Key), RoutingStrategies.Tunnel);
        DetachedFromVisualTree += (_, _) => _down.Clear();
    }

    /// <summary>Raised by Esc and by the close button.</summary>
    public event EventHandler? CancelRequested;

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    /// <summary>
    /// The control a card starts on, when it is not the first of its body: the dialog host puts the focus there when it shows the card (a list gets it on its selected entry). A control that cannot take the focus then
    /// is ignored. A card sets this instead of calling Focus itself: when it attaches, its controls are not in the tree yet.
    /// </summary>
    public Control? InitialFocus { get; set; }

    /// <summary>
    /// Moves the focus to <see cref="InitialFocus"/>, else to the first control of the body, else to the default button of the footer (the card's safe or primary answer, wherever the
    /// footer order puts it), else to the first control of the footer, else to the close button.
    /// </summary>
    internal void FocusFirst()
    {
        var candidates = FocusableControls();
        bool InFooter(InputElement c) => _footerBar is not null && _footerBar.IsVisualAncestorOf(c);
        var own = InitialFocus is { } wanted ? candidates.FirstOrDefault(c => ReferenceEquals(c, wanted) || (c is Visual visual && wanted.IsVisualAncestorOf(visual))) : null;
        var first = own
            ?? candidates.FirstOrDefault(c => !ReferenceEquals(c, _close) && !InFooter(c))
            ?? candidates.OfType<Button>().FirstOrDefault(b => b.IsDefault && InFooter(b))
            ?? candidates.FirstOrDefault(c => !ReferenceEquals(c, _close))
            ?? candidates.FirstOrDefault();
        first?.Focus(NavigationMethod.Tab);
        (first as Control)?.BringIntoView();
    }

    internal void RaiseCancelRequested() => CancelRequested?.Invoke(this, EventArgs.Empty);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        if (_close is not null)
        {
            _close.Click -= OnCloseClick;
        }

        _footerBar = e.NameScope.Find<Control>("PART_FooterBar");
        _close = e.NameScope.Find<Button>("PART_Close");
        if (_close is not null)
        {
            AutomationProperties.SetName(_close, ShellStrings.Close);
            _close.Click += OnCloseClick;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
        {
            AutomationProperties.SetName(this, Title);
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => RaiseCancelRequested();

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        // A held Enter must not press a button again and again, nor the default button of the card: only the key going down counts (the key-up
        // clears it). Avalonia has no repeat flag on the event, so the dialog remembers which keys are down.
        if (e.Key == Key.Enter && !_down.Add(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            // An open select consumes Esc to close its list first.
            if (OpenSelectOf(e.Source) is not null)
            {
                return;
            }

            e.Handled = true;
            RaiseCancelRequested();
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is CheckBox or RadioButton or SegmentedControl or SegmentedControlItem)
        {
            // Space ticks a box; Enter answers the card, as it does everywhere else in it. A segmented choice is a row of radio buttons
            // (its list would take Enter for itself and leave the card open).
            e.Handled = true;
            if (FocusableControls().OfType<Button>().FirstOrDefault(b => b.IsDefault) is { } answer)
            {
                ControlAutomationPeer.CreatePeerForElement(answer).GetProvider<IInvokeProvider>()?.Invoke();
            }
        }
        else if (e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            e.Handled = true;
            MoveFocus(backwards: e.KeyModifiers == KeyModifiers.Shift);
        }
    }

    private void MoveFocus(bool backwards)
    {
        var current = FocusedElement();

        // Tab leaves an open drop-down list: the list closes and the focus goes on from its control.
        if (OpenSelectOf(current) is { } open)
        {
            open.IsDropDownOpen = false;
            current = open;
        }

        var candidates = FocusableControls();
        if (candidates.Count == 0)
        {
            return;
        }

        var index = candidates.FindIndex(c => ReferenceEquals(c, current));
        var next = index < 0
            ? (backwards ? candidates.Count - 1 : 0)
            : (index + (backwards ? candidates.Count - 1 : 1)) % candidates.Count;
        candidates[next].Focus(NavigationMethod.Tab);

        // The body scrolls: the control that got the focus must be in view (the layout may be stale after a content change).
        (candidates[next] as Control)?.BringIntoView();
    }

    private static ComboBox? OpenSelectOf(object? element) =>
        PopupOwners.SelfAndOwners(element).OfType<ComboBox>().FirstOrDefault(c => c.IsDropDownOpen);

    private IInputElement? FocusedElement() => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();

    /// <summary>The controls Tab can reach inside the dialog, in visual order. A list is one stop (the arrows move inside it): its entry with the focus, else the selected one, else the first.</summary>
    private List<InputElement> FocusableControls()
    {
        var all = this.GetVisualDescendants()
            .OfType<InputElement>()
            .Where(c => c.Focusable && c.IsTabStop && c.IsEffectivelyEnabled && c.IsEffectivelyVisible)
            .ToList();
        var focused = FocusedElement();
        var stops = new Dictionary<ListBox, ListBoxItem>();
        foreach (var entries in all.OfType<ListBoxItem>().GroupBy(ListOf))
        {
            if (entries.Key is { } list)
            {
                stops[list] = entries.FirstOrDefault(e => ReferenceEquals(e, focused))
                    ?? entries.FirstOrDefault(e => list.IndexFromContainer(e) == list.SelectedIndex)
                    ?? entries.MinBy(list.IndexFromContainer)!;
            }
        }

        return all.Where(c => c is not ListBoxItem entry || ListOf(entry) is not { } list || ReferenceEquals(stops[list], entry)).ToList();
    }

    private static ListBox? ListOf(ListBoxItem entry) => ItemsControl.ItemsControlFromItemContainer(entry) as ListBox;
}
