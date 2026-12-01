using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;
using Raffica.Write.Commands;

namespace Raffica.Write.Find;

/// <summary>
/// The find and replace bar above the page view of a tab: the find box with the count, previous, next, the two switches and close; the replace row; and one line of words. It shows the state of its
/// <see cref="FindController"/> and passes on what the user does. Enter and Shift+Enter in the find box go to the next and previous hit, Enter in the replace box replaces, Esc closes; keys typed in the bar act
/// on nothing else.
/// </summary>
internal sealed class FindBar : Border
{
    private const double BoxWidth = 260;

    private readonly FindController _controller;
    private readonly WrapPanel _replaceRow;

    public FindBar(FindController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
        Classes.Add("find-bar");
        AutomationProperties.SetName(this, WriteStrings.FindBarName);

        FindBox = Box(WriteStrings.FindBox, "PART_Find");
        ReplaceBox = Box(WriteStrings.FindReplaceBox, "PART_Replace");
        CountLabel = Announced("find-count");
        MessageLabel = Announced("find-message");
        MessageLabel.TextWrapping = TextWrapping.Wrap;
        MessageLabel.IsVisible = false;
        PreviousButton = IconButton(WriteCommandIds.FindPrevious);
        NextButton = IconButton(WriteCommandIds.FindNext);
        MatchCaseBox = new CheckBox { Content = WriteStrings.FindMatchCase };
        WholeWordBox = new CheckBox { Content = WriteStrings.FindWholeWords };
        CloseButton = new Button { Content = Icon("X") };
        CloseButton.Classes.Add("find-icon");
        Label(CloseButton, WriteStrings.FindClose);
        ReplaceButton = new Button { Content = WriteStrings.FindReplaceOne };
        ReplaceAllButton = new Button { Content = WriteStrings.FindReplaceAll };
        ToolTip.SetShowOnDisabled(PreviousButton, true);
        ToolTip.SetShowOnDisabled(NextButton, true);
        ToolTip.SetShowOnDisabled(ReplaceButton, true);
        ToolTip.SetShowOnDisabled(ReplaceAllButton, true);

        var findRow = Row(FindBox, CountLabel, PreviousButton, NextButton, MatchCaseBox, WholeWordBox, CloseButton);
        _replaceRow = Row(ReplaceBox, ReplaceButton, ReplaceAllButton);
        var rows = new StackPanel { Orientation = Orientation.Vertical };
        rows.Children.Add(findRow);
        rows.Children.Add(_replaceRow);
        rows.Children.Add(MessageLabel);
        Child = rows;

        FindBox.TextChanged += (_, _) => Take(FindBox, _controller.SetQuery);
        ReplaceBox.TextChanged += (_, _) => Take(ReplaceBox, _controller.SetReplacement);
        MatchCaseBox.IsCheckedChanged += (_, _) => TakeOptions();
        WholeWordBox.IsCheckedChanged += (_, _) => TakeOptions();
        PreviousButton.Click += (_, _) => Act(_controller.Previous);
        NextButton.Click += (_, _) => Act(_controller.Next);
        ReplaceButton.Click += (_, _) => Act(_controller.Replace);
        ReplaceAllButton.Click += (_, _) => Act(_controller.ReplaceAll);
        CloseButton.Click += (_, _) => _controller.Close();
        AddHandler(KeyDownEvent, OnBarKey, RoutingStrategies.Tunnel);
        Refresh();
    }

    public TextBox FindBox { get; }

    public TextBox ReplaceBox { get; }

    public TextBlock CountLabel { get; }

    public TextBlock MessageLabel { get; }

    public Button PreviousButton { get; }

    public Button NextButton { get; }

    public CheckBox MatchCaseBox { get; }

    public CheckBox WholeWordBox { get; }

    public Button CloseButton { get; }

    public Button ReplaceButton { get; }

    public Button ReplaceAllButton { get; }

    protected override Type StyleKeyOverride => typeof(Border);

