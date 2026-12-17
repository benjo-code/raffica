using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The parts of a pane's footer and the rule that a control that is off says why.</summary>
public sealed class PaneFooterTests
{
    [AvaloniaFact]
    public void AReasonDisablesTheControlAndShowsItOnTheMouseAndToAssistiveTechnology()
    {
        var button = new Button();
        DisabledReason.Apply(button, "Select a row first.");

        Assert.False(button.IsEnabled);
        Assert.Equal("Select a row first.", ToolTip.GetTip(button));
        Assert.True(ToolTip.GetShowOnDisabled(button));
        Assert.Equal("Select a row first.", AutomationProperties.GetHelpText(button));
    }

    [AvaloniaFact]
    public void NoReasonEnablesTheControlAndClearsTheTipAndTheHelp()
    {
        var button = new Button();
        DisabledReason.Apply(button, "Why not.");
        DisabledReason.Apply(button, null);

        Assert.True(button.IsEnabled);
        Assert.Null(ToolTip.GetTip(button));
        Assert.True(ToolTip.GetShowOnDisabled(button));
        Assert.Equal(string.Empty, AutomationProperties.GetHelpText(button));
    }

    [AvaloniaFact]
    public void ADisabledControlWithoutAReasonStaysDisabled()
    {
        var button = new Button();
        DisabledReason.Apply(button, false, null);

        Assert.False(button.IsEnabled);
        Assert.Null(ToolTip.GetTip(button));
        Assert.Equal(string.Empty, AutomationProperties.GetHelpText(button));

        DisabledReason.Apply(button, true, null);
        Assert.True(button.IsEnabled);
    }

    [AvaloniaFact]
    public void AButtonOfACommandFollowsItsStateAndSaysWhyItIsOff()
    {
        var on = false;
        var command = new CommandDefinition("pages.delete", "Delete pages", "Raffica.Icon.Save", "1", () => { }, EnabledWhen: () => on, DisabledReason: () => "One page must stay.");
        var button = PaneFooter.IconButton("Save", command.Name, () => { });

        DisabledReason.ApplyToIcon(button, command);
        Assert.False(button.IsEnabled);
        Assert.Equal("One page must stay.", ToolTip.GetTip(button));
        Assert.True(ToolTip.GetShowOnDisabled(button));
        Assert.Equal("One page must stay.", AutomationProperties.GetHelpText(button));
        Assert.Equal("Delete pages", AutomationProperties.GetName(button));

        on = true;
        DisabledReason.ApplyToIcon(button, command);
        Assert.True(button.IsEnabled);
        Assert.Equal("Delete pages", ToolTip.GetTip(button));
        Assert.Equal(string.Empty, AutomationProperties.GetHelpText(button));

        // A command that is off without a reason stays off and keeps its name.
        DisabledReason.ApplyToIcon(button, command with { EnabledWhen = () => false, DisabledReason = null });
        Assert.False(button.IsEnabled);
        Assert.Equal("Delete pages", ToolTip.GetTip(button));
    }

    [AvaloniaFact]
    public void TheRowOfAFooterHoldsTheLabelAndTheButtons()
    {
        var ran = 0;
        var icon = PaneFooter.IconButton("Save", "Save it", () => ran++);
        var text = PaneFooter.TextButton("Save", "Apply", () => ran++);
        var row = PaneFooter.Row(PaneFooter.Label("Page"), PaneFooter.Group(icon, text));
        var window = ControlHarness.Show(row, ThemeMode.Light);

        Assert.Equal(26, icon.Bounds.Width);
        Assert.Contains("quiet", icon.Classes);
        Assert.Contains("quiet", text.Classes);
        Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Page" && t.Classes.Contains("index-small"));
        icon.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        text.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(2, ran);
        window.Close();
    }
}
