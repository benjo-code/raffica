#:property PublishAot=false
#:package HarfBuzzSharp@8.3.1.3
#:package HarfBuzzSharp.NativeAssets.Linux@8.3.1.3

// Makes the four spine words of the title bar as path geometries (milestone 1.3.2, spec 2026-12-09-shell-redesign-b1-design.md,
// sections 3 and 5): Write, Sheets, PDF and Slides in Barlow Semi Condensed Bold Italic at 18 px, the only place that weight and
// style appear, so the shell draws them as outlines and ships no fifth font file.
//   dotnet run tools/spine-words.cs -- generate --font <ttf> --out <axaml>   writes the resource dictionary
//   dotnet run tools/spine-words.cs -- --check [--font <ttf>]               makes it in memory and compares it with
//                                                                            src/Raffica.Shell/Styles/SpineWords.axaml
// Exit 0 written or equal, 1 different, 2 bad input (usage, a missing file, a font that is not the pinned one, a failed download).
// Run from the repository root (--root <dir> names another one). `--check` without --font downloads the pinned font file (the
// only use of the network); the font is a design-time input and is not in the repository.
//
// Each word is shaped by HarfBuzz with kerning on, in font units. Each glyph's outline is read from the font's own glyf table
// (simple glyphs and composites made of offset components): whole font units, the implied on-curve points between two control
// points halves. The outline is not taken from Skia (SKFont.GetGlyphPath, as first planned): Skia hands on the outline of the
// system's font engine, FreeType on Linux rounds it to 1/1024 em and DirectWrite on Windows to floats with the quadratics raised to
// cubics, so the same font gave other bytes on the two systems and the CI check on Linux could not pass (milestone 1.3.2, task 2).
// The outline read here is the one Skia gives on Windows: each contour is written in one form (the closing line left to Z, no line
// of no length, starting at its topmost, then leftmost on-curve point), and so written, DirectWrite's outline gave the same bytes.
// Every coordinate is scaled to 18 px in decimal arithmetic and rounded to 1/100 px (half away from zero), written in invariant
// culture, so every run on every system gives the same bytes. Coordinates are px: x from the left end of the word's advance, y down
// with the baseline at y = 13. The paths are filled nonzero (F1): the contours of this font overlap. Each word's advance width is
// written as a comment before its geometry.

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HarfBuzzSharp;

const string FontUrl = "https://raw.githubusercontent.com/google/fonts/1179807583d55291a13604e30b6affd988d08bb4/ofl/barlowsemicondensed/BarlowSemiCondensed-BoldItalic.ttf";
const string FontSha256 = "65270ba022e056074b0b8f4a9e51a03b0df2e10d04700dcd0a792e524a87bced";

var root = ".";
string? verb = null;
string? fontPath = null;
string? outPath = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--root" when i + 1 < args.Length:
            root = args[++i];
            break;
        case "--font" when i + 1 < args.Length:
            fontPath = args[++i];
            break;
        case "--out" when i + 1 < args.Length:
            outPath = args[++i];
            break;
        case "--check" or "check":
            verb = "check";
            break;
        case "generate":
            verb = "generate";
            break;
        default:
            return Usage();
    }
}

if (verb is null || (verb == "generate") != (outPath is not null) || (verb == "generate" && fontPath is null))
{
    return Usage();
}

byte[] font;
try
{
    font = fontPath is not null ? File.ReadAllBytes(fontPath) : await Download();
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
{
    Console.Error.WriteLine($"cannot read the font: {e.Message}");
    return 2;
}

var hash = Convert.ToHexStringLower(SHA256.HashData(font));
if (hash != FontSha256)
{
    Console.Error.WriteLine($"the font is not the pinned file (SHA-256 {hash}, expected {FontSha256} of {FontUrl})");
    return 2;
}

string text;
try
{
    text = SpineWords.Make(font, hash);
}
catch (InvalidDataException e)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
if (verb == "generate")
{
    File.WriteAllBytes(outPath!, bytes);
    Console.WriteLine($"wrote {outPath}");
    return 0;
}

var committed = Path.Combine(root, "src", "Raffica.Shell", "Styles", "SpineWords.axaml");
if (!File.Exists(committed))
{
    Console.Error.WriteLine($"missing {committed} (run from the repository root)");
    return 2;
}

if (!File.ReadAllBytes(committed).AsSpan().SequenceEqual(bytes))
{
    Console.Error.WriteLine($"{Path.GetRelativePath(root, committed)}: not what tools/spine-words.cs makes (run it with generate)");
    return 1;
}

Console.WriteLine("the spine words are up to date");
return 0;

static async Task<byte[]> Download()
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("raffica-spine-words");
    return await http.GetByteArrayAsync(FontUrl);
}

