using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Raffica.Gallery;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The quick-access buttons of the title bar (B1 spec 5, item 1): Save, Undo and Redo, icon only, in the order the app gives.</summary>
public sealed class QuickAccessBarTests
{
    private sealed class State
    {
        public bool CanUndo { get; set; } = true;

        public List<string> Ran { get; } = [];
    }

    private static IReadOnlyList<CommandDefinition> Commands(State state) =>
    [
        new("file.save", "Save", "Raffica.Icon.Save", "1", () => state.Ran.Add("save"), Shortcut: "Ctrl+S", Description: "Save the document."),
        new("edit.undo", "Undo", "Raffica.Icon.Undo", "2", () => state.Ran.Add("undo"), Shortcut: "Ctrl+Z", EnabledWhen: () => state.CanUndo, DisabledReason: () => "There is nothing to undo."),
        new("edit.redo", "Redo", "Raffica.Icon.Redo", "3", () => state.Ran.Add("redo"), Shortcut: "Ctrl+Y"),
    ];

    private static (Window Window, QuickAccessBar Bar, State State, List<CommandDefinition> Invoked) Show(ThemeMode mode = ThemeMode.Light, bool canUndo = true)
    {
        var state = new State { CanUndo = canUndo };
        var bar = new QuickAccessBar { Commands = Commands(state), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var invoked = new List<CommandDefinition>();
        bar.CommandInvoked += invoked.Add;
        var window = ControlHarness.Show(bar, mode);
        ControlHarness.Settle(window);
        return (window, bar, state, invoked);
    }

    private static Button Quick(QuickAccessBar bar, int index) => ControlHarness.Part<Button>(bar, "PART_Quick" + index);

    [AvaloniaFact]
    public void TheButtonsStandInTheOrderGivenAndShowOnlyTheirIcon()
    {
        var (_, bar, _, _) = Show();

        var buttons = bar.Children.OfType<Button>().ToList();
        Assert.Equal(["PART_Quick0", "PART_Quick1", "PART_Quick2"], buttons.Select(b => b.Name));
        Assert.Equal(["Save", "Undo", "Redo"], buttons.Select(AutomationProperties.GetName));
        for (var i = 0; i < 3; i++)
        {
            var button = buttons[i];
            Assert.Equal(28, button.Bounds.Width, 0.01);
            Assert.Equal(28, button.Bounds.Height, 0.01);
            Assert.IsType<StrokeIcon>(button.Content);
            Assert.DoesNotContain(ControlHarness.Descendants(button).OfType<TextBlock>(), t => !string.IsNullOrEmpty(t.Text));
            Assert.Equal(WindowDecorationsElementRole.User, WindowDecorationProperties.GetElementRole(button));
        }

        // 1 px apart.
        Assert.Equal(29, buttons[1].Bounds.X - buttons[0].Bounds.X, 0.01);
        Assert.Equal(29, buttons[2].Bounds.X - buttons[1].Bounds.X, 0.01);
    }

    [AvaloniaFact]
    public void TheTooltipNamesTheCommandAndItsShortcut()
    {
        var (_, bar, _, _) = Show();

        var tip = Assert.IsType<TooltipContent>(ToolTip.GetTip(Quick(bar, 0)));
        Assert.Equal("Save", tip.Title);
        Assert.Equal("Ctrl+S", tip.Shortcut);
        Assert.Null(tip.Description);
        Assert.True(ToolTip.GetShowOnDisabled(Quick(bar, 0)));
    }

    [AvaloniaFact]
    public void ADisabledCommandIsDisabledAndItsTooltipGivesTheReason()
    {
        var (_, bar, _, _) = Show(canUndo: false);

        var undo = Quick(bar, 1);
        Assert.False(undo.IsEnabled);
        var tip = Assert.IsType<TooltipContent>(ToolTip.GetTip(undo));
        Assert.Equal("Undo", tip.Title);
        Assert.Equal("There is nothing to undo.", tip.Description);
        Assert.True(Quick(bar, 0).IsEnabled);
    }

    [AvaloniaFact]
    public void AClickRunsTheCommandAndRaisesCommandInvoked()
    {
        var (window, bar, state, invoked) = Show();

        Quick(bar, 2).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        ControlHarness.Settle(window);

        Assert.Equal(["redo"], state.Ran);
        Assert.Equal(["edit.redo"], invoked.Select(c => c.Id));
    }

    [AvaloniaFact]
    public void RefreshStatesFollowsEnabledWhen()
    {
        var (window, bar, state, invoked) = Show();
        var undo = Quick(bar, 1);
        Assert.True(undo.IsEnabled);

        state.CanUndo = false;
        bar.RefreshStates();
        ControlHarness.Settle(window);
        Assert.False(undo.IsEnabled);
        Assert.Equal("There is nothing to undo.", Assert.IsType<TooltipContent>(ToolTip.GetTip(undo)).Description);

        // A click that arrives anyway runs nothing while the command is disabled.
        undo.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(state.Ran);
        Assert.Empty(invoked);

        state.CanUndo = true;
        bar.RefreshStates();
        ControlHarness.Settle(window);
        Assert.True(undo.IsEnabled);
        Assert.Null(Assert.IsType<TooltipContent>(ToolTip.GetTip(undo)).Description);
    }

    [AvaloniaFact]
    public void NewCommandsReplaceTheButtons()
    {
        var (window, bar, state, _) = Show();

        bar.Commands = Commands(state).Take(2).ToList();
        ControlHarness.Settle(window);

        Assert.Equal(["PART_Quick0", "PART_Quick1"], bar.Children.OfType<Button>().Select(b => b.Name));
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheHoverFillIsTheBoardHover(ThemeMode mode)
    {
        var (window, bar, _, _) = Show(mode);
        var save = Quick(bar, 0);
        Assert.Equal(Avalonia.Media.Colors.Transparent, ControlHarness.ColorOf(ControlHarness.Presenter(save).Background));

        StateMatrix.Force(save, ":pointerover");
        ControlHarness.Settle(window);

        ControlHarness.AssertToken("Raffica.Brush.Surface.DeskHover", ControlHarness.Presenter(save).Background, "hover");
    }
}
