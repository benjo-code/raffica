using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Sheets.Reading;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Panes;

/// <summary>The name of a group above its rows. The keyboard passes it.</summary>
internal sealed record NavigatorHeading(string Text);

/// <summary>What the workbook on screen consists of. A click or Enter on a row chooses it; the arrow keys only move.</summary>
internal sealed class NavigatorPane : UserControl, IPaneSheet
{
    private readonly TextBlock _reading;
    private WorkbookOutline? _outline;
    private List<NavigatorRow> _rows = [];

    public NavigatorPane()
    {
        List = new ListBox
        {
            Classes = { "pane-rows" },
            SelectionMode = SelectionMode.Single,
            ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<object>(static (item, _) => item switch
            {
                NavigatorHeading heading => HeadingOf(heading),
                NavigatorRow row => LineOf(row),
                _ => null,
            }),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(List, SheetsStrings.CmdNavigator);
        List.ContainerPrepared += (_, e) => Prepare(e.Container, List.Items[e.Index]);
        List.AddHandler(KeyDownEvent, OnListKey, RoutingStrategies.Tunnel);
        List.AddHandler(PointerReleasedEvent, OnListReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        Content = List;
        _reading = new TextBlock { Text = SheetsStrings.NavigatorReading, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 4), VerticalAlignment = VerticalAlignment.Center };
        _reading.Classes.Add("secondary");
    }

    /// <summary>The user chose a row, one without a target too.</summary>
    public event Action<NavigatorRow>? Chosen;

    public event Action? SheetChanged;

    /// <summary>None: sheets, names and links together are no number that says anything.</summary>
    public int? Count => null;

    /// <summary>Says that reading goes on, as long as it does.</summary>
    public Control? Footer { get; private set; }

    internal ListBox List { get; }

    /// <summary>How often the rows of an outline were asked for.</summary>
    internal int ReadCount { get; private set; }

    /// <summary>How often the list was filled.</summary>
    internal int BuildCount { get; private set; }

    /// <summary>Why nothing happens when a row is chosen, or null when it leads somewhere.</summary>
    public static string? ReasonOf(NavigatorRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Target is not null ? null : row.Group == NavigatorGroup.Hidden ? SheetsStrings.NoteEntryHidden : SheetsStrings.NoteEntryWithoutCells;
    }

    /// <summary>Shows an outline. Rows that are the same as before stay as they are.</summary>
    /// <param name="isReading">Whether more of the workbook will come.</param>
    public void Show(WorkbookOutline outline, bool isReading)
    {
        ArgumentNullException.ThrowIfNull(outline);
        if (!ReferenceEquals(outline, _outline))
        {
            _outline = outline;
            ReadCount++;
            List<NavigatorRow> rows = [.. NavigatorRows.Of(outline)];
            if (!rows.SequenceEqual(_rows))
            {
                Fill(rows);
            }
        }

        if (isReading != Footer is not null)
        {
            Footer = isReading ? _reading : null;
            SheetChanged?.Invoke();
        }
    }

    /// <summary>The selected row takes the keyboard, else that of the sheet on screen, else the first one.</summary>
    /// <param name="activeSheet">The index of the sheet on screen, -1 for none.</param>
    /// <param name="method">How the user asked for it: only the keyboard shows a ring.</param>
    public void FocusRows(int activeSheet, NavigationMethod method)
    {
        // The heading of the sheets is in front of them.
        var ofSheet = _rows.FindIndex(r => r.Group == NavigatorGroup.Sheets && r.Target?.Sheet == activeSheet) + 1;
        FocusRow(List.SelectedIndex >= 0 ? List.SelectedIndex : Math.Max(ofSheet, 1), method);
    }

    private void Fill(List<NavigatorRow> rows)
    {
        BuildCount++;
        _rows = rows;
        var selected = List.SelectedItem;
        var hadKeyboard = List.IsKeyboardFocusWithin;
        var offset = List.Scroll?.Offset ?? default;
        var items = new List<object>(rows.Count + 6);
        foreach (var row in rows)
        {
            if (items.Count == 0 || ((NavigatorRow)items[^1]).Group != row.Group)
            {
                items.Add(new NavigatorHeading(NameOf(row.Group)));
            }

            items.Add(row);
        }

        List.ItemsSource = items;
        List.SelectedIndex = selected is null ? -1 : items.IndexOf(selected);
        if (hadKeyboard)
        {
            FocusRows(-1, NavigationMethod.Unspecified);
        }
        else if (List.Scroll is { } scroll && List.SelectedIndex >= 0)
        {
            scroll.Offset = offset;
        }
    }

    private static string NameOf(NavigatorGroup group) => group switch
    {
        NavigatorGroup.Sheets => SheetsStrings.NavigatorSheets,
        NavigatorGroup.Names => SheetsStrings.NavigatorNames,
        NavigatorGroup.Tables => SheetsStrings.NavigatorTables,
        NavigatorGroup.Drawings => SheetsStrings.NavigatorDrawings,
        NavigatorGroup.Hidden => SheetsStrings.NavigatorHidden,
        _ => SheetsStrings.NavigatorExternalLinks,
    };

    private static TextBlock HeadingOf(NavigatorHeading heading)
    {
        var text = new TextBlock { Classes = { "index-small" }, Text = heading.Text, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(5, 0, 0, 3) };
        text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable("Raffica.Brush.Text.Secondary"));
        return text;
    }