static int Usage()
{
    Console.Error.WriteLine("usage: dotnet run tools/spine-words.cs -- generate --font <ttf> --out <axaml> | --check [--font <ttf>]  [--root <dir>]");
    return 2;
}
internal static class SpineWords
{
    /// <summary>The size of the words in px, and the baseline's y within the geometry.</summary>
    private const decimal Size = 18m;
    private const decimal Baseline = 13m;

    private static readonly (string Key, string Text)[] Words = [("Write", "Write"), ("Sheets", "Sheets"), ("Pdf", "PDF"), ("Slides", "Slides")];

    /// <summary>The whole resource dictionary, with LF line ends.</summary>
    public static string Make(byte[] font, string hash)
    {
        var glyphs = new GlyfTable(font);
        using var blob = Blob.FromStream(new MemoryStream(font));
        using var face = new Face(blob, 0);
        using var shaper = new HarfBuzzSharp.Font(face);
        var upem = face.UnitsPerEm;
        if (upem != glyphs.UnitsPerEm)
        {
            throw new InvalidDataException("HarfBuzz and the head table name different units per em.");
        }

        shaper.SetScale(upem, upem);
        shaper.SetFunctionsOpenType();

        var sb = new StringBuilder();
        sb.Append("<ResourceDictionary xmlns=\"https://github.com/avaloniaui\"\n");
        sb.Append("                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n");
        sb.Append("  <!--\n");
        sb.Append("    Generated by tools/spine-words.cs (verb generate; CI runs its check, which fails when this file differs); do not edit.\n");
        sb.Append("    The four words of the spine label in Barlow Semi Condensed Bold Italic at 18 px (SIL Open\n");
        sb.Append("    Font License 1.1, third-party/barlow-semi-condensed), shaped with kerning, as outlines in px: x from the left end of the\n");
        sb.Append("    advance, y down with the baseline at y = 13, filled nonzero. Font: google/fonts at commit\n");
        sb.Append("    1179807583d55291a13604e30b6affd988d08bb4, ofl/barlowsemicondensed/BarlowSemiCondensed-BoldItalic.ttf,\n");
        sb.Append(CultureInfo.InvariantCulture, $"    SHA-256 {hash}. It is a design-time input and is not shipped.\n");
        sb.Append("  -->\n");
        foreach (var (key, text) in Words)
        {
            var (path, advance) = Word(text, shaper, glyphs);
            sb.Append(CultureInfo.InvariantCulture, $"  <!-- Raffica.Geometry.Spine.{key}: advance {Number(advance)} px -->\n");
            sb.Append(CultureInfo.InvariantCulture, $"  <StreamGeometry x:Key=\"Raffica.Geometry.Spine.{key}\">{path}</StreamGeometry>\n");
        }

        sb.Append("</ResourceDictionary>\n");
        return sb.ToString();
    }

    private static (string Path, decimal Advance) Word(string text, HarfBuzzSharp.Font shaper, GlyfTable glyphs)
    {
        using var buffer = new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(text);
        // Fixed, never the process locale: the font has locl lookups (TRK, AZE, CRT, CAT, ROM) that could swap a glyph.
        buffer.Direction = Direction.LeftToRight;
        buffer.Script = Script.Latin;
        buffer.Language = new Language("en");
        shaper.Shape(buffer, new Feature(Tag.Parse("kern"), 1u));

        var infos = buffer.GetGlyphInfoSpan().ToArray();
        var positions = buffer.GetGlyphPositionSpan().ToArray();
        var sb = new StringBuilder("F1");
        var pen = 0;
        for (var g = 0; g < infos.Length; g++)
        {
            // HarfBuzz and the glyf table count y up; the path counts it down.
            var origin = new Pt(pen + positions[g].XOffset, -positions[g].YOffset);
            foreach (var contour in glyphs.Contours((int)infos[g].Codepoint))
            {
                Append(sb, Canonical(contour, origin), glyphs.UnitsPerEm);
            }

            pen += positions[g].XAdvance;
        }

        return (sb.ToString(), Px(pen, glyphs.UnitsPerEm));
    }

