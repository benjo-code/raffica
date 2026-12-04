using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Viewing;

namespace Raffica.Write.Panes;

/// <summary>
/// The revisions pane of one document tab (256 px, the right slot of the frame, shared with the formatting and the Sections pane): the tracked changes of the document in document order, each with what happened, who did it,
/// when and an excerpt of the text; a filter by author and one by kind (changes of formatting are hidden until the kind filter shows them, and the pane says how many it hides); the buttons Accept, Reject, Next and Previous.
/// Selecting a row moves the caret to the change and scrolls there. A row names its revision by its index in the scan and its value, and acts only when the document, read again after the pending refresh, still holds an
/// equal row at that index: a row that no longer belongs to the document does nothing and says so. A row whose change Write cannot resolve shows the reason as its tooltip and the editor leaves it when asked (the pane never
/// decides what can be resolved: it reads the outcome of the operation). Like the other panes it is made when first opened and kept until the tab closes (nothing exists before), follows the tab's edits through one
/// debounced refresh (never a read per key), reads on the UI thread where the model is edited, reads nothing while a save runs, lists at most <see cref="RevisionsSource.MaximumRows"/> rows and lets go of everything
/// while hidden. The rows are compared by value: a refresh that finds them as they were makes none again, which keeps the selection, the focus and the scroll position.
/// </summary>
internal sealed class RevisionsPane : UserControl, IDisposable, IRightSlotPane
{
    private static readonly RevisionKindFilter[] s_kinds = [RevisionKindFilter.Changes, RevisionKindFilter.Insertions, RevisionKindFilter.Deletions, RevisionKindFilter.Moves, RevisionKindFilter.Formatting, RevisionKindFilter.All];

    private readonly WriteTab _tab;
    private readonly RevisionsPaneActions _actions;
    private readonly RevisionsSource _source = new();
    private readonly FormatDisplayRefresh _refresh;
    private readonly TextBlock _hint;
    private readonly TextBlock _notice;
    private readonly TextBlock _hiddenLine;
    private readonly ComboBox _author;
    private readonly ComboBox _kind;
    private readonly ListBox _list;
    private readonly Button _accept;
    private readonly Button _reject;
    private readonly Button _next;
    private readonly Button _previous;
    private readonly ObservableCollection<RevisionRow> _rows = [];
    private readonly List<(string Text, string? Author)> _authorChoices = [];
    private RevisionFilter _filter = RevisionFilter.Default;
    private RevisionsView? _view;
    private LayoutRunner? _runner;
    private bool _syncing;
    private bool _active = true;
    private bool _disposed;

    /// <summary>Makes the pane of a tab; it reads the revisions at once and follows the tab's edits.</summary>
    public RevisionsPane(WriteTab tab, RevisionsPaneActions actions)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(actions);
        _tab = tab;
        _actions = actions;
        _refresh = new FormatDisplayRefresh(RefreshNow, RefreshDelay);

        _hint = Text("revisions-hint");
        _hint.Text = WriteStrings.RevisionsHint;
        _hint.Focusable = true;
        _hint.IsTabStop = true;
        AutomationProperties.SetName(_hint, WriteStrings.RevisionsHint);

        _author = Combo("PART_Author", WriteStrings.RevisionsAuthorLabel);
        _kind = Combo("PART_Kind", WriteStrings.RevisionsKindLabel);
        _kind.ItemsSource = new[] { WriteStrings.RevisionsKindChanges, WriteStrings.RevisionsKindInsertions, WriteStrings.RevisionsKindDeletions, WriteStrings.RevisionsKindMoves, WriteStrings.RevisionsKindFormatting, WriteStrings.RevisionsKindAll };
        _kind.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => OnFilterChosen();
        _author.SelectionChanged += (_, _) => OnFilterChosen();

        _hiddenLine = Text("revisions-line");
        _hiddenLine.IsVisible = false;
        _notice = Text("revisions-hint");
        _notice.IsVisible = false;

        _list = new ListBox
        {
            Name = "PART_List",
            ItemsSource = _rows,
            ItemTemplate = new FuncDataTemplate<RevisionRow>((row, _) => row is null ? null : CreateRow(row)),
            IsVisible = false,
        };
        AutomationProperties.SetName(_list, WriteStrings.RevisionsTitle);
        _list.SelectionChanged += OnRowSelected;

