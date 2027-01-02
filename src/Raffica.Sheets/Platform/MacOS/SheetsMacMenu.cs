using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Editing;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Platform.MacOS;

/// <summary>What the menu bar of macOS needs of the window it acts on.</summary>
internal interface ISheetsMenuWindow
{
    /// <summary>Something that the menu shows may be different now.</summary>
    event Action? StatesChanged;

    /// <summary>Whether a card is open. The menu does nothing then, as the keys do.</summary>
    bool IsModal { get; }

    /// <summary>The files that were opened last, the newest first.</summary>
    IReadOnlyList<RecentFile> RecentFiles { get; }

    /// <summary>Whether a command may run, and with a value of its list whether this one can be chosen.</summary>
    bool CanRun(string id, string? value = null);

    /// <summary>Runs a command as its key does; <paramref name="value"/> is what was chosen in its list.</summary>
    void RunCommand(string id, string? value = null);

    /// <summary>Whether a switch is on.</summary>
    bool IsOn(string id);

    /// <summary>The value that holds in the list of a command, or null.</summary>
    string? ChosenOf(string id);

    void OpenRecent(RecentFile file);

    void Minimize();

    void ToggleWindowZoom();

    void BringAllToFront();
}

/// <summary>Avalonia takes the menu of the application as the menu under its name only; the others are set on each window.</summary>
internal enum SheetsMenuPart
{
    /// <summary>About, Settings, and Open while there is no window.</summary>
    App,

    /// <summary>File, Edit, Data, View and Window.</summary>
    Window,
}

/// <summary>
/// The menu bar of macOS. Every command of the catalog has one line in it, with the name, the key and the state that it has everywhere else; a command with a list is a submenu with a line for
/// each value. The system adds Services, Hide and Quit itself.
/// </summary>
internal sealed class SheetsMacMenu
{
    private readonly Func<ISheetsMenuWindow?> _current;
    private readonly List<Action<ISheetsMenuWindow?>> _refreshes = [];
    private readonly NativeMenu? _recent;
    private ISheetsMenuWindow? _followed;
    private IReadOnlyList<RecentFile>? _shownRecent;

    /// <param name="current">The window that the menu acts on, or null.</param>
    /// <param name="openWithoutWindow">Opens a file while there is no window (only <see cref="SheetsMenuPart.App"/>).</param>
    public SheetsMacMenu(Func<ISheetsMenuWindow?> current, Action openWithoutWindow, SheetsMenuPart part)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(openWithoutWindow);
        _current = current;
        Menu = NewMenu();
        if (part == SheetsMenuPart.App)
        {
            Menu.Items.Add(CommandItem(SheetsCommandIds.About));
            Menu.Items.Add(CommandItem(SheetsCommandIds.Settings));

            // With a window its File menu has this line, and the key would be there twice.
            var catalog = CommandOf(SheetsCommandIds.Open);
            var open = Item(catalog.Name, () => _current() is null, openWithoutWindow, catalog.ShortcutFor(macOs: true)?.MacGesture);
            _refreshes.Add(window => open.IsVisible = window is null);
            Menu.Items.Add(open);
            return;
        }

