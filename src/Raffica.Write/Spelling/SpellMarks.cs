using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Raffica.Write.Layout;
using TextBox = Raffica.Write.Layout.TextBox;

namespace Raffica.Write.Spelling;

/// <summary>
/// The look of the marks of the spell check: a wavy line under the word, in the shell's danger colour. The pages are white in both themes, so the line always takes the colour the light theme gives the danger brush
/// (the dark theme's is made for a dark surface and would not show on white); there is no token of its own. The geometry is made in device-independent pixels at draw time from the box of a line of text.
/// </summary>
internal static class SpellSquiggle
{
    /// <summary>The resource the line takes its colour from.</summary>
    public const string BrushKey = "Raffica.Brush.Danger";

    /// <summary>The distance between two peaks of the wave, in DIPs.</summary>
    public const double Period = 4;

    /// <summary>The height of the wave, in DIPs.</summary>
    public const double Amplitude = 1.5;

    /// <summary>The thickness of the line, in DIPs.</summary>
    public const double Thickness = 1;

    /// <summary>The brush of the line: the danger brush of the light theme, found from <paramref name="host"/>; a firebrick when the resource is not there (a test without the shell's styles).</summary>
    public static IBrush BrushFor(Control host) =>
        host.TryFindResource(BrushKey, ThemeVariant.Light, out var found) && found is IBrush brush ? brush : Brushes.Firebrick;

    /// <summary>The wave from <paramref name="x"/> across <paramref name="width"/> with its lowest points on the line <paramref name="baseline"/>.</summary>
    public static StreamGeometry Wave(double x, double baseline, double width)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        var half = Period / 2;
        var steps = Math.Max(1, (int)Math.Ceiling(width / half));
        context.BeginFigure(new Point(x, baseline), false);
        for (var i = 1; i <= steps; i++)
        {
            var at = Math.Min(x + (i * half), x + width);
            context.LineTo(new Point(at, i % 2 == 1 ? baseline - Amplitude : baseline));
        }

        context.EndFigure(false);
        return geometry;
    }
}

/// <summary>The boxes of the marks of the pages that were drawn, kept for the state they were made for.</summary>
internal sealed class SpellBoxes(object layout, int revision, int generation, int changes, long moves)
{
    /// <summary>Whether the cache still holds for this state: the layout object and its revision, the checker's generation, the runner's change count and the edit moves.</summary>
    public bool Holds(object layout1, int revision1, int generation1, int changes1, long moves1) =>
        ReferenceEquals(layout, layout1) && revision == revision1 && generation == generation1 && changes == changes1 && moves == moves1;

    /// <summary>The boxes by page index.</summary>
    public Dictionary<int, List<TextBox>> Pages { get; } = [];
}
