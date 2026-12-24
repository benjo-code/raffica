using System.Collections.Concurrent;
using SkiaSharp;

namespace Raffica.Fonts;

/// <summary>The installed fonts of the operating system, through Skia's font manager.</summary>
internal sealed class SkiaSystemFonts : ISystemFonts
{
    // Many characters come from the same font, and a face holds a copy of the whole font file (an emoji or CJK font is tens of MB),
    // so a fallback face is read once for each font and requested style.
    private readonly ConcurrentDictionary<(string Family, int Weight, int Width, SKFontStyleSlant Slant, bool Bold, bool Italic), Lazy<FontFace?>> _fallbackFaces = new();

    public FontFace? Match(string family, bool bold, bool italic)
    {
        try
        {
            var style = StyleOf(bold, italic);
            var typeface = SKFontManager.Default.MatchFamily(family, style);
            if (typeface is null)
            {
                return null;
            }

            // Some font managers answer an unknown family with their default font; that is not the family asked for.
            if (!string.Equals(typeface.FamilyName, family, StringComparison.OrdinalIgnoreCase))
            {
                typeface.Dispose();
                return null;
            }

            return FontFace.FromTypeface(typeface, family, bold, italic);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    public FontFace? MatchCharacter(int codepoint, bool bold, bool italic)
    {
        try
        {
            using var typeface = SKFontManager.Default.MatchCharacter(null, StyleOf(bold, italic), null, codepoint);

            // A font manager may answer its default font for a character it has no font for.
            if (typeface is null || !typeface.ContainsGlyph(codepoint))
            {
                return null;
            }

            var key = (typeface.FamilyName, typeface.FontWeight, typeface.FontWidth, typeface.FontSlant, bold, italic);
            var face = _fallbackFaces.GetOrAdd(key, _ => new Lazy<FontFace?>(() => FontFace.FromTypeface(typeface, typeface.FamilyName, bold, italic))).Value;

            // Two faces of one collection can report the same name and style and differ in their characters.
            return face is not null && face.Typeface.ContainsGlyph(codepoint) ? face : FontFace.FromTypeface(typeface, typeface.FamilyName, bold, italic);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static SKFontStyle StyleOf(bool bold, bool italic) => new(
        bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
        SKFontStyleWidth.Normal,
        italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);

    public IEnumerable<string> Families()
    {
        try
        {
            return [.. SKFontManager.Default.FontFamilies];
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            return [];
        }
    }
}
