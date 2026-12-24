using System.Globalization;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>Turns a colour element of a style into 0xFFRRGGBB.</summary>
internal sealed class ColorResolver
{
    private const uint Opaque = 0xFF000000;

    // The palette of BIFF8, which holds for the indices 0 to 63 of a file without one of its own.
    private static readonly uint[] s_palette =
    [
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
        0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
        0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
        0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
        0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
        0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333,
    ];

    private readonly IReadOnlyList<uint>? _theme;
    private readonly uint[] _indexed;

    public ColorResolver(IEnumerable<UnknownElement> styleElements, WorkbookTheme? theme)
    {
        _theme = theme?.Colors;
        _indexed = [.. s_palette];

        var colors = styleElements.FirstOrDefault(e => e.LocalName == "colors");
        var own = colors is null ? null : StyleXml.Parse(colors.Xml)?.Child("indexedColors");
        for (var i = 0; own is not null && i < Math.Min(own.Children.Count, _indexed.Length); i++)
        {
            if (Rgb(own.Children[i]["rgb"]) is { } rgb)
            {
                _indexed[i] = rgb;
            }
        }
    }

    /// <summary>The colour of an element, null for an automatic one and for one that cannot be told.</summary>
    public uint? Resolve(StyleXml? color)
    {
        if (color is null || color.Flag("auto"))
        {
            return null;
        }

        var rgb = Rgb(color["rgb"]) ?? Theme(color.Integer("theme")) ?? Indexed(color.Integer("indexed"));
        return rgb is { } value ? Opaque | Tinted(value, color.Number("tint") ?? 0) : null;
    }

    // Excel takes no notice of the alpha: files that write 00 there show the colour.
    private static uint? Rgb(string? value) =>
        value is { Length: 6 or 8 } && uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var argb) ? argb & 0xFFFFFF : null;

    private uint? Theme(int? index) => _theme is not null && index >= 0 && index < _theme.Count ? _theme[index.Value] & 0xFFFFFF : null;

    // 64 and 65 are the colours of the system for the foreground and the background.
    private uint? Indexed(int? index) => index switch
    {
        >= 0 and < 64 => _indexed[index.Value],
        64 => 0x000000,
        65 => 0xFFFFFF,
        _ => null,
    };

    /// <summary>A tint changes the lightness in HSL: towards black below zero, towards white above.</summary>
    private static uint Tinted(uint rgb, double tint)
    {
        if (tint == 0)
        {
            return rgb;
        }

        tint = Math.Clamp(tint, -1, 1);
        var (r, g, b) = ((rgb >> 16) / 255.0, ((rgb >> 8) & 0xFF) / 255.0, (rgb & 0xFF) / 255.0);
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        var chroma = max - min;
        var saturation = chroma == 0 ? 0 : chroma / (1 - Math.Abs((2 * lightness) - 1));
        var hue = chroma == 0 ? 0
            : max == r ? (((g - b) / chroma) + 6) % 6
            : max == g ? ((b - r) / chroma) + 2
            : ((r - g) / chroma) + 4;

        lightness = tint < 0 ? lightness * (1 + tint) : (lightness * (1 - tint)) + tint;

        var c = (1 - Math.Abs((2 * lightness) - 1)) * saturation;
        var x = c * (1 - Math.Abs((hue % 2) - 1));
        var (red, green, blue) = (int)hue switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        var m = lightness - (c / 2);
        return (Channel(red + m) << 16) | (Channel(green + m) << 8) | Channel(blue + m);
    }

    private static uint Channel(double value) => (uint)Math.Clamp((int)Math.Round(value * 255, MidpointRounding.AwayFromZero), 0, 255);
}
