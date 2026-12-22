using SkiaSharp;

namespace GridSpike;

/// <summary>
/// Shaped text per string and font, used by the render thread only (the UI thread never shapes). An entry is the text as one or
/// more <see cref="SKTextBlob"/> runs (a run per typeface: a character the cell font lacks, an emoji for instance, gets a fallback
/// face from the font manager) and its advance width in device pixels. The key is (text, font) at the current pixel size; a new
/// size (another screen scaling) clears the cache. Two generations bound the memory: when the current one holds
/// <see cref="GenerationSize"/> entries it becomes the old one and the entries of the generation before are disposed. A blob is
/// only used inside one draw, and the snapshot holds strings, never blobs, so nothing can use a disposed blob.
/// </summary>
public sealed class TextCache : IDisposable
{
    public const int GenerationSize = 8192;

    public sealed class Entry(SKTextBlob?[] runs, float[] runX, float width) : IDisposable
    {
        public readonly SKTextBlob?[] Runs = runs;
        public readonly float[] RunX = runX;
        public readonly float Width = width;

        public void Dispose() { foreach (var r in Runs) r?.Dispose(); }
    }

    readonly record struct Key(string Text, int Font);

    readonly object _lock = new();
    Dictionary<Key, Entry> _current = new(), _old = new();
    readonly SKTypeface[] _faces;
    readonly SKFont[] _fonts;
    readonly Dictionary<int, SKFont> _fallback = new();
    float _size = -1;

#if PROFILE
    public int Hits { get; private set; }
    public int Misses { get; private set; }
#endif
    public int Count { get { lock (_lock) return _current.Count + _old.Count; } }

    /// <param name="faces">The faces by font id (0 regular, 1 bold).</param>
    public TextCache(SKTypeface[] faces)
    {
        _faces = faces;
        _fonts = faces.Select(f => new SKFont(f) { Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.Normal, Subpixel = true }).ToArray();
    }

    /// <summary>The faces of a cell: Calibri (Excel's default), else Carlito (metric-compatible), else the system default.</summary>
    public static SKTypeface[] DefaultFaces()
    {
        var fm = SKFontManager.Default;
        SKTypeface? Pick(SKFontStyleWeight w)
        {
            foreach (var family in new[] { "Calibri", "Carlito" })
            {
                var t = fm.MatchFamily(family, new SKFontStyle(w, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
                if (t is not null && string.Equals(t.FamilyName, family, StringComparison.OrdinalIgnoreCase)) return t;
                t?.Dispose();
            }
            return null;
        }
        return [Pick(SKFontStyleWeight.Normal) ?? SKTypeface.Default, Pick(SKFontStyleWeight.Bold) ?? SKTypeface.FromFamilyName(null, SKFontStyle.Bold)];
    }

    public string FamilyName => _faces[0].FamilyName;

    /// <summary>Sets the pixel size of every font; a change clears the cache.</summary>
    public void SetSize(float pixels)
    {
        lock (_lock)
        {
            if (pixels == _size) return;
            _size = pixels;
            foreach (var f in _fonts) f.Size = pixels;
            foreach (var f in _fallback.Values) f.Size = pixels;
            Clear();
        }
    }

    public SKFont Font(int font) => _fonts[font];

    public Entry Get(string text, int font)
    {
        var key = new Key(text, font);
        lock (_lock)
        {
            if (_current.TryGetValue(key, out var e)) { Tally(true); return e; }
            if (_old.Remove(key, out e)) { _current[key] = e; Tally(true); return e; }
            Tally(false);
            e = Shape(text, font);
            if (_current.Count >= GenerationSize)
            {
                foreach (var dead in _old.Values) dead.Dispose();
                _old = _current;
                _current = new Dictionary<Key, Entry>();
            }
            _current[key] = e;
            return e;
        }
    }

    [System.Diagnostics.Conditional("PROFILE")]
    void Tally(bool hit)
    {
#if PROFILE
        if (hit) Hits++; else Misses++;
#endif
    }

    Entry Shape(string text, int fontId)
    {
        var font = _fonts[fontId];
        if (text.Length == 0) return new Entry([], [], 0);
        // the common case: every character is in the cell face
        if (font.ContainsGlyphs(text)) return Single(font, text, 0);
        // runs by face: the cell face where it has the glyph, else a fallback face the font manager picks for that character
        var runs = new List<SKTextBlob?>();
        var xs = new List<float>();
        float x = 0;
        int i = 0;
        while (i < text.Length)
        {
            var runFont = FontFor(font, fontId, CodeAt(text, i, out int len));
            int start = i;
            i += len;
            while (i < text.Length && FontFor(font, fontId, CodeAt(text, i, out len)) == runFont) i += len;
            var part = text.Substring(start, i - start);
            xs.Add(x);
            runs.Add(SKTextBlob.Create(part, runFont));
            x += runFont.MeasureText(part);
        }
        return new Entry([.. runs], [.. xs], x);
    }

    static int CodeAt(string s, int i, out int len)
    {
        if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { len = 2; return char.ConvertToUtf32(s[i], s[i + 1]); }
        len = 1;
        return s[i];
    }

    static Entry Single(SKFont font, string text, float x)
    {
        float w = font.MeasureText(text);
        var blob = SKTextBlob.Create(text, font);
        return new Entry([blob], [x], w);
    }

    SKFont FontFor(SKFont cell, int fontId, int codepoint)
    {
        if (cell.Typeface.ContainsGlyph(codepoint)) return cell;
        var t = SKFontManager.Default.MatchCharacter(cell.Typeface.FamilyName, cell.Typeface.FontStyle, null, codepoint);
        if (t is null) return cell;
        int key = (fontId << 24) ^ t.FamilyName.GetHashCode(StringComparison.Ordinal);
        if (_fallback.TryGetValue(key, out var f)) { t.Dispose(); return f; }
        f = new SKFont(t, cell.Size) { Edging = cell.Edging, Hinting = cell.Hinting, Subpixel = cell.Subpixel };
        _fallback[key] = f;
        return f;
    }

    void Clear()
    {
        foreach (var e in _current.Values) e.Dispose();
        foreach (var e in _old.Values) e.Dispose();
        _current = new();
        _old = new();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Clear();
            foreach (var f in _fonts) f.Dispose();
            foreach (var f in _fallback.Values) f.Dispose();
        }
    }

}
