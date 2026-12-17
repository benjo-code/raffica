using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>One item of the status bar: a flat button with a figure text, an icon or both.</summary>
public sealed class StatusItemTests
{
    private static Window Show(StatusItem item, ThemeMode mode = ThemeMode.Light)
    {
        item.HorizontalAlignment = HorizontalAlignment.Center;
        return ControlHarness.Show(item, mode);
    }

    private static TextBlock TextOf(StatusItem item) => ControlHarness.Descendants(item).OfType<TextBlock>().Single();

    private static Point CentreOf(Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static CommandDefinition Command(Action? run = null, Func<bool>? enabled = null, Func<bool>? on = null) =>
        new("view.outline", "Outline", "Raffica.Icon.Save", "8", run, EnabledWhen: enabled, DisabledReason: () => "No document is open.", CheckedWhen: on);

    [AvaloniaFact]
    public void AnItemHasTheSizesOfTheBoard()
    {
        var item = new StatusItem { Text = "Page 1 of 12", IconKey = "Raffica.Icon.TriangleAlert" };
        Show(item);

        Assert.Equal(25, item.Bounds.Height, 0.01);
        var icon = ControlHarness.Descendants(item).OfType<StrokeIcon>().Single();
        var text = TextOf(item);
        Assert.NotNull(icon.Data);
        Assert.Equal(new Size(14, 14), icon.Bounds.Size);
        Assert.Contains("index-figure", text.Classes);
        Assert.Equal(13.5, text.FontSize);
        Assert.Equal(FontWeight.Medium, text.FontWeight);

        // 9 px, the icon, 5 px, the text, 9 px.
        var iconX = icon.TranslatePoint(default, item)!.Value.X;
        var textX = text.TranslatePoint(default, item)!.Value.X;
        Assert.Equal(9, iconX, 0.01);
        Assert.Equal(iconX + 14 + 5, textX, 0.01);
        Assert.Equal(item.Bounds.Width - 9, textX + text.Bounds.Width, 0.5);
    }

    [AvaloniaFact]
    public void TheMinimumWidthIsThatOfTheFigure()
    {
        var item = new StatusItem { Text = "1", FigureMinWidth = 80 };
        var window = Show(item);
        Assert.Equal(80 + 18, item.Bounds.Width, 0.01);

        item.Text = "999 words";
        ControlHarness.Settle(window);
        Assert.Equal(80 + 18, item.Bounds.Width, 0.01);

        item.FigureMinWidth = 0;
        item.Text = "1";
        ControlHarness.Settle(window);
        Assert.True(item.Bounds.Width < 40, $"{item.Bounds.Width}");
    }

    [AvaloniaFact]
    public void TheHelpTextIsTheReasonWhileTheItemIsOff()
    {
        var enabled = true;
        var item = new StatusItem { Text = "German", Command = Command(enabled: () => enabled) };
        ToolTip.SetTip(item, "Proofing language");
        Show(item);
        Assert.Equal("Proofing language", AutomationProperties.GetHelpText(item));

        enabled = false;
        item.RefreshState();
        Assert.Equal("No document is open.", AutomationProperties.GetHelpText(item));

        // A tooltip the app sets meanwhile waits for the item to be on again.
        ToolTip.SetTip(item, "No dictionary for French");
        Assert.Equal("No document is open.", AutomationProperties.GetHelpText(item));
        enabled = true;
        item.RefreshState();
        Assert.Equal("No dictionary for French", AutomationProperties.GetHelpText(item));
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheColoursFollowTheState(ThemeMode mode)
    {
        var on = false;
        var item = new StatusItem { Classes = { "switch" }, Text = "Outline", IconKey = "Raffica.Icon.Save", Command = Command(on: () => on) };
        var window = Show(item, mode);
        var icon = ControlHarness.Descendants(item).OfType<StrokeIcon>().Single();

        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(ControlHarness.Presenter(item).Background));
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", TextOf(item).Foreground);
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", icon.EffectiveStroke);

        window.MouseMove(CentreOf(window, item));
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.State.Hover", ControlHarness.Presenter(item).Background);
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", TextOf(item).Foreground);

        // On wins over the pointer.
        on = true;
        item.RefreshState();
        ControlHarness.Settle(window);
        Assert.True(item.IsOn);
        ControlHarness.AssertToken("Raffica.Brush.Tint", ControlHarness.Presenter(item).Background);
        ControlHarness.AssertToken("Raffica.Brush.Ink", TextOf(item).Foreground);
        ControlHarness.AssertToken("Raffica.Brush.Ink", icon.EffectiveStroke);

        on = false;
        item.RefreshState();
        window.MouseMove(new Point(1, 1));
        ControlHarness.Settle(window);
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(ControlHarness.Presenter(item).Background));
    }