        _recent = NewMenu();
        AddMenu(
            SheetsStrings.MenuFile,
            CommandItem(SheetsCommandIds.New),
            CommandItem(SheetsCommandIds.Open),
            new NativeMenuItem(SheetsStrings.MenuOpenRecent) { Menu = _recent },
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.CloseTab),
            CommandItem(SheetsCommandIds.Save),
            CommandItem(SheetsCommandIds.SaveAs));
        AddMenu(
            SheetsStrings.MenuEdit,
            CommandItem(SheetsCommandIds.Undo),
            CommandItem(SheetsCommandIds.Redo),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.Cut),
            CommandItem(SheetsCommandIds.Copy),
            CommandItem(SheetsCommandIds.Paste),
            ListItem(SheetsCommandIds.PasteSpecial),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.EditCell),
            CommandItem(SheetsCommandIds.ClearContents),
            CommandItem(SheetsCommandIds.FillDown),
            CommandItem(SheetsCommandIds.FillRight),
            CommandItem(SheetsCommandIds.Today),
            CommandItem(SheetsCommandIds.TimeNow),
            new NativeMenuItemSeparator(),
            ListItem(SheetsCommandIds.InsertCells),
            ListItem(SheetsCommandIds.DeleteCells),
            CommandItem(SheetsCommandIds.HideRows),
            CommandItem(SheetsCommandIds.ShowRows),
            CommandItem(SheetsCommandIds.HideColumns),
            CommandItem(SheetsCommandIds.ShowColumns),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.AddSheet),
            CommandItem(SheetsCommandIds.RenameSheet),
            CommandItem(SheetsCommandIds.DeleteSheet),
            CommandItem(SheetsCommandIds.MoveSheetLeft),
            CommandItem(SheetsCommandIds.MoveSheetRight),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.SelectAll),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.GoTo),
            CommandItem(SheetsCommandIds.PreviousSheet),
            CommandItem(SheetsCommandIds.NextSheet),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.OpenLink));
        AddMenu(
            SheetsStrings.TabData,
            ListItem(SheetsCommandIds.CsvSeparator),
            ListItem(SheetsCommandIds.CsvDecimalMark),
            ListItem(SheetsCommandIds.CsvColumnType),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.CsvBar),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.CalculateNow),
            CommandItem(SheetsCommandIds.CalculateManually));
        AddMenu(
            SheetsStrings.TabView,
            CommandItem(SheetsCommandIds.ZoomIn),
            CommandItem(SheetsCommandIds.ZoomOut),
            CommandItem(SheetsCommandIds.ZoomReset),
            new NativeMenuItemSeparator(),
            CommandItem(SheetsCommandIds.Navigator));
        AddMenu(
            SheetsStrings.MenuWindow,
            WindowItem(SheetsStrings.MenuMinimize, static w => w.Minimize(), new KeyGesture(Key.M, KeyModifiers.Meta)),
            WindowItem(SheetsStrings.MenuZoomWindow, static w => w.ToggleWindowZoom()),
            new NativeMenuItemSeparator(),
            WindowItem(SheetsStrings.MenuBringAllToFront, static w => w.BringAllToFront()));
    }

    public NativeMenu Menu { get; }

    /// <summary>Gives a window its menus. They act on this window and no other.</summary>
    public static SheetsMacMenu Attach(SheetsWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var menu = new SheetsMacMenu(() => window, static () => { }, SheetsMenuPart.Window);
        NativeMenu.SetMenu(window, menu.Menu);
        menu.Refresh();
        return menu;
    }

    /// <summary>Reads every state again, and follows the window that is in front now.</summary>
    public void Refresh()
    {
        var window = _current();
        if (!ReferenceEquals(window, _followed))
        {
            if (_followed is not null)
            {
                _followed.StatesChanged -= Refresh;
            }

            _followed = window;
            if (window is not null)
            {
                window.StatesChanged += Refresh;
            }
        }

        foreach (var refresh in _refreshes)
        {
            refresh(window);
        }

        ShowRecent(window?.RecentFiles ?? []);
    }

    private static CatalogCommand CommandOf(string id) => SheetsCommandCatalog.Commands.Single(c => c.Id == id);

    // The system asks before it opens a menu.
    private NativeMenu NewMenu()
    {
        var menu = new NativeMenu();
        menu.NeedsUpdate += (_, _) => Refresh();
        return menu;
    }

    private void AddMenu(string header, params NativeMenuItemBase[] items) => Menu.Items.Add(new NativeMenuItem(header) { Menu = MenuOf(items) });

    private NativeMenu MenuOf(IEnumerable<NativeMenuItemBase> items)
    {
        var menu = NewMenu();
        foreach (var item in items)
        {
            menu.Items.Add(item);
        }

        return menu;
    }

    private NativeMenuItem CommandItem(string id)
    {
        var command = CommandOf(id);
        var item = Item(command.Name, () => IsOffered(id), () => _current()?.RunCommand(id), command.ShortcutFor(macOs: true)?.MacGesture);
        if (command.Kind == CatalogKind.Switch)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            _refreshes.Add(window => item.IsChecked = window?.IsOn(id) == true);
        }

        return item;
    }

    // What there is to choose is the same for every file, so the lines stay; the values that a file does not allow are off. Inserting and deleting are done, and nothing holds afterwards.
    private NativeMenuItem ListItem(string id)
    {
        var actions = EditCommands.ItemsOf(id);
        var parent = new NativeMenuItem(CommandOf(id).Name) { Menu = MenuOf((actions ?? CsvChoices.AllOf(id)).Select(ValueItem)) };
        _refreshes.Add(_ => parent.IsEnabled = IsOffered(id));
        return parent;

        NativeMenuItem ValueItem(PickerItem value)
        {
            var item = Item(value.Label, () => IsOffered(id, value.Id), () => _current()?.RunCommand(id, value.Id));
            if (actions is null)
            {
                item.ToggleType = MenuItemToggleType.Radio;
                _refreshes.Add(window => item.IsChecked = window?.ChosenOf(id) == value.Id);
            }

            return item;
        }
    }

    private NativeMenuItem WindowItem(string header, Action<ISheetsMenuWindow> run, KeyGesture? gesture = null) => Item(
        header,
        () => _current() is { IsModal: false },
        () =>
        {
            if (_current() is { } window)
            {
                run(window);
            }
        },
        gesture);

    private bool IsOffered(string id, string? value = null) => _current() is { IsModal: false } window && window.CanRun(id, value);

    private NativeMenuItem Item(string header, Func<bool> canRun, Action run, KeyGesture? gesture = null)
    {
        var command = new MenuCommand(canRun, run);
        _refreshes.Add(_ => command.Tell());
        return new NativeMenuItem(header) { Command = command, Gesture = gesture };
    }

    private void ShowRecent(IReadOnlyList<RecentFile> files)
    {
        if (_recent is null || (_shownRecent is not null && _shownRecent.SequenceEqual(files)))
        {
            return;
        }

        _shownRecent = [.. files];
        _recent.Items.Clear();
        foreach (var file in _shownRecent)
        {
            _recent.Items.Add(new NativeMenuItem(file.Name) { Command = new MenuCommand(() => _current() is { IsModal: false }, () => _current()?.OpenRecent(file)) });
        }

        if (_shownRecent.Count == 0)
        {
            _recent.Items.Add(new NativeMenuItem(SheetsStrings.MenuNoRecent) { Command = new MenuCommand(static () => false, static () => { }) });
        }
    }

    private sealed class MenuCommand(Func<bool> canRun, Action run) : ICommand
    {
        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => canRun();

        public void Execute(object? parameter)
        {
            if (canRun())
            {
                run();
            }
        }

        public void Tell() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
