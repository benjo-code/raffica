using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

/// <summary>Figures are tabular everywhere in the chrome (B1 spec 4.2), in both faces.</summary>
public sealed class TabularFiguresTests
{
    [AvaloniaTheory]
    [InlineData("Raffica.Font.Ui")]
    [InlineData("Raffica.Font.Index")]
    public void DigitsHaveTheSameWidthWithTabularFigures(string face)
    {
        Assert.Equal(WidthOf(face, "1111"), WidthOf(face, "0000"));
    }

    [AvaloniaFact]
    public void TheIndexFaceNeedsTheTnumClass()
    {
        // Negative control: Barlow Semi Condensed has proportional figures by default, so the test above is not vacuous for it.
        Assert.NotEqual(WidthOf("Raffica.Font.Index", "1111", tabular: false), WidthOf("Raffica.Font.Index", "0000", tabular: false));
    }

    [AvaloniaFact]
    public void TheTextFaceHasTabularFiguresByDefault()
    {
        // Source Sans 3 sets its default figures tabular; tnum changes nothing there, and a cell in the text face still aligns.
        Assert.Equal(WidthOf("Raffica.Font.Ui", "1111", tabular: false), WidthOf("Raffica.Font.Ui", "0000", tabular: false));
    }

    private static double WidthOf(string face, string digits, bool tabular = true)
    {
        Assert.True(Application.Current!.TryGetResource(face, Application.Current!.ActualThemeVariant, out var font));
        var text = new TextBlock { Text = digits };
        text.Classes.Add("ui");
        text.FontFamily = (FontFamily)font!;
        if (tabular)
        {
            text.Classes.Add("tnum");
        }

        var window = new Window { Content = text };
        window.Show();
        text.Measure(Size.Infinity);
        return text.DesiredSize.Width;
    }
}
