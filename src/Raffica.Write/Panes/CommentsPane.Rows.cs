using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Write.Layout;

namespace Raffica.Write.Panes;

internal sealed partial class CommentsPane
{
    // The buttons of a row carry their kind in the tag; the row is their data context.
    private enum RowButton
    {
        Reply,
        Resolve,
        Edit,
        Delete,
    }

    private const double ResolvedOpacity = 0.6;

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

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        if (!row.IsReply)
        {
            buttons.Children.Add(RowButtonOf(RowButton.Reply, WriteStrings.CommentsReply, author, row));
            buttons.Children.Add(RowButtonOf(RowButton.Resolve, row.Done ? WriteStrings.CommentsReopen : WriteStrings.CommentsResolve, author, row));
        }

        buttons.Children.Add(RowButtonOf(RowButton.Edit, WriteStrings.CommentsEdit, author, row));
        buttons.Children.Add(RowButtonOf(RowButton.Delete, WriteStrings.CommentsDelete, author, row));
        lines.Children.Add(buttons);

        var border = new Border { Child = lines, Padding = new Thickness(8, 6), DataContext = row };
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

    private Button RowButtonOf(RowButton kind, string text, string author, CommentRow row)
    {
        var button = new Button { Content = text, Tag = kind, DataContext = row, MinHeight = 24, Margin = new Thickness(0, 0, 4, 0) };
        button.Classes.Add("boxed");
        AutomationProperties.SetName(button, $"{text}, {author}");
        button.Click += (_, _) => OnRowButton(kind, row);
        ApplyRowButton(button, kind, row);
        return button;
    }

    // The rules of a row button: a block (a save, an opening, a failed session) holds all four, and a comment that is not plain cannot be edited (the reason is the tooltip and the help text, never silence).
    private void ApplyRowButton(Button button, RowButton kind, CommentRow row)
    {
        var blocked = _actions.BlockedReason();
        string? why = blocked;
        if (why is null && kind == RowButton.Edit && !row.IsPlain)
        {
            why = WriteStrings.ReasonCommentNotPlain;
        }

        DisabledReason.Apply(button, why);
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
                _ = _actions.Run(new CommentRowAction(row.Done ? CommentRowCommand.Reopen : CommentRowCommand.Resolve, comment));
                ForceRefresh();
                break;
            case RowButton.Delete:
                _ = _actions.Run(new CommentRowAction(CommentRowCommand.Delete, comment));
                ForceRefresh();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static TextBlock Line(string text)
    {
        var line = Text("comments-line");
        line.Text = text;
        return line;
    }
}
