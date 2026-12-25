using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Bars;

/// <summary>
/// The name box and the content of the cell that has the input: its formula, else its whole value. The content cannot be changed yet, but selected and copied. Enter and
/// Esc in either box give the keyboard back to the cells.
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
    private string _content = string.Empty;
    private IDisposable? _whole;

    // The formula that is wanted, and the last answer. The worker is asked one question at a time, so a held arrow key asks for the cells it passes only as often as answers come.
    private Question? _wanted;
    private Answer? _answer;
    private bool _isAsking;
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
        ContentBox = new TextBox { Text = _content, IsReadOnly = true, Padding = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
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
        ContentBox.GotFocus += (_, _) =>
        {
            ShowContent();
            ShowWhole();
        };

        var cells = tab.View.Cells;
        cells.SelectionChanged += () => Show(evenWhatWasTyped: false);
        cells.GotFocus += (_, _) => Show(evenWhatWasTyped: true);
        tab.Changed += () => Show(evenWhatWasTyped: false);
        Show(evenWhatWasTyped: true);
    }

    /// <summary>The address of the cell that has the input, and where a place is typed to go to.</summary>
    internal TextBox NameBox { get; }

    internal TextBox ContentBox { get; }

    /// <summary>How often the worker was asked for a formula.</summary>
    internal int Questions { get; private set; }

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
        _wanted = null;
        var cells = _tab.View.Cells;
        if (cells.Scene is not { } scene)
        {
            Set(string.Empty, _tab.View.Statement ?? SheetsStrings.FormulaBarLoading);
            return;
        }

        var (sheet, cell) = (scene.Sheet, cells.Position.Selection.Input);
        if (!sheet.IsComplete && cell.Row >= sheet.LoadedRows)
        {
            Set(string.Empty, _tab.Session.FailureOf(_tab.ActiveSheet) is null ? SheetsStrings.FormulaBarLoading : SheetsStrings.FormulaBarNotRead);
            return;
        }

        if (sheet.Cells.Formula(cell.Row, cell.Col) < 0)
        {
            Set(CellContent.Of(sheet, scene.Styles, cell), SheetsStrings.FormulaBarReadOnly);
            return;
        }

        var question = new Question(_tab.Session, _tab.ActiveSheet, cell);
        if (_answer is not { } answer || answer.To != question)
        {
            Set(string.Empty, SheetsStrings.FormulaBarLoading);
            _wanted = question;
            _ = AskAsync();
        }
        else if (answer.IsLost)
        {
            Set(string.Empty, SheetsStrings.FormulaBarNotRead);
        }
        else
        {
            Set(answer.Formula is { } formula ? "=" + CellContent.OneLine(formula) : CellContent.Of(sheet, scene.Styles, cell), SheetsStrings.FormulaBarReadOnly);
        }
    }

    private async Task AskAsync()
    {
        if (_isAsking)
        {
            return;
        }

        _isAsking = true;
        while (_wanted is { } question)
        {
            Questions++;
            try
            {
                _answer = new Answer(question, await question.Session.FormulaAsync(question.Sheet, question.Cell), IsLost: false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The sheet is damaged in front of the row, or the file was closed.
                _answer = new Answer(question, null, IsLost: true);
            }

            if (_wanted == question)
            {
                ShowContent();
            }
        }

        _isAsking = false;
    }

    private void Set(string text, string help)
    {
        if (_content != text)
        {
            _content = text;
            _whole?.Dispose();
            _whole = null;
            ContentBox.Text = ContentBox.IsFocused ? text : CellContent.Cut(text, QuickLength);
            ContentBox.CaretIndex = 0;
            if (ContentBox.Text.Length < text.Length)
            {
                _whole = _runLater(ShowWhole, s_rest);
            }
        }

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
            ContentBox.Text = _content;
            if (isAllSelected)
            {
                ContentBox.SelectAll();
            }
        }
    }

    private sealed record Question(WorkbookSession Session, int Sheet, CellRef Cell);

    private sealed record Answer(Question To, string? Formula, bool IsLost);
}
