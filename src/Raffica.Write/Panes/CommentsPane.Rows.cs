using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Write.Layout;

namespace Raffica.Write.Panes;

internal sealed partial class CommentsPane
{
    // The buttons of a row carry their kind in the tag; the row is their data context. Edit and Delete are in the More menu alone, Resolve is a button and an item of the menu.
    private enum RowButton
    {
        Reply,
        Resolve,
        More,
        Edit,
        Delete,
    }

    private const double ResolvedOpacity = 0.6;
    private const int RowIconSize = 15;

    // The menu of each More button, made when it is first opened (the button owns it: a row that is rebuilt has a new button and so a new menu, and no old menu can act on a new row).
    private readonly ConditionalWeakTable<Button, RowMenu> _moreMenus = new();
    private RowMenu? _openMenu;

    /// <summary>How many More menus were made (none before the first one is opened).</summary>
    internal int MoreMenusMade { get; private set; }

    /// <summary>The menu of a More button, null while it has never been opened.</summary>
    internal MenuFlyout? MoreMenuOf(Button more) => _moreMenus.TryGetValue(more, out var menu) ? menu.Flyout : null;

    private Border CreateRow(CommentRow row)
    {
        RowsBuilt++;
        var author = CommentWording.Author(row);
        var date = CommentWording.Date(row);
        var lines = new StackPanel { Spacing = 2 };

        // The author with the colour the layout gives that name (a swatch: never the only sign, the name stands beside it) and, for a resolved thread, the word.
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var swatch = new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromUInt32(AuthorColors.For(row.Author))),
        };
        var name = Text("comments-author");
        name.Text = author;
        head.Children.Add(swatch);
        head.Children.Add(name);
        lines.Children.Add(head);
        var meta = date.Length > 0 ? date : string.Empty;
        if (row.Done)
        {
            meta = meta.Length > 0 ? $"{meta}, {WriteStrings.CommentsResolvedMark}" : WriteStrings.CommentsResolvedMark;
        }

        if (meta.Length > 0)
        {
            lines.Children.Add(Line(meta));
        }

        if (row.Text.Length > 0)
        {
            var text = Text("comments-text");
            text.Text = row.Text;
            lines.Children.Add(text);
        }

        if (CommentWording.ProblemReason(row.Problem) is { } problem)
        {
            var warn = Text("comments-problem");
            warn.Text = problem;
            lines.Children.Add(warn);
        }

        if (!row.IsPlain)
        {
            lines.Children.Add(Line(WriteStrings.CommentsReadOnly));
        }

        // Reply and Resolve (Reopen) stand at the left, More at the right end; a reply cannot be answered or resolved, so it has More alone.
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(-6, 5, 0, 0) };
        if (!row.IsReply)
        {
            actions.Children.Add(RowButtonOf(RowButton.Reply, "Reply", WriteStrings.CommentsReply, author, row));
            var resolve = RowButtonOf(RowButton.Resolve, row.Done ? "RotateCcw" : "Check", row.Done ? WriteStrings.CommentsReopen : WriteStrings.CommentsResolve, author, row);
            Grid.SetColumn(resolve, 1);
            actions.Children.Add(resolve);
        }

        var more = MoreButtonOf(author, row);
        Grid.SetColumn(more, 3);
        actions.Children.Add(more);
        lines.Children.Add(actions);

        var border = new Border { Child = lines, DataContext = row };
        border.Classes.Add("comments-row");
        if (row.IsReply)
        {
            border.Classes.Add("reply");
        }

        if (row.Done)
        {
            // Dimmed in code as well as by the class: the dimming is part of what the row is, not of whether a style file was loaded.
            border.Classes.Add("resolved");
            border.Opacity = ResolvedOpacity;
        }

        var summary = $"{author}, {meta}".TrimEnd(',', ' ');
        AutomationProperties.SetName(border, row.Text.Length > 0 ? $"{summary}: {row.Text}" : summary);
        return border;
    }

    // A quiet button with a 15 px icon and its label; the name is the label and the author, as before.
    private Button RowButtonOf(RowButton kind, string icon, string text, string author, CommentRow row)
    {
        var label = new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        content.Children.Add(Icon(icon));
        content.Children.Add(label);
        var button = new Button { Content = content, Tag = kind, DataContext = row };
        button.Classes.Add("quiet");
        button.Classes.Add("comments-act");
        AutomationProperties.SetName(button, $"{text}, {author}");
        button.Click += (_, _) => OnRowButton(kind, row);
        ApplyRowButton(button, kind, row);
        return button;
    }

    // The 24 px icon button at the end of a row: it opens the menu of the comment (Click covers Enter and Space; the Menu key, Shift+F10 and a right click anywhere on the row ask for the menu too).
    private Button MoreButtonOf(string author, CommentRow row)
    {
        var button = new Button
        {
            Content = Icon("Ellipsis"),
            Tag = RowButton.More,
            DataContext = row,
            Width = 24,
            MinWidth = 24,
            Height = 24,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        button.Classes.Add("quiet");
        button.Classes.Add("comments-act");
        AutomationProperties.SetName(button, $"{WriteStrings.CommentsMore}, {author}");
        ToolTip.SetTip(button, WriteStrings.CommentsMoreTip);
        button.Click += (_, _) => ShowMore(button, row);
        return button;
    }

    // The menu keys and a right click mean the row they come from, whether the row itself or one of its buttons has the keyboard. A platform that raises the request for the keys as well finds the menu open.
    private void AskForMenus()
    {
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift))
            {
                e.Handled = ShowMenuOf(e.Source, atPointer: false);
            }
        };
        _list.ContextRequested += (_, e) => e.Handled = ShowMenuOf(e.Source, atPointer: e.TryGetPosition(_list, out Point _));
    }

    private bool ShowMenuOf(object? source, bool atPointer)
    {
        if ((source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: CommentRow row } item
            || item.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Tag is RowButton.More) is not { } more)
        {
            return false;
        }

        ShowMore(more, row, atPointer);
        return true;
    }

    private static StrokeIcon Icon(string name)
    {
        var icon = new StrokeIcon { Size = RowIconSize, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(StrokeIcon.DataProperty, icon.GetResourceObservable("Raffica.Icon." + name, value => value as Geometry));
        return icon;
    }

    // The rules of a row button: a block (a save, an opening, a failed session) holds it with the reason as its tooltip and help text.
    private void ApplyRowButton(Button button, RowButton kind, CommentRow row)
    {
        if (kind == RowButton.More)
        {
            // More stays on so that the reasons of its items can be read; a menu that exists reads the rules again.
            if (_moreMenus.TryGetValue(button, out var menu))
            {
                ApplyMenu(menu);
            }

            return;
        }

        DisabledReason.Apply(button, _actions.BlockedReason());
    }

    // The items of a menu: a block holds all of them, and a comment that is not plain cannot be edited; the reason is the tooltip and the help text (a screen reader finds it on the item), never silence.
    private void ApplyMenu(RowMenu menu)
    {
        var blocked = _actions.BlockedReason();
        if (menu.Resolve is { } resolve)
        {
            DisabledReason.Apply(resolve, blocked);
        }

        DisabledReason.Apply(menu.Edit, blocked ?? (menu.Row.IsPlain ? null : WriteStrings.ReasonCommentNotPlain));
        DisabledReason.Apply(menu.Delete, blocked);
    }

    // The buttons of the rows that exist now (a list is virtualized: only the visible rows have buttons) read the rules again.
    private void UpdateRowButtons()
    {
        foreach (var button in _list.GetVisualDescendants().OfType<Button>())
        {
            if (button is { Tag: RowButton kind, DataContext: CommentRow row })
            {
                ApplyRowButton(button, kind, row);
            }
        }
    }

    // The menu of the row, made on its first open. Its items act on the row the button was made for. It stands below the button, or at the pointer that asked for it.
    private void ShowMore(Button button, CommentRow row, bool atPointer = false)
    {
        if (IsDisposed)
        {
            return;
        }

        if (!_moreMenus.TryGetValue(button, out var menu))
        {
            menu = MakeMenu(row);
            _moreMenus.Add(button, menu);
            MoreMenusMade++;
        }

        if (menu.Flyout.IsOpen)
        {
            return;
        }

        CloseMoreMenu();
        if (atPointer && button.FindAncestorOfType<ListBoxItem>() is { IsKeyboardFocusWithin: false } item)
        {
            // A right click moves no focus by itself: the closing menu gives the keyboard to its own row, not to the row that had it before.
            item.Focus(NavigationMethod.Pointer);
        }

        ApplyMenu(menu);
        _openMenu = menu;
        menu.Flyout.ShowAt(button, atPointer);
    }

    private RowMenu MakeMenu(CommentRow row)
    {
        var edit = new MenuItem { Header = WriteStrings.CommentsEdit };
        var delete = new MenuItem { Header = WriteStrings.CommentsDelete };
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        MenuItem? resolve = null;
        if (!row.IsReply)
        {
            resolve = new MenuItem { Header = row.Done ? WriteStrings.CommentsReopen : WriteStrings.CommentsResolve };
            resolve.Click += (_, _) => RunFromMenu(RowButton.Resolve, row);
            flyout.Items.Add(resolve);
        }

        flyout.Items.Add(edit);
        flyout.Items.Add(delete);
        var menu = new RowMenu(row, flyout, resolve, edit, delete);
        edit.Click += (_, _) => RunFromMenu(RowButton.Edit, row);
        delete.Click += (_, _) => RunFromMenu(RowButton.Delete, row);
        flyout.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openMenu, menu))
            {
                _openMenu = null;
            }
        };
        return menu;
    }

    // The closing menu gives the focus back to its button: the action runs after that, so that what it hands the focus to (the composer) keeps it. It checks the row again when it runs.
    private void RunFromMenu(RowButton kind, CommentRow row) =>
        Dispatcher.Post(
            () =>
            {
                if (!IsDisposed)
                {
                    OnRowButton(kind, row);
                }
            },
            DispatcherPriority.Background);

    // An open menu belongs to a row that is about to change or go (a rebuild of the list, the pane hidden or gone): it closes first.
    private void CloseMoreMenu()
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

    // A button of a row: the pending refresh runs first, and a row that is not among the rows read now (a comment changed or removed before it) does nothing and says so.
    private void OnRowButton(RowButton kind, CommentRow row)
    {
        if (_actions.BlockedReason() is { } blocked)
        {
            _actions.Note?.Invoke(blocked);
            return;
        }

        Refresh.Flush();
        if (LiveCommentOf(row) is not { } comment)
        {
            _actions.Note?.Invoke(WriteStrings.NoteCommentRowStale);
            ForceRefresh();
            KeepTheFocus();
            return;
        }

        switch (kind)
        {
            case RowButton.Reply:
                WithAuthor(() => OpenComposer(CommentPostKind.Reply, comment, row));
                break;
            case RowButton.Edit:
                if (!row.IsPlain)
                {
                    _actions.Note?.Invoke(WriteStrings.ReasonCommentNotPlain);
                    return;
                }

                OpenComposer(CommentPostKind.Edit, comment, row);
                break;
            case RowButton.Resolve:
                var place = IndexOfRow(row);
                _ = _actions.Run(new CommentRowAction(row.Done ? CommentRowCommand.Reopen : CommentRowCommand.Resolve, comment));
                ForceRefresh();
                KeepTheFocus(place);
                break;
            case RowButton.Delete:
                _ = _actions.Run(new CommentRowAction(CommentRowCommand.Delete, comment));
                ForceRefresh();
                KeepTheFocus();
                break;
            case RowButton.More:
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    // The row of the action was rebuilt or removed, and the focus on it or on its button went with it: the focus goes to the row at its place (when one is asked for), else to the list or the page,
    // at once, and is checked once more after the menu has closed.
    private void KeepTheFocus(int place = -1)
    {
        FocusIfLost(place);
        Dispatcher.Post(() => FocusIfLost(place), DispatcherPriority.Background);
    }

    private NavigationMethod LastInput => _actions.LastInput?.Invoke() ?? NavigationMethod.Tab;

    private void FocusIfLost(int place)
    {
        if (IsDisposed || !IsEffectivelyVisible)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } focused && focused.IsAttachedToVisualTree())
        {
            return;
        }

        if (place >= 0 && _rows.Count > 0)
        {
            _list.UpdateLayout();
            if (_list.ContainerFromIndex(Math.Min(place, _rows.Count - 1)) is { } item && item.Focus(LastInput))
            {
                return;
            }
        }

        FocusAfterComposer();
    }

    private static TextBlock Line(string text)
    {
        var line = Text("comments-line");
        line.Text = text;
        return line;
    }

    // The menu of one row with the items the rules switch.
    private sealed class RowMenu(CommentRow row, MenuFlyout flyout, MenuItem? resolve, MenuItem edit, MenuItem delete)
    {
        public CommentRow Row { get; } = row;

        public MenuFlyout Flyout { get; } = flyout;

        /// <summary>Resolve or Reopen; null for a reply, which follows its thread.</summary>
        public MenuItem? Resolve { get; } = resolve;

        public MenuItem Edit { get; } = edit;

        public MenuItem Delete { get; } = delete;
    }
}
