using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Core.Redaction;
using Raffica.Pdf.Redacting;
using Raffica.Pdf.Viewing;
using Raffica.Shell.Frame;

namespace Raffica.Pdf.Panes;

/// <summary>
/// The pane of the redact mode, in the right slot instead of the marks pane while the mode is on: the counter ("4 marks on 2 pages"), the
/// hint that nothing is removed until the marks are applied, the marks grouped by page (kind and term for the user, but the name for assistive
/// technology is the page alone, never the marked text) and a note for what was refused. The count in the header is the number of marks and the
/// footer holds the primary button "Apply…", off with its reason until there is a mark. A click, Enter or Space on a row selects the mark and shows it on the page; Delete removes the selected marks. The Find panel
/// (<see cref="RedactFindPanel"/>) is made when it is first opened by <see cref="ToggleFind"/> and dropped, with its search, when it is closed or
/// the pane goes. The Look rows (fill, pictures, text on the marks, pages as images) are in <c>RedactPane.Look.cs</c>. Used on the UI thread only.
/// </summary>
internal sealed partial class RedactPane : UserControl, IPaneSheet, IDisposable
{
    private const int TermPreviewLength = 40;

    private readonly RedactSession _session;
    private readonly PageView _view;
    private readonly ListBox _list;
    private readonly TextBlock _counter;
    private readonly TextBlock _hint;
    private readonly TextBlock _note;
    private readonly ScrollViewer _findHost;
    private RedactFindPanel? _findPanel;
    private bool _syncing;
    private int _builtVersion = -1;
    private int _noteVersion;
    private IReadOnlyList<Row> _rows = [];
    private bool _disposed;

    public RedactPane(RedactSession session, PageView view)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(view);
        _session = session;
        _view = view;