    [AvaloniaFact]
    public void ASwitchButtonIsTwentySixByTwentyAndNamedByItsCommand()
    {
        var on = true;
        var item = new StatusItem { Classes = { "switch" }, IconKey = "Raffica.Icon.Save", Command = Command(() => on = !on, on: () => on) };
        Show(item);

        Assert.Equal(new Size(26, 20), item.Bounds.Size);
        var peer = ControlAutomationPeer.CreatePeerForElement(item);
        Assert.Equal("Outline", peer.GetName());
        Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
        var toggle = Assert.IsAssignableFrom<IToggleProvider>(peer);
        Assert.Equal(ToggleState.On, toggle.ToggleState);

        // Assistive technology runs the command as a click does.
        toggle.Toggle();
        item.RefreshState();
        Assert.False(on);
        Assert.Equal(ToggleState.Off, toggle.ToggleState);

        // It has no text on show, so its tooltip names it.
        Assert.Equal("Outline", Assert.IsType<TooltipContent>(ToolTip.GetTip(item)).Title);
    }

    [AvaloniaFact]
    public void OnlyASwitchItemShowsTheOnState()
    {
        // The page item opens a pane: the pane shows that it is open, the information stays plain.
        var on = true;
        var command = Command(on: () => on);
        var item = new StatusItem { Text = "Page 1 of 12", IconKey = "Raffica.Icon.Save", Command = command };
        var window = Show(item);
        Assert.True(command.IsChecked);
        Assert.False(item.IsOn);
        Assert.DoesNotContain("checked", item.Classes);
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(ControlHarness.Presenter(item).Background));
        Assert.IsNotAssignableFrom<IToggleProvider>(ControlAutomationPeer.CreatePeerForElement(item));

        // The class counts whenever the app sets it.
        var button = new StatusItem { IconKey = "Raffica.Icon.Save", Command = command };
        button.Classes.Add("switch");
        Assert.True(button.IsOn);
        Assert.IsAssignableFrom<IToggleProvider>(ControlAutomationPeer.CreatePeerForElement(button));
        button.Classes.Remove("switch");
        Assert.False(button.IsOn);

