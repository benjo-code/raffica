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

/// <summary>The Files part of Start: the heading with the filter and the table of pinned and recent files, with its rows and their menus.</summary>
public partial class StartView
{
    // The columns of the heads and the rows: name, folder, date, the room of the two actions (26 + 4 + 26 and the 10 px of the cell on each side, the board's 76).
    private const string FileColumns = "2*,1.4*,128,76";

    // Every cell of the heads and the rows keeps 10 px on each side (the board's padding 0, 10), so no two texts ever touch.
    private static readonly Thickness CellPadding = new(10, 0);

    private readonly List<FileRow> _rows = [];
    private readonly Dictionary<Button, RowMenu> _menus = [];
    private Control? _filesPart;
    private TextBox? _filter;
    private TextBlock? _empty;
    private Control? _heads;
    private StackPanel? _table;
    private RowMenu? _openMenu;
    private bool _filesScheduled;
    private string _filterText = string.Empty;

    // The list or the places changed while Start was away (detached or hidden): the rows and folders are made again when it shows, once.
    private bool _filesDirty;

    /// <summary>How many menus of rows were made (each on its first open).</summary>
    internal int MenusMade { get; private set; }

    /// <summary>The menu of a row that is open now, or null.</summary>
    internal MenuFlyout? OpenMenu => _openMenu is { Flyout.IsOpen: true } menu ? menu.Flyout : null;

    private bool ReadyForFiles => _files is not null && Recent is not null && IsVisible && this.IsAttachedToVisualTree();

    private void OnRecentChanged()
    {
        if (_filesPart is null || !ReadyForFiles)
        {
            // Away: nothing is made now (a file opened behind a document must not pay for Start); the next show does it once.
            _filesDirty = _filesPart is not null;
            ScheduleFiles();
            return;
        }

        RebuildFolders();
        RebuildRows();
    }

    // The Files part is made one dispatcher turn after the view is attached, visible and loaded, so the first frame of a window never pays for it.
    private void ScheduleFiles()
    {
        if ((_filesPart is not null && !_filesDirty) || _filesScheduled || !ReadyForFiles)
        {
            return;
        }

        _filesScheduled = true;
        Dispatcher.UIThread.Post(BuildFilesIfReady, DispatcherPriority.Background);
    }

    private void BuildFilesIfReady()
    {
        _filesScheduled = false;
        if (!ReadyForFiles)
        {
            return;
        }

        if (_filesPart is not null)
        {
            if (_filesDirty)
            {
                _filesDirty = false;
                RebuildFolders();
                RebuildRows();
            }

            return;
        }

        // The places first: a source that answers at once gives the rows their folder text before they are made (one build, not two).
        ResolvePlaces();
        BuildFilesPart();
        RebuildFolders();
        RebuildRows();
    }

    private void BuildFilesPart()
    {
        FilesBuildCount++;
        var heading = new TextBlock { Text = ShellStrings.StartFiles, VerticalAlignment = VerticalAlignment.Center };
        heading.Classes.Add("heading-view");
        AutomationProperties.SetHeadingLevel(heading, 2);

        var searchIcon = RibbonButton.CreateIcon("Raffica.Icon.Search", 15);
        searchIcon.Classes.Add("start-filter-icon");
        _filter = new TextBox
        {
            PlaceholderText = ShellStrings.StartFilter,
            InnerLeftContent = new Border { Margin = new Thickness(9, 0, 0, 0), Child = searchIcon, VerticalAlignment = VerticalAlignment.Center },
        };
        _filter.Classes.Add("start-filter");
        AutomationProperties.SetName(_filter, ShellStrings.StartFilter);
        _filter.TextChanged += (_, _) =>
        {
            // The box reports its first empty text as a change too: only a new filter rebuilds the rows.
            if (!string.Equals(_filterText, _filter.Text ?? string.Empty, StringComparison.Ordinal))
            {
                RebuildRows();
            }
        };
        _filter.AddHandler(KeyDownEvent, OnFilterKeyDown, RoutingStrategies.Tunnel);
        Grid.SetColumn(_filter, 1);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { heading, _filter } };
        top.Classes.Add("start-files-top");

        _empty = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _empty.Classes.Add("secondary");
        _empty.Classes.Add("start-empty");

        _heads = Heads();

        _table = new StackPanel();
        _table.Classes.Add("start-table");
        KeyboardNavigation.SetTabNavigation(_table, KeyboardNavigationMode.Once);
        AutomationProperties.SetName(_table, ShellStrings.StartFileList);
        AutomationProperties.SetControlTypeOverride(_table, AutomationControlType.List);
        _table.KeyDown += OnTableKeyDown;
        _table.ContextRequested += (_, e) => e.Handled = ShowMenuOf(e.Source, atPointer: e.TryGetPosition(_table, out Point _));

