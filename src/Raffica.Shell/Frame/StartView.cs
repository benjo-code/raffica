using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// Start (B1 spec 5, item 10, and the boards <c>Docs/design/direction-b1/B1-Start-light.html</c> and <c>-dark.html</c>): what an app shows in its document slot while
/// no document is open or File asks for it. On the board at the left, 232 px wide: <b>Open</b> with its shortcut, the <b>Locations</b> (Documents, Desktop,
/// Downloads), the <b>Folders of recent files</b> with their counts and, at the bottom, Settings and About. At the right a sheet that scrolls as a whole:
/// <b>New</b> with one tile per <see cref="StartTile"/> (none: no section) and <b>Files</b>, the pinned and recent files in one table with a filter.
/// <para>
/// The view runs the commands the app hands it and raises events for what only the app can do (open a file, the picker in a folder, pin, remove, open the
/// folder); it never changes <see cref="Recent"/> itself. Start is the first frame of a window that opens files, so its template is cheap: the Files part, the
/// folders of recent files and the places are made only while the view is attached and visible <b>and</b> <see cref="Recent"/> has loaded (it is null until then),
/// one dispatcher turn after that (<see cref="FilesBuildCount"/>, <see cref="RowBuildCount"/>, <see cref="PlacesResolved"/>).
/// </para>
/// <para>
/// Keyboard (plan call 8): Tab runs through Open, the list of the left column (one stop: Up, Down, Home, End, Enter, Space), the tiles (one stop: Left and Right),
/// the filter and the table (one stop: Up, Down, Home and End; Enter opens; the Menu key and Shift+F10 open the menu of the row; Up on the first row goes back to
/// the filter, Down in the filter to the first row). Esc in the filter clears it; with an empty filter it is not taken, so the app's rule for Esc on Start holds.
/// </para>
/// </summary>
public partial class StartView : TemplatedControl
{
    /// <summary>The most files that can be pinned (Core's <c>RecentFiles.MaxPinned</c>; a test in the Hosting tests keeps the two equal).</summary>
    public const int MaxPinned = 20;

    /// <summary>The recent list, pinned entries included, newest first; null while it has not loaded.</summary>
    public static readonly StyledProperty<IReadOnlyList<RecentFile>?> RecentProperty =
        AvaloniaProperty.Register<StartView, IReadOnlyList<RecentFile>?>(nameof(Recent));

    // The size of the icon slot of the left column and the rows (the board's 18 px); the shell draws its stroke icons at 16 in it (StrokeIcon has no 18).
    private const double IconSlot = 18;

    private Button? _open;
    private TextBlock? _openLabel;
    private TextBlock? _openKeycap;
    private Border? _openKeycapBox;
    private Control? _newSection;
    private TextBlock? _newHeading;
    private StackPanel? _tiles;
    private ContentControl? _files;

    // How the user acted last in the view: a focus Start moves (after a rebuild of the rows) shows the ring of the keyboard only to who works with it.
    private NavigationMethod _lastInput = NavigationMethod.Tab;

    static StartView()
    {
        RecentProperty.Changed.AddClassHandler<StartView>((view, _) => view.OnRecentChanged());
        IsVisibleProperty.Changed.AddClassHandler<StartView>((view, _) => view.ScheduleFiles());
    }

