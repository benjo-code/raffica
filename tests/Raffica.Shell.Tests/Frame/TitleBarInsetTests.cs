using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class TitleBarInsetTests
{
    [AvaloniaFact]
    public void FullScreenOnMacRemovesTheInset() =>
        Assert.Equal(0, TitleBar.EffectiveInset(80, WindowState.FullScreen, true));

    [AvaloniaFact]
    public void NormalOnMacKeepsIt()
    {
        Assert.Equal(80, TitleBar.EffectiveInset(80, WindowState.Normal, true));
        Assert.Equal(80, TitleBar.EffectiveInset(80, WindowState.Maximized, true));
    }

    [AvaloniaFact]
    public void FullScreenElsewhereChangesNothing()
    {
        Assert.Equal(0, TitleBar.EffectiveInset(0, WindowState.FullScreen, false));
        Assert.Equal(80, TitleBar.EffectiveInset(80, WindowState.FullScreen, false));
    }

    [AvaloniaFact]
    public void PositionsFollowTheInset()
    {
        foreach (var quickAccess in new[] { true, false })
        {
            // As on macOS: the system's window buttons on the left, none of ours on the right.
            var bar = new TitleBar { VerticalAlignment = VerticalAlignment.Top, LeadingInset = 80, ShowCaptionButtons = false, ShowQuickAccess = quickAccess, IsMacOs = true };
            TitleBarPlaces.Fill(bar, ["Annual report.docx", "Minutes.docx", "Letter.docx"]);
            var window = ControlHarness.Show(bar, ThemeMode.Light);
            window.Width = 1200;
            ControlHarness.Settle(window);

            // The 80 px inset adds 80 to every part.
            TitleBarPlaces.AssertAt(bar, 80, quickAccess);

            // Full screen on macOS hides the system buttons and the inset goes; back from full screen it comes again.
            window.WindowState = WindowState.FullScreen;
            ControlHarness.Settle(window);
            TitleBarPlaces.AssertAt(bar, 0, quickAccess);

            window.WindowState = WindowState.Normal;
            ControlHarness.Settle(window);
            TitleBarPlaces.AssertAt(bar, 80, quickAccess);

            // Elsewhere full screen keeps the inset the app asked for.
            bar.IsMacOs = false;
            window.WindowState = WindowState.FullScreen;
            ControlHarness.Settle(window);
            TitleBarPlaces.AssertAt(bar, 80, quickAccess);
            window.Close();
        }
    }
}
