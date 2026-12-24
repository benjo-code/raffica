using System.Collections.Concurrent;
using SkiaSharp;

namespace Raffica.Fonts;

/// <summary>
/// The fallback faces read so far, by installed typeface and requested style. A face holds a copy of the whole font file (an emoji
/// or CJK font is tens of MB), so a typeface is read once, and once more at most: two faces of one collection can report the same
/// name and style and differ in their characters.
/// </summary>
internal sealed class FallbackFaceCache
{
    private const int MaxFacesPerKey = 2;

    private readonly ConcurrentDictionary<(string Family, int Weight, int Width, SKFontStyleSlant Slant, bool Bold, bool Italic), List<FontFace?>> _faces = new();

    /// <summary>A face of <paramref name="key"/> that has <paramref name="codepoint"/>, or null. <paramref name="read"/> reads the typeface found for that character.</summary>
    public FontFace? Find((string Family, int Weight, int Width, SKFontStyleSlant Slant, bool Bold, bool Italic) key, int codepoint, Func<FontFace?> read)
    {
        var faces = _faces.GetOrAdd(key, static _ => []);
        lock (faces)
        {
            foreach (var face in faces)
            {
                if (face is not null && face.Typeface.ContainsGlyph(codepoint))
                {
                    return face;
                }
            }

            if (faces.Count >= MaxFacesPerKey)
            {
                return null;
            }

            // A typeface that cannot be read counts too, so it is not tried for every character.
            var made = read();
            faces.Add(made);
            return made is not null && made.Typeface.ContainsGlyph(codepoint) ? made : null;
        }
    }
}
