using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Raffica.Gallery;
using Xunit;

namespace Raffica.Shell.Tests.Controls;

/// <summary>The rows of a pane (milestone 1.3.3): <c>ListBox.pane-rows</c> gives flush rows of 28 with a hover and a selected look and no edge.</summary>
public sealed class PaneRowsTests
{
    private static (Window Window, ListBox List, ListBoxItem[] Items) Show(ThemeMode mode)
    {
        var list = new ListBox
        {
            Width = 232,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            ItemsSource = new[] { "Introduction", "Method", "Results" },
        };
        list.Classes.Add("pane-rows");
        var window = ControlHarness.Show(list, mode);
        ControlHarness.Settle(window);
        var items = list.GetRealizedContainers().OfType<ListBoxItem>().ToArray();
        return (window, list, items);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void RowsAre28HighAndFlush(ThemeMode mode)
    {
        var (_, list, items) = Show(mode);

        Assert.Equal(3, items.Length);
        Assert.All(items, item => Assert.Equal(28, item.Bounds.Height, 0.01));
        Assert.All(items, item => Assert.Equal(232, item.Bounds.Width, 0.01));
        Assert.Equal(new Thickness(0), list.BorderThickness);
        Assert.Equal(new Thickness(0), list.Padding);
        Assert.Equal(28, items[1].Bounds.Y - items[0].Bounds.Y, 0.01);
    }

    [AvaloniaFact]
    public void CardsAreAsHighAsTheirContentAndFlush()
    {
        var list = new ListBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { new Border { Height = 70 }, new Border { Height = 44 } } };
        list.Classes.Add("pane-rows");
        list.Classes.Add("cards");
        var window = ControlHarness.Show(list, ThemeMode.Light);
        ControlHarness.Settle(window);
        var items = list.GetRealizedContainers().OfType<ListBoxItem>().ToArray();

        Assert.Equal([70.0, 44.0], items.Select(i => i.Bounds.Height));
        Assert.All(items, i => Assert.Equal(300, ((Border)i.Content!).Bounds.Width, 0.01));

        // They keep the looks of the rows.
        list.SelectedIndex = 1;
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.Tint", ControlHarness.Presenter(items[1]).Background);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void AHoveredRowTakesTheHoverToken(ThemeMode mode)
    {
        var (window, _, items) = Show(mode);
        var presenter = ControlHarness.Presenter(items[1]);
        Assert.Equal(Avalonia.Media.Colors.Transparent, ControlHarness.ColorOf(presenter.Background));
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", presenter.Foreground);

        StateMatrix.Force(items[1], ":pointerover");
        ControlHarness.Settle(window);

        ControlHarness.AssertToken("Raffica.Brush.State.Hover", presenter.Background);
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", presenter.Foreground);
        Assert.Equal(new Thickness(0), presenter.BorderThickness);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void ASelectedRowIsTheTintWithTheInkTextAndNoEdge(ThemeMode mode)
    {
        var (window, list, items) = Show(mode);
        list.SelectedIndex = 1;
        ControlHarness.Settle(window);
        var presenter = ControlHarness.Presenter(items[1]);

        ControlHarness.AssertToken("Raffica.Brush.Tint", presenter.Background);
        ControlHarness.AssertToken("Raffica.Brush.Ink", presenter.Foreground);

        // Under the pointer and with the keyboard focus the selected row keeps its look, and none of the states draws an edge.
        StateMatrix.Force(items[1], ":pointerover", ":focus");
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.Tint", presenter.Background);
        ControlHarness.AssertToken("Raffica.Brush.Ink", presenter.Foreground);
        foreach (var item in items)
        {
            var other = ControlHarness.Presenter(item);
            Assert.Equal(new Thickness(0), other.BorderThickness);
            Assert.Equal(new CornerRadius(0), other.CornerRadius);
        }
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void ADisabledRowReadsInTheDisabledTextColour(ThemeMode mode)
    {
        var (window, list, items) = Show(mode);
        items[0].IsEnabled = false;
        list.SelectedIndex = 1;
        items[1].IsEnabled = false;
        ControlHarness.Settle(window);

        ControlHarness.AssertToken("Raffica.Brush.Text.Disabled", ControlHarness.Presenter(items[0]).Foreground);
        ControlHarness.AssertToken("Raffica.Brush.Text.Disabled", ControlHarness.Presenter(items[1]).Foreground, "selected and disabled");
        StateMatrix.Force(items[0], ":pointerover");
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.Text.Disabled", ControlHarness.Presenter(items[0]).Foreground, "under the pointer");
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", ControlHarness.Presenter(items[2]).Foreground, "an enabled row");
    }
}
