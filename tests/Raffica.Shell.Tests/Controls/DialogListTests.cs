using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Controls;

/// <summary>Lists in a dialog: the keys of an open drop-down list are the list's own (the list sits in a popup, outside the visual tree of the card), and Tab stops once at a list, not at each of its entries.</summary>
public sealed class DialogListTests
{
    private sealed record Fixture(Window Window, DialogHost Host, Dialog Dialog, TextBox First, SelectBox Select, ListBox List, Button Ok, List<string> Cancels);

    private static Fixture Create()
    {
        var first = new TextBox();
        var select = new SelectBox { ItemsSource = new[] { "Alpha", "Beta", "Gamma" }, SelectedIndex = 0, Width = 200 };
        var list = new ListBox { ItemsSource = new[] { "One", "Two", "Three", "Four" }, SelectedIndex = 1, Height = 160, Width = 200 };
        var ok = new Button { Content = "OK", IsDefault = true };
        var dialog = new Dialog
        {
            Title = "Lists",
            Content = new StackPanel { Spacing = 8, Children = { first, select, list } },
            Footer = new StackPanel { Orientation = Orientation.Horizontal, Children = { ok } },
        };
        var cancels = new List<string>();
        dialog.CancelRequested += (_, _) => cancels.Add("cancel");
        var host = new DialogHost { Content = new Button { Content = "Behind" } };
        var window = ControlHarness.Show(host, ThemeMode.Light);
        window.Width = 800;
        window.Height = 700;
        ControlHarness.Settle(window);
        host.Show(dialog);
        ControlHarness.Settle(window);
        return new Fixture(window, host, dialog, first, select, list, ok, cancels);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        ControlHarness.Settle(window);
    }

    private static Control? Focused(Window window) => window.FocusManager!.GetFocusedElement() as Control;

    private static void OpenList(Fixture f)
    {
        f.Select.Focus(NavigationMethod.Tab);
        ControlHarness.Settle(f.Window);
        Press(f.Window, PhysicalKey.Enter);
        Assert.True(f.Select.IsDropDownOpen, "Enter opens the list");
        Assert.IsType<ComboBoxItem>(Focused(f.Window));
    }

    [AvaloniaFact]
    public void ArrowsAndEnterInAnOpenDropDownListChooseTheEntry()
    {
        var f = Create();
        var answered = 0;
        f.Ok.Click += (_, _) => answered++;
        OpenList(f);

        Press(f.Window, PhysicalKey.ArrowDown);
        Press(f.Window, PhysicalKey.ArrowDown);
        Assert.True(f.Select.IsDropDownOpen);
        Press(f.Window, PhysicalKey.Enter);

        Assert.False(f.Select.IsDropDownOpen);
        Assert.Equal(2, f.Select.SelectedIndex);
        Assert.True(f.Select.IsKeyboardFocusWithin, "the focus stays at the drop-down list");
        Assert.Equal(0, answered);
        Assert.Empty(f.Cancels);
    }

    [AvaloniaFact]
    public void EscClosesTheOpenListAndLeavesTheDialogAlone()
    {
        var f = Create();
        OpenList(f);

        Press(f.Window, PhysicalKey.Escape);

        Assert.False(f.Select.IsDropDownOpen);
        Assert.Empty(f.Cancels);
        Assert.True(f.Host.IsOpen);

        // The next Esc is the card's.
        Press(f.Window, PhysicalKey.Escape);
        Assert.Single(f.Cancels);
    }

    [AvaloniaFact]
    public void TabFromAnOpenListClosesItAndGoesOnFromTheDropDown()
    {
        var f = Create();
        OpenList(f);

        Press(f.Window, PhysicalKey.Tab);

        Assert.False(f.Select.IsDropDownOpen);
        Assert.Same(f.List.ContainerFromIndex(1), Focused(f.Window));
    }

