using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Frame;

namespace Raffica.Gallery.FrameDemo;

/// <summary>One row of a demo pane: the text, an icon or none, and the level of indent.</summary>
internal sealed record DemoRow(string Text, string? Icon = null, int Level = 1);

/// <summary>
/// The content of the four panes of the frame demo, as the apps give theirs: a list of flush rows of 28 (class <c>pane-rows</c>) or cards, the count
/// of the header and a footer with the actions of the selection (the heading buttons of the outline, the composer of the comments, the buttons
/// that accept or reject a change). Nothing but the rows and buttons do anything: an action reports "Ran: name" through <c>ran</c>.
/// </summary>
internal static class DemoPanes
{
    private static readonly FuncDataTemplate<DemoRow> s_row = new((row, _) => RowContent(row), supportsRecycling: false);

    /// <summary>The sheet of <paramref name="pane"/> in the running language.</summary>
    public static DemoPaneSheet Create(DemoPane pane, Action<string> ran) => pane switch
    {
        DemoPane.Outline => Outline(ran),
        DemoPane.Pages => Pages(),
        DemoPane.Comments => Comments(ran),
        _ => Changes(ran),
    };

    private static DemoPaneSheet Outline(Action<string> ran)
    {
        var rows = new[]
        {
            new DemoRow(GalleryStrings.Outline1, "ChevronDown"),
            new DemoRow(GalleryStrings.Outline2, Level: 2),
            new DemoRow(GalleryStrings.Outline3, Level: 2),
            new DemoRow(GalleryStrings.Outline4, "ChevronRight"),
        };
        var footer = Footer(
            GalleryStrings.FooterHeading,
            Action("ArrowUp", GalleryStrings.FooterMoveUp, ran),
            Action("ArrowDown", GalleryStrings.FooterMoveDown, ran),
            Action("ListIndentDecrease", GalleryStrings.FooterPromote, ran),
            Action("ListIndentIncrease", GalleryStrings.FooterDemote, ran));
        return new DemoPaneSheet(Rows(rows, GalleryStrings.OutlineName), footer, rows.Length);
    }

    private static DemoPaneSheet Pages()
    {
        var rows = Enumerable.Range(1, 12).Select(n => new DemoRow(GalleryStrings.PageRow(n), "File")).ToList();
        return new DemoPaneSheet(Rows(rows, GalleryStrings.PanePages), footer: null, rows.Count);
    }

    private static DemoPaneSheet Comments(Action<string> ran)
    {
        var threads = new StackPanel
        {
            Children =
            {
                Thread(GalleryStrings.CommentAuthor1, GalleryStrings.Comment1, current: true, ran),
                Thread(GalleryStrings.CommentAuthor2, GalleryStrings.Comment2, current: false, ran),
            },
        };
        var field = new TextBox { PlaceholderText = GalleryStrings.ComposerPlaceholder, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(field, GalleryStrings.ComposerPlaceholder);
        var send = new Button { Content = GalleryStrings.ComposerSend, VerticalAlignment = VerticalAlignment.Center };
        send.Classes.Add("primary");
        send.Click += (_, _) => ran(GalleryStrings.ComposerSend);
        Grid.SetColumn(send, 1);
        var composer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { field, send } };
        field.Margin = new Thickness(0, 0, 6, 0);
        return new DemoPaneSheet(new ScrollViewer { Content = threads }, composer, threads.Children.Count);
    }

    private static DemoPaneSheet Changes(Action<string> ran)
    {
        var rows = new ObservableCollection<DemoRow>
        {
            new(GalleryStrings.ChangeRow1, "Plus"),
            new(GalleryStrings.ChangeRow2, "Minus"),
            new(GalleryStrings.ChangeRow3, "Pencil"),
        };
        var list = Rows(rows, GalleryStrings.PaneChanges);
        DemoPaneSheet? sheet = null;
        Button Resolve(string icon, string name) => DemoIcon.Quiet(icon, name, () =>
        {
            // Accepting and rejecting both settle the selected change: it leaves the list.
            if (list.SelectedIndex >= 0)
            {
                rows.RemoveAt(list.SelectedIndex);
                list.SelectedIndex = rows.Count > 0 ? 0 : -1;
                sheet!.Count = rows.Count;
            }

            ran(name);
        });
        var footer = Footer(GalleryStrings.FooterChange, Resolve("Check", GalleryStrings.FooterAccept), Resolve("X", GalleryStrings.FooterReject), Action("SkipForward", GalleryStrings.FooterNext, ran));
        sheet = new DemoPaneSheet(list, footer, rows.Count);
        return sheet;
    }

    private static ListBox Rows(System.Collections.IEnumerable rows, string name)
    {
        var list = new ListBox { ItemsSource = rows, ItemTemplate = s_row, SelectedIndex = 0 };
        list.Classes.Add("pane-rows");
        AutomationProperties.SetName(list, name);
        list.ContainerPrepared += (_, e) => AutomationProperties.SetName(e.Container, (e.Container as ContentControl)?.Content is DemoRow row ? row.Text : null);
        return list;
    }

    private static StackPanel RowContent(DemoRow row)
    {
        var text = new TextBlock { Text = row.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(row.Level > 1 ? 30 : 0, 0, 0, 0) };
        if (row.Icon is not null)
        {
            content.Children.Add(DemoIcon.Create(row.Icon, 14));
        }

        content.Children.Add(text);
        return content;
    }

    // A thread of the comments pane: author, text and the two actions. The thread the caret is in has the fill of the sheet.
    private static Border Thread(string author, string text, bool current, Action<string> ran)
    {
        var name = new TextBlock { Text = author };
        name.Classes.Add("ui-emphasis");
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        body.Classes.Add("ui");
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            Margin = new Thickness(-6, 7, 0, 0),
            Children =
            {
                DemoIcon.Quiet("Reply", GalleryStrings.CommentReply, GalleryStrings.CommentReply, () => ran(GalleryStrings.CommentReply)),
                DemoIcon.Quiet("MessageSquareCheck", GalleryStrings.CommentResolve, GalleryStrings.CommentResolve, () => ran(GalleryStrings.CommentResolve)),
            },
        };
        var card = new Border { Padding = new Thickness(12, 11, 12, 9), BorderThickness = new Thickness(0, 0, 0, 1), Child = new StackPanel { Children = { name, body, actions } } };
        card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("Raffica.Brush.Rule"));
        if (current)
        {
            card.Bind(Border.BackgroundProperty, card.GetResourceObservable("Raffica.Brush.Surface.Fill"));
        }

        return card;
    }

    private static Button Action(string icon, string name, Action<string> ran) => DemoIcon.Quiet(icon, name, () => ran(name));

    // The footer of a sheet: the label of what its buttons act on at the left, the buttons at the right.
    private static Grid Footer(string label, params Button[] buttons)
    {
        var text = new TextBlock { Text = label, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Classes.Add("index-small");
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.AddRange(buttons);
        Grid.SetColumn(stack, 2);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { text, stack } };
    }
}
