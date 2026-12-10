using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// The command search of the title bar (B1 spec 5, item 1): 26 px high with a magnifier, the placeholder and, while the field is empty and
/// not focused, a keycap at its right end that names the shortcut (the tooltip names it too). Typing lists the commands of <see cref="Source"/> whose name matches (<see cref="CommandMatcher"/>)
/// in a popup of 28 px rows, name on the left and shortcut on the right. Up and Down move the choice, Enter or a click raises
/// <see cref="CommandChosen"/>, Escape closes the list and keeps the text. Search finds commands; it is never the only path to one.
/// </summary>
public class SearchField : TemplatedControl
{
    private const int MaxVisibleRows = 8;
    private const int MaxEntriesPerGroup = 8;

    public static readonly StyledProperty<RibbonDefinition?> SourceProperty = AvaloniaProperty.Register<SearchField, RibbonDefinition?>(nameof(Source));

    public static readonly StyledProperty<Func<string, IReadOnlyList<SearchEntry>>?> ExtraResultsProperty =
        AvaloniaProperty.Register<SearchField, Func<string, IReadOnlyList<SearchEntry>>?>(nameof(ExtraResults));

    private readonly StackPanel _list = new();
    private readonly Border _results;
    private readonly TextBlock _noResults;
    private readonly TextBlock _keycapText = new() { Name = "PART_KeycapText", VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _keycap;
    private readonly List<SearchResultRow> _rows = [];
    private TextBox? _input;
    private Popup? _popup;
    private int _active;
    private PixelPoint? _restAt;
    private long _builtAt;
    private bool _clearing;

    public SearchField()
    {
        _noResults = new TextBlock { Text = ShellStrings.SearchNoResults, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        _noResults.Classes.Add("search-empty");
        _results = new Border { Name = "PART_Results", Child = new ScrollViewer { Name = "PART_ResultsScroll", MaxHeight = MaxVisibleRows * 32, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new StackPanel { Children = { _list, _noResults } } } };
        _results.Classes.Add("search-results");
        _keycap = new Border { Name = "PART_Keycap", Child = _keycapText, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        _keycap.Classes.Add("search-keycap");
        // The keycap repeats the tooltip and the placeholder names the field: a screen reader does not read it.
        AutomationProperties.SetAccessibilityView(_keycap, AccessibilityView.Raw);
        _keycapText.Text = KeycapText(SearchShortcut.CtrlK);
        ToolTip.SetTip(this, CreateTooltip());
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.User);
        FieldCodeBadge.SetCode(this, "Q");
    }

    /// <summary>Raised when the user picks a command from the list; the app runs it.</summary>
    public event Action<CommandDefinition>? CommandChosen;

    /// <summary>The ribbon whose commands are searched.</summary>
    public RibbonDefinition? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>
    /// Optional provider of more results than the commands (pages, bookmarks, ...), called with the non-empty query. Its entries are
    /// listed after the commands under their <see cref="SearchEntry.Group"/> heading, at most eight per group.
    /// </summary>
    public Func<string, IReadOnlyList<SearchEntry>>? ExtraResults { get => GetValue(ExtraResultsProperty); set => SetValue(ExtraResultsProperty, value); }

    /// <summary>The key the app made the search field's shortcut (<see cref="FrameKeys.Attach"/> sets it); the tooltip names it.</summary>
    public SearchShortcut Shortcut
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                ToolTip.SetTip(this, CreateTooltip(value));
                _keycapText.Text = KeycapText(value);
            }
        }
    }

    /// <summary>The tooltip: "Search (Ctrl+K)" / "Suchen (Strg+K)", the shortcut written by <see cref="KeyNames"/> (Cmd+K on macOS; for <see cref="SearchShortcut.AltQ"/> "Alt+Q", Shift+Cmd+K on macOS).</summary>
    internal static TooltipContent CreateTooltip(SearchShortcut shortcut = SearchShortcut.CtrlK) =>
        new() { Title = ShellStrings.SearchTooltip(KeycapText(shortcut)) };

    /// <summary>The shortcut as the UI writes it ("Ctrl+K", "Strg+K", "Alt+Q", "⌘K"): the text of the keycap and of the tooltip.</summary>
    private static string KeycapText(SearchShortcut shortcut) => KeyNames.Format(FrameKeys.TextOf(shortcut, OperatingSystem.IsMacOS()), ShellStrings.Culture);

    /// <summary>Puts the keyboard focus into the field and selects its text.</summary>
    public void FocusAndSelect()
    {
        ApplyTemplate();
        if (_input is null)
        {
            return;
        }

        _input.Focus(NavigationMethod.Tab);
        _input.SelectAll();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FieldCodeBadge.HasBadgeProperty)
        {
            UpdateKeycap();
        }
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_input is not null)
        {
            _input.RemoveHandler(KeyDownEvent, OnInputKeyDown);
            _input.TextChanged -= OnTextChanged;
            _input.LostFocus -= OnLostFocus;
            _input.GotFocus -= OnInputFocusChanged;
            _input.LostFocus -= OnInputFocusChanged;
            _input.InnerRightContent = null;
        }

        _input = e.NameScope.Find<TextBox>("PART_Input");
        _popup = e.NameScope.Find<Popup>("PART_Popup");
        if (_input is null || _popup is null)
        {
            return;
        }

        _input.PlaceholderText = ShellStrings.SearchCommands;
        AutomationProperties.SetName(_input, ShellStrings.SearchCommands);
        _input.InnerLeftContent = new Border
        {
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Child = RibbonButton.CreateIcon("Raffica.Icon.Search", 16),
        };
        _input.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
        _input.TextChanged += OnTextChanged;
        _input.LostFocus += OnLostFocus;
        _input.GotFocus += OnInputFocusChanged;
        _input.LostFocus += OnInputFocusChanged;
        _input.InnerRightContent = _keycap;
        UpdateKeycap();
        _popup.PlacementTarget = this;
        _popup.Child = _results;
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        UpdateKeycap();
        if (!_clearing)
        {
            UpdateResults();
        }
    }

    private void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        // A click on a row must still reach the row, so the list stays while the pointer is over it.
        if (_popup is { IsOpen: true } && !_results.IsPointerOver)
        {
            _popup.IsOpen = false;
        }
    }

    private void OnInputFocusChanged(object? sender, RoutedEventArgs e) => UpdateKeycap();

    // The keycap shows only while the field is empty and does not have the focus (the boards): typing or a caret in the field hides it.
    // While the field's own key tip shows, the badge says the key and would cover the keycap's text, so the keycap gives way until it goes.
    private void UpdateKeycap() =>
        _keycap.IsVisible = _input is not null && string.IsNullOrEmpty(_input.Text) && !_input.IsFocused && !FieldCodeBadge.GetHasBadge(this);

    private void UpdateResults()
    {
        if (_input is null || _popup is null)
        {
            return;
        }

        _rows.Clear();
        _list.Children.Clear();
        var query = _input.Text ?? string.Empty;
        if (Source is null || string.IsNullOrWhiteSpace(query))
        {
            _popup.IsOpen = false;
            return;
        }

        var commandNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in CommandMatcher.Find(Source, query, ShellStrings.Culture))
        {
            commandNames.Add(command.Name);
            AddRow(new SearchResultRow(command));
        }

        if (ExtraResults is { } provider)
        {
            // An extra entry that is named like a command would only repeat the command row.
            foreach (var group in provider(query).Where(entry => !commandNames.Contains(entry.Name)).GroupBy(entry => entry.Group))
            {
                var heading = new TextBlock { Text = group.Key };
                heading.Classes.Add("search-group");
                _list.Children.Add(heading);
                foreach (var entry in group.Take(MaxEntriesPerGroup))
                {
                    AddRow(new SearchResultRow(entry));
                }
            }
        }

        _noResults.IsVisible = _rows.Count == 0;
        _active = 0;
        SetActive(0);
        // Every list is a new one for the pointer: what it did while the list was built does not count, and its rest place is read again.
        _restAt = null;
        _builtAt = Stopwatch.GetTimestamp();
        _results.MinWidth = Math.Max(Bounds.Width, 200);
        // The longest description would make the list wider than the window (the popup is a window of its own and sticks out of it): the list is right-aligned to the field, at most as wide as the window
        // and at most as wide as the distance from the window's left edge to the field's right edge, so its left edge never lies left of the window (a popup that would does not stay right-aligned: the platform flips it).
        _results.MaxWidth = TopLevel.GetTopLevel(this) is { } top
            ? Math.Max(_results.MinWidth, Math.Min(top.ClientSize.Width - 16, this.TranslatePoint(new Point(Bounds.Width, 0), top)?.X ?? double.PositiveInfinity))
            : double.PositiveInfinity;
        _popup.IsOpen = true;
    }

    private void AddRow(SearchResultRow row)
    {
        var index = _rows.Count;
        // A row takes the active place only when the pointer really travels over the list, never because it came to lie under a pointer that rests: the list opens, or is built again by the next typed
        // letter, under a pointer that has not moved, and Enter would then run the row the pointer happens to rest on and not the first one. A pointer that rests is not silent: a platform reports it as
        // entered and moved, and its position can differ by a rounding between those events (the hosted macOS pass still ran the second row after a version that compared the positions exactly), so only a distance of a few DIPs from the rest place
        // counts, and no move within the settle time after the list was built does.
        row.PointerMoved += (_, e) =>
        {
            if (PointerHasTravelled(row.PointToScreen(e.GetPosition(row))))
            {
                SetActive(index);
            }
        };
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
            {
                Choose(row);
                e.Handled = true;
            }
        };
        _rows.Add(row);
        _list.Children.Add(row);
    }

    /// <summary>The time after a list was built in which a pointer event is the platform settling under a pointer that rests, never a hand moving.</summary>
    internal TimeSpan PointerSettleTime { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>The distance in DIPs a pointer must travel from its rest place before it picks a row.</summary>
    internal const double PointerTravel = 4;

    // The place is the screen's, in pixels: the popup is a window of its own that the platform may move or resize after it opened, and a pointer that rests has no travel on the screen whatever the window does.
    // A row that never got an entered event (the list was built under a pointer that rested, so the pointer-over state was not worked out again) gets a first move and no more, like any first event.
    private bool PointerHasTravelled(PixelPoint at)
    {
        if (_restAt is not { } rest || Stopwatch.GetElapsedTime(_builtAt) < PointerSettleTime)
        {
            _restAt = at;
            return false;
        }

        var limit = PointerTravel * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        return Math.Abs(at.X - rest.X) >= limit || Math.Abs(at.Y - rest.Y) >= limit;
    }

    private void SetActive(int index)
    {
        _active = index;
        for (var i = 0; i < _rows.Count; i++)
        {
            _rows[i].IsActive = i == index;
        }

        // The list scrolls after eight rows: the active row must stay visible while the arrow keys move it.
        if (index >= 0 && index < _rows.Count)
        {
            _rows[index].BringIntoView();
        }
    }

    private void Choose(SearchResultRow row)
    {
        if (row.Command is { IsEnabled: false })
        {
            // A disabled command is listed (so the user finds out that it exists) but cannot be chosen; the list stays.
            return;
        }

        if (_popup is not null)
        {
            _popup.IsOpen = false;
        }

        if (_input is not null)
        {
            _clearing = true;
            try
            {
                _input.Text = string.Empty;
            }
            finally
            {
                _clearing = false;
            }
        }

        _rows.Clear();
        _list.Children.Clear();
        if (row.Command is { } command)
        {
            CommandChosen?.Invoke(command);
        }
        else
        {
            row.Entry?.Run();
        }
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (_popup is not { IsOpen: true })
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                SetActive(Math.Min(_active + 1, _rows.Count - 1));
                e.Handled = true;
                break;
            case Key.Up:
                SetActive(Math.Max(_active - 1, 0));
                e.Handled = true;
                break;
            case Key.Enter:
                if (_rows.Count > 0)
                {
                    Choose(_rows[_active]);
                }

                e.Handled = true;
                break;
            case Key.Escape:
                _popup.IsOpen = false;
                e.Handled = true;
                break;
        }
    }
}

