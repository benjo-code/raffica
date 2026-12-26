using System.Globalization;
using System.Text;
using HarfBuzzSharp;
using Raffica.Fonts;
using SkiaSharp;
using Buffer = HarfBuzzSharp.Buffer;

namespace Raffica.Sheets.Grid;

/// <summary>
/// Shapes the text of cells with HarfBuzz, one run per face, and keeps the results. Control characters show nothing. A character
/// the font lacks takes a fallback face; the system is asked a bounded number of times, after that the character shows as missing.
/// All text is shown from left to right, right-to-left scripts too, as in Write (no bidirectional reordering). One thread.
/// </summary>
public sealed class TextShaper
{
    private const int WidthBucket = 16;
    private const float MaxSize = 10_000f;
    private const float MaxTextWidth = 1_000_000f;
    private const int MaxLookedAt = 8_192;
    private const int LookedAtPerEm = 8;
    private const int LookedAtLeast = 256;
    private const int MaxCachedChars = 4 * 1024 * 1024;
    private const int MaxQueriesPerShape = 16;
    private const int MaxUnansweredQueries = 256;

    private readonly FontCatalog _fonts;
    private readonly List<(FontFace Face, bool Bold, bool Italic)> _fallbacks = [];
    private readonly HashSet<(int Codepoint, bool Bold, bool Italic)> _unanswered = [];
    private Dictionary<Key, ShapedText> _current = new(KeyComparer.Instance);
    private Dictionary<Key, ShapedText> _previous = new(KeyComparer.Instance);
    private int _currentChars;
    private int _queries;
    private int _limit = FrameCache<Key, ShapedText>.LimitFor(0);