    private static void Append(StringBuilder sb, (Pt Start, List<Segment> Segments) contour, int upem)
    {
        var (start, segments) = contour;
        sb.Append(" M").Append(Text(start));
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            if (s.Control is { } control)
            {
                sb.Append(" Q").Append(Text(control)).Append(' ').Append(Text(s.End));
            }
            else if (i < segments.Count - 1)
            {
                sb.Append(" L").Append(Text(s.End));
            }
        }

        sb.Append(" Z");

        string Text(Pt p) => Number(Px(p.X, upem)) + " " + Number(Baseline + Px(p.Y, upem));
    }

    /// <summary>
    /// One TrueType contour (points with their on-curve flag, y up) as a closed cycle of lines and quadratic curves, y down, moved
    /// to <paramref name="origin"/>: no line of no length, starting at the topmost, then leftmost on-curve point. The list ends on
    /// its own start, so a last line is left to Z and a last curve is written before it.
    /// </summary>
    private static (Pt Start, List<Segment> Segments) Canonical(IReadOnlyList<(int X, int Y, bool On)> points, Pt origin)
    {
        Pt At(int i) => new(origin.X + points[i].X, origin.Y - points[i].Y);
        static Pt Mid(Pt a, Pt b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

        var n = points.Count;
        Pt start;
        int first;
        if (points[0].On)
        {
            (start, first) = (At(0), 1);
        }
        else if (points[n - 1].On)
        {
            (start, first) = (At(n - 1), 0);
            n--;
        }
        else
        {
            (start, first) = (Mid(At(n - 1), At(0)), 0);
        }

        var cycle = new List<Segment>();
        Pt? control = null;
        for (var k = first; k <= n; k++)
        {
            // k == n closes the contour back to its start (the start's control point, if any, is still pending).
            var (on, p) = k == n ? (true, start) : (points[k].On, At(k));
            if (!on)
            {
                if (control is { } previous)
                {
                    cycle.Add(new Segment(previous, Mid(previous, p)));
                }

                control = p;
                continue;
            }

            cycle.Add(new Segment(control, p));
            control = null;
        }

        var kept = new List<Segment>();
        for (var i = 0; i < cycle.Count; i++)
        {
            var from = i == 0 ? start : cycle[i - 1].End;
            if (cycle[i].Control is not null || cycle[i].End != from)
            {
                kept.Add(cycle[i]);
            }
        }

        if (kept.Count == 0)
        {
            return (start, kept);
        }

        Pt StartOf(int i) => kept[(i + kept.Count - 1) % kept.Count].End;
        var best = 0;
        for (var i = 1; i < kept.Count; i++)
        {
            var (a, b) = (StartOf(i), StartOf(best));
            if (a.Y < b.Y || (a.Y == b.Y && a.X < b.X))
            {
                best = i;
            }
        }

        return (StartOf(best), kept.Skip(best).Concat(kept.Take(best)).ToList());
    }

    private static decimal Px(decimal units, int upem) => units * Size / upem;

    private static string Number(decimal px)
    {
        var rounded = Math.Round(px, 2, MidpointRounding.AwayFromZero);
        return rounded == 0 ? "0" : rounded.ToString("0.##", CultureInfo.InvariantCulture);
    }
}

/// <summary>A point in font units, x right and y down.</summary>
internal readonly record struct Pt(decimal X, decimal Y);

/// <summary>A line (no control point) or a quadratic curve to <see cref="End"/>.</summary>
internal readonly record struct Segment(Pt? Control, Pt End);

/// <summary>The outlines of a TrueType font from its head, maxp, loca and glyf tables.</summary>
internal sealed class GlyfTable
{
    private const int MaxDepth = 8;

    private readonly byte[] _font;
    private readonly int _glyf;
    private readonly int _loca;
    private readonly bool _longLoca;
    private readonly int _glyphs;

    public GlyfTable(byte[] font)
    {
        _font = font;
        var tables = new Dictionary<string, int>(StringComparer.Ordinal);
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var record = 12 + (i * 16);
            tables[Encoding.ASCII.GetString(font, record, 4)] = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
        }

        if (!tables.TryGetValue("glyf", out _glyf) || !tables.TryGetValue("loca", out _loca))
        {
            throw new InvalidDataException("the font has no glyf outlines");
        }