/// <summary>One result of the <see cref="SearchField"/>, a command or a <see cref="SearchEntry"/>: 28 px high, the name on the left, the shortcut on the right (a command without a shortcut shows its description there, which tells commands with alike names apart; an entry its detail).</summary>
internal sealed class SearchResultRow : Border
{
    public SearchResultRow(CommandDefinition command)
        : this(command.Name, command.Shortcut is { Length: > 0 } shortcut ? KeyNames.Format(shortcut, ShellStrings.Culture) : command.Description, command.Shortcut is { Length: > 0 } ? "search-shortcut" : "search-detail")
    {
        Command = command;
        ShortcutText = command.Shortcut;
        IsEnabled = command.IsEnabled;
    }

    public SearchResultRow(SearchEntry entry)
        : this(entry.Name, entry.Detail, "search-detail")
    {
        Entry = entry;
    }

    private SearchResultRow(string name, string? right, string rightClass)
    {
        Label = name;
        Classes.Add("search-row");
        AutomationProperties.SetName(this, name);

        var label = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        // The name takes what it needs and the right column the rest (a long description is trimmed, the name never is), right-aligned.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(12, 0) };
        grid.Children.Add(label);
        if (!string.IsNullOrEmpty(right))
        {
            var second = new TextBlock { Text = right, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis };
            second.Classes.Add(rightClass);
            Grid.SetColumn(second, 1);
            grid.Children.Add(second);
        }

        Child = grid;
    }

    /// <summary>The text of the row.</summary>
    public string Label { get; }

    /// <summary>The command of this row, or <c>null</c> for an extra <see cref="Entry"/>.</summary>
    public CommandDefinition? Command { get; }

    /// <summary>The extra entry of this row, or <c>null</c> for a command.</summary>
    public SearchEntry? Entry { get; }

    protected override Type StyleKeyOverride => typeof(Border);

    public string? ShortcutText { get; }

    public bool IsActive
    {
        get => PseudoClasses.Contains(":active");
        set => PseudoClasses.Set(":active", value);
    }
}
