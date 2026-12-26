#pragma warning disable
using System.Diagnostics;
using System.Globalization;
using HarfBuzzSharp;
using SkiaSharp;

namespace Raffica.Fonts;

/// <summary>Throwaway: what a fallback face costs in each way of making it, and whether the ways agree.</summary>
public static class TmpFontProbe
{
    public static void Run(TextWriter o)
    {
        (string Name, int Codepoint, string Text)[] cases =
        [
            ("emoji", 0x1F4BE, "\U0001F4BE \U0001F600\U0001F468\u200D\U0001F469\u200D\U0001F467 1\uFE0F\u20E3 \u2764\uFE0F"), ("han", 0x65E5, "日本語 中文"), ("hangul", 0xD55C, "한국어"),
            ("hebrew", 0x5D0, "עברית"), ("arabic", 0x627, "العربية"), ("thai", 0xE01, "ภาษาไทย"), ("devanagari", 0x928, "नमस्ते क्षत्रिय"), ("symbol", 0x2713, "✓ ➜"),
        ];
        foreach (var bold in new[] { false, true })
        foreach (var c in cases)
        {
            var at = Stopwatch.GetTimestamp();
            var typeface = SKFontManager.Default.MatchCharacter(null, new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright), null, c.Codepoint);
            var match = Ms(at);
            if (typeface is null)
            {
                o.WriteLine($"P {c.Name} bold={bold}: none");
                continue;
            }

            var tags = typeface.GetTableTags();
            var sizes = tags.Select(t => (Tag: Name(t), Size: (long)typeface.GetTableSize(t))).OrderByDescending(t => t.Size).ToArray();
            o.WriteLine($"P {c.Name} bold={bold}: family=\"{typeface.FamilyName}\" weight={typeface.FontWeight} match={match} tables={tags.Length} sum={sizes.Sum(s => s.Size) / 1048576.0:0.0} MiB variable={sizes.Any(s => s.Tag == "fvar")} largest: {string.Join(' ', sizes.Take(5).Select(s => $"{s.Tag}={s.Size / 1048576.0:0.00}"))}");
            var faces = new Dictionary<string, FontFace?>();
            foreach (var way in new[] { "tables", "once", "old" })
            {
                var before = Process.GetCurrentProcess().WorkingSet64;
                at = Stopwatch.GetTimestamp();
                var face = FontFace.FromTypefaceAs(way, typeface, c.Name, bold, false);
                var made = Ms(at);
                at = Stopwatch.GetTimestamp();
                var shaped = Shape(face, c.Text);
                var first = Ms(at);
                at = Stopwatch.GetTimestamp();
                var pixels = Draw(face, shaped);
                var drawn = Ms(at);
                faces[way] = face;
                o.WriteLine($"P   {way,-6} make={made} shape={first} draw={drawn} ws+={(Process.GetCurrentProcess().WorkingSet64 - before) / 1048576.0:0.0} MiB own-typeface={ReferenceEquals(face?.Typeface, typeface)} asc={face?.Ascent:0.0000} desc={face?.Descent:0.0000} scale={Scale(face)} glyphs={string.Join(',', shaped.Select(g => $"{g.Glyph}:{g.Advance}"))} pixels={pixels}");
            }
        }
    }

    private static string Ms(long from) => Stopwatch.GetElapsedTime(from).TotalMilliseconds.ToString("0.00", CultureInfo.InvariantCulture) + "ms";

    private static string Name(uint t) => new([(char)(t >> 24), (char)((t >> 16) & 255), (char)((t >> 8) & 255), (char)(t & 255)]);

    private static int Scale(FontFace? face)
    {
        var x = 0;
        face?.Shaper.GetScale(out x, out _);
        return x;
    }

    private static (uint Glyph, int Advance)[] Shape(FontFace? face, string text)
    {
        using var buffer = new HarfBuzzSharp.Buffer { Direction = Direction.LeftToRight };
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        face!.Shaper.Shape(buffer);
        var positions = buffer.GetGlyphPositionSpan().ToArray();
        return [.. buffer.GetGlyphInfoSpan().ToArray().Select((g, i) => (g.Codepoint, positions[i].XAdvance))];
    }

    private static string Draw(FontFace? face, (uint Glyph, int Advance)[] shaped)
    {
        using var bitmap = new SKBitmap(900, 60, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var font = new SKFont(face!.Typeface, 32) { Subpixel = true, Hinting = SKFontHinting.None, Edging = SKFontEdging.Antialias };
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(font, shaped.Length);
        var glyphs = run.Glyphs;
        var points = run.Positions;
        var x = 4f;
        for (var i = 0; i < shaped.Length; i++)
        {
            glyphs[i] = (ushort)shaped[i].Glyph;
            points[i] = new SKPoint(x, 0);
            x += shaped[i].Advance * 32f / Scale(face);
        }

        using var paint = new SKPaint();
        canvas.DrawText(builder.Build(), 0, 44, paint);
        canvas.Flush();
        var span = bitmap.GetPixelSpan();
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(span))[..12];
    }
}