    [AvaloniaFact]
    public void TabStopsOnceAtAListAtItsSelectedEntry()
    {
        var f = Create();
        f.Select.Focus(NavigationMethod.Tab);
        ControlHarness.Settle(f.Window);

        Press(f.Window, PhysicalKey.Tab);
        Assert.Same(f.List.ContainerFromIndex(1), Focused(f.Window));
        Press(f.Window, PhysicalKey.Tab);
        Assert.Same(f.Ok, Focused(f.Window));
        Press(f.Window, PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(f.List.ContainerFromIndex(1), Focused(f.Window));
    }

    [AvaloniaFact]
    public void TheArrowsMoveInTheListAndTabLeavesItFromAnyEntry()
    {
        var f = Create();
        f.List.ContainerFromIndex(1)!.Focus(NavigationMethod.Tab);
        ControlHarness.Settle(f.Window);

        Press(f.Window, PhysicalKey.ArrowDown);
        Assert.Equal(2, f.List.SelectedIndex);
        Assert.Same(f.List.ContainerFromIndex(2), Focused(f.Window));

        Press(f.Window, PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(f.Select, Focused(f.Window));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnterOnACheckBoxPressesTheDefaultButtonAndLeavesTheTick(bool radio)
    {
        ToggleButton tick = radio ? new RadioButton { Content = "Pick", IsChecked = true } : new CheckBox { Content = "Tick", IsChecked = true };
        var clicks = 0;
        var ok = new Button { Content = "OK", IsDefault = true };
        ok.Click += (_, _) => clicks++;
        var dialog = new Dialog { Title = "Tick", Content = tick, Footer = new StackPanel { Orientation = Orientation.Horizontal, Children = { ok } } };
        var host = new DialogHost { Content = new Button { Content = "Behind" } };
        var window = ControlHarness.Show(host, ThemeMode.Light);
        host.Show(dialog);
        ControlHarness.Settle(window);
        Assert.Same(tick, Focused(window));

        Press(window, PhysicalKey.Enter);

        Assert.Equal(1, clicks);
        Assert.True(tick.IsChecked);
    }

    [AvaloniaFact]
    public void EnterOnASegmentedChoicePressesTheDefaultButtonAndKeepsTheChoice()
    {
        // A segmented choice is a row of radio buttons drawn as a list: the list would take Enter for itself, and the card stayed open
        // (found on the print card of Write on a Mac, milestone 4.7).
        var choice = new SegmentedControl { ItemsSource = new[] { "All", "Current", "Range" }, SelectedIndex = 2 };
        var clicks = 0;
        var ok = new Button { Content = "OK", IsDefault = true };
        ok.Click += (_, _) => clicks++;
        var dialog = new Dialog { Title = "Choice", Content = choice, Footer = new StackPanel { Orientation = Orientation.Horizontal, Children = { ok } } };
        var host = new DialogHost { Content = new Button { Content = "Behind" } };
        var window = ControlHarness.Show(host, ThemeMode.Light);
        host.Show(dialog);
        ControlHarness.Settle(window);
        Press(window, PhysicalKey.Home);
        Assert.Equal(0, choice.SelectedIndex);
        Assert.IsType<SegmentedControlItem>(Focused(window));

        Press(window, PhysicalKey.Enter);

        Assert.Equal(1, clicks);
        Assert.Equal(0, choice.SelectedIndex);
    }

    [AvaloniaFact]
    public void SpaceStillTogglesACheckBoxAndADisabledDefaultButtonIsNotPressed()
    {
        var tick = new CheckBox { Content = "Tick", IsChecked = false };
        var clicks = 0;
        var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = false };
        ok.Click += (_, _) => clicks++;
        var dialog = new Dialog { Title = "Tick", Content = tick, Footer = new StackPanel { Orientation = Orientation.Horizontal, Children = { ok } } };
        var host = new DialogHost { Content = new Button { Content = "Behind" } };
        var window = ControlHarness.Show(host, ThemeMode.Light);
        host.Show(dialog);
        ControlHarness.Settle(window);

        Press(window, PhysicalKey.Space);
        Assert.True(tick.IsChecked);
        Press(window, PhysicalKey.Enter);

        Assert.Equal(0, clicks);
        Assert.True(tick.IsChecked);
    }

    [AvaloniaFact]
    public void AListWithoutASelectionIsReachedAtItsFirstEntry()
    {
        var f = Create();
        f.List.SelectedIndex = -1;
        f.Select.Focus(NavigationMethod.Tab);
        ControlHarness.Settle(f.Window);

        Press(f.Window, PhysicalKey.Tab);

        Assert.Same(f.List.ContainerFromIndex(0), Focused(f.Window));
    }
}
