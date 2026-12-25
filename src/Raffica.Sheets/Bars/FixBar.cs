using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Hosting;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Reading;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Bars;

/// <summary>
/// The bar above a text file: what was detected, and the lists that change it. A new bar takes its room and is empty; its content is made by the first <see cref="Show"/>, so that
/// the first rows need not wait for it and stay where they are.
/// </summary>
internal sealed class FixBar : UserControl
{
    private const double SmallText = 12;

    private readonly Row _row = new();
    private TextBlock? _text;
    private TextBlock? _typeLabel;
    private CsvChoices? _choices;
    private ColumnChange? _change;
    private bool _isShowing;

    public FixBar()
    {
        AutomationProperties.SetName(this, SheetsStrings.CmdTextFileBar);
        var frame = new Border { Padding = new Thickness(8, 0, 6, 0), BorderThickness = new Thickness(0, 0, 0, 1), Child = _row };
        frame.Bind(Border.BackgroundProperty, this.GetResourceObservable("Raffica.Brush.Surface.Band"));
        frame.Bind(Border.BorderBrushProperty, this.GetResourceObservable("Raffica.Brush.Edge.Sheet"));
        Content = frame;
        Announcer = new LiveAnnouncer(_row.Children.Add);
    }

    public event Action<char>? SeparatorChosen;

    public event Action<char>? DecimalMarkChosen;

    public event Action<ColumnType>? TypeChosen;

    /// <summary>The user closed the bar. It is still there: the owner hides it.</summary>
    public event Action? Closed;

    /// <summary>Esc: the keyboard is to go back to the cells.</summary>
    public event Action? Left;

    // Null until the first Show.
    internal SelectBox? Separators { get; private set; }

    internal SelectBox? DecimalMarks { get; private set; }

    internal SelectBox? Types { get; private set; }

    internal Button? CloseButton { get; private set; }

    internal string Sentence => _text?.Text ?? string.Empty;

    /// <summary>Says what a change of a type did.</summary>
    internal LiveAnnouncer Announcer { get; }

    /// <summary>Shows the file as it is. A list with a choice that was not taken goes back to what holds.</summary>
    /// <param name="activeColumn">The column whose type can be changed.</param>
    /// <param name="isBroken">Whether the rest of the file cannot be read.</param>
    /// <param name="pending">What the file is being read again with, or null.</param>
    /// <param name="change">What the last change of a type did, or null.</param>
    /// <param name="pendingType">The type the column is being given, or null.</param>
    public void Show(CsvDetails csv, int activeColumn, bool isBroken = false, CsvOptions? pending = null, ColumnChange? change = null, ColumnType? pendingType = null)
    {
        ArgumentNullException.ThrowIfNull(csv);
        if (_text is null)
        {
            Fill();
        }

        // What was just done stands in front, where it is never cut.
        var text = FixBarText.Of(csv, isBroken);
        if (change is not null)
        {
            text = $"{FixBarText.Of(change)} {text}";
        }

        if (_text!.Text != text)
        {
            _text.Text = text;
            ToolTip.SetTip(_text, text);
        }

        _choices = new CsvChoices(csv, activeColumn, isBroken, pending, pendingType);
        Show(Separators!, _choices, SheetsCommandIds.CsvSeparator);
        Show(DecimalMarks!, _choices, SheetsCommandIds.CsvDecimalMark);
        Show(Types!, _choices, SheetsCommandIds.CsvColumnType);
        _typeLabel!.Text = SheetsStrings.Fill(SheetsStrings.TypeOfColumn, CsvChoices.LettersOf(activeColumn));
        AutomationProperties.SetName(Types!, _typeLabel.Text);
        if (IsVisible && change is not null && !ReferenceEquals(change, _change))
        {
            Announcer.Say(FixBarText.Of(change));
        }

        _change = change;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e is { Handled: false, Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            e.Handled = true;
            Left?.Invoke();
        }
    }