        var head = tables["head"];
        UnitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(head + 18));
        _longLoca = BinaryPrimitives.ReadInt16BigEndian(font.AsSpan(head + 50)) == 1;
        _glyphs = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(tables["maxp"] + 4));
    }

    public int UnitsPerEm { get; }

    /// <summary>The contours of a glyph: each a list of points in font units (y up) with their on-curve flag.</summary>
    public List<List<(int X, int Y, bool On)>> Contours(int glyph, int dx = 0, int dy = 0, int depth = 0)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException($"glyph {glyph} is a composite nested deeper than {MaxDepth} levels");
        }

        if (glyph < 0 || glyph >= _glyphs)
        {
            throw new InvalidDataException($"glyph {glyph} is not in the font");
        }

        var start = _glyf + Loca(glyph);
        var end = _glyf + Loca(glyph + 1);
        var contours = new List<List<(int X, int Y, bool On)>>();
        if (end <= start)
        {
            return contours;
        }

        var span = _font.AsSpan(start, end - start);
        var count = BinaryPrimitives.ReadInt16BigEndian(span);
        if (count < 0)
        {
            Composite(span, dx, dy, depth, contours);
            return contours;
        }

        var ends = new int[count];
        for (var c = 0; c < count; c++)
        {
            ends[c] = BinaryPrimitives.ReadUInt16BigEndian(span[(10 + (c * 2))..]);
        }

        var total = count == 0 ? 0 : ends[^1] + 1;
        var p = 10 + (count * 2);
        p += 2 + BinaryPrimitives.ReadUInt16BigEndian(span[p..]); // the instructions are skipped
        var flags = new byte[total];
        for (var i = 0; i < total;)
        {
            var flag = span[p++];
            flags[i++] = flag;
            if ((flag & 0x08) != 0)
            {
                for (var r = span[p++]; r > 0; r--)
                {
                    flags[i++] = flag;
                }
            }
        }

        var xs = Coordinates(span, ref p, flags, shortBit: 0x02, sameBit: 0x10);
        var ys = Coordinates(span, ref p, flags, shortBit: 0x04, sameBit: 0x20);
        var first = 0;
        foreach (var last in ends)
        {
            var contour = new List<(int X, int Y, bool On)>();
            for (var i = first; i <= last; i++)
            {
                contour.Add((xs[i] + dx, ys[i] + dy, (flags[i] & 0x01) != 0));
            }

            if (contour.Count > 0)
            {
                contours.Add(contour);
            }

            first = last + 1;
        }

        return contours;
    }

    private void Composite(ReadOnlySpan<byte> span, int dx, int dy, int depth, List<List<(int X, int Y, bool On)>> contours)
    {
        var p = 10;
        while (true)
        {
            var flags = BinaryPrimitives.ReadUInt16BigEndian(span[p..]);
            var component = BinaryPrimitives.ReadUInt16BigEndian(span[(p + 2)..]);
            p += 4;
            int x, y;
            if ((flags & 0x0001) != 0)
            {
                (x, y) = (BinaryPrimitives.ReadInt16BigEndian(span[p..]), BinaryPrimitives.ReadInt16BigEndian(span[(p + 2)..]));
                p += 4;
            }
            else
            {
                (x, y) = ((sbyte)span[p], (sbyte)span[p + 1]);
                p += 2;
            }

            // Only offsets: matched points and scaled or turned components never occur in the four words and are refused.
            if ((flags & 0x0002) == 0 || (flags & (0x0008 | 0x0040 | 0x0080)) != 0)
            {
                throw new InvalidDataException("a composite glyph has a component this tool does not place (point matching or a scale)");
            }

            contours.AddRange(Contours(component, dx + x, dy + y, depth + 1));
            if ((flags & 0x0020) == 0)
            {
                return;
            }
        }
    }

    private static int[] Coordinates(ReadOnlySpan<byte> span, ref int p, byte[] flags, int shortBit, int sameBit)
    {
        var values = new int[flags.Length];
        var value = 0;
        for (var i = 0; i < flags.Length; i++)
        {
            if ((flags[i] & shortBit) != 0)
            {
                var delta = span[p++];
                value += (flags[i] & sameBit) != 0 ? delta : -delta;
            }
            else if ((flags[i] & sameBit) == 0)
            {
                value += BinaryPrimitives.ReadInt16BigEndian(span[p..]);
                p += 2;
            }

            values[i] = value;
        }

        return values;
    }

    private int Loca(int glyph) => _longLoca
        ? (int)BinaryPrimitives.ReadUInt32BigEndian(_font.AsSpan(_loca + (glyph * 4)))
        : BinaryPrimitives.ReadUInt16BigEndian(_font.AsSpan(_loca + (glyph * 2))) * 2;
}
