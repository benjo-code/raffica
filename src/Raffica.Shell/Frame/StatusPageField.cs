using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// The page field of the <see cref="StatusBar"/>: the previous page button, "Page [n] of N" with a field to type the number in, and the next page button.
/// Enter asks for the typed page (<see cref="PageRequested"/>); a number that is not a page, or no number, goes nowhere and <see cref="Refused"/> tells why.
/// Esc and leaving the field bring the current page back. The field is as wide as the largest page number (at least three digits), so typing and turning
/// pages move nothing. <see cref="StatusBar.RefreshStates"/> and a change of page ask the two commands for their state again.
/// </summary>
public sealed class StatusPageField : TemplatedControl
{
    /// <summary>The current page, from 1.</summary>
    public static readonly StyledProperty<int> PageProperty = AvaloniaProperty.Register<StatusPageField, int>(nameof(Page), 1);

    /// <summary>The number of pages.</summary>
    public static readonly StyledProperty<int> PageCountProperty = AvaloniaProperty.Register<StatusPageField, int>(nameof(PageCount), 1);

    private const int MinDigits = 3;

    private CommandDefinition? _previous;
    private CommandDefinition? _next;
    private StatusItem? _previousButton;
    private StatusItem? _nextButton;
    private TextBox? _field;
    private TextBlock? _digits;
    private TextBlock? _after;
    private bool _syncing;

    // The user changed the number and has neither gone there nor given up.
    private bool _editing;

    static StatusPageField()
    {
        PageProperty.Changed.AddClassHandler<StatusPageField>((field, _) => field.OnPageChanged());
        PageCountProperty.Changed.AddClassHandler<StatusPageField>((field, _) => field.OnPageChanged());
    }

    /// <summary>Raised with the page (from 1 to <see cref="PageCount"/>) the user typed and confirmed. The app goes there and sets <see cref="Page"/>.</summary>
    public event Action<int>? PageRequested;

    /// <summary>Raised with the reason, in the UI language, when what the user typed is not a page of the document.</summary>
    public event Action<string>? Refused;

    public int Page { get => GetValue(PageProperty); set => SetValue(PageProperty, value); }

    public int PageCount { get => GetValue(PageCountProperty); set => SetValue(PageCountProperty, value); }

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
        _previousButton?.RefreshState();
        _nextButton?.RefreshState();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_field is not null)
        {
            _field.KeyDown -= OnFieldKeyDown;
            _field.PropertyChanged -= OnFieldPropertyChanged;
            _field.LostFocus -= OnFieldLostFocus;
        }

        _previousButton = e.NameScope.Find<StatusItem>("PART_Previous");
        _nextButton = e.NameScope.Find<StatusItem>("PART_Next");
        _digits = e.NameScope.Find<TextBlock>("PART_Digits");
        _after = e.NameScope.Find<TextBlock>("PART_After");
        _field = e.NameScope.Find<TextBox>("PART_Field");
        Assign(_previousButton, _previous);
        Assign(_nextButton, _next);
        if (e.NameScope.Find<TextBlock>("PART_Before") is { } before)
        {
            before.Text = ShellStrings.StatusPageBefore;
        }

        _editing = false;
        OnPageChanged();
        if (_field is not null)
        {
            AutomationProperties.SetName(_field, ShellStrings.StatusPageField);
            _field.KeyDown += OnFieldKeyDown;
            _field.PropertyChanged += OnFieldPropertyChanged;
            _field.LostFocus += OnFieldLostFocus;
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

    private void OnPageChanged()
    {
        if (_digits is not null)
        {
            _digits.Text = new string('0', Math.Max(MinDigits, PageCount.ToString(CultureInfo.InvariantCulture).Length));
        }

        var after = ShellStrings.StatusPageAfter(PageCount);
        if (_after is not null)
        {
            _after.Text = after;
        }

        if (_field is not null)
        {
            AutomationProperties.SetHelpText(_field, after);
        }

        if (!_editing)
        {
            ShowPage();
        }

        RefreshStates();
    }

    private void ShowPage()
    {
        _editing = false;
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
        }
    }

    private void OnFieldLostFocus(object? sender, RoutedEventArgs e)
    {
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
        _editing = true;
        _field?.SelectAll();
        Refused?.Invoke(ShellStrings.StatusPageRefused(PageCount));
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
