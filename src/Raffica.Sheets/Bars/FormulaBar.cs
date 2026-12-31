using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Bars;

/// <summary>
/// The name box and the content of the cell that has the input: its formula, else its whole value. Whoever goes into the content edits it, with the keys that an entry has in
/// the cell. Enter and Esc in the name box give the keyboard back to the cells.
/// </summary>
internal sealed class FormulaBar : UserControl
{
    // Holds XFD1048576.
    private const double NameWidth = 112;
    private const double Gap = 6;
    private const double BarHeight = 34;

    // More than fits into the widest window. Laying out the longest text there can be takes longer than a frame, which a held arrow key would show.
    private const int QuickLength = 2_000;

    private static readonly TimeSpan s_rest = TimeSpan.FromMilliseconds(250);

    private readonly SheetsTab _tab;
    private readonly Func<string, bool> _goTo;
    private readonly Action _leave;
    private readonly Func<Action, TimeSpan, IDisposable> _runLater;

    private string _address = string.Empty;

    // The whole content, and what will bring it in when only its beginning is shown.
    private string? _content = string.Empty;
    private IDisposable? _whole;

    private bool _isClickFirst;

    /// <param name="goTo">Goes to what was typed; false when it is no place that can be shown, which the caller says.</param>
    /// <param name="leave">Gives the keyboard to the cells.</param>
    /// <param name="runLater">Runs something on the UI thread after a time, unless it is disposed before.</param>
    public FormulaBar(SheetsTab tab, Func<string, bool> goTo, Action leave, Func<Action, TimeSpan, IDisposable> runLater)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(goTo);
        ArgumentNullException.ThrowIfNull(leave);
        ArgumentNullException.ThrowIfNull(runLater);
        (_tab, _goTo, _leave, _runLater) = (tab, goTo, leave, runLater);
        NameBox = new TextBox { FontSize = 14, FontWeight = FontWeight.Medium, Padding = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
        NameBox.Bind(FontFamilyProperty, this.GetResourceObservable("Raffica.Font.Index"));
        AutomationProperties.SetName(NameBox, SheetsStrings.NameBoxName);
        AutomationProperties.SetHelpText(NameBox, SheetsStrings.NameBoxHelp);

        // It can hold several lines, and the text of such a box begins at its top edge unless it is told otherwise.
        ContentBox = new EntryTextBox
        {
            Text = _content,
            IsReadOnly = true,
            Padding = new Thickness(6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(ContentBox, SheetsStrings.FormulaBarName);
        Avalonia.Controls.Grid.SetColumn(ContentBox, 1);

        var row = new Border
        {
            Height = BarHeight,
            Padding = new Thickness(Gap, 0),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Avalonia.Controls.Grid { ColumnDefinitions = [new ColumnDefinition(NameWidth, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star)], ColumnSpacing = Gap, Children = { NameBox, ContentBox } },
        };
        row.Bind(Border.BackgroundProperty, this.GetResourceObservable("Raffica.Brush.Surface.Band"));
        row.Bind(Border.BorderBrushProperty, this.GetResourceObservable("Raffica.Brush.Edge.Sheet"));
        Content = row;

        NameBox.AddHandler(PointerPressedEvent, (_, _) => _isClickFirst = !NameBox.IsFocused, RoutingStrategies.Tunnel);
        NameBox.AddHandler(PointerReleasedEvent, OnNameReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        NameBox.GotFocus += (_, _) => EndEntry();
        ContentBox.GotFocus += OnContentFocused;
        ContentBox.TextEntered += text =>
        {
            if (!tab.Entries.Begin(text, inBar: true))
            {
                // It is said why, and nothing was entered.
                ContentBox.Show(_content ?? string.Empty);
            }
        };
        ContentBox.Asked += action =>
        {
            if (tab.EntriesIfMade is { Edit: not null } entries)
            {
                entries.Do(action);
            }
            else
            {
                leave();
            }
        };

        var cells = tab.View.Cells;
        cells.SelectionChanged += () => Show(evenWhatWasTyped: false);
        cells.GotFocus += (_, _) => Show(evenWhatWasTyped: true);
        tab.Changed += () => Show(evenWhatWasTyped: false);
        tab.EntriesMade += () => tab.Entries.Changed += ShowContent;
        Show(evenWhatWasTyped: true);
    }

    /// <summary>The address of the cell that has the input, and where a place is typed to go to.</summary>
    internal TextBox NameBox { get; }

    /// <summary>Shows the entry that is open, whichever box it is typed in, and opens one when it takes the keyboard.</summary>
    internal EntryTextBox ContentBox { get; }

    /// <summary>The name box takes the keyboard, and what is typed replaces the address.</summary>
    /// <param name="method">How the user asked for it: only the keyboard shows a ring.</param>
    public void FocusNameBox(NavigationMethod method)
    {
        NameBox.Focus(method);
        NameBox.SelectAll();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        e.Handled = true;
        if (e.Key == Key.Enter && NameBox.IsFocused && NameBox.Text?.Trim() is { Length: > 0 } text && !_goTo(text))
        {
            // It stays to be corrected, or to be typed over.
            NameBox.SelectAll();
            return;
        }

        ShowAddress(evenWhatWasTyped: true);
        _leave();
    }

    // The content is edited as soon as somebody is in it, as in Excel. With Tab the whole of it is selected, as in every other box.
    private void OnContentFocused(object? sender, FocusChangedEventArgs e)
    {
        ShowContent();
        ShowWhole();
        if (ContentBox.IsReadOnly)
        {
            return;
        }

        if (_tab.EntriesIfMade is { Edit: not null } entries)
        {
            entries.EnterBar();
        }
        else if (_tab.Entries.Begin(null, inBar: true) && e.NavigationMethod == NavigationMethod.Tab)
        {
            ContentBox.SelectAll();
        }
    }

    // Going to another place ends the entry. When it cannot, the keyboard goes back to it.
    private void EndEntry()
    {
        if (_tab.EntriesIfMade is { Edit: not null } entries && !entries.TryLeave())
        {
            entries.Focus();
        }
    }

    // The first click selects the address, as in Excel; one that drags over a part of it keeps that.
    private void OnNameReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isClickFirst && NameBox.SelectionStart == NameBox.SelectionEnd)
        {
            NameBox.SelectAll();
        }

        _isClickFirst = false;
    }

    private void Show(bool evenWhatWasTyped)
    {
        ShowAddress(evenWhatWasTyped);
        ShowContent();
    }

    private void ShowAddress(bool evenWhatWasTyped)
    {
        var cells = _tab.View.Cells;
        var address = cells.Scene is null ? string.Empty : cells.Position.Selection.Input.ToString();
        if (!evenWhatWasTyped && address == _address)
        {
            return;
        }

        // A sheet can arrive while a place is typed.
        var isTyping = NameBox.IsFocused && NameBox.Text != _address;
        _address = address;
        if (evenWhatWasTyped || !isTyping)
        {
            NameBox.Text = address;
            if (NameBox.IsFocused)
            {
                NameBox.SelectAll();
            }
        }
    }

    private void ShowContent()
    {
        var cells = _tab.View.Cells;
        var entries = _tab.EntriesIfMade;
        ContentBox.Edit = entries?.Edit;
        if (ContentBox.Edit is not null)
        {
            // Whatever shows afterwards is something else.
            _content = null;
            _whole?.Dispose();
            _whole = null;
            Say(SheetsStrings.FormulaBarHelp, isReadOnly: false);
            return;
        }

        if (cells.Scene is not { } scene)
        {
            Set(string.Empty, _tab.View.Statement ?? SheetsStrings.FormulaBarLoading, isReadOnly: true);
            return;
        }

        var cell = cells.Position.Selection.Input;
        if ((entries?.Pending.TextAt(_tab.ActiveSheet, cell) ?? CellContent.ToEdit(scene, cell)) is { } text)
        {
            Set(CellContent.OneLine(text), SheetsStrings.FormulaBarHelp, isReadOnly: false);
        }
        else
        {
            Set(string.Empty, _tab.Session.FailureOf(_tab.ActiveSheet) is null ? SheetsStrings.FormulaBarLoading : SheetsStrings.FormulaBarNotRead, isReadOnly: true);
        }
    }

    private void Set(string text, string help, bool isReadOnly)
    {
        if (_content != text)
        {
            _content = text;
            _whole?.Dispose();
            _whole = null;
            var shown = ContentBox.IsFocused ? text : CellContent.Cut(text, QuickLength);
            ContentBox.Show(shown);
            ContentBox.CaretIndex = 0;
            if (shown.Length < text.Length)
            {
                _whole = _runLater(ShowWhole, s_rest);
            }
        }

        Say(help, isReadOnly);
    }

    private void Say(string help, bool isReadOnly)
    {
        ContentBox.IsReadOnly = isReadOnly;
        AutomationProperties.SetHelpText(ContentBox, help);
    }

    private void ShowWhole()
    {
        if (_whole is not null)
        {
            _whole.Dispose();
            _whole = null;

            // Tab into the box selected all that was there.
            var isAllSelected = ContentBox.Text is { Length: > 0 } text && ContentBox.SelectedText.Length == text.Length;
            ContentBox.Show(_content ?? string.Empty);
            if (isAllSelected)
            {
                ContentBox.SelectAll();
            }
        }
    }
}