    // The text keeps its room, and what stands behind it gets the rest.
    private static Avalonia.Controls.Grid LineOf(NavigatorRow row)
    {
        var text = new TextBlock { Text = row.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, MaxWidth = row.Detail is null ? double.PositiveInfinity : 130 };
        var line = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Margin = new Thickness(13, 0, 0, 0), Children = { text } };
        if (row.Detail is null)
        {
            line.ColumnDefinitions = new ColumnDefinitions("*");
            return line;
        }

        var detail = new TextBlock { Classes = { "secondary" }, Text = row.Detail, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Controls.Grid.SetColumn(detail, 1);
        line.Children.Add(detail);
        return line;
    }

    // Containers are used again for another item.
    private static void Prepare(Control container, object? item)
    {
        var row = item as NavigatorRow;
        container.Focusable = row is not null;
        container.IsHitTestVisible = row is not null;
        var name = row is null ? ((NavigatorHeading)item!).Text : row.Detail is null ? row.Text : $"{row.Text}, {row.Detail}";
        AutomationProperties.SetName(container, name);
        AutomationProperties.SetHeadingLevel(container, row is null ? 2 : 0);
        AutomationProperties.SetHelpText(container, row is null ? null : ReasonOf(row));
        ToolTip.SetTip(container, row is null ? null : name);
    }

    // Home and End of the list stop at a heading; the rows begin and end elsewhere.
    private void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Home or Key.End or Key.Enter or Key.Space))
        {
            return;
        }

        e.Handled = true;
        if (e.Key is Key.Home or Key.End)
        {
            FocusRow(e.Key == Key.Home ? 1 : List.ItemCount - 1, NavigationMethod.Directional);
        }
        else if (List.SelectedItem is NavigatorRow row)
        {
            Chosen?.Invoke(row);
        }
    }

    private void OnListReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { IsPointerOver: true } container
            && List.ItemFromContainer(container) is NavigatorRow row)
        {
            Chosen?.Invoke(row);
        }
    }

    private void FocusRow(int index, NavigationMethod method)
    {
        if (index >= List.ItemCount || index < 0)
        {
            return;
        }

        if (index == 1)
        {
            // With its heading.
            List.ScrollIntoView(0);
        }

        List.SelectedIndex = index;
        List.ScrollIntoView(index);
        List.ContainerFromIndex(index)?.Focus(method);
    }
}
