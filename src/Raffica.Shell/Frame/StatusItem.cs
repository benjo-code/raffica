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
/// it and the item follows its enabled state (while it is disabled the tooltip and the help text name the reason in place of the app's own tooltip);
/// an item without one is the app's own to handle by <see cref="Button.Click"/>. The class <c>switch</c> makes the 26 x 20 button of a view switch: neighbours with it stand together as one group, and only
/// such an item shows the checked state of its command (an item that informs, the page for one, stays plain while the pane it opens is open). The
/// accessible name is the text, for an icon alone the name of the command, and the app's tooltip while there is neither, unless the app sets one.
/// </summary>
public sealed class StatusItem : Button
{
    /// <summary>The text of the item, or null for an icon alone.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StatusItem, string?>(nameof(Text));

    /// <summary>The resource key of the icon (<c>Raffica.Icon.*</c>), or null for none.</summary>
    public static readonly StyledProperty<string?> IconKeyProperty = AvaloniaProperty.Register<StatusItem, string?>(nameof(IconKey));

    /// <summary>The least width of the text: a figure that stays within it changes without moving the items beside it.</summary>
    public static readonly StyledProperty<double> FigureMinWidthProperty = AvaloniaProperty.Register<StatusItem, double>(nameof(FigureMinWidth));

    private const string SwitchClass = "switch";
    private const int IconSize = 14;
    private const double IconGap = 5;

    private readonly StackPanel _content;
    private readonly TextBlock _text;
    private StrokeIcon? _icon;
    private CommandDefinition? _command;
    private string? _ownName;
    private bool _isSwitch;

    // The tooltip with the reason (or the name of an icon alone), and what the app set, which it stands in for.
    private TooltipContent? _ownTip;
    private object? _appTip;
    private bool _settingTip;

    static StatusItem()
    {
        TextProperty.Changed.AddClassHandler<StatusItem>((item, _) => item.UpdateText());
        IconKeyProperty.Changed.AddClassHandler<StatusItem>((item, _) => item.UpdateIcon());
        FigureMinWidthProperty.Changed.AddClassHandler<StatusItem>((item, _) => item._text.MinWidth = item.FigureMinWidth);
        ToolTip.TipProperty.Changed.AddClassHandler<StatusItem>((item, e) => item.OnTipChanged(e.NewValue));
    }

    public StatusItem()
    {
        _text = new TextBlock { IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        _text.Classes.Add("index-figure");
        _content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = IconGap, VerticalAlignment = VerticalAlignment.Center, Children = { _text } };
        Content = _content;
        Click += OnClick;
        Classes.CollectionChanged += (_, _) =>
        {
            if (Classes.Contains(SwitchClass) != _isSwitch)
            {
                _isSwitch = !_isSwitch;
                SetOn(_isSwitch && _command is { IsChecked: true });
            }
        };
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
                UpdateTip();
                SetOn(false);
            }

            UpdateName();
            RefreshState();
        }
    }

    /// <summary>
    /// Why a click could do nothing but refuse although the item is enabled, or null when it would act: asked again with the states, and the help text while it has an answer. The refusal itself is the app's to
    /// say (<see cref="StatusBar.Message"/>).
    /// </summary>
    public Func<string?>? RefusesWith { get; set; }

    /// <summary>Whether the item is a switch button whose command is on.</summary>
    internal bool IsOn { get; private set; }

    protected override Type StyleKeyOverride => typeof(StatusItem);

    /// <summary>Takes over the enabled state of the command, and of a switch button its checked state.</summary>
    internal void RefreshState()
    {
        if (_command is not { } command)
        {
            return;
        }

        IsEnabled = command.IsEnabled;
        UpdateTip();
        SetOn(_isSwitch && command.IsChecked);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        _isSwitch && _command is { IsToggle: true } ? new CommandToggleAutomationPeer(this, () => IsOn) : base.OnCreateAutomationPeer();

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

    private void OnTipChanged(object? tip)
    {
        if (!_settingTip)
        {
            _appTip = tip;
            UpdateTip();
            UpdateName();
        }
    }

    // A disabled item shows the reason. Else the tooltip is the app's; without one an icon alone shows the name of its command. Assistive technology hears the reason (also the one a click would refuse with), or the words of the app, as the help text.
    private void UpdateTip()
    {
        AutomationProperties.SetHelpText(this, _command is { IsEnabled: false } off ? off.CurrentDisabledReason : RefusesWith?.Invoke() ?? _appTip as string);
        var tip = _appTip;
        if (_command is { } command && (!IsEnabled || (tip is null && string.IsNullOrEmpty(Text))))
        {
            _ownTip ??= new TooltipContent();
            _ownTip.Title = command.Name;
            _ownTip.Description = command.CurrentDisabledReason;
            tip = _ownTip;
        }

        if (ReferenceEquals(ToolTip.GetTip(this), tip))
        {
            return;
        }

        _settingTip = true;
        ToolTip.SetTip(this, tip);
        _settingTip = false;
        if (tip is not null && ReferenceEquals(tip, _ownTip))
        {
            ToolTip.SetShowOnDisabled(this, true);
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

        _ownName = string.IsNullOrEmpty(Text) ? _command?.Name ?? _appTip as string : Text;
        AutomationProperties.SetName(this, _ownName);
    }
}
