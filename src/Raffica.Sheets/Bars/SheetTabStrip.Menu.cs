using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Model;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Bars;

// The menu of the tabs, one for all of them, and the other ways to the command for a name: F2 and a double click.
internal sealed partial class SheetTabStrip
{
    private static readonly string[] s_menuCommands =
        [SheetsCommandIds.AddSheet, SheetsCommandIds.RenameSheet, SheetsCommandIds.DeleteSheet, SheetsCommandIds.MoveSheetLeft, SheetsCommandIds.MoveSheetRight];

    private TabMenu? _menu;
    private SheetId _menuSheet;

    // Tapped twice with a finger or a pen that is still down.
    private (SheetId Sheet, IPointer Pointer)? _tapped;

    /// <summary>A command is wanted for the sheet of a tab, which need not be on screen.</summary>
    public event Action<SheetId, string>? MenuCommand;

    /// <summary>Why a command cannot be done with a sheet now, null when it can.</summary>
    public Func<SheetId, string, string?>? ReasonOf { get; set; }

    /// <summary>The menu of the tabs, null before it was opened for the first time.</summary>
    internal MenuFlyout? Menu => _menu;

    private void AttachMenu()
    {
        List.KeyDown += (_, e) =>
        {
            if (SheetOf(e.Source) is not { } sheet)
            {
                return;
            }

            if (e.Key == Key.Apps || e is { Key: Key.F10, KeyModifiers: KeyModifiers.Shift })
            {
                e.Handled = true;
                OpenMenu(sheet, atPointer: false);
            }
            else if (e is { Key: Key.F2, KeyModifiers: KeyModifiers.None })
            {
                e.Handled = true;
                MenuCommand?.Invoke(sheet, SheetsCommandIds.RenameSheet);
            }
        };
        List.ContextRequested += (_, e) =>
        {
            _tapped = null;
            if (SheetOf(e.Source) is { } sheet)
            {
                e.Handled = true;
                OpenMenu(sheet, atPointer: e.TryGetPosition(List, out Point _));
            }
        };
        List.DoubleTapped += (_, e) =>
        {
            // With Ctrl or Shift it is a click that lists select with.
            if (e.KeyModifiers != KeyModifiers.None || SheetOf(e.Source) is not { } sheet)
            {
                return;
            }

            if (e.Pointer.Type == PointerType.Mouse)
            {
                MenuCommand?.Invoke(sheet, SheetsCommandIds.RenameSheet);
            }
            else
            {
                _tapped = (sheet, e.Pointer);
            }
        };

        // A finger chooses its tab only when it is lifted, which gives the keyboard to the cells. The box takes it after that.
        List.AddHandler(
            PointerReleasedEvent,
            (_, e) =>
            {
                if (_tapped is { } tapped && tapped.Pointer == e.Pointer && !IsDragging)
                {
                    Dispatcher.Post(() => MenuCommand?.Invoke(tapped.Sheet, SheetsCommandIds.RenameSheet), DispatcherPriority.Background);
                }

                _tapped = null;
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        // A scroll takes the finger, and then no release comes here.
        List.PointerCaptureLost += (_, _) => _tapped = null;
    }

    private static SheetId? SheetOf(object? source) => (source as Visual)?.FindAncestorOfType<SheetTab>(includeSelf: true)?.Model?.Sheet;

    // Behind the click: a right click shows the sheet, which gives the keyboard to the cells, and the menu takes it from there.
    private void OpenMenu(SheetId sheet, bool atPointer) => Dispatcher.Post(
        () =>
        {
            if (_menu is { IsOpen: true } || List.ContainerFromIndex(_tabs.FindIndex(tab => tab.Sheet == sheet)) is not { } at || !at.IsAttachedToVisualTree())
            {
                return;
            }

            _menu ??= CreateMenu();
            _menuSheet = sheet;
            foreach (var item in _menu.Items.OfType<MenuItem>())
            {
                DisabledReason.Apply(item, ReasonOf?.Invoke(sheet, (string)item.Tag!));
            }

            _menu.ShowAt(at, atPointer);
        },
        DispatcherPriority.Background);

    private TabMenu CreateMenu()
    {
        var menu = new TabMenu { Placement = PlacementMode.TopEdgeAlignedLeft };
        foreach (var id in s_menuCommands)
        {
            var item = new MenuItem { Header = SheetsCommandCatalog.Commands.Single(command => command.Id == id).Name, Tag = id };

            // The closing menu gives the keyboard back to where it was, and the box for a name takes it after that.
            item.Click += (_, _) =>
            {
                var sheet = _menuSheet;
                Dispatcher.Post(() => MenuCommand?.Invoke(sheet, id), DispatcherPriority.Background);
            };
            menu.Items.Add(item);
        }

        return menu;
    }

    /// <summary>A menu that has the keyboard also when every command is off: Esc would not close it otherwise.</summary>
    private sealed class TabMenu : MenuFlyout
    {
        private Control? _presenter;

        protected override Control CreatePresenter() => _presenter = base.CreatePresenter();

        protected override void OnOpening(CancelEventArgs args)
        {
            _presenter?.Focusable = !Items.OfType<MenuItem>().Any(item => item.IsEnabled);
            base.OnOpening(args);
        }
    }
}
