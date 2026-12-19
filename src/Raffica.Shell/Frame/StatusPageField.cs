using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// The page field of the <see cref="StatusBar"/>: the previous page button, "Page [n] of N" with a field to type the number in, and the next page button.
/// Enter asks for the typed page (<see cref="PageRequested"/>); a number that is not a page, or no number, goes nowhere and <see cref="Refused"/> tells why.
/// Esc and leaving the field bring the current page back. The field is as wide as the largest page number (at least three digits), so typing and turning
/// pages move nothing. A click that brings the focus into the field selects the number, so the next one typed replaces it; a button that is disabled while it
/// has the focus (the last page is reached) hands it to the field. <see cref="StatusBar.RefreshStates"/> asks the two commands for their state again, and so does a page that reaches or leaves the first or the last one.
/// While <see cref="IsDeferred"/> the field shows "Page n of N" as plain text in exactly the room of the live field and makes neither the box nor the two buttons.
/// </summary>
public sealed class StatusPageField : TemplatedControl
{
    /// <summary>The current page, from 1.</summary>
    public static readonly StyledProperty<int> PageProperty = AvaloniaProperty.Register<StatusPageField, int>(nameof(Page), 1);

    /// <summary>The number of pages.</summary>
    public static readonly StyledProperty<int> PageCountProperty = AvaloniaProperty.Register<StatusPageField, int>(nameof(PageCount), 1);

    /// <summary>
    /// Whether the field waits to be made (pseudo-class <c>:deferred</c>): it shows the page as plain text in the room the live field takes, so nothing beside it moves when it turns live.
    /// An app sets it until its first page is drawn, so the frame of that page does not make the box and the buttons.
    /// </summary>
    public static readonly StyledProperty<bool> IsDeferredProperty = AvaloniaProperty.Register<StatusPageField, bool>(nameof(IsDeferred));

    private const int MinDigits = 3;

    private CommandDefinition? _previous;
    private CommandDefinition? _next;
    private StatusItem? _previousButton;
    private StatusItem? _nextButton;
    private TextBox? _field;
    private TextBlock? _number;
    private TextBlock? _digits;
    private TextBlock? _after;
    private bool _syncing;

    // The user changed the number and has neither gone there nor given up.
    private bool _editing;

    // What was typed was refused, and the reason still holds.
    private bool _refused;

    // Whether the page was the first and the last one when the two commands were asked last.
    private (bool First, bool Last) _ends;

    // The press that brought the focus into the field is still down.
    private bool _entering;

    static StatusPageField()
    {
        PageProperty.Changed.AddClassHandler<StatusPageField>((field, _) => field.OnPageChanged());
        PageCountProperty.Changed.AddClassHandler<StatusPageField>((field, _) =>
        {
            field.ShowCount();
            field.OnPageChanged();
        });
        IsDeferredProperty.Changed.AddClassHandler<StatusPageField>((field, e) => field.PseudoClasses.Set(":deferred", e.GetNewValue<bool>()));
    }

    /// <summary>Raised with the page (from 1 to <see cref="PageCount"/>) the user typed and confirmed. The app goes there and sets <see cref="Page"/>.</summary>
    public event Action<int>? PageRequested;

    /// <summary>Raised with the reason, in the UI language, when what the user typed is not a page of the document. The reason is the help text of the field while it holds.</summary>
    public event Action<string>? Refused;

    /// <summary>Raised when the reason of the last <see cref="Refused"/> no longer holds: the user typed on, gave up, left the field or went to a page, or the page changed.</summary>
    public event Action? RefusalEnded;

    public int Page { get => GetValue(PageProperty); set => SetValue(PageProperty, value); }

    public int PageCount { get => GetValue(PageCountProperty); set => SetValue(PageCountProperty, value); }

    /// <summary>Whether the field waits to be made: plain text in the room of the live field, no box and no buttons.</summary>
    public bool IsDeferred { get => GetValue(IsDeferredProperty); set => SetValue(IsDeferredProperty, value); }

    /// <summary>The command of the button in front of the field; it brings the name, the icon and the reason while it is disabled.</summary>
    public CommandDefinition? Previous
    {
        get => _previous;
        set
        {
            _previous = value;
            Assign(_previousButton, value);
        }
    }

    /// <summary>The command of the button behind the field.</summary>
    public CommandDefinition? Next
    {
        get => _next;
        set
        {
            _next = value;
            Assign(_nextButton, value);
        }
    }

    /// <summary>Asks the two commands for their state again.</summary>
    internal void RefreshStates()
    {
        var focused = _previousButton is { IsFocused: true } ? _previousButton : _nextButton is { IsFocused: true } ? _nextButton : null;
        var method = focused?.Classes.Contains(":focus-visible") is true ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        _previousButton?.RefreshState();
        _nextButton?.RefreshState();
        if (focused is { IsEnabled: false })
        {
            // A new page and a new number of pages come one after the other: the button may be enabled again before the turn ends.
            Dispatcher.Post(() => KeepFocus(focused, method), DispatcherPriority.Input);
        }
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_field is not null)
        {
            _field.KeyDown -= OnFieldKeyDown;
            _field.PropertyChanged -= OnFieldPropertyChanged;
            _field.GotFocus -= OnFieldGotFocus;
            _field.LostFocus -= OnFieldLostFocus;
            _field.RemoveHandler(PointerReleasedEvent, OnFieldPointerReleased);
        }

