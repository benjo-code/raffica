using Avalonia.Headless.XUnit;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Tests.Frame;
using Xunit;

namespace Raffica.Pdf.Tests;

/// <summary>
/// The status bar of the real window never cuts an item: the page field, the size and the marks show in full in a narrow window, at the default width and at 1920, in both languages.
/// </summary>
public sealed class StatusBarFitTests
{
    public static TheoryData<string, int> LanguagesAndWidths => new()
    {
        { "en", 1024 },
        { "en", 1280 },
        { "en", 1920 },
        { "de", 1024 },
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
        Assert.True(window.StatusItems.Page.IsEffectivelyVisible && window.StatusItems.Size.IsEffectivelyVisible && window.StatusItems.Marks.IsEffectivelyVisible);
        var clipped = Clipped(window);

        // The longest texts the items can show: the last of a thousand pages, a large page and the marks of a long document.
        window.StatusItems.Page.PageCount = 1000;
        window.StatusItems.Page.Page = 1000;
        window.StatusItems.Size.Text = "1189 × 1682 mm";
        window.StatusItems.Marks.Text = PdfStrings.Fill(PdfStrings.StatusMarks, 1234);
        PdfRibbonLayoutTests.Layout(window);
        clipped.AddRange(Clipped(window));

        Assert.True(clipped.Count == 0, $"[{language} {width}] clipped:{Environment.NewLine}{string.Join(Environment.NewLine, clipped.Distinct())}");
    }

    private static List<string> Clipped(PdfWindow window) =>
        LabelFit.FindClipped(window).Where(c => c.Contains("(status bar", StringComparison.Ordinal)).ToList();
}