    /// <summary>Creates a view; the time of the date texts is the local time of now.</summary>
    public StartView()
    {
        AddHandler(PointerPressedEvent, (_, _) => _lastInput = NavigationMethod.Pointer, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => _lastInput = NavigationMethod.Tab, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>Raised by a row of the file table (a click, Enter) and by Open in its menu.</summary>
    public event Action<RecentFile>? OpenRequested;

    /// <summary>Raised by a location or a folder of recent files with the path of the folder: the app shows its open picker there.</summary>
    public event Action<string>? OpenInRequested;

    /// <summary>Raised by the pin button and the menu of a row: the file and whether it is to be pinned (true) or unpinned (false).</summary>
    public event Action<RecentFile, bool>? PinRequested;

    /// <summary>Raised by "Remove from the list" in the menu of a row.</summary>
    public event Action<RecentFile>? RemoveRequested;

    /// <summary>Raised by "Open folder" in the menu of a row.</summary>
    public event Action<RecentFile>? OpenFolderRequested;

    /// <summary>The command of the Open button (its name is not shown: the button says "Open"; its shortcut is the keycap). Null: no Open button.</summary>
    public CommandDefinition? OpenCommand
    {
        get;
        set
        {
            field = value;
            ApplyOpen();
        }
    }

    /// <summary>The tiles of the New section, in order; none hides the section (Raffica PDF makes no document).</summary>
    public IReadOnlyList<StartTile> Tiles
    {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
            RebuildTiles();
        }
    } = [];

    /// <summary>The command of Settings at the bottom of the left column; its name is the label. Null: none.</summary>
    public CommandDefinition? SettingsCommand
    {
        get;
        set
        {
            field = value;
            RebuildNavEnd();
        }
    }

    /// <summary>The command of About at the bottom of the left column; its name is the label. Null: none.</summary>
    public CommandDefinition? AboutCommand
    {
        get;
        set
        {
            field = value;
            RebuildNavEnd();
        }
    }

    /// <summary>The recent list, pinned entries included, newest first; null while it has not loaded (nothing of the Files part is made until then).</summary>
    public IReadOnlyList<RecentFile>? Recent
    {
        get => GetValue(RecentProperty);
        set => SetValue(RecentProperty, value);
    }

    /// <summary>Where the places come from; null: the storage provider of the view's top level (<see cref="StoragePlaces"/>).</summary>
    public IStartPlaces? Places { get; set; }

    /// <summary>The time "now" of the date texts and the Today group.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    /// <summary>The time zone of the date texts and the Today group.</summary>
    internal TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Local;

    /// <summary>How often the Files part (heading, filter, table) was made: once per view, never before it was attached, visible and loaded.</summary>
    internal int FilesBuildCount { get; private set; }

    /// <summary>How often the rows of the table were made.</summary>
    internal int RowBuildCount { get; private set; }

    /// <summary>Whether the places were asked for (at the first build of the Files part or the first click on a location).</summary>
    internal bool PlacesResolved { get; private set; }

    /// <summary>
    /// Moves the keyboard focus to the first tile, else to Open (for a host that just showed the view). Returns false when neither can take it.
    /// </summary>
    public bool FocusFirst()
    {
        // The template parts are laid out first: a control that is not in the window yet cannot take the focus.
        ApplyTemplate();
        UpdateLayout();
        if (TileButtons().FirstOrDefault(t => t.IsEffectivelyVisible && t.IsEffectivelyEnabled) is { } tile)
        {
            return tile.Focus(NavigationMethod.Tab);
        }

        return _open is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } open && open.Focus(NavigationMethod.Tab);
    }