        _counter = new TextBlock { Name = "PART_Counter", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(_counter, AutomationLiveSetting.Polite);
        _hint = new TextBlock { Name = "PART_Hint", Text = PdfStrings.RedactHint, TextWrapping = TextWrapping.Wrap };
        _hint.Classes.Add("nav-hint");
        _note = new TextBlock { Name = "PART_Note", TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(12, 8, 12, 12) };
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Polite);
        _list = new ListBox
        {
            Name = "PART_List",
            SelectionMode = SelectionMode.Multiple,
            ItemTemplate = new FuncDataTemplate<Row>((row, _) => RowView(row)),
        };
        _list.Classes.Add("pane-rows");
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(_list, PdfStrings.RedactListName);
        _list.ContainerPrepared += (_, e) =>
        {
            if (e.Container is ListBoxItem item && item.DataContext is Row row)
            {
                item.IsEnabled = !row.IsHeader;
                item.Focusable = !row.IsHeader;
                AutomationProperties.SetName(item, row.Name);
            }
        };
        _list.SelectionChanged += OnListSelectionChanged;
        _list.AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        ApplyButton = new Button { Name = "PART_Apply", Content = PdfStrings.RedactApplyButton, Classes = { "primary" } };
        ApplyButton.Click += (_, _) => ApplyRequested?.Invoke();
        Footer = PaneFooter.Row(new Panel(), ApplyButton);
        Footer.AddHandler(KeyDownEvent, OnFooterKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        BuildLook();
        var top = new StackPanel { Spacing = 6, Margin = new Thickness(12, 12, 12, 8), Children = { _counter, _hint, _lookToggle } };
        _findHost = new ScrollViewer { Name = "PART_FindHost", MaxHeight = 460, IsVisible = false, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto") };
        Grid.SetRow(top, 0);
        Grid.SetRow(_findHost, 1);
        Grid.SetRow(_lookScroll, 2);
        Grid.SetRow(_list, 3);
        Grid.SetRow(_note, 4);
        grid.Children.Add(top);
        grid.Children.Add(_findHost);
        grid.Children.Add(_lookScroll);
        grid.Children.Add(_list);
        grid.Children.Add(_note);
        Content = grid;

        _note.Bind(TextBlock.ForegroundProperty, _note.GetResourceObservable("Raffica.Brush.Text.Primary"));
        session.Changed += OnSessionChanged;
        session.Selection.Changed += SyncLook;
        view.ViewChanged += OnViewChanged;
        Refresh();
    }

    /// <summary>Raised when the user asks to apply the marks. Nothing listens yet: the apply flow arrives with its own step.</summary>
    public event Action? ApplyRequested;

    /// <summary>
    /// The "Recognize text…" command of the ribbon, given by the window; the Find panel offers it when pages are pictures. It runs only when it is
    /// wired and allowed, and the panel never starts it by itself.
    /// </summary>
    public Func<CommandDefinition?>? OcrCommand { get; set; }

    /// <summary>The command "Apply redactions…" of the ribbon, given by the window: the button of the footer is on and off with it and gives its reason.</summary>
    public Func<CommandDefinition?>? ApplyCommand { get; set; }

    /// <summary>How the user acted last, with the pointer or the keyboard, given by the window: a row that takes the keyboard over shows its ring for the keyboard only. Without it the ring follows the row that had it.</summary>
    public Func<NavigationMethod>? LastInput { get; set; }

    /// <inheritdoc/>
    public event Action? SheetChanged;

    /// <summary>The number of marks of the plan.</summary>
    public int? Count => _session.Plan.Marks.Count;

    /// <inheritdoc/>
    public Control Footer { get; }

    /// <summary>The button of the footer asks its command again: whether it can run, and why not.</summary>
    public void RefreshFooter()
    {
        var hadKeyboard = ApplyButton.IsFocused;
        var method = ApplyButton.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        if (ApplyCommand?.Invoke() is { } command)
        {
            DisabledReason.Apply(ApplyButton, command.IsEnabled, command.CurrentDisabledReason);
        }
        else
        {
            DisabledReason.Apply(ApplyButton, _session.Plan.IsEmpty ? PdfStrings.ReasonNothingMarkedToRedact : null);
        }

        if (hadKeyboard && !ApplyButton.IsEnabled)
        {
            PaneFooter.PassKeyboardOn(Footer, () => FocusFirst(method));
        }
    }

    // The first mark in the list, or the first control of the pane when there is none.
    private void FocusFirst(NavigationMethod method)
    {
        Control target = _list.GetRealizedContainers().FirstOrDefault(c => c is { Focusable: true, IsEnabled: true }) ?? (Control)_lookToggle;
        target.Focus(method);
    }

    /// <summary>Whether the Find panel is open.</summary>
    public bool IsFindOpen => _findPanel is not null;

    /// <summary>The Find panel while it is open, else null (nothing exists before the first toggle).</summary>
    internal RedactFindPanel? FindPanel => _findPanel;

    /// <summary>Opens the Find panel, or closes it (dropping its search and hits).</summary>
    public void ToggleFind()
    {
        if (_disposed)
        {
            return;
        }

        if (_findPanel is { } open)
        {
            CloseFind(open);
            return;
        }

        var panel = new RedactFindPanel(new FindSession(_session), this);
        _findPanel = panel;
        _findHost.Content = panel;
        _findHost.IsVisible = true;
        panel.TermBox.Focus();
    }

    private void CloseFind(RedactFindPanel panel)
    {
        _findPanel = null;
        _findHost.IsVisible = false;
        _findHost.Content = null;
        var find = panel.Find;
        panel.Dispose();
        find.Dispose();
    }

    /// <summary>The primary button in the footer; on once the plan has a mark.</summary>
    public Button ApplyButton { get; }

    /// <summary>The list of the marks (for tests).</summary>
    internal ListBox List => _list;

    /// <summary>The counter text ("4 marks on 2 pages").</summary>
    public string CounterText => _counter.Text ?? string.Empty;

    /// <summary>The hint that nothing is removed before the marks are applied.</summary>
    public string HintText => _hint.Text ?? string.Empty;

    /// <summary>What the last refusal said; empty when there is none to show.</summary>
    public string NoteText => _note.IsVisible ? _note.Text ?? string.Empty : string.Empty;

    /// <summary>The names of the rows in order: the header of a page, then the names of its marks (the page, never the marked text).</summary>
    public IReadOnlyList<string> RowNames => [.. _rows.Select(r => r.Name)];

    /// <summary>Selects a mark and shows it on the page (a click, Enter or Space on its row).</summary>
    public void Choose(Guid id)
    {
        _session.Selection.Select(id);
        RevealPrimary();
    }

    /// <summary>Removes the selected marks (the Delete key of the list).</summary>
    public void DeleteSelected()
    {
        if (_session.Selection.Count > 0)
        {
            Report(_session.Delete(new HashSet<Guid>(_session.Selection.Ids)));
        }
    }

    /// <summary>Says why something was refused (until the plan changes again).</summary>
    public void Report(RedactResult result)
    {
        if (result.IsDone)
        {
            return;
        }

        _note.Text = PdfStrings.RedactRefusal(result);
        _note.IsVisible = true;
        _noteVersion = _session.Version;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.Changed -= OnSessionChanged;
        _session.Selection.Changed -= SyncLook;
        _view.ViewChanged -= OnViewChanged;
        if (_findPanel is { } panel)
        {
            CloseFind(panel);
        }
    }

    private static TextBlock RowView(Row? row)
    {
        var text = new TextBlock { Text = row?.Text ?? string.Empty, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(5, 0, 0, 0) };
        if (row?.IsHeader == true)
        {
            text.FontWeight = FontWeight.SemiBold;
            text.Classes.Add("nav-hint");
        }

        return text;
    }

    private void OnSessionChanged()
    {
        if (_note.IsVisible && _session.Version != _noteVersion)
        {
            _note.IsVisible = false;
        }

        Refresh();
    }

    private void Refresh()
    {
        var plan = _session.Plan;
        _counter.Text = PdfStrings.RedactCounter(plan.Marks.Count, plan.Pages.Count);
        RefreshFooter();
        if (_builtVersion != _session.Version)
        {
            _builtVersion = _session.Version;
            var place = KeyboardPlace();
            _rows = BuildRows(plan);
            _syncing = true;
            try
            {
                _list.ItemsSource = _rows;
            }
            finally
            {
                _syncing = false;
            }

            if (place is { } at)
            {
                // The row that has the keyboard goes with the old list.
                PaneFooter.PassKeyboardOn(_list, () => FocusPlace(at));
            }

            SheetChanged?.Invoke();
        }

        SyncSelection();
        SyncLook();
    }

    // The row that has the keyboard: its mark, its place among the marks and whether it shows the ring; null when the keyboard is not in the list.
    private Place? KeyboardPlace()
    {
        if (!_list.IsKeyboardFocusWithin)
        {
            return null;
        }

        var item = (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        var id = (item?.DataContext as Row)?.Id;
        var index = _rows.Where(r => !r.IsHeader).TakeWhile(r => r.Id != id).Count();
        return new Place(id, id is null ? 0 : index, item?.Classes.Contains(":focus-visible") == true);
    }

    // The keyboard goes to the same mark when it is still there, else to the one that is now at its place (the last one when the place is gone), else to the first control of the pane. The row is not selected, so a
    // Delete key held down takes no further mark.
    private void FocusPlace(Place place)
    {
        var method = place.HadRing ? NavigationMethod.Tab : LastInput?.Invoke() ?? NavigationMethod.Unspecified;
        var marks = _rows.Where(r => !r.IsHeader).ToList();
        if (marks.Count == 0)
        {
            _lookToggle.Focus(method);
            return;
        }

        var row = marks.Find(r => r.Id == place.Id) ?? marks[Math.Min(place.Index, marks.Count - 1)];
        _list.ScrollIntoView(row);
        _list.UpdateLayout();
        (_list.ContainerFromItem(row) ?? _list).Focus(method);
    }

    private static List<Row> BuildRows(RedactionPlan plan)
    {
        var rows = new List<Row>();
        var page = -1;
        foreach (var mark in RedactSelection.ReadingOrder(plan))
        {
            if (mark.Page != page)
            {
                page = mark.Page;
                var header = PdfStrings.RedactPageHeaderFormat.Replace("{0}", (page + 1).ToString(PdfStrings.Culture), StringComparison.Ordinal);
                rows.Add(new Row(null, header, header, true));
            }

            rows.Add(new Row(mark.Id, TextOf(mark), RedactOverlay.NameOf(mark), false));
        }

        return rows;
    }

    // What the user reads in the row: the kind, and for a text mark the term (cut short). The name for assistive technology is the page alone.
    private static string TextOf(RedactionMark mark)
    {
        var kind = mark.Kind switch
        {
            RedactionKind.Text => PdfStrings.RedactKindText,
            RedactionKind.Hit => PdfStrings.RedactKindHit,
            _ => PdfStrings.RedactKindArea,
        };
        if (mark.Term is not { Length: > 0 } term)
        {
            return kind;
        }

        var shown = term.Length > TermPreviewLength ? term[..TermPreviewLength] + "…" : term;
        return PdfStrings.RedactRowTextFormat.Replace("{0}", kind, StringComparison.Ordinal).Replace("{1}", shown, StringComparison.Ordinal);
    }

    private void SyncSelection()
    {
        _syncing = true;
        try
        {
            var wanted = _rows.Where(r => r.Id is { } id && _session.Selection.Contains(id)).ToList();
            var selected = _list.SelectedItems!;
            var same = selected.Count == wanted.Count && wanted.All(selected.Contains);
            if (!same)
            {
                selected.Clear();
                foreach (var row in wanted)
                {
                    selected.Add(row);
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _disposed)
        {
            return;
        }

        _session.Selection.Set(_list.SelectedItems!.OfType<Row>().Where(r => r.Id is not null).Select(r => r.Id!.Value));
        RevealPrimary();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (e.Key is Key.Delete or Key.Back && _session.Selection.Count > 0)
        {
            DeleteSelected();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _session.Selection.Primary is not null)
        {
            RevealPrimary();
            e.Handled = true;
        }
    }

    // The Delete key removes the selected marks from the footer too; Enter and Space belong to the button there.
    private void OnFooterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Delete or Key.Back)
        {
            OnKeyDown(sender, e);
        }
    }

    private void RevealPrimary()
    {
        if (_session.Selection.Primary is { } id && _session.Plan.Marks.FirstOrDefault(m => m.Id == id) is { } mark)
        {
            _view.Reveal(mark.Page, mark.Areas[0]);
        }
    }

    private sealed record Place(Guid? Id, int Index, bool HadRing);

    private sealed record Row(Guid? Id, string Text, string Name, bool IsHeader);
}
