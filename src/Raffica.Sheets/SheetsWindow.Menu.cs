using Avalonia.Controls;
using Avalonia.Input;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Editing;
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
        _ when (IsOfText(id) || KeyInText(id) is not null) && FocusedElement() is TextBox => true,

        // The Delete key of a chip, which closes its document, must not empty cells.
        _ when KeyInText(id) is not null && Workspace.Active?.View.Cells.IsFocused != true => false,
        _ => DefinitionOf(id).IsEnabled
            && (value is null || (EditCommands.ItemsOf(id) ?? Workspace.Active?.Choices?.ItemsOf(id))?.Any(i => i.Id == value && i.DisabledReason is null) == true),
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
                case SheetsCommandIds.Cut:
                    box.Cut();
                    break;
                case SheetsCommandIds.Copy:
                    box.Copy();
                    break;
                case SheetsCommandIds.Paste:
                    box.Paste();
                    break;
                default:
                    box.SelectAll();
                    break;
            }
        }
        else if (KeyInText(id) is { } key && FocusedElement() is TextBox typed)
        {
            typed.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Source = typed, Key = key });
        }
        else
        {
            RunCommand(id, value);
        }
    }

    // The menu takes these keys from the box that has the keyboard, so they are given back to it: they delete a character and switch between typing and editing there.
    private static Key? KeyInText(string id) => id switch
    {
        SheetsCommandIds.ClearContents => Key.Delete,
        SheetsCommandIds.EditCell => Key.F2,
        _ => null,
    };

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
