using System.Collections.Frozen;

namespace Raffica.Sheets.Grid;

/// <summary>
/// How far apart the lines of a wrapped text stand in Excel, in whole pixels at zoom 1. Excel takes the metrics that Windows gives for the font at that size,
/// hinted and rounded: the size, the descent, one pixel, and twice what the ascent is more than the size. That is right for 208 of 216 probed fonts and sizes
/// (Docs/sheets-excel-check.md, "The grid's look (5.2a)"); the other eight are entered as Excel has them. Other systems do not have these
/// metrics, so they are in a table for the fonts that were probed; the ones of other fonts are made from the outlines and can be a pixel off.
/// </summary>
internal static class ExcelLinePitch
{
    private const int Smallest = 8;

    // What is added to the size, a digit (then a letter from 10 on) for each size from 8 to 48 pixels: regular, bold, italic, both, or one for all.
    private static readonly FrozenDictionary<string, string[]> s_known =
        new Dictionary<string, string[]>
        {
            ["Calibri"] = ["334444555666677778889999aaaabbbbcccddddee"],
            ["Cambria"] = ["3333444455555666677777888899999aaaabbbbbc"],
            ["Arial"] =
            [
                "334444444555566676777788888999aaaaabbbbbb",
                "333444455555666677788888889aaaaaaabcccccc",
                "44444444456666777777788899999aaaabbbbcccc",
                "333344444556666676777888889999aaaabbbbbbb",
            ],
            ["Times New Roman"] =
            [
                "3334444555566667777888889999aaaabbbbccccd",
                "5533444455566666667777888889999aaaaabbbbc",
                "3334444555566667777888889999aaaabbbbccccd",
                "43344555566776677777777888899999aaaabbbbc",
            ],
            ["Segoe UI"] = ["3333467778a8cdbbbeeeefffigggghhhiiklllljk"],
            ["Verdana"] = ["3333344444557556688677797888aa9999baaaacd"],
            ["Tahoma"] = ["3333344445555566666777778888899999aaaabbb"],
            ["Georgia"] = ["3344444445556677777777888889999aaaaabbbbc"],
            ["Courier New"] =
            [
                "334445555666677788889999aaabbbbcccddddeee",
                "444455566667778889999aaabbbccccdddeeeffff",
                "3445555666667777888899999aaaabcccdddddeee",
                "444455566667778889999aaabbbccccdddeeeffff",
            ],
            ["Carlito"] = ["334444555666677778889999aaaabbbbcccddddee"],
            ["Caladea"] = ["3333444455555666677777888899999aaaabbbbbc"],
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <param name="font">The font that the file asks for, whichever is drawn in its place.</param>
    /// <param name="ascent">That of the drawn font for a size of 1.</param>
    /// <param name="descent">That of the drawn font for a size of 1, positive.</param>
    public static int Of(FontSpec font, float ascent, float descent)
    {
        var size = (int)Math.Clamp(Math.Floor((font.SizePt * 96 / 72) + 0.5), 1, 100_000);
        if (s_known.TryGetValue(font.Family, out var faces))
        {
            var added = faces[faces.Length == 1 ? 0 : (font.Bold ? 1 : 0) + (font.Italic ? 2 : 0)];
            if (size >= Smallest && size - Smallest < added.Length)
            {
                var digit = added[size - Smallest];
                return size + (digit <= '9' ? digit - '0' : digit - 'a' + 10);
            }
        }

        return size + 1 + Whole(descent * size) + (2 * Math.Max(0, Whole(ascent * size) - size));
    }

    private static int Whole(float value) => float.IsFinite(value) ? (int)Math.Clamp(MathF.Round(value, MidpointRounding.AwayFromZero), 0, 1_000_000) : 0;
}
