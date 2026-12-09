using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

/// <summary>The width of a text in one of the shell's font resources, measured by a TextBlock.</summary>
internal static class FaceWidths
{
    public static double Of(string key, FontWeight weight, string text, double size)
    {
        Assert.True(Application.Current!.TryGetResource(key, Application.Current!.ActualThemeVariant, out var font));
        var block = new TextBlock { Text = text, FontFamily = (FontFamily)font!, FontSize = size, FontWeight = weight };
        block.Measure(Size.Infinity);
        return block.DesiredSize.Width;
    }
}
