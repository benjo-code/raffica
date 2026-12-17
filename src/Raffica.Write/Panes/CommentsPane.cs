using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;

namespace Raffica.Write.Panes;

/// <summary>
/// The comments pane of one document tab (300 px, the right slot of the frame, shared with the formatting, Sections and revisions panes): the comments of the document in the order of the text, every reply right under the root of
/// its thread, each with its author (and the colour the layout gives that name), its date as the file has it, its text, and the buttons Reply, Resolve or Reopen and More (the menu of the row, which the menu keys and a right click open too: Resolve or Reopen, Edit, Delete); a "Show resolved" filter (on at the start, resolved
/// threads dimmed and marked); and one composer in the footer, there while it is open, for a new comment, a reply or an edit (Post, Cancel, Esc cancels and keeps the text for next time, Ctrl or Command with Enter posts). Selecting a row selects its range
/// in the text and scrolls there, and a caret inside a range selects that comment's row after a pause. A row names its comment by its position in the read of the moment and acts only when the document, read again after the pending
/// refresh, still holds an equal row there; the action then checks the identity of the live comment itself (two comments with one number are told apart by object, never by number). Like the other panes it is made when first
/// opened and kept until the tab closes (nothing exists before), follows the tab's edits through one debounced refresh (never a read per key), reads on the UI thread, reads nothing while a save runs, lists at most
/// <see cref="CommentsSource.MaximumRows"/> rows and lets go of everything while hidden. The slot shows the number of threads that pass the filter. The rows are compared by value: a refresh that finds them as they were makes none again, which keeps the selection, the focus and the scroll.
/// </summary>
internal sealed partial class CommentsPane : RightSlotPane
{
    private readonly CommentsPaneActions _actions;
    private readonly CommentsSource _source = new();
    private readonly TextBlock _hint;
    private readonly TextBlock _notice;
    private readonly CheckBox _showResolved;
    private readonly ListBox _list;
    private readonly ObservableCollection<CommentRow> _rows = [];
    private readonly FormatDisplayRefresh _caretSync;
    private CommentsView? _view;
    private EditSession? _session;
    private Viewing.LayoutRunner? _runnerHooked;
    private bool _syncing;

    /// <summary>Makes the pane of a tab; it reads the comments at once and follows the tab's edits.</summary>
    public CommentsPane(WriteTab tab, CommentsPaneActions actions)
        : base(tab, RefreshDelay, followsNewEditors: true)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _actions = actions;
        _caretSync = new FormatDisplayRefresh(SyncCaret, RefreshDelay);

        _hint = Text("comments-hint");
        _hint.Text = WriteStrings.CommentsHint;
        _hint.Focusable = true;
        _hint.IsTabStop = true;
        AutomationProperties.SetName(_hint, WriteStrings.CommentsHint);

        _showResolved = new CheckBox { Name = "PART_ShowResolved", Content = WriteStrings.CommentsShowResolved, IsChecked = true };
        AutomationProperties.SetName(_showResolved, WriteStrings.CommentsShowResolved);
        _showResolved.IsCheckedChanged += (_, _) => OnFilterChosen();

        _notice = Text("comments-hint");
        _notice.IsVisible = false;

        _list = new ListBox
        {
            Name = "PART_List",
            ItemsSource = _rows,
            ItemTemplate = new FuncDataTemplate<CommentRow>((row, _) => row is null ? null : CreateRow(row)),
            IsVisible = false,
        };
        _list.Classes.Add("pane-rows");
        _list.Classes.Add("cards");
        AutomationProperties.SetName(_list, WriteStrings.CommentsTitle);
        _list.SelectionChanged += OnRowSelected;
        AskForMenus();

        BuildComposer();
        var top = new StackPanel { Spacing = 6, Margin = new Thickness(12, 6, 12, 8) };
        top.Children.Add(_hint);
        top.Children.Add(_showResolved);
        top.Children.Add(_notice);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(top);
        Grid.SetRow(_list, 1);
        root.Children.Add(_list);
        Content = root;

