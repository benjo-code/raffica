using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// One item of the <see cref="StatusBar"/>: a flat button with a text in tabular figures, a 14 px icon or both. With a <see cref="Command"/> a click runs
/// it and the item follows its enabled state (the tooltip then names the reason) and its checked state; an item without one is the app's own to handle by
/// <see cref="Button.Click"/>. The class <c>switch</c> makes the 26 x 20 button of a view switch: neighbours with it stand together as one group. The
/// accessible name is the text, for an icon alone the name of the command, unless the app sets one.
/// </summary>
public sealed class StatusItem : Button
{
    /// <summary>The text of the item, or null for an icon alone.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StatusItem, string?>(nameof(Text));

    /// <summary>The resource key of the icon (<c>Raffica.Icon.*</c>), or null for none.</summary>
    public static readonly StyledProperty<string?> IconKeyProperty = AvaloniaProperty.Register<StatusItem, string?>(nameof(IconKey));

    /// <summary>The least width of the text: a figure that stays within it changes without moving the items beside it.</summary>
    public static readonly StyledProperty<double> FigureMinWidthProperty = AvaloniaProperty.Register<StatusItem, double>(nameof(FigureMinWidth));

    private const int IconSize = 14;
    private const double IconGap = 5;

    private readonly StackPanel _content;
    private readonly TextBlock _text;
    private StrokeIcon? _icon;
    private CommandDefinition? _command;
    private string? _ownName;
    private bool _hasTip;

    static StatusItem()
    {
        TextProperty.Changed.AddClassHandler<StatusItem>((item, _) => item.UpdateText());
        IconKeyProperty.Changed.AddClassHandler<StatusItem>((item, _) => item.UpdateIcon());
        FigureMinWidthProperty.Changed.AddClassHandler<StatusItem>((item, _) => item._text.MinWidth = item.FigureMinWidth);
    }

    public StatusItem()
    {
        _text = new TextBlock { IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        _text.Classes.Add("index-figure");
        _content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = IconGap, VerticalAlignment = VerticalAlignment.Center, Children = { _text } };
        Content = _content;
        Click += OnClick;
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public string? IconKey { get => GetValue(IconKeyProperty); set => SetValue(IconKeyProperty, value); }

    public double FigureMinWidth { get => GetValue(FigureMinWidthProperty); set => SetValue(FigureMinWidthProperty, value); }

    /// <summary>The command a click runs, or null. <see cref="StatusBar.RefreshStates"/> asks for its enabled and its checked state again.</summary>
    public new CommandDefinition? Command
    {
        get => _command;
        set
        {
            if (ReferenceEquals(_command, value))
            {
                return;
            }

            _command = value;
            if (value is null)
            {
                IsEnabled = true;
                ClearTip();
                SetOn(false);
            }

            UpdateName();
            RefreshState();
        }
    }

    /// <summary>Whether the command is a switch or a choice that is on.</summary>
    internal bool IsOn { get; private set; }

    protected override Type StyleKeyOverride => typeof(StatusItem);

    /// <summary>Takes over the enabled and the checked state of the command.</summary>
    internal void RefreshState()
    {
        if (_command is not { } command)
        {
            return;
        }

        // An icon alone keeps a tooltip with the name; a text needs one only for the reason, and a tooltip the app gave an enabled item stays.
        var iconOnly = string.IsNullOrEmpty(Text);
        if (iconOnly || !command.IsEnabled)
        {
            CommandReasonTip.Apply(this, command, command.Name, nameWhenEnabled: true);
            _hasTip = true;
        }
        else
        {
            IsEnabled = true;
            ClearTip();
        }

        SetOn(command.IsChecked);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        _command is { IsToggle: true } ? new CommandToggleAutomationPeer(this, () => IsOn) : base.OnCreateAutomationPeer();

    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (_command is not { IsEnabled: true } command)
        {
            return;
        }

        // The command may take the item out of the bar.
        var bar = this.FindAncestorOfType<StatusBar>();
        command.Run?.Invoke();
        bar?.NotifyInvoked(command);
    }

    private void SetOn(bool on)
    {
        if (on == IsOn)
        {
            return;
        }

        IsOn = on;
        Classes.Set("checked", on);
        CommandToggleAutomationPeer.NotifyChanged(this, on);
    }

    private void ClearTip()
    {
        if (_hasTip)
        {
            _hasTip = false;
            ToolTip.SetTip(this, null);
        }
    }

    private void UpdateText()
    {
        _text.Text = Text;
        _text.IsVisible = !string.IsNullOrEmpty(Text);
        UpdateName();
        RefreshState();
    }

    private void UpdateIcon()
    {
        if (_icon is not null)
        {
            _content.Children.Remove(_icon);
            _icon = null;
        }

        if (!string.IsNullOrEmpty(IconKey))
        {
            _icon = RibbonButton.CreateIcon(IconKey, IconSize);
            _content.Children.Insert(0, _icon);
        }
    }

    private void UpdateName()
    {
        if (AutomationProperties.GetName(this) is { Length: > 0 } name && name != _ownName)
        {
            return;
        }

        _ownName = string.IsNullOrEmpty(Text) ? _command?.Name : Text;
        AutomationProperties.SetName(this, _ownName);
    }
}
