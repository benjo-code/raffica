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
        foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true) })
        foreach (var c in cases)
        {
            var at = Stopwatch.GetTimestamp();
            var typeface = SKFontManager.Default.MatchCharacter(null, new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright), null, c.Codepoint);
            var match = Ms(at);
            if (typeface is null)
            {
                o.WriteLine($"P {c.Name} bold={bold} italic={italic}: none");
                continue;
            }

            var tags = typeface.GetTableTags();
            var sizes = tags.Select(t => (Tag: Name(t), Size: (long)typeface.GetTableSize(t))).OrderByDescending(t => t.Size).ToArray();
            o.WriteLine($"P {c.Name} bold={bold} italic={italic}: family=\"{typeface.FamilyName}\" weight={typeface.FontWeight} slant={typeface.FontSlant} own={Own(typeface)} match={match} tables={tags.Length} sum={sizes.Sum(s => s.Size) / 1048576.0:0.0} MiB variable={sizes.Any(s => s.Tag == "fvar")} largest: {string.Join(' ', sizes.Take(5).Select(s => $"{s.Tag}={s.Size / 1048576.0:0.00}"))}");
            var faces = new Dictionary<string, FontFace?>();
            foreach (var way in new[] { "tables", "once", "old" })
            {
                var before = Process.GetCurrentProcess().WorkingSet64;
                at = Stopwatch.GetTimestamp();
                var face = FontFace.FromTypefaceAs(way, typeface, c.Name, bold, italic);
                var made = Ms(at);
                at = Stopwatch.GetTimestamp();
                var shaped = Shape(face, c.Text);
                var first = Ms(at);
                at = Stopwatch.GetTimestamp();
                var pixels = Draw(face, shaped);
                var drawn = Ms(at);
                faces[way] = face;
                Picture(o, face, shaped, $"{c.Name}-{(bold ? "b" : "r")}{(italic ? "i" : "")}-{way}");
                o.WriteLine($"P   {way,-6} make={made} shape={first} draw={drawn} ws+={(Process.GetCurrentProcess().WorkingSet64 - before) / 1048576.0:0.0} MiB own-typeface={ReferenceEquals(face?.Typeface, typeface)} asc={face?.Ascent:0.0000} desc={face?.Descent:0.0000} scale={Scale(face)} glyphs={string.Join(',', shaped.Select(g => $"{g.Glyph}:{g.Advance}"))} pixels={pixels}");
            }
        }
    }

    // What the font file itself says: weight of OS/2 and the bold and italic bits of head.macStyle.
    private static string Own(SKTypeface t)
    {
        var os2 = t.TryGetTableData(0x4F532F32, out var a) && a.Length > 63 ? ((a[4] << 8) | a[5]) + "/" + ((a[62] << 8) | a[63]).ToString("X") : "none";
        var head = t.TryGetTableData(0x68656164, out var b) && b.Length > 45 ? ((b[44] << 8) | b[45]).ToString("X") : "none";
        return os2 + "/" + head;
    }

    private static void Picture(TextWriter o, FontFace? face, (uint Glyph, int Advance)[] shaped, string name)
    {
        float[] sizes = [11, 14.667f, 18, 22, 29.333f, 44, 64];
        using var bitmap = new SKBitmap(900, 330, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        using var line = new SKPaint { Color = SKColors.Red };
        var y = 4f;
        foreach (var size in sizes)
        {
            using var font = new SKFont(face!.Typeface, size) { Subpixel = true, Hinting = SKFontHinting.None, Edging = SKFontEdging.Antialias };
            var ids = shaped.Select(g => (ushort)g.Glyph).ToArray();
            font.GetFontMetrics(out var m);
            var widths = font.GetGlyphWidths(ids, out var bounds, paint);
            o.WriteLine(FormattableString.Invariant($"P     {name} size={size} asc={-m.Ascent / size:0.000} desc={m.Descent / size:0.000} hb={string.Join(',', shaped.Select(g => (g.Advance * size / Scale(face)).ToString("0.0", CultureInfo.InvariantCulture)))} skia={string.Join(',', widths.Select(w => w.ToString("0.0", CultureInfo.InvariantCulture)))} box={string.Join(' ', bounds.Select(b => FormattableString.Invariant($"{b.Left:0.0},{b.Top:0.0},{b.Right:0.0},{b.Bottom:0.0}")))}"));
            using var builder = new SKTextBlobBuilder();
            var run = builder.AllocatePositionedRun(font, shaped.Length);
            var glyphs = run.Glyphs;
            var points = run.Positions;
            var x = 4f;
            var baseline = MathF.Round(y + (face.Ascent * size));
            for (var i = 0; i < shaped.Length; i++)
            {
                glyphs[i] = (ushort)shaped[i].Glyph;
                points[i] = new SKPoint(x, 0);
                canvas.DrawRect(x, baseline, 1, 3, line);
                x += shaped[i].Advance * size / Scale(face);
            }

            canvas.DrawRect(x, baseline, 1, 3, line);
            canvas.DrawText(builder.Build(), 0, baseline, paint);
            y += size * 1.35f;
        }

        canvas.Flush();
        var folder = Environment.GetEnvironmentVariable("TMP_PICTURES");
        if (string.IsNullOrEmpty(folder)) return;
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), data.ToArray());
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