    private void Fill()
    {
        _text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Separators = ListOf(136, SheetsCommandIds.CsvSeparator, SheetsStrings.CmdSeparator, id => SeparatorChosen?.Invoke(id[0]));
        DecimalMarks = ListOf(88, SheetsCommandIds.CsvDecimalMark, SheetsStrings.CmdDecimalMark, id => DecimalMarkChosen?.Invoke(id[0]));
        Types = ListOf(132, SheetsCommandIds.CsvColumnType, SheetsStrings.CmdColumnType, id => TypeChosen?.Invoke(Enum.Parse<ColumnType>(id)));
        _typeLabel = LabelOf(string.Empty);
        var choices = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { LabelOf(SheetsStrings.CmdSeparator), Separators, LabelOf(SheetsStrings.CmdDecimalMark), DecimalMarks, _typeLabel, Types },
        };
        CloseButton = BarParts.CloseButton(SheetsStrings.CloseImportBar, () => Closed?.Invoke());
        _row.Fill(_text, choices, CloseButton);
    }

    private TextBlock LabelOf(string text)
    {
        var label = new TextBlock { Text = text, FontSize = SmallText, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        label.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Raffica.Brush.Text.Secondary"));
        return label;
    }

    private SelectBox ListOf(double width, string command, string name, Action<string> chosen)
    {
        var box = new SelectBox { Width = width, FontSize = SmallText, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) =>
        {
            if (_isShowing || box.SelectedItem is not ComboBoxItem { Tag: string id } item)
            {
                return;
            }

            if (item.IsEnabled)
            {
                chosen(id);
            }
            else
            {
                // The keyboard reaches it by its first letter.
                Show(box, _choices!, command);
            }
        };

        // A choice reads the file again, which nobody wants for every notch over a closed list.
        box.AddHandler(PointerWheelChangedEvent, (_, e) => e.Handled |= !box.IsDropDownOpen, RoutingStrategies.Tunnel);
        return box;
    }

    private void Show(SelectBox box, CsvChoices choices, string command)
    {
        _isShowing = true;
        var items = choices.ItemsOf(command);
        if (box.Tag is not IReadOnlyList<PickerItem> shown || !shown.SequenceEqual(items))
        {
            box.Tag = items;
            box.ItemsSource = items.Select(ItemOf).ToList();
        }

        var selected = choices.SelectedOf(command);
        box.SelectedIndex = items.TakeWhile(i => i.Id != selected).Count() is var index && index < items.Count ? index : -1;
        box.PlaceholderText = choices.LabelOf(command);
        DisabledReason.Apply(box, choices.ReasonOf(command));
        _isShowing = false;

        static ComboBoxItem ItemOf(PickerItem item)
        {
            var choice = new ComboBoxItem { Content = item.Label, Tag = item.Id };
            DisabledReason.Apply(choice, item.DisabledReason);
            return choice;
        }
    }

    /// <summary>
    /// The sentence with the lists below it, or beside it in a very wide window, and the close button at the end. Its height comes from its width alone, so that what the
    /// sentence says moves nothing, and holds the longest sentence there is: a warning that is cut warns nobody.
    /// </summary>
    private sealed class Row : Panel
    {
        private const double WideFrom = 1700;
        private const double TwoLinesFrom = 1040;
        private const double TwoLines = 43;
        private const double ThreeLines = 62;
        private const double ListHeight = 34;
        private const double Gap = 10;

        private Control? _text;
        private Control? _choices;
        private Control? _close;

        public void Fill(Control text, Control choices, Control close)
        {
            (_text, _choices, _close) = (text, choices, close);
            Children.AddRange([text, choices, close]);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsFinite(availableSize.Width) ? availableSize.Width : WideFrom;
            foreach (var child in Children)
            {
                if (child != _text)
                {
                    child.Measure(new Size(double.PositiveInfinity, TwoLines));
                }
            }

            _text?.Measure(new Size(RoomOfText(width), HeightOfText(width)));
            return new Size(width, HeightOfText(width) + (width >= WideFrom ? 0 : ListHeight));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var child in Children)
            {
                // The words for a screen reader take one pixel that nobody sees.
                child.Arrange(new Rect(0, 0, child.DesiredSize.Width, child.DesiredSize.Height));
            }

            if (_text is null || _choices is null || _close is null)
            {
                return finalSize;
            }

            var (choices, close, text) = (_choices.DesiredSize.Width, _close.DesiredSize.Width, HeightOfText(finalSize.Width));
            _text.Arrange(new Rect(0, 0, RoomOfText(finalSize.Width), text));
            _close.Arrange(new Rect(Math.Max(0, finalSize.Width - close), 0, close, TwoLines));
            _choices.Arrange(finalSize.Width >= WideFrom
                ? new Rect(finalSize.Width - close - Gap - choices, 0, choices, text)
                : new Rect(-6, text, choices, ListHeight));
            return finalSize;
        }

        private static double HeightOfText(double width) => width >= TwoLinesFrom ? TwoLines : ThreeLines;

        private double RoomOfText(double width) =>
            Math.Max(0, width - Gap - (_close?.DesiredSize.Width ?? 0) - (width >= WideFrom ? Gap + (_choices?.DesiredSize.Width ?? 0) : 0));
    }
}
