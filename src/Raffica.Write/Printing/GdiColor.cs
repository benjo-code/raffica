namespace Raffica.Write.Printing;

/// <summary>Colours for GDI, which has no transparency.</summary>
internal static class GdiColor
{
    /// <summary>
    /// The <c>COLORREF</c> (0x00BBGGRR) of a 0xAARRGGBB colour blended onto white paper by its alpha: what the colour looks like on the page, as a screen shows it.
    /// </summary>
    public static uint OnWhite(uint argb)
    {
        var alpha = argb >> 24;
        var red = Blend((argb >> 16) & 0xFF, alpha);
        var green = Blend((argb >> 8) & 0xFF, alpha);
        var blue = Blend(argb & 0xFF, alpha);
        return (blue << 16) | (green << 8) | red;
    }

    private static uint Blend(uint channel, uint alpha) => ((channel * alpha) + (255 * (255 - alpha)) + 127) / 255;
}
