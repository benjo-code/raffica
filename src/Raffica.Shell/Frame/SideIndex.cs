using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>The side of the window a <see cref="SideIndex"/> and its panes stand at.</summary>
public enum PaneSide
{
    /// <summary>The left window edge.</summary>
    Left,

    /// <summary>The right window edge.</summary>
    Right,
}

/// <summary>One tab of a <see cref="SideIndex"/>: the name and icon of a pane and the command that opens or closes it.</summary>
/// <param name="Label">The name read in the tab and by assistive technology.</param>
/// <param name="IconKey">The icon resource of the tab.</param>
/// <param name="Command">The command the tab runs. Its <see cref="CommandDefinition.CheckedWhen"/> says whether the pane is open (the tab is then current), its <see cref="CommandDefinition.EnabledWhen"/> and <see cref="CommandDefinition.DisabledReason"/> whether and why the tab is off.</param>
public sealed record SideTabDefinition(string Label, string IconKey, CommandDefinition Command);

/// <summary>
/// A side index (B1 spec 5.7): the strip, 28 px wide, at the left or right window edge that holds one rotated <see cref="SideTab"/> per pane of
/// that side, 2 px apart, the first 6 px below the top. A tab runs its command, which opens the pane or, for the current tab, closes it again;
/// <see cref="RefreshStates"/> asks the commands again. The index is one tab stop (Tab enters on the current tab, else the first, and leaves
/// again; Up, Down, Home and End move between the enabled tabs, Enter and Space run the focused one). For assistive technology it is a tab list
/// named after its side. It is a stop of the F6 ring while it has tabs; with none (pseudo-class <c>:empty</c>) it takes no room.
/// </summary>
public sealed class SideIndex : TemplatedControl, IPaneStop
{
    /// <summary>The side of the window the index stands at.</summary>
    public static readonly StyledProperty<PaneSide> SideProperty =
        AvaloniaProperty.Register<SideIndex, PaneSide>(nameof(Side));

    private StackPanel? _panel;

    static SideIndex()
    {
        SideProperty.Changed.AddClassHandler<SideIndex>((index, _) => index.Rebuild());
    }

    /// <summary>Creates an index with no tabs.</summary>
    public SideIndex() => PseudoClasses.Set(":empty", true);

    /// <summary>Raised after a tab's command ran (its <see cref="CommandDefinition.Run"/> has been called).</summary>
    public event Action<CommandDefinition>? CommandInvoked;

    /// <summary>The side of the window the index stands at.</summary>
    public PaneSide Side
    {
        get => GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    /// <summary>The tabs, top to bottom. Setting the list builds the tabs again.</summary>
    public IReadOnlyList<SideTabDefinition> Tabs
    {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
            Rebuild();
            PseudoClasses.Set(":empty", value.Count == 0);
        }
    } = [];

    /// <inheritdoc />
    string IPaneItem.Name => Side == PaneSide.Left ? ShellStrings.SideIndexLeft : ShellStrings.SideIndexRight;

    /// <inheritdoc />
    bool IPaneItem.IsAvailable => Tabs.Count > 0 && PaneFocus.IsOnScreen(this);

    /// <inheritdoc />
    public bool IsPaneFocused { get; set; }

    /// <summary>Asks every command again whether it is enabled and on, and updates the tabs.</summary>
    public void RefreshStates()
    {
        foreach (var tab in CurrentTabs())
        {
            tab.RefreshState();
        }

        MarkEntryTab();
    }

    /// <summary>Moves the keyboard focus to the current tab, else to the first enabled one. False when there is none.</summary>
    public bool FocusFirst() => FocusFirst(NavigationMethod.Tab);

    internal bool FocusFirst(NavigationMethod method)
    {
        var tabs = CurrentTabs().Where(t => t.IsEnabled && t.IsVisible).ToList();
        var target = tabs.FirstOrDefault(t => t.IsCurrent) ?? tabs.FirstOrDefault();
        return target?.Focus(method) ?? false;
    }

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _panel = e.NameScope.Find<StackPanel>("PART_Tabs");
        Rebuild();
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Source is not Visual source)
        {
            return;
        }

        var tabs = CurrentTabs().Where(t => t.IsEnabled && t.IsVisible).ToList();
        if (tabs.Count == 0)
        {
            return;
        }

        var at = tabs.FindIndex(t => ReferenceEquals(t, source) || t.IsVisualAncestorOf(source));
        var target = e.Key switch
        {
            Key.Down => at < 0 ? 0 : Math.Min(at + 1, tabs.Count - 1),
            Key.Up => at < 0 ? tabs.Count - 1 : Math.Max(at - 1, 0),
            Key.Home => 0,
            Key.End => tabs.Count - 1,
            _ => -1,
        };
        if (target >= 0)
        {
            tabs[target].Focus(NavigationMethod.Directional);
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new SideIndexAutomationPeer(this);

    private IEnumerable<SideTab> CurrentTabs() => _panel is null ? [] : _panel.Children.OfType<SideTab>();

    private void Rebuild()
    {
        if (_panel is null)
        {
            return;
        }

        _panel.Children.Clear();
        var left = Side == PaneSide.Left;
        foreach (var definition in Tabs)
        {
            var tab = new SideTab(definition, Side)
            {
                // The tab reaches one pixel over the edge the pane stands at, so the pane's edge does not run under a current tab.
                HorizontalAlignment = left ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = left ? new Thickness(0, 0, -1, 0) : new Thickness(-1, 0, 0, 0),
            };
            tab.Click += (_, _) => Invoke(definition.Command);
            _panel.Children.Add(tab);
        }

        MarkEntryTab();
    }

    // The index is one tab stop that Tab enters on the current tab; with no current tab the container takes its first one.
    private void MarkEntryTab()
    {
        if (_panel is not null)
        {
            KeyboardNavigation.SetTabOnceActiveElement(_panel, CurrentTabs().FirstOrDefault(t => t.IsCurrent && t.IsEnabled));
        }
    }

    private void Invoke(CommandDefinition command)
    {
        if (!command.IsEnabled)
        {
            return;
        }

        command.Run?.Invoke();
        CommandInvoked?.Invoke(command);
    }

    /// <summary>The index as an automation tab list named after its side.</summary>
    private sealed class SideIndexAutomationPeer(SideIndex owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;

        protected override string? GetNameCore() => ((IPaneItem)owner).Name;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}