        _accept = ActionButton("PART_Accept", WriteStrings.CmdAcceptChange, () => Act(RevisionAction.Accept));
        _reject = ActionButton("PART_Reject", WriteStrings.CmdRejectChange, () => Act(RevisionAction.Reject));
        _next = ActionButton("PART_Next", WriteStrings.CmdNextChange, () => Step(forward: true));
        _previous = ActionButton("PART_Previous", WriteStrings.CmdPreviousChange, () => Step(forward: false));

        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 4 };
        AddFilter(filters, 0, WriteStrings.RevisionsAuthorLabel, _author);
        AddFilter(filters, 1, WriteStrings.RevisionsKindLabel, _kind);

        var top = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(_hint);
        top.Children.Add(filters);
        top.Children.Add(_hiddenLine);
        top.Children.Add(_notice);

        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 4, RowSpacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        Place(buttons, _accept, 0, 0);
        Place(buttons, _reject, 0, 1);
        Place(buttons, _next, 1, 0);
        Place(buttons, _previous, 1, 1);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(top);
        Grid.SetRow(_list, 1);
        root.Children.Add(_list);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);
        Content = root;

        _tab.Disposing += Dispose;
        Attach();
        RefreshNow();
    }

    /// <summary>How long the edits must pause before the pane reads again.</summary>
    internal static TimeSpan RefreshDelay { get; } = TimeSpan.FromMilliseconds(200);

    /// <summary>The refresh that waits for the pause (tests run it now with <see cref="FormatDisplayRefresh.Flush"/>).</summary>
    internal FormatDisplayRefresh Refresh => _refresh;

    /// <summary>The source the pane reads through (tests count its reads).</summary>
    internal RevisionsSource Source => _source;

    /// <summary>How many times the pane showed a state (the first fill and every refresh that ran).</summary>
    internal int RefreshCount { get; private set; }

    /// <summary>How many rows were made (a row is a few controls; a refresh that finds the rows as they are makes none).</summary>
    internal int RowsBuilt { get; private set; }

    /// <summary>How many times the list of rows changed.</summary>
    internal int Rebuilds { get; private set; }

    /// <summary>The rows as shown, in order.</summary>
    internal IReadOnlyList<RevisionRow> Rows => [.. _rows];

    /// <summary>The line that stands in for the list or says how many rows there are (no changes, none that pass the filters, too many); null while there is none.</summary>
    internal string? NoticeText => _notice.IsVisible ? _notice.Text : null;

    /// <summary>The line "n formatting changes hidden", null while none are hidden.</summary>
    internal string? HiddenText => _hiddenLine.IsVisible ? _hiddenLine.Text : null;

    internal bool IsDisposed => _disposed;

    /// <summary>A control of the pane by its name (<c>PART_List</c>, <c>PART_Accept</c>, <c>PART_Author</c> and so on); null when there is none.</summary>
    internal Control? ControlOf(string name) => this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);

    /// <summary>Puts the keyboard focus on the first control of the pane that can take it.</summary>
    public void FocusContent()
    {
        var target = this.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(e => e.Focusable && e.IsTabStop && e.IsEffectivelyVisible && e.IsEffectivelyEnabled);
        target?.Focus(NavigationMethod.Tab);
    }

    /// <summary>The pane left the screen: nothing is read until it is shown again.</summary>
    public void Hidden()
    {
        if (_disposed || !_active)
        {
            return;
        }

        _active = false;
        Detach();
        _refresh.Cancel();
    }

    /// <summary>The pane is on screen again: it follows the tab again and shows what the document says now (one read).</summary>
    public void Shown()
    {
        if (_disposed || _active)
        {
            return;
        }

        _active = true;
        Attach();
        RefreshNow();
    }

    /// <summary>Asks for a refresh once the edits pause.</summary>
    public void RequestRefresh()
    {
        if (!_disposed && _active)
        {
            _refresh.Request();
        }
    }

    /// <summary>Reads the rules of the buttons again (cheap); the rows wait for <see cref="RequestRefresh"/>.</summary>
    public void RefreshButtons()
    {
        if (!_disposed && _active)
        {
            UpdateControls();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tab.Disposing -= Dispose;
        Detach();
        _refresh.Dispose();
    }

    // The pane follows the tab's edits (every edit, undo, redo, refresh of fields and change of the selection asks for the debounced refresh, which is the only read, and the source answers a repeated question from memory)
    // and, while only the first blocks of the file are open, the layout (the full model arriving gives the first read).
    private void Attach()
    {
        Detach();
        _tab.ModelEdited += RequestRefresh;
        _runner = _tab.Runner;
        _runner.Changed += OnRunnerChanged;
    }

    private void Detach()
    {
        _tab.ModelEdited -= RequestRefresh;
        if (_runner is { } runner)
        {
            runner.Changed -= OnRunnerChanged;
            _runner = null;
        }
    }

    private void OnRunnerChanged()
    {
        if (_view is null)
        {
            RequestRefresh();
        }
    }

    // The read and the redraw of the pane (UI thread only: the model is edited there).
    private void RefreshNow()
    {
        if (_disposed || !_active)
        {
            return;
        }

        RefreshCount++;
        if (_tab.Docx.IsPrefix)
        {
            ShowNotice(WriteStrings.ReasonEditOpening);
            return;
        }

        if (_actions.BlockedReason() is not null)
        {
            // The model is not read while a save holds it (the check the buttons use, so it holds with or without a session); what is on show stays until the save ends (the window asks again then).
            UpdateControls();
            return;
        }

        var model = _tab.Docx.Model;
        var notes = _actions.IncludeNotes();
        var view = _source.Read(model, _filter, notes);

        // An author who has no change any more (all were resolved) is no choice any more: the list goes back to every author.
        if (_filter.Author is { } author && !Lists(view, author))
        {
            _filter = _filter with { Author = null };
            view = _source.Read(model, _filter, notes);
        }

        _view = view;
        _syncing = true;
        try
        {
            SyncAuthors(view);
            SyncRows(view.Rows);
            ShowState(view);
        }
        finally
        {
            _syncing = false;
        }

        UpdateControls();
    }

    private static bool Lists(RevisionsView view, string author) => author.Length == 0 ? view.HasUnknownAuthor : view.Authors.Contains(author, StringComparer.Ordinal);

    // The line that stands in for the list while the file is still opening.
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

        _hiddenLine.IsVisible = false;
        _list.IsVisible = false;
        SetNotice(text);
        UpdateControls();
    }

    private void SetNotice(string? text)
    {
        _notice.IsVisible = text is not null;
        _notice.Text = text ?? string.Empty;
        AutomationProperties.SetName(_notice, text ?? string.Empty);
    }

    private void ShowState(RevisionsView view)
    {
        SetNotice(
            view.Total == 0 ? WriteStrings.ReasonReviewNone
            : view.Matching == 0 ? WriteStrings.RevisionsNoneListed
            : view.Matching > RevisionsSource.MaximumRows ? WriteStrings.Fill(WriteStrings.RevisionsTooMany, view.Matching, RevisionsSource.MaximumRows)
            : null);
        _list.IsVisible = view.Rows.Count > 0;
        var hidden = !_filter.ShowsFormatting ? view.FormattingHidden : 0;
        _hiddenLine.IsVisible = hidden > 0;
        _hiddenLine.Text = hidden == 0 ? string.Empty : hidden == 1 ? WriteStrings.RevisionsFormattingHiddenOne : WriteStrings.Fill(WriteStrings.RevisionsFormattingHiddenMany, hidden);
    }

    // The author choices: every author of the document, and "Unknown author" for changes that name none; replaced only when they differ, and the chosen author stays chosen.
    private void SyncAuthors(RevisionsView view)
    {
        List<(string Text, string? Author)> choices = [(WriteStrings.RevisionsAllAuthors, null), .. view.Authors.Select(a => (RevisionRowWording.Shown(a), (string?)a))];
        if (view.HasUnknownAuthor)
        {
            choices.Add((WriteStrings.RevisionsUnknownAuthor, string.Empty));
        }

        if (!choices.SequenceEqual(_authorChoices))
        {
            _authorChoices.Clear();
            _authorChoices.AddRange(choices);
            _author.ItemsSource = choices.Select(c => c.Text).ToArray();
        }

        _author.SelectedIndex = Math.Max(0, _authorChoices.FindIndex(c => c.Author == _filter.Author));
    }

    // The rows are replaced where they differ (the common start and end stay): a refresh that finds them as they were changes nothing, and the selection goes by value.
    private void SyncRows(IReadOnlyList<RevisionRow> rows)
    {
        var selected = _list.SelectedItem as RevisionRow;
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
            for (var i = _rows.Count - suffix - 1; i >= prefix; i--)
            {
                _rows.RemoveAt(i);
            }

            for (var i = prefix; i < rows.Count - suffix; i++)
            {
                _rows.Insert(i, rows[i]);
            }
        }

        var index = selected is null ? -1 : _rows.IndexOf(selected);
        if (_list.SelectedIndex != index)
        {
            _list.SelectedIndex = index;
        }
    }

    private void OnFilterChosen()
    {
        if (_syncing || _disposed)
        {
            return;
        }

        var author = _author.SelectedIndex >= 0 && _author.SelectedIndex < _authorChoices.Count ? _authorChoices[_author.SelectedIndex].Author : null;
        var kind = _kind.SelectedIndex >= 0 && _kind.SelectedIndex < s_kinds.Length ? s_kinds[_kind.SelectedIndex] : RevisionKindFilter.Changes;
        var filter = new RevisionFilter(author, kind);
        if (filter == _filter)
        {
            return;
        }

        _filter = filter;
        ForceRefresh();
    }

    // A selected row moves the caret to its change and scrolls there; a row the view cannot go to says so (the view's note) and the list is read again.
    private void OnRowSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _disposed)
        {
            return;
        }

        UpdateControls();
        if (_list.SelectedItem is not RevisionRow row)
        {
            return;
        }

        // A blocked document (a save runs) goes nowhere; the row says why, as the buttons do, and the list is not read.
        if (_actions.BlockedReason() is { } blocked)
        {
            _actions.Note?.Invoke(blocked);
            return;
        }

        if (!_actions.GoTo(row))
        {
            ForceRefresh();
        }
    }

    // Accept or reject the selected row's change: the pending refresh runs first, and a row that is not among the rows read now (a change resolved or added before it, an edit of its text) does nothing and says so.
    private void Act(RevisionAction action)
    {
        if (_list.SelectedItem is not RevisionRow row)
        {
            return;
        }

        _refresh.Flush();
        if (_view is null || !_view.Rows.Contains(row))
        {
            _actions.Note?.Invoke(WriteStrings.NoteRevisionRowStale);
            ForceRefresh();
            return;
        }

        _ = _actions.Run(new RevisionRowAction(action, row));

        // The list shows the document as it is now at once: the change is gone (or, when Write left it, still there with the note).
        ForceRefresh();
    }

    private void Step(bool forward)
    {
        _refresh.Flush();
        _ = _actions.Step(forward);
    }

    private void ForceRefresh()
    {
        _refresh.Cancel();
        RefreshNow();
    }

    // The buttons: enabled by the rules, and a disabled one says why in its tooltip and help text. A block (a save, an opening, a failed session) holds all four; Accept and Reject need a selected row and Next
    // and Previous a change the view can go to (the same filter as the commands).
    private void UpdateControls()
    {
        var blocked = _actions.BlockedReason();
        var needRow = _list.SelectedItem is null ? WriteStrings.RevisionsSelectRow : null;
        var walk = _view is { Navigable: 0 } ? WriteStrings.ReasonReviewNone : null;
        ApplyRule(_accept, blocked ?? needRow);
        ApplyRule(_reject, blocked ?? needRow);
        ApplyRule(_next, blocked ?? walk);
        ApplyRule(_previous, blocked ?? walk);
    }

    private static void ApplyRule(Control control, string? why)
    {
        control.IsEnabled = why is null;
        ToolTip.SetTip(control, why);

        // A disabled control shows no tooltip unless it is told to: the reason must reach the mouse user as well as the keyboard and screen reader user.
        ToolTip.SetShowOnDisabled(control, true);
        AutomationProperties.SetHelpText(control, why ?? string.Empty);
    }

    private Border CreateRow(RevisionRow row)
    {
        RowsBuilt++;
        var title = RevisionRowWording.Title(row);
        var lines = new StackPanel { Spacing = 2 };
        var heading = Text("revisions-title");
        heading.Text = title;
        lines.Children.Add(heading);
        var date = RevisionRowWording.Date(row);
        if (date.Length > 0)
        {
            lines.Children.Add(Line(date));
        }

        if (row.Excerpt.Length > 0)
        {
            var excerpt = Line(row.Excerpt);
            excerpt.Classes.Add("revisions-excerpt");
            lines.Children.Add(excerpt);
        }

        var reason = RevisionRowWording.SupportReason(row.Support);
        var border = new Border { Child = lines, Padding = new Thickness(8, 6) };
        border.Classes.Add("revisions-row");
        ToolTip.SetTip(border, reason);
        AutomationProperties.SetName(border, date.Length > 0 ? $"{title}, {date}" : title);
        AutomationProperties.SetHelpText(border, reason ?? string.Empty);
        return border;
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

    private static ComboBox Combo(string name, string label)
    {
        var box = new ComboBox { Name = name, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, label);
        return box;
    }

    private static void AddFilter(Grid grid, int row, string label, Control box)
    {
        var text = Text("revisions-line");
        text.Text = label;
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(text, row);
        Grid.SetColumn(box, 1);
        Grid.SetRow(box, row);
        grid.Children.Add(text);
        grid.Children.Add(box);
    }

    private static void Place(Grid grid, Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private static TextBlock Line(string text)
    {
        var line = Text("revisions-line");
        line.Text = text;
        return line;
    }

    private static TextBlock Text(string style)
    {
        var text = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        text.Classes.Add(style);
        return text;
    }
}
