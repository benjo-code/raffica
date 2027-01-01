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
    private TextBlock? _warnings;
    private TextBlock? _typeLabel;
    private CsvOptions? _warnedOf;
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

    /// <summary>All that is said, the warnings included.</summary>
    internal string Sentence { get; private set; } = string.Empty;

    /// <summary>Says what a change of a type did.</summary>
    internal LiveAnnouncer Announcer { get; }

    /// <summary>Shows the file as it is. A list with a choice that was not taken goes back to what holds.</summary>
    /// <param name="activeColumn">The column whose type can be changed.</param>
    /// <param name="isBroken">Whether the rest of the file cannot be read.</param>
    /// <param name="pending">What the file is being read again with, or null.</param>
    /// <param name="change">What the last change of a type did, or null.</param>
    /// <param name="pendingType">The type the column is being given, or null.</param>
    /// <param name="isEdited">Whether anything was entered into the cells.</param>
    /// <param name="isSaving">Whether the cells are being saved as a workbook.</param>
    public void Show(
        CsvDetails csv, int activeColumn, bool isBroken = false, CsvOptions? pending = null, ColumnChange? change = null, ColumnType? pendingType = null, bool isEdited = false,
        bool isSaving = false)
    {
        ArgumentNullException.ThrowIfNull(csv);
        if (_text is null)
        {
            Fill();
        }

        // What was just done stands in front.
        var changed = change is null ? string.Empty : FixBarText.Of(change);
        _text!.Text = FixBarText.Join(changed, FixBarText.DetectedOf(csv, isBroken));
        ShowWarnings(csv);
        var sentence = FixBarText.Join(changed, FixBarText.Of(csv, isBroken));
        if (Sentence != sentence)
        {
            Sentence = sentence;
            ToolTip.SetTip(_text, sentence);
        }

        _choices = new CsvChoices(csv, activeColumn, isBroken, pending, pendingType, isEdited, isSaving);
        Show(Separators!, _choices, SheetsCommandIds.CsvSeparator);
        Show(DecimalMarks!, _choices, SheetsCommandIds.CsvDecimalMark);
        Show(Types!, _choices, SheetsCommandIds.CsvColumnType);
        _typeLabel!.Text = SheetsStrings.Fill(SheetsStrings.TypeOfColumn, CsvChoices.LettersOf(activeColumn));
        AutomationProperties.SetName(Types!, _typeLabel.Text);
        if (IsVisible && change is not null && !ReferenceEquals(change, _change))
        {
            Announcer.Say(changed);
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

    // The line is there from the first warning on. It goes only when the file is read with other choices: read again with the same ones it has the same warning at its end, and the cells would move twice.
    private void ShowWarnings(CsvDetails csv)
    {
        var text = FixBarText.WarningsOf(csv);
        if (text.Length > 0)
        {
            if (_warnings is null)
            {
                _warnings = new TextBlock { TextWrapping = TextWrapping.Wrap };
                _row.AddWarnings(_warnings);
            }

            (_warnedOf, _warnings.Text, _warnings.MinHeight, _warnings.IsVisible) = (csv.Options, text, 0, true);
        }
        else if (_warnings is { IsVisible: true })
        {
            if (_warnings.Text is { Length: > 0 })
            {
                (_warnings.MinHeight, _warnings.Text) = (_warnings.Bounds.Height, null);
            }

            _warnings.IsVisible = csv.Options == _warnedOf;
        }
    }

    private void Fill()
    {
        _text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Separators = ListOf(130, SheetsCommandIds.CsvSeparator, SheetsStrings.CmdSeparator, id => SeparatorChosen?.Invoke(id[0]));
        DecimalMarks = ListOf(88, SheetsCommandIds.CsvDecimalMark, SheetsStrings.CmdDecimalMark, id => DecimalMarkChosen?.Invoke(id[0]));
        Types = ListOf(118, SheetsCommandIds.CsvColumnType, SheetsStrings.CmdColumnType, id => TypeChosen?.Invoke(Enum.Parse<ColumnType>(id)));
        _typeLabel = LabelOf(string.Empty);
        var choices = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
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
    /// What was detected with the lists beside it, or below it in a narrow window, and the close button at the end. The height of that comes from its width alone, so that the end of
    /// the read moves nothing, and holds the longest text there is. The warnings have a line below it over the whole width, which is as high as they need.
    /// </summary>
    private sealed class Row : Panel
    {
        private const double WideFrom = 1220;
        private const double TwoLines = 43;
        private const double ListHeight = 34;
        private const double Gap = 6;
        private const double BelowWarnings = 6;

        private Control? _text;
        private Control? _choices;
        private Control? _close;
        private Control? _warnings;

        public void Fill(Control text, Control choices, Control close)
        {
            (_text, _choices, _close) = (text, choices, close);
            Children.AddRange([text, choices, close]);
        }

        public void AddWarnings(Control warnings)
        {
            _warnings = warnings;
            Children.Add(warnings);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsFinite(availableSize.Width) ? availableSize.Width : WideFrom;
            foreach (var child in Children)
            {
                if (child != _text && child != _warnings)
                {
                    child.Measure(new Size(double.PositiveInfinity, TwoLines));
                }
            }

            _text?.Measure(new Size(RoomOfText(width), TwoLines));
            _warnings?.Measure(new Size(width, double.PositiveInfinity));
            return new Size(width, HeightOfRow(width) + (_warnings is { IsVisible: true } ? Math.Ceiling(_warnings.DesiredSize.Height) + BelowWarnings : 0));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var child in Children)
            {
                // The words for a screen reader take one pixel that nobody sees.
                child.Arrange(new Rect(0, 0, child.DesiredSize.Width, child.DesiredSize.Height));
            }

            var width = finalSize.Width;
            _warnings?.Arrange(new Rect(0, HeightOfRow(width), width, _warnings.DesiredSize.Height));
            if (_text is null || _choices is null || _close is null)
            {
                return finalSize;
            }

            var (choices, close) = (_choices.DesiredSize.Width, _close.DesiredSize.Width);
            _text.Arrange(new Rect(0, 0, RoomOfText(width), TwoLines));
            _close.Arrange(new Rect(Math.Max(0, width - close), 0, close, TwoLines));
            _choices.Arrange(width >= WideFrom ? new Rect(width - close - Gap - choices, 0, choices, TwoLines) : new Rect(-6, TwoLines, choices, ListHeight));
            return finalSize;
        }

        private static double HeightOfRow(double width) => TwoLines + (width >= WideFrom ? 0 : ListHeight);

        private double RoomOfText(double width) =>
            Math.Max(0, width - Gap - (_close?.DesiredSize.Width ?? 0) - (width >= WideFrom ? Gap + (_choices?.DesiredSize.Width ?? 0) : 0));
    }
}
