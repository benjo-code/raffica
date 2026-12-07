using System.Globalization;
using Avalonia.Headless.XUnit;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Frame;
using Raffica.Write;
using Raffica.Write.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests;

/// <summary>
/// The key tips (Alt) of the ribbon of Write cover no text of any control of the band and stay inside the band, on every tab, in the full and the compact band, in English and German (the rule of the shell, checked
/// for the PDF app in <c>PdfRibbonKeyTipTests</c>; found missing for Write by the look at the Review tab). A tip may cover the icon of the small button it names and its neighbour's, never a label or the text of a box.
/// </summary>
public sealed class RibbonKeyTipFitTests
{
    public static TheoryData<string, bool, int> Cases => new()
    {
        { "en", false, 1920 },
        { "en", true, 1920 },
        { "de", false, 1920 },
        { "de", true, 1920 },

        // The default and the smallest window (the live pass found the tips of the German Layout tab on the text of two pickers at 1280 and 1024 px).
        { "en", false, 1280 },
        { "de", false, 1280 },
        { "en", false, 1024 },
        { "de", false, 1024 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Cases))]
    public async Task NoKeyTipCoversTextOrLeavesTheBand(string language, bool compact, int width)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        ShellStrings.Culture = culture;
        WriteStrings.Culture = culture;
        using var fixture = new WindowFixture { KeyTips = true };
        var window = fixture.Show();
        window.Width = width;
        _ = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Poi)).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsLayoutComplete: true });
        window.SetCompact(compact);
        Layout(window);
        window.Ribbon.ShowFieldCodes = true;
        var offenders = new List<string>();
        foreach (var tab in window.Ribbon.Definition!.Tabs)
        {
            window.Ribbon.ActiveTab = tab;
            window.Ribbon.FieldCodeTabLetter = tab.Letter;
            Layout(window);
            offenders.AddRange(BadgeFit.Find(window, window.Ribbon.Band).Select(o => $"{tab.Name}: {o}"));
        }

        Assert.True(offenders.Count == 0, $"[{language} compact {compact}, {width} px, compact band {window.Ribbon.IsEffectivelyCompact}]{Environment.NewLine}{string.Join(Environment.NewLine, offenders.Distinct())}");
    }

    private static void Layout(WriteWindow window)
    {
        WindowFixture.Pump();
        window.UpdateLayout();
        WindowFixture.Pump();
        window.UpdateLayout();
    }
}
