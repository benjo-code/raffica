using SkiaSharp;

namespace Raffica.Fonts;

/// <summary>The installed fonts of the operating system, through Skia's font manager.</summary>
internal sealed class SkiaSystemFonts : ISystemFonts
{
    private const string AppleEmoji = "Apple Color Emoji";
    private const string AppleEmojiPath = "/System/Library/Fonts/Apple Color Emoji.ttc";

    private readonly FallbackFaceCache _fallbackFaces = new();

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

            return FaceOf(typeface, family, bold, italic);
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
            // Not disposed here: a face may draw with it, and Skia hands out one object for one font.
            var typeface = SKFontManager.Default.MatchCharacter(null, StyleOf(bold, italic), null, codepoint);

            // A font manager may answer its default font for a character it has no font for.
            if (typeface is null || !typeface.ContainsGlyph(codepoint))
            {
                return null;
            }

            var key = (typeface.FamilyName, typeface.FontWeight, typeface.FontWidth, typeface.FontSlant, bold, italic);
            return _fallbackFaces.Find(key, codepoint, () => FaceOf(typeface, typeface.FamilyName, bold, italic));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    // The installed emoji font of macOS draws small pictures larger than their advance, so it cannot be drawn with, and it has 188 MB, so
    // it cannot be read either. The font opened from its file draws the pictures in their own size.
    private static FontFace? FaceOf(SKTypeface typeface, string family, bool bold, bool italic) =>
        (OperatingSystem.IsMacOS() && typeface.FamilyName == AppleEmoji ? FontFace.FromFile(AppleEmojiPath, typeface, family, bold, italic) : null)
        ?? FontFace.FromTypeface(typeface, family, bold, italic);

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
