using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// A pane of the app frame (B1 spec 5.6): a sheet on the band surface with a 1 px edge on its left, top and right and a 3 px radius on the top
/// corners. Its header (38 px) holds the name in 14 / 600 text, the count of what the pane lists and, when a <see cref="CloseCommand"/> is set,
/// a close button; below it the content stands flush (a content that is not an <see cref="IPaneSheet"/> keeps a 12 px inset), and a footer
/// shows the control the content offers as <see cref="IPaneSheet.Footer"/>. <see cref="IsOpen"/> false collapses it. While it holds the F6 focus
/// (<see cref="IsPaneFocused"/>, set by <see cref="PaneFocus"/>) its edge is drawn in ink. The document pane (<see cref="IsDocument"/>) has no
/// header, no footer, no padding, no edge and no band surface of its own.
/// </summary>
public class Pane : ContentControl, IPaneStop
{
    /// <summary>The text in the header.</summary>
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<Pane, string?>(nameof(Title));

    /// <summary>The name in the status bar during F6 navigation; defaults to <see cref="Title"/>.</summary>
    public static readonly StyledProperty<string?> PaneNameProperty = AvaloniaProperty.Register<Pane, string?>(nameof(PaneName));

    /// <summary>False collapses the pane and takes it out of the F6 ring.</summary>
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<Pane, bool>(nameof(IsOpen), true);

    /// <summary>Whether the pane holds the F6 focus; drawn as the ink edge.</summary>
    public static readonly StyledProperty<bool> IsPaneFocusedProperty = AvaloniaProperty.Register<Pane, bool>(nameof(IsPaneFocused));

    /// <summary>The document pane: no header, no padding, no band surface.</summary>
    public static readonly StyledProperty<bool> IsDocumentProperty = AvaloniaProperty.Register<Pane, bool>(nameof(IsDocument));

    /// <summary>The command the close button in the header runs; null leaves the button out.</summary>
    public static readonly StyledProperty<CommandDefinition?> CloseCommandProperty = AvaloniaProperty.Register<Pane, CommandDefinition?>(nameof(CloseCommand));

    /// <summary>The count of the content (<see cref="IPaneSheet.Count"/>), null when there is none.</summary>
    public static readonly DirectProperty<Pane, int?> CountProperty = AvaloniaProperty.RegisterDirect<Pane, int?>(nameof(Count), p => p.Count);

    /// <summary>The footer of the content (<see cref="IPaneSheet.Footer"/>), null when there is none.</summary>
    public static readonly DirectProperty<Pane, Control?> FooterProperty = AvaloniaProperty.RegisterDirect<Pane, Control?>(nameof(Footer), p => p.Footer);

    private Panel? _closeHost;
    private Border? _body;
    private TextBlock? _countText;

    static Pane()
    {
        IsOpenProperty.Changed.AddClassHandler<Pane>((pane, e) => pane.IsVisible = e.GetNewValue<bool>());
        IsPaneFocusedProperty.Changed.AddClassHandler<Pane>((pane, e) => pane.PseudoClasses.Set(":pane-focused", e.GetNewValue<bool>()));
        IsDocumentProperty.Changed.AddClassHandler<Pane>((pane, e) => pane.PseudoClasses.Set(":document", e.GetNewValue<bool>()));
        CloseCommandProperty.Changed.AddClassHandler<Pane>((pane, _) => pane.UpdateCloseButton());
        TitleProperty.Changed.AddClassHandler<Pane>((pane, e) =>
        {
            pane.UpdateCloseButton();
            (ControlAutomationPeer.FromElement(pane) as PaneAutomationPeer)?.TitleChanged(e.OldValue as string);
        });
        ContentProperty.Changed.AddClassHandler<Pane>((pane, e) => pane.ContentChanged(e.OldValue as IPaneSheet, e.NewValue as IPaneSheet));
    }

    /// <summary>Raised after the close button ran its command.</summary>
    public event Action<CommandDefinition>? CommandInvoked;

    /// <summary>The text in the header.</summary>
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>The name in the status bar during F6 navigation; defaults to <see cref="Title"/>.</summary>
    public string? PaneName { get => GetValue(PaneNameProperty); set => SetValue(PaneNameProperty, value); }

    /// <summary>False collapses the pane and takes it out of the F6 ring.</summary>
    public bool IsOpen { get => GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }

    /// <summary>Whether the pane holds the F6 focus.</summary>
    public bool IsPaneFocused { get => GetValue(IsPaneFocusedProperty); set => SetValue(IsPaneFocusedProperty, value); }

    /// <summary>Whether this is the document pane.</summary>
    public bool IsDocument { get => GetValue(IsDocumentProperty); set => SetValue(IsDocumentProperty, value); }

    /// <summary>The control of the content that takes the keyboard when the pane gets it, as long as it can; null for the first one that can.</summary>
    public Control? FocusTarget { get; set; }

    /// <summary>The command the close button runs; null for no close button.</summary>
    public CommandDefinition? CloseCommand { get => GetValue(CloseCommandProperty); set => SetValue(CloseCommandProperty, value); }

