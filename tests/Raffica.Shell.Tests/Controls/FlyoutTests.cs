using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Shell;
using Xunit;

namespace Raffica.Shell.Tests.Controls;

/// <summary>A flyout with content of its own has the sheet of a menu.</summary>
public sealed class FlyoutTests
{
    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void AFlyoutIsASheet(ThemeMode mode)
    {
        var owner = new Button { Content = "Open" };
        var window = ControlHarness.Show(owner, mode);
        var content = new TextBlock { Text = "Counts" };
        var flyout = new Flyout { Content = content };

        flyout.ShowAt(owner);
        ControlHarness.Settle(window);

        var presenter = Assert.IsType<FlyoutPresenter>(content.FindAncestorOfType<FlyoutPresenter>());
        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", presenter.Background, "flyout fill");
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", presenter.BorderBrush, "flyout edge");
        Assert.Equal(new Thickness(1), presenter.BorderThickness);
        Assert.Equal(new CornerRadius(3), presenter.CornerRadius);
        Assert.Equal(new Thickness(12), presenter.Padding);
        flyout.Hide();
        window.Close();
    }
}
