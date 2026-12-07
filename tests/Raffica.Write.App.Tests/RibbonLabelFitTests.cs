using System.Globalization;
using Avalonia.Headless.XUnit;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Frame;
using Raffica.Write;
using Raffica.Write.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests;

/// <summary>
/// No label of the ribbon of Write is cut off (an ellipsis) or clipped on any tab, in English and German, at the width of a wide, the default and the smallest window (the check of the PDF app in
/// <c>PdfRibbonLabelTests</c>; found missing for Write by the live pass, where the German "Link einfügen oder bearbeiten" was cut at the 160 px of a small button).
/// </summary>
public sealed class RibbonLabelFitTests
{
    public static TheoryData<string, int> Cases => new()
    {
        { "en", 1920 },
        { "de", 1920 },
        { "en", 1280 },
        { "de", 1280 },
        { "en", 1024 },
        { "de", 1024 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Cases))]
    public async Task NoRibbonLabelOfAnyTabIsCutOrClipped(string language, int width)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        ShellStrings.Culture = culture;
        WriteStrings.Culture = culture;
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.Width = width;
        _ = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Poi)).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        window.Ribbon.ReleaseBand();
        Layout(window);
        var clipped = new List<string>();
        foreach (var tab in window.Ribbon.Definition!.Tabs)
        {
            window.Ribbon.ActiveTab = tab;
            Layout(window);

            // The ribbon only: the status bar and the title bar have their own checks.
            clipped.AddRange(LabelFit.FindClipped(window).Where(c => c.Contains("(ribbon", StringComparison.Ordinal)).Select(c => $"{tab.Name}: {c}"));
        }

        Assert.True(clipped.Count == 0, $"[{language} {width}, compact band {window.Ribbon.IsEffectivelyCompact}] cut or clipped:{Environment.NewLine}{string.Join(Environment.NewLine, clipped.Distinct())}");
    }

    private static void Layout(WriteWindow window)
    {
        WindowFixture.Pump();
        window.UpdateLayout();
        WindowFixture.Pump();
        window.UpdateLayout();
    }
}
