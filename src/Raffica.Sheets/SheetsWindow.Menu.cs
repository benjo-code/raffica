using Avalonia.Controls;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>What the menu bar of macOS asks of the window. A line of it does what the key of the command does.</summary>
internal sealed partial class SheetsWindow : ISheetsMenuWindow
{
    private const int RecentInMenu = 5;

    private Action? _menuStatesChanged;

    event Action? ISheetsMenuWindow.StatesChanged
    {
        add
        {
            // Nobody but a menu asks, so without one nothing is told either.
            if (_menuStatesChanged is null)
            {
                _recent.Changed += TellMenu;
                Host.PropertyChanged += OnHostChanged;
            }

            _menuStatesChanged += value;
        }
        remove
        {
            _menuStatesChanged -= value;
            if (_menuStatesChanged is null)
            {
                _recent.Changed -= TellMenu;
                Host.PropertyChanged -= OnHostChanged;
            }
        }
    }

    bool ISheetsMenuWindow.IsModal => Host.IsOpen;

    IReadOnlyList<RecentFile> ISheetsMenuWindow.RecentFiles => _recent.ForPalette(RecentInMenu);

    bool ISheetsMenuWindow.CanRun(string id, string? value) => id switch
    {
        // Without a document it closes the window, and in a box these are about its text.
        SheetsCommandIds.CloseTab => true,
        _ when IsOfText(id) && FocusedElement() is TextBox => true,
        _ => DefinitionOf(id).IsEnabled && (value is null || Workspace.Active?.Choices?.ItemsOf(id).Any(i => i.Id == value && i.DisabledReason is null) == true),
    };

    void ISheetsMenuWindow.RunCommand(string id, string? value)
    {
        if (id == SheetsCommandIds.CloseTab)
        {
            CloseTabOrWindow();
        }
        else if (IsOfText(id) && FocusedElement() is TextBox box)
        {
            switch (id)
            {
                case SheetsCommandIds.Undo:
                    box.Undo();
                    break;
                case SheetsCommandIds.Redo:
                    box.Redo();
                    break;
                default:
                    box.SelectAll();
                    break;
            }
        }
        else
        {
            RunCommand(id, value);
        }
    }

    bool ISheetsMenuWindow.IsOn(string id) => Switches[id]();

    string? ISheetsMenuWindow.ChosenOf(string id) => Workspace.Active?.Choices?.SelectedOf(id);

    void ISheetsMenuWindow.OpenRecent(RecentFile file) => _ = GuardAsync(() => OpenFilesAsync([file.Path]));

    void ISheetsMenuWindow.Minimize() => WindowState = WindowState.Minimized;

    void ISheetsMenuWindow.ToggleWindowZoom() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void ISheetsMenuWindow.BringAllToFront() => Activate();

    private void TellMenu() => _menuStatesChanged?.Invoke();

    private void OnHostChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == DialogHost.ActiveDialogProperty)
        {
            TellMenu();
        }
    }
}