        var part = new StackPanel { Children = { top, _empty, _heads, _table } };
        part.Classes.Add("start-files");
        _filesPart = part;
        if (_files is not null)
        {
            _files.Content = part;
        }
    }

    // The column heads: Name, Folder, Last opened (the face of the index, 28 high, the control edge below).
    private static Border Heads()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(FileColumns) };
        string[] names = [ShellStrings.StartColumnName, ShellStrings.StartColumnFolder, ShellStrings.StartColumnOpened];
        for (var i = 0; i < names.Length; i++)
        {
            var head = new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            head.Classes.Add("index-small");
            head.Classes.Add("start-head");
            head.Margin = CellPadding;

            AutomationProperties.SetIsColumnHeader(head, true);
            Grid.SetColumn(head, i);
            grid.Children.Add(head);
        }

        var heads = new Border { Child = grid };
        heads.Classes.Add("start-heads");
        return heads;
    }

    // The rows of the table, made again for each change of the list, the filter or the places. The file that had the keyboard keeps it (by its path), else the row at its place.
    private void RebuildRows()
    {
        if (_table is null || _empty is null || _heads is null || _filter is null || Recent is not { } recent)
        {
            return;
        }

        CloseMenu();
        _filesDirty = false;
        var focused = FocusedRow(out var focusedIndex);
        RowBuildCount++;
        if (recent.Count == 0 && !string.IsNullOrEmpty(_filter.Text))
        {
            // With no file left the filter hides: it holds no text that would hide the next file. The rows are being made here, so the change makes none.
            _filterText = string.Empty;
            _filter.Text = string.Empty;
        }

        _rows.Clear();
        _menus.Clear();
        _table.Children.Clear();

        _filterText = _filter.Text ?? string.Empty;
        var rows = StartFiles.Rows(recent, _filterText, Clock(), Zone, _places ?? [], ShellStrings.Culture);
        var pinned = recent.Count(f => f.Pinned);
        var hasFiles = recent.Count > 0;
        _filter.IsVisible = hasFiles;
        _empty.Text = !hasFiles ? ShellStrings.StartFilesEmpty : rows.Count == 0 ? ShellStrings.StartFilterEmpty : null;
        _empty.IsVisible = _empty.Text is not null;
        _heads.IsVisible = rows.Count > 0;
        _table.IsVisible = rows.Count > 0;

        StartGroup? group = null;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Group != group)
            {
                group = row.Group;
                _table.Children.Add(GroupHead(row.Group));
            }

            var fileRow = CreateRow(row, i + 1, rows.Count, pinned);
            _rows.Add(fileRow);
            _table.Children.Add(fileRow.Container);
        }

        KeyboardNavigation.SetTabOnceActiveElement(_table, _rows.FirstOrDefault()?.Open);
        if (focused is not null)
        {
            RestoreFocus(focused, focusedIndex);
        }
    }

    // The row that has the keyboard (the row itself, its pin or its More button), with its index.
    private RecentFile? FocusedRow(out int index)
    {
        index = -1;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Visual focused)
        {
            return null;
        }

        for (var i = 0; i < _rows.Count; i++)
        {
            var container = _rows[i].Container;
            if (ReferenceEquals(container, focused) || container.IsVisualAncestorOf(focused))
            {
                index = i;
                return _rows[i].Row.File;
            }
        }

        return null;
    }

    private void RestoreFocus(RecentFile file, int index)
    {
        var target = _rows.FirstOrDefault(r => StartPaths.Comparer.Equals(r.Row.File.Path, file.Path))
            ?? (_rows.Count > 0 ? _rows[Math.Clamp(index, 0, _rows.Count - 1)] : null);
        if (target is not null)
        {
            KeyboardNavigation.SetTabOnceActiveElement(_table!, target.Open);
            target.Open.Focus(_lastInput);
        }
        else if (_filter is { IsVisible: true } filter)
        {
            // The filter left no row: the keyboard goes back to it.
            filter.Focus(_lastInput);
        }
        else
        {
            // The last file is gone and the filter with it: the first tile, else Open.
            FocusFirst();
        }
    }

    private static Border GroupHead(StartGroup group)
    {
        var text = new TextBlock
        {
            Text = group switch
            {
                StartGroup.Pinned => ShellStrings.StartGroupPinned,
                StartGroup.Today => ShellStrings.StartGroupToday,
                _ => ShellStrings.StartGroupEarlier,
            },
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        text.Classes.Add("index-small");
        text.Classes.Add("start-group-name");
        AutomationProperties.SetHeadingLevel(text, 3);
        var head = new Border { Child = text };
        head.Classes.Add("start-group");
        return head;
    }

    // A row: one open target over the icon, the name, the folder and the date (the one Tab stop of the row) and, as its siblings, Pin and More (no Tab stops; the menu reaches both).
    private FileRow CreateRow(StartRow row, int position, int count, int pinnedCount)
    {
        var file = row.File;
        var icon = Icon("Raffica.Icon.File", "start-file-icon");
        var name = new TextBlock { Text = file.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        name.Classes.Add("ui-emphasis");
        name.Classes.Add("start-name");
        // A grid, not a stack: the name gets the width of its column and trims there.
        Grid.SetColumn(name, 1);
        var nameCell = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Margin = CellPadding, Children = { icon, name } };
        var folder = new TextBlock { Text = row.FolderText, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = CellPadding };
        folder.Classes.Add("start-row-secondary");
        folder.Classes.Add("start-folder");
        var date = new TextBlock { Text = row.DateText, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = CellPadding };
        date.Classes.Add("index-figure");
        date.Classes.Add("start-row-secondary");
        Grid.SetColumn(folder, 1);
        Grid.SetColumn(date, 2);
        var cells = new Grid { ColumnDefinitions = new ColumnDefinitions(FileColumns), Children = { nameCell, folder, date } };

        var open = new Button { Content = cells };
        open.Classes.Add("start-row");
        Grid.SetColumnSpan(open, 4);
        AutomationProperties.SetName(open, file.Name);
        AutomationProperties.SetControlTypeOverride(open, AutomationControlType.ListItem);
        AutomationProperties.SetHelpText(open, HelpOf(row));
        AutomationProperties.SetPositionInSet(open, position);
        AutomationProperties.SetSizeOfSet(open, count);
        open.Click += (_, _) => OpenRequested?.Invoke(file);

        var pin = new Button { Content = ActionIcon("Raffica.Icon.Pin", file.Pinned), IsTabStop = false, Tag = file };
        pin.Classes.Add("quiet");
        pin.Classes.Add("start-act");
        pin.Classes.Set("pinned", file.Pinned);
        var pinName = file.Pinned ? ShellStrings.StartUnpin(file.Name) : ShellStrings.StartPin(file.Name);
        AutomationProperties.SetName(pin, pinName);
        DisabledReason.ApplyToIcon(pin, pinName, PinRefusal(file, pinnedCount));
        pin.Click += (_, _) => PinRequested?.Invoke(file, !file.Pinned);

        var more = new Button { Content = ActionIcon("Raffica.Icon.Ellipsis", pinned: false), IsTabStop = false };
        more.Classes.Add("quiet");
        more.Classes.Add("start-act");
        AutomationProperties.SetName(more, ShellStrings.StartMore(file.Name));
        ToolTip.SetTip(more, ShellStrings.StartMore(file.Name));

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = CellPadding,
            Children = { pin, more },
        };
        actions.Classes.Add("start-actions");
        Grid.SetColumn(actions, 3);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(FileColumns), Children = { open, actions } };
        var container = new Border { Child = grid };
        container.Classes.Add("start-file");

        var fileRow = new FileRow(row, container, open, pin, more, pinnedCount);
        more.Click += (_, _) => ShowMenu(fileRow, atPointer: false);
        return fileRow;
    }

    // What a screen reader hears after the name: the folder, the date and, for a pinned file, "Pinned".
    private static string HelpOf(StartRow row)
    {
        var help = $"{row.File.Folder}, {row.DateText}";
        return row.File.Pinned ? $"{help}, {ShellStrings.StartGroupPinned}" : help;
    }

    // Pinning one more file is refused at the limit; unpinning never is.
    private static string? PinRefusal(RecentFile file, int pinnedCount) =>
        !file.Pinned && pinnedCount >= MaxPinned ? ShellStrings.StartPinLimit : null;

    private static StrokeIcon ActionIcon(string key, bool pinned)
    {
        var icon = RibbonButton.CreateIcon(key, 15);
        if (pinned)
        {
            // A pinned file shows the pin filled in the ink of the app.
            icon.Bind(StrokeIcon.FillProperty, icon.GetResourceObservable("Raffica.Brush.Ink", value => value as IBrush));
        }

        return icon;
    }

    // Down in the filter goes to the table; Esc clears a filter that has text (an empty one leaves Esc to the app).
    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || _filter is null)
        {
            return;
        }

        if (e.Key == Key.Down && _rows.Count > 0)
        {
            var target = KeyboardNavigation.GetTabOnceActiveElement(_table!) as Button ?? _rows[0].Open;
            e.Handled = target.Focus(NavigationMethod.Directional);
        }
        else if (e.Key == Key.Escape && !string.IsNullOrEmpty(_filter.Text))
        {
            _filter.Text = string.Empty;
            e.Handled = true;
        }
    }

    // Up, Down, Home and End move between the rows (the table is one Tab stop); Up on the first row goes back to the filter. The menu keys open the menu of the row.
    private void OnTableKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        if (e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift))
        {
            e.Handled = ShowMenuOf(e.Source, atPointer: false);
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var opens = _rows.Select(r => (Control)r.Open).ToList();
        if (e.Key == Key.Up && _filter is { IsVisible: true } filter && _rows.Count > 0 && RowOf(e.Source) is { } current && ReferenceEquals(current, _rows[0]))
        {
            e.Handled = filter.Focus(NavigationMethod.Directional);
            return;
        }

        var step = e.Key switch
        {
            Key.Up => -1,
            Key.Down => 1,
            Key.Home => int.MinValue,
            Key.End => int.MaxValue,
            _ => 0,
        };
        if (step != 0)
        {
            var from = RowOf(e.Source)?.Open ?? e.Source;
            e.Handled = MoveFocus(opens, from, step);
        }
    }

    private FileRow? RowOf(object? source) =>
        source is Visual visual ? _rows.FirstOrDefault(r => ReferenceEquals(r.Container, visual) || r.Container.IsVisualAncestorOf(visual)) : null;

    private bool ShowMenuOf(object? source, bool atPointer)
    {
        if (RowOf(source) is not { } row)
        {
            return false;
        }

        ShowMenu(row, atPointer);
        return true;
    }

    // The menu of a row, made on its first open: Open, Pin or Unpin, Open folder, Remove from the list. It stands below More, or at the pointer that asked for it.
    private void ShowMenu(FileRow row, bool atPointer)
    {
        if (!_menus.TryGetValue(row.More, out var menu))
        {
            menu = MakeMenu(row);
            _menus.Add(row.More, menu);
            MenusMade++;
        }

        if (menu.Flyout.IsOpen)
        {
            return;
        }

        CloseMenu();
        if (atPointer && !row.Container.IsKeyboardFocusWithin)
        {
            // A right click moves no focus by itself: the closing menu gives the keyboard to its own row.
            row.Open.Focus(NavigationMethod.Pointer);
        }

        _openMenu = menu;
        menu.Flyout.ShowAt(row.More, atPointer);
    }

    private RowMenu MakeMenu(FileRow row)
    {
        var file = row.Row.File;
        var open = new MenuItem { Header = ShellStrings.StartMenuOpen };
        var pin = new MenuItem { Header = file.Pinned ? ShellStrings.StartMenuUnpin : ShellStrings.StartMenuPin };
        var refusal = PinRefusal(file, row.PinnedCount);
        DisabledReason.Apply(pin, refusal is null, refusal);
        var folder = new MenuItem { Header = ShellStrings.StartMenuOpenFolder };
        var remove = new MenuItem { Header = ShellStrings.StartMenuRemove };
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight, Items = { open, pin, folder, remove } };
        var menu = new RowMenu(flyout);
        open.Click += (_, _) => RunFromMenu(() => OpenRequested?.Invoke(file));
        pin.Click += (_, _) => RunFromMenu(() => PinRequested?.Invoke(file, !file.Pinned));
        folder.Click += (_, _) => RunFromMenu(() => OpenFolderRequested?.Invoke(file));
        remove.Click += (_, _) => RunFromMenu(() => RemoveRequested?.Invoke(file));
        flyout.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openMenu, menu))
            {
                _openMenu = null;
            }
        };
        return menu;
    }

    // The closing menu gives the focus back to its row: the action runs after that, so what it does to the rows (a rebuild) finds the focus where it belongs.
    private static void RunFromMenu(Action action) => Dispatcher.UIThread.Post(action, DispatcherPriority.Background);

    // An open menu belongs to a row that is about to change or go (a rebuild, the view detached): it closes first.
    private void CloseMenu()
    {
        if (_openMenu is { } menu)
        {
            _openMenu = null;
            if (menu.Flyout.IsOpen)
            {
                menu.Flyout.Hide();
            }
        }
    }

    private sealed record FileRow(StartRow Row, Border Container, Button Open, Button Pin, Button More, int PinnedCount);

    private sealed class RowMenu(MenuFlyout flyout)
    {
        public MenuFlyout Flyout { get; } = flyout;
    }
}
