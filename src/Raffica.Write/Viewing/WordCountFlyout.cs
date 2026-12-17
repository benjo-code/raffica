using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Raffica.Write.Editing;

namespace Raffica.Write.Viewing;

/// <summary>
/// The flyout of the words item of the status bar: the words, the characters without and with spaces and the paragraphs of the document, as four rows of a name and a figure. It takes the
/// keyboard focus when it opens, so a screen reader reads the counts (its name) and Esc closes it; the focus then goes back to the item. The counts may change while it is open.
/// </summary>
internal sealed class WordCountFlyout : Flyout
{
    private readonly (string Label, TextBlock Figure, Func<TextCounts, int> Value)[] _rows =
    [
        Row(WriteStrings.StatusWordsFlyoutWords, c => c.Words),
        Row(WriteStrings.StatusWordsFlyoutCharacters, c => c.Characters),
        Row(WriteStrings.StatusWordsFlyoutCharactersWithSpaces, c => c.CharactersWithSpaces),
        Row(WriteStrings.StatusWordsFlyoutParagraphs, c => c.Paragraphs),
    ];

    private readonly CountsPanel _content = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24, RowSpacing = 6, MinWidth = 200, Focusable = true };

    public WordCountFlyout()
    {
        Placement = PlacementMode.TopEdgeAlignedLeft;
        var title = new TextBlock { Text = WriteStrings.StatusWordsFlyoutTitle };
        title.Classes.Add("ui-emphasis");
        Grid.SetColumnSpan(title, 2);
        _content.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _content.Children.Add(title);
        foreach (var (text, figure, _) in _rows)
        {
            var label = new TextBlock { Text = text };
            label.Classes.Add("ui");
            figure.HorizontalAlignment = HorizontalAlignment.Right;
            figure.Classes.Add("ui");
            figure.Classes.Add("tnum");
            Grid.SetRow(label, _content.RowDefinitions.Count);
            Grid.SetRow(figure, _content.RowDefinitions.Count);
            Grid.SetColumn(figure, 1);
            _content.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _content.Children.Add(label);
            _content.Children.Add(figure);
        }

        Content = _content;
        Opened += (_, _) => _content.Focus(NavigationMethod.Unspecified);
    }

    /// <summary>Writes the counts into the rows and into the name.</summary>
    public void Show(TextCounts counts)
    {
        foreach (var (_, figure, value) in _rows)
        {
            figure.Text = value(counts).ToString("N0", WriteStrings.Culture);
        }

        AutomationProperties.SetName(_content, WriteStrings.StatusWordsFlyoutTitle + ". " + string.Join(", ", _rows.Select(r => $"{r.Label}: {r.Figure.Text}")));
    }

    private static (string, TextBlock, Func<TextCounts, int>) Row(string label, Func<TextCounts, int> value) => (label, new TextBlock(), value);

    /// <summary>The rows as one group for assistive technology (a plain grid is none, and its name would not be read).</summary>
    private sealed class CountsPanel : Grid
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new CountsPeer(this);
    }

    private sealed class CountsPeer(CountsPanel owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}
