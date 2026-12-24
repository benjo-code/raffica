using System.Globalization;
using System.Runtime.CompilerServices;
using Raffica.Sheets.Engine.Formats;

namespace Raffica.Sheets.Grid;

/// <summary>A piece of a text that stands in one line.</summary>
internal readonly record struct LineRange(int Start, int Length);

/// <summary>
/// Finds where a text breaks into lines: at line breaks, at spaces, and inside a word that is wider than the line. Keeps what it found; only as much of a
/// text is measured as the wanted lines need. One thread.
/// </summary>
internal sealed class TextWrapper(TextShaper shaper)
{
    private const int LeastChunk = 256;

    private readonly FrameCache<Key, LineRange[]> _known = new(KeyComparer.Instance);

    /// <summary>Makes room for the texts of a view with so many cells.</summary>
    public void Reserve(int cells) => _known.Limit = FrameCache<Key, LineRange[]>.LimitFor(cells);

    /// <summary>
    /// The first lines of <paramref name="text"/>. The results are kept by the instances <paramref name="value"/> and <paramref name="format"/>, which decide
    /// what the text is, so that a long text is not compared in each frame.
    /// </summary>
    public LineRange[] Wrap(string value, NumberFormat format, string text, FontSpec font, float size, float width, int maxLines)
    {
        var key = new Key(value, format, font.Family, font.Bold, font.Italic, size, width, maxLines);
        if (!_known.TryGet(key, out var lines))
        {
            lines = [.. Break(text, font, size, width, maxLines)];
            _known.Add(key, lines);
        }

        return lines;
    }

    private List<LineRange> Break(string text, FontSpec font, float size, float width, int maxLines)
    {
        var lines = new List<LineRange>();
        var chunk = (int)Math.Clamp(width / size * 8, LeastChunk, 8192);
        for (var start = 0; start <= text.Length && lines.Count < maxLines;)
        {
            var end = text.IndexOf('\n', start);
            end = end < 0 ? text.Length : end;
            if (start == end)
            {
                lines.Add(new LineRange(start, 0));
            }

            while (start < end && lines.Count < maxLines)
            {
                var stop = Math.Min(end, start + chunk);
                stop -= stop < end && char.IsHighSurrogate(text[stop - 1]) ? 1 : 0;
                start = BreakChunk(text, start, stop, stop == end, shaper.Advances(text.AsSpan(start, stop - start), font, size), width, maxLines, lines);
            }

            start = end + 1;
        }

        return lines;
    }

    /// <summary>Adds the lines of a measured piece and gives where the next line starts, which may be inside the piece: its end was not seen yet.</summary>
    private static int BreakChunk(string text, int from, int stop, bool isEnd, float[] advances, float width, int maxLines, List<LineRange> lines)
    {
        var line = from;
        while (line < stop && lines.Count < maxLines)
        {
            // The last place to break: the line ends at its first space and the next one starts behind the last.
            var (breakEnd, breakNext) = (-1, -1);
            var sum = 0f;
            var at = line;
            while (at < stop)
            {
                if (text[at] is ' ' or '\t')
                {
                    breakEnd = breakNext == at ? breakEnd : at;
                    sum += advances[at - from];
                    breakNext = ++at;
                    continue;
                }

                var next = at + StringInfo.GetNextTextElementLength(text.AsSpan(at, stop - at));
                var advance = 0f;
                for (var i = at; i < next; i++)
                {
                    advance += advances[i - from];
                }

                if (sum + advance > width && at > line)
                {
                    break;
                }

                sum += advance;
                at = next;
            }

            if (at < stop)
            {
                var atSpace = breakEnd > line;
                lines.Add(new LineRange(line, (atSpace ? breakEnd : at) - line));
                line = atSpace ? breakNext : at;
            }
            else if (isEnd || line == from)
            {
                lines.Add(new LineRange(line, stop - line));
                line = stop;
            }
            else
            {
                break;
            }
        }

        return line;
    }

    private readonly record struct Key(string Value, NumberFormat Format, string Family, bool Bold, bool Italic, float Size, float Width, int MaxLines);

    private sealed class KeyComparer : IEqualityComparer<Key>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals(Key x, Key y) =>
            ReferenceEquals(x.Value, y.Value) && ReferenceEquals(x.Format, y.Format) && x.Bold == y.Bold && x.Italic == y.Italic && x.Size.Equals(y.Size)
            && x.Width.Equals(y.Width) && x.MaxLines == y.MaxLines && string.Equals(x.Family, y.Family, StringComparison.Ordinal);

        public int GetHashCode(Key obj) => HashCode.Combine(
            RuntimeHelpers.GetHashCode(obj.Value), RuntimeHelpers.GetHashCode(obj.Format), obj.Bold, obj.Italic, obj.Size, obj.Width, obj.MaxLines);
    }
}