        on = false;
        item.RefreshState();
        ControlHarness.Settle(window);
        Assert.False(item.IsOn);
    }

    [AvaloniaFact]
    public void TheAutomationNameIsTheText()
    {
        var item = new StatusItem { Text = "Page 1 of 12", Command = Command() };
        Show(item);
        var peer = ControlAutomationPeer.CreatePeerForElement(item);
        Assert.Equal("Page 1 of 12", peer.GetName());
        Assert.IsNotAssignableFrom<IToggleProvider>(peer);

        item.Text = "Page 2 of 12";
        Assert.Equal("Page 2 of 12", peer.GetName());

        item.Text = null;
        Assert.Equal("Outline", peer.GetName());

        // A name the app sets stays.
        AutomationProperties.SetName(item, "Words: 12");
        item.Text = "12 words";
        Assert.Equal("Words: 12", peer.GetName());
    }

    [AvaloniaFact]
    public void AnItemWithoutATextOrACommandIsNamedByItsTooltip()
    {
        var item = new StatusItem();
        ToolTip.SetTip(item, "Word count");
        Show(item);
        var peer = ControlAutomationPeer.CreatePeerForElement(item);
        Assert.Equal("Word count", peer.GetName());

        item.Text = "12 words";
        Assert.Equal("12 words", peer.GetName());

        // The text names it whatever the tooltip says.
        ToolTip.SetTip(item, "Count of the words");
        Assert.Equal("12 words", peer.GetName());

        item.Text = null;
        Assert.Equal("Count of the words", peer.GetName());

        // So does the command, which stands before the tooltip.
        item.Command = Command();
        Assert.Equal("Outline", peer.GetName());
    }

    [AvaloniaFact]
    public void AClickRunsTheCommand()
    {
        var ran = 0;
        var enabled = true;
        var item = new StatusItem { Text = "Page 1 of 12", Command = Command(() => ran++, () => enabled) };
        var window = Show(item);

        var centre = CentreOf(window, item);
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Assert.Equal(1, ran);

        item.Focus(NavigationMethod.Tab);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(2, ran);

        // The command is asked again before it runs.
        enabled = false;
        item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(2, ran);
    }

    [AvaloniaFact]
    public void ADisabledItemShowsTheReasonOfItsCommand()
    {
        var enabled = false;
        var item = new StatusItem { Text = "Page 1 of 12", Command = Command(enabled: () => enabled) };
        var window = Show(item);

        Assert.False(item.IsEnabled);
        ControlHarness.AssertToken("Raffica.Brush.Text.Disabled", TextOf(item).Foreground);
        Assert.True(ToolTip.GetShowOnDisabled(item));
        var tip = Assert.IsType<TooltipContent>(ToolTip.GetTip(item));
        Assert.Equal("Outline", tip.Title);
        Assert.Equal("No document is open.", tip.Description);

        enabled = true;
        item.RefreshState();
        ControlHarness.Settle(window);
        Assert.True(item.IsEnabled);
        Assert.Null(ToolTip.GetTip(item));

        // A tooltip of the app is not touched while the command is enabled, gives way to the reason and comes back, every time.
        ToolTip.SetTip(item, "No dictionary for French");
        item.RefreshState();
        Assert.Equal("No dictionary for French", ToolTip.GetTip(item));
        for (var cycle = 0; cycle < 2; cycle++)
        {
            enabled = false;
            item.RefreshState();
            Assert.Equal("No document is open.", Assert.IsType<TooltipContent>(ToolTip.GetTip(item)).Description);
            enabled = true;
            item.RefreshState();
            Assert.Equal("No dictionary for French", ToolTip.GetTip(item));
        }

        // The app changes its tooltip while the item is disabled: the reason stays until the item is enabled.
        enabled = false;
        item.RefreshState();
        ToolTip.SetTip(item, "No dictionary for Spanish");
        Assert.Equal("No document is open.", Assert.IsType<TooltipContent>(ToolTip.GetTip(item)).Description);
        enabled = true;
        item.RefreshState();
        Assert.Equal("No dictionary for Spanish", ToolTip.GetTip(item));

        // It takes the tooltip away meanwhile.
        enabled = false;
        item.RefreshState();
        ToolTip.SetTip(item, null);
        Assert.IsType<TooltipContent>(ToolTip.GetTip(item));
        enabled = true;
        item.RefreshState();
        Assert.Null(ToolTip.GetTip(item));
    }

    [AvaloniaTheory]
    [InlineData("French")]
    [InlineData(null)]
    public void ATooltipContentOfTheAppIsKeptAndNeverWrittenTo(string? text)
    {
        var enabled = true;
        var own = new TooltipContent { Title = "Language", Description = "No dictionary" };
        var item = new StatusItem { Text = text, IconKey = "Raffica.Icon.Save", Command = Command(enabled: () => enabled) };
        ToolTip.SetTip(item, own);
        Show(item);
        item.RefreshState();
        Assert.Same(own, ToolTip.GetTip(item));

        enabled = false;
        item.RefreshState();
        Assert.Equal("No document is open.", Assert.IsType<TooltipContent>(ToolTip.GetTip(item)).Description);
        Assert.Equal(("Language", "No dictionary"), (own.Title, own.Description));

        enabled = true;
        item.RefreshState();
        Assert.Same(own, ToolTip.GetTip(item));

        // Without a command the item is the app's again, with its tooltip.
        enabled = false;
        item.RefreshState();
        item.Command = null;
        Assert.True(item.IsEnabled);
        Assert.Same(own, ToolTip.GetTip(item));
    }

    [AvaloniaFact]
    public void TheFocusRingStaysInsideTheItem()
    {
        var item = new StatusItem { Text = "Page 1 of 12" };
        var window = Show(item);
        ControlHarness.KeyboardFocus(window, item);

        // The bar ends at the window edge, where a ring around the item would be cut off.
        var layer = AdornerLayer.GetAdornerLayer(item)!;
        var ring = Assert.Single(layer.Children.OfType<Border>());
        Assert.Equal(new Thickness(2), ring.BorderThickness);
        ControlHarness.AssertToken("Raffica.Brush.Focus.Ring", ring.BorderBrush);
        Assert.Equal(item.Bounds.Size, ring.Bounds.Size);
        Assert.Equal(item.TranslatePoint(default, layer), ring.TranslatePoint(default, layer));
    }
}
