using System.Buffers;
using System.Text;
using SkiaSharp;

namespace Raffica.Write.Layout;

/// <summary>
/// Draws glyph runs: one <see cref="SKFont"/> per face and size and one <see cref="SKTextBlob"/> per run. Everything here belongs
/// to the calling thread (the caches are thread-static), so two documents drawing at the same time never share a font, a builder or
/// a paint.
/// </summary>
internal static class GlyphDrawing
{
    private const int MaxFonts = 32;
    private const float MaxSize = 10000f;

    [ThreadStatic]
    private static Dictionary<(FontFace Face, int SizeBits), SKFont>? t_fonts;

    [ThreadStatic]
    private static SKTextBlobBuilder? t_builder;

    /// <summary>The font for a face at a size: subpixel positions, no hinting, so the text is the same at every zoom.</summary>
    private static SKFont FontFor(FontFace face, float size)
    {
        var fonts = t_fonts ??= new Dictionary<(FontFace, int), SKFont>();
        var key = (face, BitConverter.SingleToInt32Bits(size));
        if (fonts.TryGetValue(key, out var known))
        {
            return known;
        }

        if (fonts.Count >= MaxFonts)
        {
            foreach (var old in fonts.Values)
            {
                old.Dispose();
            }

            fonts.Clear();
        }

        var font = new SKFont(face.Typeface, size)
        {
            Subpixel = true,
            Hinting = SKFontHinting.None,
            Edging = SKFontEdging.SubpixelAntialias,
        };
        fonts[key] = font;
        return font;
    }

    /// <summary>
    /// Draws a run. For <see cref="DrawTarget.Document"/> a run with text is built as a text run (UTF-8 text and clusters), so a PDF writes that text for its glyphs (a
    /// ligature as its letters); a run without text (the hyphen of automatic hyphenation) and every run on a screen are glyphs only.
    /// </summary>
    public static void Draw(SKCanvas canvas, GlyphRunItem run, SKPaint paint, DrawTarget target = DrawTarget.Screen)
    {
        var glyphs = run.Glyphs.Span;
        var xs = run.Xs.Span;
        var count = Math.Min(glyphs.Length, xs.Length);
        var size = run.Size;
        if (count == 0 || !(size > 0f) || size > MaxSize || !float.IsFinite(run.X) || !float.IsFinite(run.Baseline))
        {
            return;
        }

        for (var i = 0; i < count; i++)
        {
            if (!float.IsFinite(xs[i]))
            {
                return;
            }
        }

        try
        {
            var font = FontFor(run.Face, size);
            var builder = t_builder ??= new SKTextBlobBuilder();
            if (target == DrawTarget.Document && run.Text.Length > 0 && run.Clusters.Length == count)
            {
                AddTextRun(builder, font, run, count);
            }
            else
            {
                var buffer = builder.AllocateHorizontalRun(font, count, run.Baseline);
                var glyphSpan = buffer.Glyphs;
                var positions = buffer.Positions;
                for (var i = 0; i < count; i++)
                {
                    glyphSpan[i] = glyphs[i];
                    positions[i] = run.X + xs[i];
                }
            }

            using var blob = builder.Build();
            if (blob is not null)
            {
                paint.Style = SKPaintStyle.Fill;
                paint.Color = new SKColor(run.Color);
                canvas.DrawText(blob, 0f, 0f, paint);
            }
        }
        catch (ObjectDisposedException)
        {
            // A managed wrapper that was disposed under a late draw: the run is skipped. The builder may be half-filled, so drop it.
            t_builder = null;
        }
    }

    // The run with its text: the characters as UTF-8 and each glyph's cluster as the UTF-8 byte offset of its first character (of its word, for a word with a
    // ligature: see JoinLigatureWords).
    private static void AddTextRun(SKTextBlobBuilder builder, SKFont font, GlyphRunItem run, int count)
    {
        var text = run.Text.Span;
        var offsets = ArrayPool<int>.Shared.Rent(text.Length);
        try
        {
            var bytes = Utf8Offsets(text, offsets);
            JoinLigatureWords(text, run.Clusters.Span[..count], offsets);
            var buffer = builder.AllocateHorizontalTextRun(font, count, run.Baseline, bytes);
            var glyphs = run.Glyphs.Span;
            var xs = run.Xs.Span;
            var clusters = run.Clusters.Span;
            var glyphSpan = buffer.Glyphs;
            var positions = buffer.Positions;
            var clusterSpan = buffer.Clusters;
            for (var i = 0; i < count; i++)
            {
                glyphSpan[i] = glyphs[i];
                positions[i] = run.X + xs[i];
                var index = Math.Clamp(clusters[i], 0, text.Length - 1);
                clusterSpan[i] = (uint)offsets[index];
            }

            Encoding.UTF8.GetBytes(text, buffer.Text);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(offsets);
        }
    }


    /// <summary>
    /// Gives every character of a word that holds a ligature (one glyph for two or more characters) the byte offset of the word's first character, so the word is
    /// one cluster and Skia writes one ActualText span over all of its glyphs. A span over the single glyph of a ligature is read backwards by PDFium
    /// (<c>FPDFText_GetText</c> gives "aciton" for "action" with a "ti" ligature); a span over the word is read in order. A word is a stretch of characters without
    /// white space; a surrogate pair is one character here. Returns whether a word was joined.
    /// </summary>
    internal static bool JoinLigatureWords(ReadOnlySpan<char> text, ReadOnlySpan<int> clusters, Span<int> offsets)
    {
        var joined = false;
        for (var g = 0; g < clusters.Length; g++)
        {
            var start = clusters[g];
            if ((g > 0 && clusters[g - 1] == start) || (g + 1 < clusters.Length && clusters[g + 1] == start) || start < 0 || start >= text.Length)
            {
                // Not the only glyph of its cluster (a character drawn with several glyphs), or a cluster outside the text.
                continue;
            }

            var end = g + 1 < clusters.Length ? Math.Clamp(clusters[g + 1], start, text.Length) : text.Length;
            var length = end - start;
            if (length < 2 || (length == 2 && char.IsSurrogatePair(text[start], text[start + 1])))
            {
                continue;
            }

            var wordStart = start;
            while (wordStart > 0 && !char.IsWhiteSpace(text[wordStart - 1]))
            {
                wordStart--;
            }

            var wordEnd = end;
            while (wordEnd < text.Length && !char.IsWhiteSpace(text[wordEnd]))
            {
                wordEnd++;
            }

            for (var i = wordStart + 1; i < wordEnd; i++)
            {
                offsets[i] = offsets[wordStart];
            }

            joined = true;
        }

        return joined;
    }
    /// <summary>
    /// Fills <paramref name="offsets"/> with the UTF-8 byte offset of each character of <paramref name="text"/> and returns the byte count, counted the way
    /// <see cref="Encoding.UTF8"/> encodes: a surrogate pair is four bytes and its low half has the offset of the pair; a lone surrogate is the three bytes of U+FFFD.
    /// </summary>
    internal static int Utf8Offsets(ReadOnlySpan<char> text, Span<int> offsets)
    {
        var bytes = 0;
        for (var i = 0; i < text.Length; i++)
        {
            offsets[i] = bytes;
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                offsets[i + 1] = bytes;
                bytes += 4;
                i++;
            }
            else
            {
                bytes += c < 0x80 ? 1 : c < 0x800 ? 2 : 3;
            }
        }

        return bytes;
    }
}
