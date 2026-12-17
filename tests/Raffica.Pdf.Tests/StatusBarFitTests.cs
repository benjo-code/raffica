using Avalonia.Headless.XUnit;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Tests.Frame;
using Xunit;

namespace Raffica.Pdf.Tests;

/// <summary>
/// M2.7 Task 11 step 1: the status bar of the real window never cuts an item. The page count with the page size and the
/// largest page text show in full at the default width and at 1920, in both languages (the ribbon labels are Task 10's tests).
/// </summary>
public sealed class StatusBarFitTests
{
    public static TheoryData<string, int> LanguagesAndWidths => new()
    {
        { "en", 1280 },
        { "en", 1920 },
        { "de", 1280 },
        { "de", 1920 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(LanguagesAndWidths))]
    public async Task NoStatusItemOfTheWindowIsClipped(string language, int width)
    {
        using var f = await PdfRibbonLayoutTests.ShowWithDocumentAsync(language, width);
        var window = f.Window;
        PdfRibbonLayoutTests.Layout(window);
        Assert.True(window.PageItem.IsEffectivelyVisible && window.CountItem.IsEffectivelyVisible);
        var clipped = Clipped(window);

        // The longest texts the items can show: a page count and size of a long document and the last of a thousand pages.
        window.PageItem.Text = language == "de" ? "Seite 1000 von 1000" : "Page 1000 of 1000";
        window.CountItem.Text = language == "de" ? "128 Seiten · 210 × 297 mm" : "128 pages · 210 × 297 mm";
        PdfRibbonLayoutTests.Layout(window);
        clipped.AddRange(Clipped(window));

        Assert.True(clipped.Count == 0, $"[{language} {width}] clipped:{Environment.NewLine}{string.Join(Environment.NewLine, clipped.Distinct())}");
    }

    private static List<string> Clipped(PdfWindow window) =>
        LabelFit.FindClipped(window).Where(c => c.Contains("(status bar", StringComparison.Ordinal)).ToList();
}
