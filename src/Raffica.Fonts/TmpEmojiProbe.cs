#pragma warning disable
using System.Diagnostics;
using System.Globalization;
using HarfBuzzSharp;
using SkiaSharp;

namespace Raffica.Fonts;

/// <summary>Throwaway: ways to get a typeface of the emoji font of macOS that draws as large as it is shaped, one way per process.</summary>
public static class TmpEmojiProbe
{
    private const string FilePath = "/System/Library/Fonts/Apple Color Emoji.ttc";

    public static void Run(TextWriter o, string way)
    {
        using (var warm = new SKFont(SKFontManager.Default.MatchFamily("Helvetica"), 14)) warm.GetFontMetrics(out _);
        var before = Rss();
        var at = Stopwatch.GetTimestamp();
        SKData? data = null;
        SKTypeface? typeface = way switch
        {
            "character" => SKFontManager.Default.MatchCharacter(null, SKFontStyle.Normal, null, 0x1F4BE),
            "family" => SKFontManager.Default.MatchFamily("Apple Color Emoji", SKFontStyle.Normal),
            "createpath" => SKFontManager.Default.CreateTypeface(FilePath, 0),
            "fromfile" => SKTypeface.FromFile(FilePath, 0),
            "mapped" => SKTypeface.FromData(data = SKData.Create(FilePath), 0),
            "mapped1" => SKTypeface.FromData(data = SKData.Create(FilePath), 1),
            _ => throw new ArgumentException(way),
        };
        var made = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        if (typeface is null) { o.WriteLine($"E {way}: no typeface"); return; }
        o.WriteLine(FormattableString.Invariant($"E {way}: family=\"{typeface.FamilyName}\" glyphs={typeface.GlyphCount} make={made:0.00}ms rss+={Rss() - before:0.0} data={data?.Size}"));
        var glyph = typeface.GetGlyph(0x1F4BE);
        at = Stopwatch.GetTimestamp();
        foreach (var size in new[] { 11f, 14.667f, 18f, 22f, 29.333f, 64f })
        {
            using var font = new SKFont(typeface, size) { Subpixel = true, Hinting = SKFontHinting.None };
            font.GetFontMetrics(out var m);
            var w = font.GetGlyphWidths(new[] { glyph }, out var b, null);
            o.WriteLine(FormattableString.Invariant($"E   {way} size={size} width={w[0]:0.00} box={b[0].Left:0.0},{b[0].Top:0.0},{b[0].Right:0.0},{b[0].Bottom:0.0} asc={-m.Ascent / size:0.000}"));
        }

        using var bitmap = new SKBitmap(400, 120);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using (var font = new SKFont(typeface, 14.667f) { Subpixel = true }) canvas.DrawText("\U0001F4BE\U0001F600", 4, 30, font, new SKPaint());
        using (var font = new SKFont(typeface, 64) { Subpixel = true }) canvas.DrawText("\U0001F4BE\U0001F600", 60, 80, font, new SKPaint());
        canvas.Flush();
        o.WriteLine(FormattableString.Invariant($"E   {way} drawn {Stopwatch.GetElapsedTime(at).TotalMilliseconds:0.00}ms rss+={Rss() - before:0.0} pixels={Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bitmap.GetPixelSpan()))[..12]}"));
        at = Stopwatch.GetTimestamp();
        var faces = new List<string>();
        using var face = new Face((_, tag) => { faces.Add(((uint)tag).ToString("X")); return typeface.TryGetTableData(tag, out var t) ? HarfBuzzSharp.Blob.FromStream(new MemoryStream(t)) : Blob.Empty; });
        using var shaper = new Font(face);
        using var buffer = new HarfBuzzSharp.Buffer { Direction = Direction.LeftToRight };
        buffer.AddUtf16("\U0001F4BE");
        buffer.GuessSegmentProperties();
        shaper.Shape(buffer);
        o.WriteLine(FormattableString.Invariant($"E   {way} shaped {Stopwatch.GetElapsedTime(at).TotalMilliseconds:0.00}ms glyph={buffer.GetGlyphInfoSpan()[0].Codepoint}/{glyph} advance={buffer.GetGlyphPositionSpan()[0].XAdvance} rss+={Rss() - before:0.0}"));
        using (var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(Path.Combine(Environment.GetEnvironmentVariable("TMP_PICTURES") ?? ".", "e-" + way + ".png"), encoded.ToArray());
        var footprint = Process.Start(new ProcessStartInfo("footprint", Environment.ProcessId.ToString()) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        foreach (var line in footprint.StandardOutput.ReadToEnd().Split('\n').Where(l => l.Contains("Footprint") || l.Contains("mapped file") || l.Contains("TOTAL"))) o.WriteLine("E     " + line.Trim());
        GC.KeepAlive(data);
    }

    private static double Rss()
    {
        using var p = Process.GetCurrentProcess();
        return p.WorkingSet64 / 1048576.0;
    }
}