    public TextShaper(FontCatalog fonts)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        _fonts = fonts;
    }

    /// <summary>
    /// The text in one line. Of a long text only the start is shaped: it ends after the cluster that passes
    /// <paramref name="maxWidth"/>, which is rounded up to a step of 16 pixels. No more characters are looked at than
    /// eight for each em of that width and 256, at most 8,192, so a text of characters without width is cut too.
    /// </summary>
    public ShapedText Shape(ReadOnlySpan<char> text, FontSpec font, float sizePx, float maxWidth) => Shape(text, null, font, sizePx, maxWidth, keep: true);

    /// <inheritdoc cref="Shape(ReadOnlySpan{char}, FontSpec, float, float)"/>
    /// <remarks>The string is kept with the result instead of a copy of its characters.</remarks>
    public ShapedText Shape(string text, FontSpec font, float sizePx, float maxWidth) => Shape(text, font, sizePx, maxWidth, keep: true);

    /// <summary>How many texts were shaped and not found in the cache.</summary>
    internal long ShapeCount { get; private set; }

    /// <summary>Makes room for the texts of a view with so many cells.</summary>
    internal void Reserve(int cells) => _limit = FrameCache<Key, ShapedText>.LimitFor(cells);

    /// <summary>With <paramref name="keep"/> false the result is not kept: for a text that is only measured on the way to the one that is shown.</summary>
    internal ShapedText Shape(string text, FontSpec font, float sizePx, float maxWidth, bool keep)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Shape(text, text, font, sizePx, maxWidth, keep);
    }

    /// <summary>The text is all of <paramref name="whole"/>, or characters of a caller that has no string of them.</summary>
    private ShapedText Shape(ReadOnlySpan<char> text, string? whole, FontSpec font, float sizePx, float maxWidth, bool keep)
    {
        ArgumentNullException.ThrowIfNull(font);
        var size = float.IsFinite(sizePx) && sizePx > 0 ? Math.Min(sizePx, MaxSize) : 0f;
        var limit = maxWidth > 0 ? Math.Min(maxWidth, MaxTextWidth) : 0f;
        var bucket = (int)MathF.Ceiling(limit / WidthBucket) * WidthBucket;

        // Everything that depends on the text depends on these characters only, so they are the key: two more than may be
        // shaped, to see whether a cluster goes on.
        var cap = size > 0 ? (int)Math.Min(MaxLookedAt, (bucket / size * LookedAtPerEm) + LookedAtLeast) : 0;
        text = text[..Math.Min(text.Length, cap + 2)];

        var probe = new Probe(text, font.Family, font.Bold, font.Italic, size, bucket);
        var lookup = _current.GetAlternateLookup<Probe>();
        if (lookup.TryGetValue(probe, out var known))
        {
            return known;
        }

        if (!_previous.GetAlternateLookup<Probe>().TryGetValue(probe, out var shaped))
        {
            ShapeCount++;
            shaped = Make(text, cap, font, size, bucket);
            if (!keep || !shaped.IsComplete)
            {
                return shaped;
            }
        }

        if (_current.Count >= _limit || _currentChars >= MaxCachedChars)
        {
            (_previous, _current) = (_current, _previous);
            _current.Clear();
            _currentChars = 0;
        }

        // A string that is longer than what was looked at is not held on to.
        _current[new Key(whole?.Length == text.Length ? whole : text.ToString(), font.Family, font.Bold, font.Italic, size, bucket)] = shaped;
        _currentChars += text.Length;
        return shaped;
    }

    /// <summary>The width of the widest digit in whole pixels, the unit of column widths.</summary>
    public float MaxDigitWidth(FontSpec font, float sizePx)
    {
        var widest = 0f;
        for (var digit = '0'; digit <= '9'; digit++)
        {
            widest = Math.Max(widest, Shape([digit], font, sizePx, MaxTextWidth).Width);
        }

        return MathF.Round(widest, MidpointRounding.AwayFromZero);
    }

    /// <summary>The advance that belongs to each character of the text, to find where a line breaks. Not kept.</summary>
    internal float[] Advances(ReadOnlySpan<char> text, FontSpec font, float sizePx)
    {
        if (text.IsEmpty || !float.IsFinite(sizePx) || sizePx <= 0)
        {
            return new float[text.Length];
        }

        using var buffer = new Buffer();
        var queries = 0;
        var face = _fonts.Resolve(font.Family, font.Bold, font.Italic);
        return Arrange(text, face, font, Math.Min(sizePx, MaxSize), buffer, ref queries).Advances;
    }

    private ShapedText Make(ReadOnlySpan<char> text, int cap, FontSpec font, float size, int maxWidth)
    {
        var face = _fonts.Resolve(font.Family, font.Bold, font.Italic);
        if (size <= 0 || text.IsEmpty)
        {
            return new ShapedText([], 0, face.Ascent * size, face.Descent * size, false, []);
        }

        using var buffer = new Buffer();
        var queries = 0;
        var limit = text.Length <= cap ? text.Length : Boundary(text, cap);
        var looked = text[..limit];

        // Shape a start of the text and take a longer one until it passes the width; the rest is never looked at.
        var wanted = (int)Math.Min(looked.Length, (maxWidth / size * 4) + 16);
        int end;
        Line line;
        while (true)
        {
            end = ClusterEnd(looked, wanted);
            line = Arrange(looked[..end], face, font, size, buffer, ref queries);
            if (end == looked.Length || line.Width > maxWidth)
            {
                break;
            }

            wanted = (int)Math.Min(looked.Length, end * 2L);
        }

        if (line.Width > maxWidth)
        {
            var width = 0f;
            var cut = 0;
            while (cut < end && width <= maxWidth)
            {
                var next = cut + StringInfo.GetNextTextElementLength(text[cut..end]);
                for (; cut < next; cut++)
                {
                    width += line.Advances[cut];
                }
            }

            if (cut < end)
            {
                end = cut;
                line = Arrange(text[..end], face, font, size, buffer, ref queries);
            }
        }

        var ascent = face.Ascent;
        var descent = face.Descent;
        var runs = new List<(SKTextBlob, float)>(line.Segments.Count);
        var glyphs = new List<ushort>();
        var x = 0f;
        foreach (var segment in line.Segments)
        {
            ascent = Math.Max(ascent, segment.Face.Ascent);
            descent = Math.Max(descent, segment.Face.Descent);
            var (blob, width) = Build(text[segment.Start..segment.End], segment.Face, size, buffer, glyphs);
            if (blob is not null)
            {
                runs.Add((blob, x));
            }

            x += width;
        }

        return new ShapedText(runs, x, ascent * size, descent * size, end < text.Length, glyphs) { IsComplete = queries <= MaxQueriesPerShape };
    }

    // The last end of a grapheme cluster at or before cap; inside a cluster longer than that, cap itself.
    private static int Boundary(ReadOnlySpan<char> text, int cap)
    {
        var end = 0;
        while (end < cap)
        {
            var next = end + StringInfo.GetNextTextElementLength(text[end..]);
            if (next > cap)
            {
                break;
            }

            end = next;
        }

        if (end > 0)
        {
            return end;
        }

        return char.IsSurrogatePair(text[cap - 1], text[cap]) ? cap - 1 : cap;
    }

    // The first end of a grapheme cluster at or after wanted.
    private static int ClusterEnd(ReadOnlySpan<char> text, int wanted)
    {
        var end = 0;
        while (end < wanted)
        {
            end += StringInfo.GetNextTextElementLength(text[end..]);
        }

        return end;
    }

    /// <summary>Splits the text into runs of one face and measures the advance that belongs to each character.</summary>
    private Line Arrange(ReadOnlySpan<char> text, FontFace face, FontSpec font, float size, Buffer buffer, ref int queries)
    {
        var advances = new float[text.Length];
        var missing = new bool[text.Length];
        var anyMissing = Measure(text, 0, face, size, buffer, advances, missing);

        var segments = new List<Segment>();
        if (!anyMissing)
        {
            segments.Add(new Segment(face, 0, text.Length));
        }
        else
        {
            for (var start = 0; start < text.Length;)
            {
                var end = start + StringInfo.GetNextTextElementLength(text[start..]);
                var chosen = face;
                if (missing.AsSpan(start, end - start).Contains(true))
                {
                    _ = Rune.DecodeFromUtf16(text[start..end], out var first, out _);
                    chosen = Fallback(first.Value, font.Bold, font.Italic, ref queries) ?? face;
                }

                if (segments.Count > 0 && ReferenceEquals(segments[^1].Face, chosen))
                {
                    segments[^1] = segments[^1] with { End = end };
                }
                else
                {
                    segments.Add(new Segment(chosen, start, end));
                }

                start = end;
            }

            JoinNeutrals(segments, text, face);
            foreach (var segment in segments)
            {
                if (!ReferenceEquals(segment.Face, face))
                {
                    Array.Clear(advances, segment.Start, segment.End - segment.Start);
                    Measure(text[segment.Start..segment.End], segment.Start, segment.Face, size, buffer, advances, missing);
                }
            }
        }

        var width = 0f;
        foreach (var advance in advances)
        {
            width += advance;
        }

        return new Line(segments, advances, width);
    }

    // Spaces and punctuation between two runs of one fallback face go to that face when it has them, so that they are shaped
    // and drawn with it, in one run.
    private static void JoinNeutrals(List<Segment> segments, ReadOnlySpan<char> text, FontFace face)
    {
        for (var i = segments.Count - 2; i > 0; i--)
        {
            var (before, middle, after) = (segments[i - 1], segments[i], segments[i + 1]);
            if (ReferenceEquals(middle.Face, face) && ReferenceEquals(before.Face, after.Face) && IsNeutral(text[middle.Start..middle.End], before.Face))
            {
                segments[i - 1] = before with { End = after.End };
                segments.RemoveRange(i, 2);
                i--;
            }
        }
    }

    private static bool IsNeutral(ReadOnlySpan<char> text, FontFace fallback)
    {
        foreach (var c in text)
        {
            if (!(char.IsWhiteSpace(c) || char.IsPunctuation(c)) || char.IsControl(c) || !fallback.Typeface.ContainsGlyph(c))
            {
                return false;
            }
        }

        return true;
    }

    private FontFace? Fallback(int codepoint, bool bold, bool italic, ref int queries)
    {
        // A face found before serves every other character it has, without a question to the system.
        foreach (var known in _fallbacks)
        {
            if (known.Bold == bold && known.Italic == italic && known.Face.Typeface.ContainsGlyph(codepoint))
            {
                return known.Face;
            }
        }

        if (_queries >= MaxUnansweredQueries || _unanswered.Contains((codepoint, bold, italic)))
        {
            return null;
        }

        // Counted past the limit too: that tells the caller that this text is not finished.
        if (++queries > MaxQueriesPerShape)
        {
            return null;
        }

        var found = _fonts.ResolveFallback(codepoint, bold, italic);
        if (found is null || !found.Typeface.ContainsGlyph(codepoint))
        {
            _unanswered.Add((codepoint, bold, italic));
            _queries++;
            return null;
        }

        _fallbacks.Add((found, bold, italic));
        return found;
    }

    private static void Run(ReadOnlySpan<char> text, FontFace face, Buffer buffer)
    {
        buffer.ClearContents();

        // Set before the guess, which keeps it: a right-to-left script would turn the digits of its run around.
        buffer.Direction = Direction.LeftToRight;

        // A mark keeps its own cluster also after a character without width, as the grapheme clusters here have it.
        buffer.ClusterLevel = ClusterLevel.MonotoneCharacters;
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        face.Shaper.Shape(buffer);
    }

    private static float Factor(FontFace face, float size)
    {
        face.Shaper.GetScale(out var scale, out _);
        return scale > 0 ? size / scale : 0f;
    }

    private static bool Shows(ReadOnlySpan<char> text, uint cluster) =>
        cluster < (uint)text.Length && text[(int)cluster] is var c && !char.IsControl(c) && c is not ('\u2028' or '\u2029');

    // Adds the advance of each cluster at its first character (offset on) and marks the characters that have no glyph.
    private static bool Measure(ReadOnlySpan<char> text, int offset, FontFace face, float size, Buffer buffer, float[] advances, bool[] missing)
    {
        Run(text, face, buffer);
        var infos = buffer.GetGlyphInfoSpan();
        var positions = buffer.GetGlyphPositionSpan();
        var factor = Factor(face, size);
        var any = false;
        for (var i = 0; i < infos.Length; i++)
        {
            var cluster = infos[i].Cluster;
            if (!Shows(text, cluster))
            {
                continue;
            }

            advances[offset + (int)cluster] += positions[i].XAdvance * factor;
            if (infos[i].Codepoint == 0)
            {
                missing[offset + (int)cluster] = true;
                any = true;
            }
        }

        return any;
    }

    private static (SKTextBlob? Blob, float Width) Build(ReadOnlySpan<char> text, FontFace face, float size, Buffer buffer, List<ushort> drawn)
    {
        Run(text, face, buffer);
        var infos = buffer.GetGlyphInfoSpan();
        var positions = buffer.GetGlyphPositionSpan();
        var count = 0;
        foreach (var info in infos)
        {
            count += Shows(text, info.Cluster) ? 1 : 0;
        }

        if (count == 0)
        {
            return (null, 0);
        }

        using var font = new SKFont(face.Typeface, size)
        {
            Subpixel = true,
            Hinting = SKFontHinting.None,
            Edging = SKFontEdging.SubpixelAntialias,
        };
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(font, count);
        var glyphs = run.Glyphs;
        var points = run.Positions;
        var factor = Factor(face, size);
        var pen = 0f;
        var next = 0;
        for (var i = 0; i < infos.Length; i++)
        {
            if (!Shows(text, infos[i].Cluster))
            {
                continue;
            }

            glyphs[next] = (ushort)infos[i].Codepoint;
            drawn.Add(glyphs[next]);
            points[next] = new SKPoint(pen + (positions[i].XOffset * factor), -positions[i].YOffset * factor);
            pen += positions[i].XAdvance * factor;
            next++;
        }

        return (builder.Build(), pen);
    }

    private readonly record struct Segment(FontFace Face, int Start, int End);

    private readonly record struct Line(List<Segment> Segments, float[] Advances, float Width);

    private readonly record struct Key(string Text, string Family, bool Bold, bool Italic, float Size, int Bucket);

    // A key over the caller's characters, so a text that is in the cache costs no copy.
    private readonly ref struct Probe(ReadOnlySpan<char> text, string family, bool bold, bool italic, float size, int bucket)
    {
        public ReadOnlySpan<char> Text { get; } = text;

        public string Family { get; } = family;

        public bool Bold { get; } = bold;

        public bool Italic { get; } = italic;

        public float Size { get; } = size;

        public int Bucket { get; } = bucket;
    }

    private sealed class KeyComparer : IEqualityComparer<Key>, IAlternateEqualityComparer<Probe, Key>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals(Key x, Key y) => x == y;

        public int GetHashCode(Key obj) => Hash(obj.Text, obj.Family, obj.Bold, obj.Italic, obj.Size, obj.Bucket);

        public bool Equals(Probe alternate, Key other) =>
            alternate.Bold == other.Bold && alternate.Italic == other.Italic && alternate.Size.Equals(other.Size) && alternate.Bucket == other.Bucket
            && string.Equals(alternate.Family, other.Family, StringComparison.Ordinal) && alternate.Text.SequenceEqual(other.Text);

        public int GetHashCode(Probe alternate) => Hash(alternate.Text, alternate.Family, alternate.Bold, alternate.Italic, alternate.Size, alternate.Bucket);

        public Key Create(Probe alternate) =>
            new(alternate.Text.ToString(), alternate.Family, alternate.Bold, alternate.Italic, alternate.Size, alternate.Bucket);

        private static int Hash(ReadOnlySpan<char> text, string family, bool bold, bool italic, float size, int bucket) =>
            HashCode.Combine(string.GetHashCode(text, StringComparison.Ordinal), family, bold, italic, size, bucket);
    }
}
