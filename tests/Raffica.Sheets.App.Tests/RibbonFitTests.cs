using Avalonia.Headless.XUnit;
using Raffica.Shell.Tests.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests;

/// <summary>No label of the ribbon is cut and no key tip covers text, on every tab, at the width of a wide, the default and the smallest window.</summary>
public sealed class RibbonFitTests
{
    [AvaloniaTheory]
    [InlineData("en", 1920)]
    [InlineData("de", 1920)]
    [InlineData("en", 1280)]
    [InlineData("de", 1280)]
    [InlineData("en", 800)]
    [InlineData("de", 800)]
    public void LabelsAndKeyTipsFit(string language, int width)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture { KeyTips = true };
        var window = fixture.Show();
        window.Width = width;
        PretendWorkbook(window);
        window.HideStart();
        var problems = new List<string>();
        foreach (var compact in new[] { false, true })
        {
            window.Ribbon.IsCompact = compact;
            foreach (var tab in window.Ribbon.Definition!.Tabs)
            {
                window.Ribbon.ShowFieldCodes = false;
                window.Ribbon.ActiveTab = tab;
                Layout(window);
                problems.AddRange(LabelFit.FindClipped(window).Select(c => $"{tab.Name}: {c}"));
                window.Ribbon.ShowFieldCodes = true;
                window.Ribbon.FieldCodeTabLetter = tab.Letter;
                Layout(window);
                problems.AddRange(BadgeFit.Find(window, window.Ribbon.Band).Select(b => $"{tab.Name}: {b}"));
            }
        }

        Assert.Empty(problems.Distinct());
    }
}