    /// <summary>The count shown beside the name, read from the content; null hides it.</summary>
    public int? Count { get; private set => SetAndRaise(CountProperty, ref field, value); }

    /// <summary>The footer, read from the content; null hides it.</summary>
    public Control? Footer { get; private set => SetAndRaise(FooterProperty, ref field, value); }

    string IPaneItem.Name => PaneName ?? Title ?? string.Empty;

    bool IPaneItem.IsAvailable => IsOpen && PaneFocus.IsOnScreen(this);

    /// <summary>
    /// Moves the keyboard focus to <see cref="FocusTarget"/>, else to the first control of the content that can take it, else to one of the footer or the header (the close button), else to the
    /// pane itself when it is focusable. False when there is none.
    /// </summary>
    public bool FocusFirst() => FocusFirst(NavigationMethod.Tab);

    /// <summary>As <see cref="FocusFirst()"/>, with the way the focus moves (<see cref="PaneFocus.LastInput"/>): only the keyboard shows a ring.</summary>
    public bool FocusFirst(NavigationMethod method)
    {
        var wanted = FocusTarget is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } own && this.IsVisualAncestorOf(own) ? own : null;
        var target = wanted
            ?? (_body is null ? null : PaneFocus.FirstFocusable(_body))
            ?? PaneFocus.FirstFocusable(this)
            ?? (Focusable && IsEffectivelyVisible && IsEffectivelyEnabled ? this : null);
        return target?.Focus(method) ?? false;
    }

    /// <summary>Asks the close command again whether it is enabled; a disabled button names the reason as its tooltip.</summary>
    public void RefreshStates()
    {
        if (CloseCommand is { } command && _closeHost?.Children.FirstOrDefault() is Button close)
        {
            DisabledReason.ApplyTitled(close, command, CloseName, nameWhenEnabled: true);
        }
    }

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _closeHost = e.NameScope.Find<Panel>("PART_CloseHost");
        _body = e.NameScope.Find<Border>("PART_Body");
        _countText = e.NameScope.Find<TextBlock>("PART_CountText");
        UpdateCloseButton();
        ShowCount();
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new PaneAutomationPeer(this);

    private string CloseName => ShellStrings.PaneClose(Title ?? PaneName ?? string.Empty);

    private void UpdateCloseButton()
    {
        if (_closeHost is null)
        {
            return;
        }

        var command = CloseCommand;
        if (command is null)
        {
            _closeHost.Children.Clear();
            return;
        }

        if (_closeHost.Children.FirstOrDefault() is not Button close)
        {
            close = new Button { Name = "PART_Close", Width = 28, Height = 28, Padding = new Thickness(0), Content = RibbonButton.CreateIcon("Raffica.Icon.X", 16) };
            close.Classes.Add("quiet");
            close.Click += (_, _) => RunClose();
            _closeHost.Children.Add(close);
        }

        AutomationProperties.SetName(close, CloseName);
        RefreshStates();
    }

    private void ShowCount()
    {
        if (_countText is not null)
        {
            _countText.Text = Count?.ToString(ShellStrings.Culture);
        }
    }

    private void RunClose()
    {
        if (CloseCommand is { IsEnabled: true } command)
        {
            command.Run?.Invoke();
            CommandInvoked?.Invoke(command);
        }
    }

    private void ContentChanged(IPaneSheet? old, IPaneSheet? sheet)
    {
        if (old is not null)
        {
            old.SheetChanged -= ReadSheet;
        }

        if (sheet is not null)
        {
            sheet.SheetChanged += ReadSheet;
        }

        PseudoClasses.Set(":sheet", sheet is not null);
        ReadSheet();
    }

    private void ReadSheet()
    {
        var sheet = Content as IPaneSheet;
        var old = Count;
        Count = sheet?.Count;
        Footer = sheet?.Footer;
        ShowCount();
        if (old != Count)
        {
            (ControlAutomationPeer.FromElement(this) as PaneAutomationPeer)?.CountChanged(old);
        }
    }

    /// <summary>The pane as a group for assistive technology, named after its title and its count, so the count is read with the name.</summary>
    private sealed class PaneAutomationPeer(Pane owner) : ContentControlAutomationPeer(owner)
    {
        protected override string? GetNameCore() => NameWith(owner.Title, owner.Count);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        // A plain content control is in the raw view only, where no reader looks: the pane is a group that has a name.
        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        internal void CountChanged(int? old) => RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, NameWith(owner.Title, old), NameWith(owner.Title, owner.Count));

        internal void TitleChanged(string? old) => RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, NameWith(old, owner.Count), NameWith(owner.Title, owner.Count));

        // The count is only added to a name there is: a pane with no title is named after its pane name, and has no ", 3" on its own.
        private string? NameWith(string? title, int? count)
        {
            var name = string.IsNullOrEmpty(title) ? owner.PaneName : title;
            return count is { } value && !string.IsNullOrEmpty(name) ? $"{name}, {value}" : name;
        }
    }
}