        _previousButton = e.NameScope.Find<StatusItem>("PART_Previous");
        _nextButton = e.NameScope.Find<StatusItem>("PART_Next");
        _digits = e.NameScope.Find<TextBlock>("PART_Digits");
        _after = e.NameScope.Find<TextBlock>("PART_After");
        _field = e.NameScope.Find<TextBox>("PART_Field");
        _number = e.NameScope.Find<TextBlock>("PART_Number");
        Assign(_previousButton, _previous);
        Assign(_nextButton, _next);
        if (e.NameScope.Find<TextBlock>("PART_Before") is { } before)
        {
            before.Text = ShellStrings.StatusPageBefore;
        }

        _editing = false;
        ShowCount();
        OnPageChanged();
        if (_field is not null)
        {
            AutomationProperties.SetName(_field, ShellStrings.StatusPageField);
            _field.KeyDown += OnFieldKeyDown;
            _field.PropertyChanged += OnFieldPropertyChanged;
            _field.GotFocus += OnFieldGotFocus;
            _field.LostFocus += OnFieldLostFocus;
            _field.AddHandler(PointerReleasedEvent, OnFieldPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        }
    }

    private static void Assign(StatusItem? button, CommandDefinition? command)
    {
        if (button is not null)
        {
            button.IconKey = command?.IconKey;
            button.Command = command;
            button.IsVisible = command is not null;
        }
    }

    // The button lost the focus because it was disabled. It gets it back when it can take it, else the field does, so the keyboard stays in the bar.
    private void KeepFocus(StatusItem button, NavigationMethod method)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not null)
        {
            return;
        }

        if (button.IsEffectivelyEnabled)
        {
            button.Focus(method);
        }
        else if (_field?.Focus(method) is true)
        {
            _field.SelectAll();
        }
    }

    // What follows the number of pages alone: the width of the field, "of N" and the help text.
    private void ShowCount()
    {
        if (_digits is not null)
        {
            _digits.Text = new string('0', Math.Max(MinDigits, PageCount.ToString(CultureInfo.InvariantCulture).Length));
        }

        if (_after is not null)
        {
            _after.Text = ShellStrings.StatusPageAfter(PageCount);
        }

        UpdateHelp(null);
    }

    private void OnPageChanged()
    {
        EndRefusal();
        if (!_editing)
        {
            ShowPage();
        }

        // The steps can only turn on or off where an end of the document is reached or left; the view reports a page of every scrolled stretch.
        var ends = (Page <= 1, Page >= PageCount);
        if (ends != _ends)
        {
            _ends = ends;
            RefreshStates();
        }
    }

    // The field tells its reader how many pages there are, or why what was typed is none of them.
    private void UpdateHelp(string? refusal)
    {
        if (_field is not null)
        {
            AutomationProperties.SetHelpText(_field, refusal ?? ShellStrings.StatusPageAfter(PageCount));
        }
    }

    private void EndRefusal()
    {
        if (_refused)
        {
            _refused = false;
            UpdateHelp(null);
            RefusalEnded?.Invoke();
        }
    }

    private void ShowPage()
    {
        _editing = false;
        EndRefusal();
        if (_number is not null)
        {
            _number.Text = Page.ToString(CultureInfo.InvariantCulture);
        }

        if (_field is null)
        {
            return;
        }

        _syncing = true;
        _field.Text = Page.ToString(CultureInfo.InvariantCulture);
        _syncing = false;
        if (_field.IsFocused)
        {
            // The next number typed replaces this one.
            _field.SelectAll();
        }
    }

    private void OnFieldPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.TextProperty && !_syncing)
        {
            _editing = true;
            EndRefusal();
        }
    }

    private void OnFieldGotFocus(object? sender, FocusChangedEventArgs e) => _entering = e.NavigationMethod == NavigationMethod.Pointer;

    private void OnFieldPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Only now: the press places the caret. Digits the user dragged over stay selected.
        if (_entering && _field is { SelectedText.Length: 0 } field)
        {
            field.SelectAll();
        }

        _entering = false;
    }

    private void OnFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        _entering = false;

        // The context menu of the field takes the focus and gives it back.
        if (_field?.ContextFlyout is not { IsOpen: true })
        {
            ShowPage();
        }
    }

    private void OnFieldKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Confirm();
        }
        else if (e.Key == Key.Escape && _editing)
        {
            e.Handled = true;
            ShowPage();
        }
    }

    private void Confirm()
    {
        if (int.TryParse(_field?.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page >= 1 && page <= PageCount)
        {
            _editing = false;
            PageRequested?.Invoke(page);
            ShowPage();
            return;
        }

        // What was typed stays, so the user sees what was refused; it counts as typed until Esc or another number.
        EndRefusal();
        _editing = true;
        _refused = true;
        _field?.SelectAll();
        var reason = ShellStrings.StatusPageRefused(PageCount);
        UpdateHelp(reason);
        Refused?.Invoke(reason);
    }
}

/// <summary>Holds the field of a <see cref="StatusPageField"/>: as wide as its first child (the widest number, not drawn), whatever the second one (the box) holds.</summary>
internal sealed class StatusPageBox : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children is not [var digits, var box])
        {
            return base.MeasureOverride(availableSize);
        }

        digits.Measure(Size.Infinity);
        box.Measure(new Size(digits.DesiredSize.Width, double.PositiveInfinity));
        return new Size(digits.DesiredSize.Width, box.DesiredSize.Height);
    }
}
