using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>
/// One line of shaped text. Each run is drawn with its left end at <c>X</c> from the start of the text, on the baseline (y 0 of
/// the blob). The blobs are shared and are never disposed: a frame on the render thread may hold them, the finalizer frees them.
/// </summary>
public sealed class ShapedText
{
    internal ShapedText(IReadOnlyList<(SKTextBlob Blob, float X)> runs, float width, float ascent, float descent, bool isCut, IReadOnlyList<ushort> glyphs)
    {
        Runs = runs;
        Glyphs = glyphs;
        Width = width;
        Ascent = ascent;
        Descent = descent;
        IsCut = isCut;
    }

    public IReadOnlyList<(SKTextBlob Blob, float X)> Runs { get; }

    /// <summary>The advance of the shaped text in pixels. It may be larger than the width asked for.</summary>
    public float Width { get; }

    /// <summary>Distance from the baseline to the top of the line (positive).</summary>
    public float Ascent { get; }

    public float Descent { get; }

    /// <summary>Whether the end of the text was left out: it stands past the width asked for, or past the characters looked at.</summary>
    public bool IsCut { get; }

    /// <summary>False when some fallback fonts were not asked for yet: shaping the text again asks for more, so the result is not to be kept.</summary>
    internal bool IsComplete { get; init; } = true;

    /// <summary>The glyphs of all runs from left to right, for tests.</summary>
    internal IReadOnlyList<ushort> Glyphs { get; }
}
