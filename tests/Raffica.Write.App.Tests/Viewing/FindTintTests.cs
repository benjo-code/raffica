using System.Globalization;
using System.Text.RegularExpressions;
using Raffica.Write.Viewing;
using Xunit;

namespace Raffica.WriteApp.Tests;

/// <summary>
/// The tints the page view lays over text (the selection, the hits of Find and the current hit, which is also the selection) keep black body text readable: found by the live pass, where the current hit
/// of Find under the selection left text at 3.99 : 1 against the 4.5 : 1 of WCAG AA. The text is black and the page white in every theme, so one calculation covers them.
/// </summary>
public sealed class FindTintTests
{
    [Fact]
    public void BlackTextUnderEveryStackOfTintsKeepsAContrastOfAtLeastFourPointFive()
    {
        var tint = TokenColor();
        var layers = new[] { PageView.SelectionOpacity, PageView.MarkOpacity, PageView.CurrentMarkOpacity };

        // Every combination that can lie over the same text: the selection alone, the hits alone, a hit that is selected (the selection is always on the current hit when Find has just stepped).
        var failures = new List<string>();
        for (var mask = 1; mask < 1 << layers.Length; mask++)
        {
            var uncovered = 1.0;
            for (var i = 0; i < layers.Length; i++)
            {
                if ((mask & (1 << i)) != 0)
                {
                    uncovered *= 1 - layers[i];
                }
            }

            var cover = 1 - uncovered;
            var background = Luminance(Blend(tint, 255, cover));
            var text = Luminance(Blend(tint, 0, cover));
            var ratio = (background + 0.05) / (text + 0.05);
            if (ratio < 4.5)
            {
                failures.Add($"layers {Convert.ToString(mask, 2).PadLeft(3, '0')}: {ratio:0.00}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    // The colour of Raffica.Color.Paper.Selection, read from the shell's token file so that a changed token is judged too (the same value in the light and the dark theme).
    private static (int R, int G, int B) TokenColor()
    {
        var text = File.ReadAllText(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "Tokens.axaml"));
        var matches = Regex.Matches(text, @"x:Key=""Raffica\.Color\.Paper\.Selection"">#([0-9A-Fa-f]{6})<");
        Assert.NotEmpty(matches);
        var values = matches.Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.Single(values);
        var hex = values[0];
        return (int.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(hex[4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    // The colour of a pixel of the given base grey (255 white page, 0 black text) under a tint that covers it by the given share.
    private static (double R, double G, double B) Blend((int R, int G, int B) tint, int under, double cover) =>
        ((tint.R * cover) + (under * (1 - cover)), (tint.G * cover) + (under * (1 - cover)), (tint.B * cover) + (under * (1 - cover)));

    private static double Luminance((double R, double G, double B) color)
    {
        static double Channel(double value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }
}
