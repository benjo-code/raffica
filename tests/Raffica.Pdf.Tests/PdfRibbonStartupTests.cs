using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Pdf.Tests;

/// <summary>
/// The start cost of the Home band (found in milestone 1.3.1: the full Home band is wider than the default 1280 px window, so every start built and laid out the full band, found it too wide
/// and built the compact band again; the page view was arranged only after that, about 15 to 20 ms later, and its first page missed a frame). The hint of the tab says it is wider than the
/// window, so the compact band is built at once, as in Write.
/// </summary>
public sealed class PdfRibbonStartupTests
{
    private static Panel GroupsOf(RibbonView ribbon) =>
        (Panel)typeof(RibbonView).GetField("_groups", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ribbon)!;

    private static int FullMeasuresOf(RibbonView ribbon) =>
        (int)typeof(RibbonView).GetProperty("FullMeasureCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ribbon)!;

    [AvaloniaFact]
    public async Task TheDefaultWindowStartsWithTheCompactHomeBandAndNeverMeasuresTheFullBand()
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo("en");
        PdfStrings.Culture = CultureInfo.GetCultureInfo("en");
        using var fixture = WindowFixture.Create(width: 1280, height: 860);
        var window = fixture.Window;
        var full = GroupsOf(window.Ribbon).Children.SelectMany(c => c.GetVisualDescendants().OfType<RibbonButton>()).ToList();
        Assert.True(full.Count > 10, $"{full.Count} buttons in the full Home band");

        await fixture.OpenAsync("text-rich.pdf");
        PdfRibbonLayoutTests.Layout(window);

        Assert.True(window.Ribbon.IsEffectivelyCompact);
        Assert.Equal(0, FullMeasuresOf(window.Ribbon));
        // The buttons of the first, full build were never measured: the compact band replaced them before the first layout.
        Assert.All(full, b => Assert.True(b.Bounds.Width == 0 && b.DesiredSize.Width == 0, "a button of the full band was laid out"));
    }

    [AvaloniaFact]
    public async Task TheHintOfTheHomeBandIsNoWiderThanTheRealBandInEnglishAndGerman()
    {
        var widths = new List<double>();
        foreach (var language in new[] { "en", "de" })
        {
            using var fixture = await PdfRibbonLayoutTests.ShowWithDocumentAsync(language, 3200);
            var window = fixture.Window;
            Assert.False(window.Ribbon.IsEffectivelyCompact);
            widths.Add(GroupsOf(window.Ribbon).DesiredSize.Width);
        }

        Assert.All(widths, w => Assert.True(w >= PdfRibbon.HomeFullWidthAtLeast, $"the full Home band measures {w:F0} px, the hint says at least {PdfRibbon.HomeFullWidthAtLeast}"));
    }

    // The app holds the content of the band until two frames after the first sharp page of the file on its command line (the start time, M1.3.4): that frame lays out no button of the band.
    [AvaloniaFact]
    public async Task StartupCreatesNoRibbonBandBeforeTheFirstSharpPage()
    {
        // The timeout must not release the band on a slow machine before the page is drawn: this test is about the release by the page.
        var saved = PdfWindow.RibbonReleaseTimeout;
        PdfWindow.RibbonReleaseTimeout = TimeSpan.FromMinutes(10);
        try
        {
            using var fixture = WindowFixture.Create(show: false, file: TestData.Pdf("text-rich.pdf"), deferRibbon: true);
            var window = fixture.Window;
            Assert.True(window.Ribbon.IsBandHeld);
            (bool Held, int Buttons)? atSharpPage = null;
            window.FirstSharpPageDrawn += _ => atSharpPage ??= (window.Ribbon.IsBandHeld, window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Count());

            window.Show();
            await ViewFixture.WaitAsync(() => atSharpPage is not null);
            Assert.Equal((true, 0), atSharpPage);

            await ViewFixture.WaitAsync(() => !window.Ribbon.IsBandHeld);
            PdfRibbonLayoutTests.Layout(window);
            Assert.NotNull(((Border)window.Ribbon.Band).Child);
            Assert.NotEmpty(window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>());
            Assert.True(window.Ribbon.IsEffectivelyCompact);
        }
        finally
        {
            PdfWindow.RibbonReleaseTimeout = saved;
        }
    }

    // A first page that is never drawn (here: a window that is not on screen) holds the band no longer than the timeout.
    [AvaloniaFact]
    public async Task TheHeldBandShowsAfterTheTimeoutWhenNoPageIsDrawn()
    {
        var saved = PdfWindow.RibbonReleaseTimeout;
        PdfWindow.RibbonReleaseTimeout = TimeSpan.FromMilliseconds(50);
        try
        {
            using var fixture = WindowFixture.Create(show: false, deferRibbon: true);
            var window = fixture.Window;
            _ = await fixture.OpenAsync("text-rich.pdf");
            await ViewFixture.WaitAsync(() => !window.Ribbon.IsBandHeld);
            Assert.False(window.ActiveView!.FirstSharpPageShown);
        }
        finally
        {
            PdfWindow.RibbonReleaseTimeout = saved;
        }
    }

    // The key tips stand on the buttons of the band, so they release it at once.
    [AvaloniaFact]
    public async Task TheKeyTipsReleaseTheHeldBand()
    {
        // The timeout must not release the band before the key tips do.
        var saved = PdfWindow.RibbonReleaseTimeout;
        PdfWindow.RibbonReleaseTimeout = TimeSpan.FromMinutes(10);
        try
        {
            using var fixture = WindowFixture.Create(show: false, deferRibbon: true);
            var window = fixture.Window;
            _ = await fixture.OpenAsync("text-rich.pdf");
            Assert.True(window.Ribbon.IsBandHeld);

            window.Ribbon.ShowFieldCodes = true;

            Assert.False(window.Ribbon.IsBandHeld);
        }
        finally
        {
            PdfWindow.RibbonReleaseTimeout = saved;
        }
    }
}