        Start();
    }

    /// <summary>How long the edits must pause before the pane reads again (and before the caret's comment is selected).</summary>
    internal static TimeSpan RefreshDelay { get; } = TimeSpan.FromMilliseconds(200);

    /// <summary>The number of threads that pass the filter; null while the comments cannot be read.</summary>
    public override int? Count => _view?.Threads;

    /// <summary>The composer while it is open.</summary>
    public override Control? Footer => IsComposerOpen ? _composerBox : null;

    /// <inheritdoc />
    protected override Control? FooterPart => _composerBox;

    /// <summary>The source the pane reads through (tests count its reads).</summary>
    internal CommentsSource Source => _source;

    /// <summary>How many rows were made (a refresh that finds the rows as they are makes none).</summary>
    internal int RowsBuilt { get; private set; }

    /// <summary>How many times the list of rows changed.</summary>
    internal int Rebuilds { get; private set; }

    /// <summary>The rows as shown, in order.</summary>
    internal IReadOnlyList<CommentRow> Rows => [.. _rows];

    /// <summary>The live comment of each row of the last read (tests; what an action checks).</summary>
    internal IReadOnlyList<Model.Comment> CommentsShown => _view?.Comments ?? [];

    /// <summary>The line that stands in for the list or says how many there are (no comments, all resolved, too many); null while there is none.</summary>
    internal string? NoticeText => _notice.IsVisible ? _notice.Text : null;

    /// <summary>The debounced caret follow (tests run it now with <see cref="FormatDisplayRefresh.Flush"/>).</summary>
    internal FormatDisplayRefresh CaretSync => _caretSync;

    /// <summary>The index of the selected row, -1 for none.</summary>
    internal int SelectedIndex => _list.SelectedIndex;

    /// <summary>The comment of the row that is selected in the list as the last read holds it, null for none (what the comment commands act on while the pane has a choice; an action checks the identity again).</summary>
    internal Model.Comment? SelectedComment => IsLive && _list.SelectedItem is CommentRow row ? LiveCommentOf(row) : null;

    /// <summary>Selects the row of a comment in the list without moving the text (the walk through the comments has already gone there); false when the list does not show it.</summary>
    internal bool SelectComment(Model.Comment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        if (!IsLive || _view is not { } view)
        {
            return false;
        }

        var at = -1;
        for (var i = 0; i < view.Comments.Count; i++)
        {
            if (ReferenceEquals(view.Comments[i], comment))
            {
                at = i;
                break;
            }
        }

        if (at < 0 || at >= _rows.Count)
        {
            return false;
        }

        _syncing = true;
        try
        {
            _list.SelectedIndex = at;
            _list.ScrollIntoView(at);
        }
        finally
        {
            _syncing = false;
        }

        UpdateControls();
        return true;
    }

    // The pane follows the tab's edits (every edit, undo, redo, refresh of fields asks for the debounced refresh, which is the only read, and the source answers a repeated question from memory), the layout while only the
    // first blocks of the file are open (the full model arriving gives the first read) and, with a session, the caret (one debounced look, nothing per key).
    protected override void Follow()
    {
        Unfollow();
        Tab.ModelEdited += RequestRefresh;
        Tab.Runner.Changed += OnRunnerChanged;
        _runnerHooked = Tab.Runner;
        if (Tab.Editor is { } session)
        {
            _session = session;
            session.SelectionChanged += OnSelectionChanged;
        }
    }

    protected override void Unfollow()
    {
        Tab.ModelEdited -= RequestRefresh;
        if (_runnerHooked is { } runner)
        {
            runner.Changed -= OnRunnerChanged;
            _runnerHooked = null;
        }

        if (_session is { } session)
        {
            session.SelectionChanged -= OnSelectionChanged;
            _session = null;
        }

        _caretSync.Cancel();
        if (IsDisposed)
        {
            _caretSync.Dispose();
        }
    }

    private void OnRunnerChanged()
    {
        if (_view is null)
        {
            RequestRefresh();
        }
    }

    // A caret move costs one restart of a timer: the comment under the caret is looked up when the caret has paused.
    private void OnSelectionChanged()
    {
        if (IsLive && _view is { Rows.Count: > 0 })
        {
            _caretSync.Request();
        }
    }

    // The read and the redraw of the pane (UI thread only: the model is edited there).
    protected override void ShowNow()
    {
        if (Tab.Docx.IsPrefix)
        {
            ShowNotice(WriteStrings.ReasonEditOpening);
            return;
        }

        if (_actions.BlockedReason() is not null)
        {
            // The model is not read while a save holds it; what is on show stays until the save ends (the window asks again then).
            UpdateControls();
            return;
        }

        var view = _source.Read(Tab.Docx.Model, _showResolved.IsChecked == true);
        _view = view;
        _syncing = true;
        try
        {
            SyncRows(view.Rows);
            ShowState(view);
        }
        finally
        {
            _syncing = false;
        }

        RaiseSheetChanged();
        UpdateControls();
    }

    private void ShowNotice(string text)
    {
        _view = null;
        _syncing = true;
        try
        {
            SyncRows([]);
        }
        finally
        {
            _syncing = false;
        }

        _list.IsVisible = false;
        SetNotice(text);
        RaiseSheetChanged();
        UpdateControls();
    }

    private void SetNotice(string? text)
    {
        _notice.IsVisible = text is not null;
        _notice.Text = text ?? string.Empty;
        AutomationProperties.SetName(_notice, text ?? string.Empty);
    }

    private void ShowState(CommentsView view)
    {
        SetNotice(
            view.Unreadable ? WriteStrings.ReasonCommentCommentsPartUnreadable
            : view.Total == 0 ? WriteStrings.CommentsNone
            : view.Matching == 0 ? WriteStrings.CommentsAllResolved
            : view.Matching > CommentsSource.MaximumRows ? WriteStrings.Fill(WriteStrings.CommentsTooMany, view.Matching, CommentsSource.MaximumRows)
            : null);
        _list.IsVisible = view.Rows.Count > 0;
    }

    // The rows are replaced where they differ (the common start and end stay): a refresh that finds them as they were changes nothing, and the selection goes by position.
    private void SyncRows(IReadOnlyList<CommentRow> rows)
    {
        var selected = _list.SelectedItem as CommentRow;
        var selectedAt = _list.SelectedIndex;
        var prefix = 0;
        while (prefix < _rows.Count && prefix < rows.Count && _rows[prefix].Equals(rows[prefix]))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < _rows.Count - prefix && suffix < rows.Count - prefix && _rows[^(suffix + 1)].Equals(rows[^(suffix + 1)]))
        {
            suffix++;
        }

        if (prefix + suffix != _rows.Count || prefix + suffix != rows.Count)
        {
            Rebuilds++;
            CloseMoreMenu();
            for (var i = _rows.Count - suffix - 1; i >= prefix; i--)
            {
                _rows.RemoveAt(i);
            }

            for (var i = prefix; i < rows.Count - suffix; i++)
            {
                _rows.Insert(i, rows[i]);
            }

            var index = selected is null ? -1 : _rows.IndexOf(selected);
            if (_list.SelectedIndex != index)
            {
                _list.SelectedIndex = index;
            }
        }
    }

    private void OnFilterChosen()
    {
        if (_syncing || IsDisposed)
        {
            return;
        }

        ForceRefresh();
    }

    // A selected row selects its comment's range and scrolls there; a row the pane cannot trust (the document changed) is read again.
    private void OnRowSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || IsDisposed)
        {
            return;
        }

        UpdateControls();
        if (_list.SelectedItem is not CommentRow row)
        {
            return;
        }

        // A blocked document (a save runs) goes nowhere; the row says why, as the buttons do, and the list is not read.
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

        if (!_actions.GoTo(comment))
        {
            ForceRefresh();
        }
    }

    // The live comment of a row of the list, or null when the read of the moment does not hold an equal row at its position (the row is stale). The position is the row's place in the list: the list and the read are the same length.
    private Model.Comment? LiveCommentOf(CommentRow row)
    {
        var at = IndexOfRow(row);
        return _view is { } view && at >= 0 && at < view.Rows.Count && view.Rows[at].Equals(row) ? view.Comments[at] : null;
    }

    private int IndexOfRow(CommentRow row)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            if (ReferenceEquals(_rows[i], row))
            {
                return i;
            }
        }

        return -1;
    }

    // The caret has paused: the comment whose range holds it is selected in the list (no move of the text: the selection of the row is the pane's own).
    private void SyncCaret()
    {
        if (!IsLive || _actions.BlockedReason() is not null || _view is null)
        {
            return;
        }

        Refresh.Flush();
        if (_view is not { } view || _actions.CommentAtCaret() is not { } comment)
        {
            return;
        }

        var at = -1;
        for (var i = 0; i < view.Comments.Count; i++)
        {
            if (ReferenceEquals(view.Comments[i], comment))
            {
                at = i;
                break;
            }
        }

        if (at < 0 || at >= _rows.Count || _list.SelectedIndex == at)
        {
            return;
        }

        _syncing = true;
        try
        {
            _list.SelectedIndex = at;
            _list.ScrollIntoView(at);
        }
        finally
        {
            _syncing = false;
        }

        UpdateControls();
    }

    private void ForceRefresh()
    {
        Refresh.Cancel();
        RefreshNow();
    }

    private static TextBlock Text(string style)
    {
        var text = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        text.Classes.Add(style);
        return text;
    }

    private static Button ActionButton(string name, string text, Action click)
    {
        var button = new Button { Name = name, Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
        button.Classes.Add("boxed");
        button.Classes.Add("wrap");
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }
}