    /// <summary>Asks the commands of Open, the tiles, Settings and About again whether they are enabled, and why not.</summary>
    public void RefreshStates()
    {
        if (_open is not null && OpenCommand is { } open)
        {
            ApplyCommand(_open, open);
        }

        foreach (var tile in TileButtons())
        {
            if (tile.Tag is StartTile definition)
            {
                ApplyCommand(tile, definition.Command);
            }
        }

        RefreshNavEnd();
    }

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_open is not null)
        {
            _open.Click -= OnOpenClick;
        }

        if (_files is not null)
        {
            // A template applied again takes the Files part that exists along.
            _files.Content = null;
        }

        _open = e.NameScope.Find<Button>("PART_Open");
        _openLabel = e.NameScope.Find<TextBlock>("PART_OpenLabel");
        _openKeycap = e.NameScope.Find<TextBlock>("PART_OpenKeycap");
        _openKeycapBox = e.NameScope.Find<Border>("PART_OpenKeycapBox");
        _newSection = e.NameScope.Find<Control>("PART_New");
        _newHeading = e.NameScope.Find<TextBlock>("PART_NewHeading");
        if (_tiles is not null)
        {
            _tiles.KeyDown -= OnTilesKeyDown;
        }

        _tiles = e.NameScope.Find<StackPanel>("PART_Tiles");
        _files = e.NameScope.Find<ContentControl>("PART_Files");

        if (e.NameScope.Find<Control>("PART_Nav") is { } nav)
        {
            AutomationProperties.SetName(nav, ShellStrings.StartNav);
            AutomationProperties.SetLandmarkType(nav, AutomationLandmarkType.Navigation);
        }

        if (_open is not null)
        {
            _open.Click += OnOpenClick;
            if (e.NameScope.Find<Border>("PART_OpenIcon") is { } openIcon)
            {
                openIcon.Child = Icon("Raffica.Icon.FolderOpen");
            }
        }

        if (_newHeading is not null)
        {
            _newHeading.Text = ShellStrings.StartNew;
            AutomationProperties.SetHeadingLevel(_newHeading, 2);
        }

        if (_tiles is not null)
        {
            _tiles.KeyDown += OnTilesKeyDown;
        }

        if (_files is not null && _filesPart is not null)
        {
            _files.Content = _filesPart;
        }

        ApplyOpen();
        RebuildTiles();
        ApplyNavTemplate(e);
        ScheduleFiles();
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ScheduleFiles();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _pendingLocation = null;
        CloseMenu();
    }

    // A stroke icon of the shell at 16 px in the board's 18 px slot.
    private static Border Icon(string key, string? iconClass = null)
    {
        var icon = RibbonButton.CreateIcon(key, 16);
        if (iconClass is not null)
        {
            icon.Classes.Add(iconClass);
        }

        return new Border { Width = IconSlot, Height = IconSlot, Child = icon, VerticalAlignment = VerticalAlignment.Center };
    }

    // The enabled state and the reason of a command on the control that runs it.
    private static void ApplyCommand(Control control, CommandDefinition command) =>
        DisabledReason.Apply(control, command.IsEnabled, command.CurrentDisabledReason);

    private static void Run(CommandDefinition command)
    {
        if (command.IsEnabled)
        {
            command.Run?.Invoke();
        }
    }

    // The shortcut of a command as the UI language and the platform write it ("Ctrl+O", "Strg+O", "⌘O"), or null without one.
    private static string? ShortcutText(CommandDefinition command) =>
        command.Shortcut is { Length: > 0 } shortcut ? KeyNames.Format(shortcut, ShellStrings.Culture) : null;

    private void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (OpenCommand is { } open)
        {
            Run(open);
        }
    }

    private void ApplyOpen()
    {
        if (_open is null)
        {
            return;
        }

        var command = OpenCommand;
        _open.IsVisible = command is not null;
        if (_openLabel is not null)
        {
            _openLabel.Text = ShellStrings.StartOpen;
        }

        AutomationProperties.SetName(_open, ShellStrings.StartOpen);
        var shortcut = command is null ? null : ShortcutText(command);
        if (_openKeycap is not null && _openKeycapBox is not null)
        {
            _openKeycap.Text = shortcut;
            _openKeycapBox.IsVisible = shortcut is not null;
        }

        AutomationProperties.SetAcceleratorKey(_open, shortcut ?? string.Empty);
        if (command is not null)
        {
            ApplyCommand(_open, command);
        }
    }

    private IEnumerable<Button> TileButtons() => _tiles is null ? [] : _tiles.Children.OfType<Button>();

    private void RebuildTiles()
    {
        if (_tiles is null)
        {
            return;
        }

        _tiles.Children.Clear();
        foreach (var tile in Tiles)
        {
            _tiles.Children.Add(CreateTile(tile));
        }

        if (_newSection is not null)
        {
            _newSection.IsVisible = Tiles.Count > 0;
        }
    }

    // A tile: the page preview (128 x 166, the clipped corner of 14 px, paper and the sheet edge, the caret of a blank page), the label and the shortcut.
    private static Button CreateTile(StartTile tile)
    {
        var page = new IndexTabShape { Part = IndexTabPart.Fill, Clip = 14, StrokeThickness = 1 };
        page.Classes.Add("start-page");
        var caret = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        caret.Classes.Add("start-caret");
        var preview = new Panel { Width = 128, Height = 166, Children = { page, caret } };
        preview.Classes.Add("start-preview");

        var label = new TextBlock { Text = tile.Label, TextTrimming = TextTrimming.CharacterEllipsis };
        label.Classes.Add("ui-emphasis");
        var content = new StackPanel { Spacing = 2, Children = { preview, label } };
        var shortcut = ShortcutText(tile.Command);
        if (shortcut is not null)
        {
            var hint = new TextBlock { Text = shortcut, TextTrimming = TextTrimming.CharacterEllipsis };
            hint.Classes.Add("secondary");
            hint.Classes.Add("start-hint");
            content.Children.Add(hint);
        }

        var button = new Button { Content = content, Tag = tile };
        button.Classes.Add("start-tile");
        AutomationProperties.SetName(button, tile.Label);
        AutomationProperties.SetAcceleratorKey(button, shortcut ?? string.Empty);
        button.Click += (_, _) => Run(tile.Command);
        ApplyCommand(button, tile.Command);
        return button;
    }

    // Left and Right move between the tiles (the row of tiles is one Tab stop).
    private void OnTilesKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End))
        {
            return;
        }

        var tiles = TileButtons().Where(t => t.IsEffectivelyVisible && t.IsEffectivelyEnabled).ToList();
        e.Handled = MoveFocus(tiles, e.Source, e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Home => int.MinValue,
            _ => int.MaxValue,
        });
    }

    // Moves the focus in a list of controls by a step (int.MinValue: the first, int.MaxValue: the last) from the one the key came from; false when nothing moved.
    private static bool MoveFocus(IReadOnlyList<Control> controls, object? source, int step)
    {
        if (controls.Count == 0)
        {
            return false;
        }

        var at = -1;
        for (var i = 0; i < controls.Count; i++)
        {
            if (source is Visual visual && (ReferenceEquals(controls[i], visual) || controls[i].IsVisualAncestorOf(visual)))
            {
                at = i;
                break;
            }
        }

        var target = step switch
        {
            int.MinValue => 0,
            int.MaxValue => controls.Count - 1,
            _ when at < 0 => step > 0 ? 0 : controls.Count - 1,
            _ => Math.Clamp(at + step, 0, controls.Count - 1),
        };
        controls[target].Focus(NavigationMethod.Directional);
        return true;
    }
}