    /// <summary>Shows the state of the controller.</summary>
    public void Refresh()
    {
        _replaceRow.IsVisible = _controller.ShowsReplace;
        CountLabel.Text = _controller.CountText;
        var message = _controller.MessageText;
        MessageLabel.Text = message;
        MessageLabel.IsVisible = message is not null;
        Enable(PreviousButton, _controller.StepReason, TipOf(WriteCommandIds.FindPrevious));
        Enable(NextButton, _controller.StepReason, TipOf(WriteCommandIds.FindNext));
        Enable(ReplaceButton, _controller.ReplaceReason, null);
        Enable(ReplaceAllButton, _controller.ReplaceReason, null);
    }

    /// <summary>Puts the find text of the controller into the box (the selected text the bar opens with).</summary>
    internal void ShowQuery(string text)
    {
        if (FindBox.Text != text)
        {
            FindBox.Text = text;
        }
    }

    internal void ShowReplacement(string text)
    {
        if (ReplaceBox.Text != text)
        {
            ReplaceBox.Text = text;
        }
    }

    /// <summary>Gives the find box, or the replace box, the focus and selects its text; a bar that is not on screen yet is tried once more.</summary>
    internal void FocusBox(bool replace)
    {
        var box = replace ? ReplaceBox : FindBox;
        bool TryFocus()
        {
            if (!box.IsEffectivelyVisible || !box.Focus())
            {
                return false;
            }

            box.SelectAll();
            return true;
        }

        if (!TryFocus())
        {
            Dispatcher.UIThread.Post(() => _ = TryFocus(), DispatcherPriority.Background);
        }
    }

    // The text of a box as the search takes it; a line break pasted into it becomes a blank in the box too.
    private static void Take(TextBox box, Action<string> take)
    {
        var text = box.Text ?? string.Empty;
        var cleaned = FindController.Clean(text);
        if (cleaned != text)
        {
            box.Text = cleaned;
            box.CaretIndex = cleaned.Length;
        }

        take(cleaned);
    }

    private void TakeOptions() => _controller.SetOptions(MatchCaseBox.IsChecked == true, WholeWordBox.IsChecked == true);

    // What the boxes hold counts, also a change whose event has not arrived yet.
    private void Act(Action action)
    {
        Take(FindBox, _controller.SetQuery);
        Take(ReplaceBox, _controller.SetReplacement);
        action();
    }

    private void OnBarKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _controller.Close();
        }
        else if (e.Key == Key.Enter && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            if (FindBox.IsFocused)
            {
                e.Handled = true;
                Act(e.KeyModifiers == KeyModifiers.Shift ? _controller.Previous : _controller.Next);
            }
            else if (ReplaceBox.IsFocused && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                Act(_controller.Replace);
            }
        }
    }

    private static void Enable(Button button, string? reason, string? tip)
    {
        button.IsEnabled = reason is null;
        var shown = reason ?? tip;
        if (!Equals(ToolTip.GetTip(button), shown))
        {
            ToolTip.SetTip(button, shown);
        }
    }

    private static string TipOf(string id)
    {
        var command = WriteCommandCatalog.Commands.Single(c => c.Id == id);
        var mac = OperatingSystem.IsMacOS();
        return command.ShortcutFor(mac) is { } shortcut ? command.Name + " (" + KeyNames.Format(shortcut.Text(mac), WriteStrings.Culture) + ")" : command.Name;
    }

    private static TextBox Box(string name, string part)
    {
        var box = new TextBox { Name = part, PlaceholderText = name, Width = BoxWidth };
        AutomationProperties.SetName(box, name);
        return box;
    }

    // A line that assistive technology announces when it changes.
    private static TextBlock Announced(string style)
    {
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        label.Classes.Add(style);
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        return label;
    }

    private static WrapPanel Row(params Control[] controls)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        row.Classes.Add("find-row");
        foreach (var control in controls)
        {
            control.Margin = new Thickness(0, 2, 8, 2);
            control.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(control);
        }

        return row;
    }

    private static Button IconButton(string id)
    {
        var command = WriteCommandCatalog.Commands.Single(c => c.Id == id);
        var button = new Button { Content = Icon(command.Icon) };
        button.Classes.Add("find-icon");
        Label(button, command.Name);
        return button;
    }

    private static void Label(Button button, string name)
    {
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
    }

    private static StrokeIcon Icon(string key)
    {
        var icon = new StrokeIcon { Size = 16 };
        icon.Bind(StrokeIcon.DataProperty, icon.GetResourceObservable("Raffica.Icon." + key, value => value as Geometry));
        return icon;
    }
}
