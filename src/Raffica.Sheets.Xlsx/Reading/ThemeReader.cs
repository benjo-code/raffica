using System.Globalization;
using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// Reads the colour scheme and the two Latin fonts of the theme part. A theme that cannot be read in full is no theme (null), not a refused workbook: a colour that
/// is missing, of a kind that is not read or changed by a child element would otherwise show as a wrong one.
/// </summary>
internal static class ThemeReader
{
    // In the order of the theme index of a colour, in which the light colour of a pair comes first; the part lists the dark one first.
    private static readonly string[] s_slots = ["lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    public static WorkbookTheme? Read(PackageIndex package, Uri part, NameTable names)
    {
        try
        {
            using var reader = package.CreateReader(part, names);
            return Read(reader);
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException)
        {
            return null;
        }
    }

    private static WorkbookTheme? Read(XmlReader reader)
    {
        if (reader.MoveToContent() != XmlNodeType.Element || !Is(reader, "theme"))
        {
            return null;
        }

        var colours = new uint?[s_slots.Length];
        var (majorFont, minorFont) = (string.Empty, string.Empty);

        // The names of the elements the reader is in: at depth 1 to 3.
        var path = new string[4];
        var slot = -1;
        var isUnreadable = false;

        // To the end, so that a part that breaks off is noticed.
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            var depth = reader.Depth;
            var name = reader.NamespaceURI == Names.Drawing ? reader.LocalName : string.Empty;
            if (depth < path.Length)
            {
                path[depth] = name;
            }

            if (depth < 3 || path[1] != "themeElements")
            {
                continue;
            }

            if (path[2] == "clrScheme")
            {
                if (depth == 3)
                {
                    slot = Array.IndexOf(s_slots, name);
                }
                else if (slot >= 0)
                {
                    // One colour and nothing in it.
                    var colour = depth == 4 && colours[slot] is null ? ColourOf(reader, name) : null;
                    isUnreadable |= colour is null;
                    colours[slot] = colour;
                }
            }
            else if (path[2] == "fontScheme" && depth == 4 && name == "latin")
            {
                var typeface = reader.GetAttribute("typeface") ?? string.Empty;
                if (path[3] == "majorFont")
                {
                    majorFont = typeface;
                }
                else if (path[3] == "minorFont")
                {
                    minorFont = typeface;
                }
            }
        }

        return isUnreadable || colours.Any(c => c is null) ? null : new WorkbookTheme(Array.AsReadOnly(colours.Select(c => c!.Value).ToArray()), majorFont, minorFont);
    }

    private static bool Is(XmlReader reader, string localName) => reader.LocalName == localName && reader.NamespaceURI == Names.Drawing;

    // A system colour carries the value it had when the file was written.
    private static uint? ColourOf(XmlReader reader, string name)
    {
        var value = name switch
        {
            "srgbClr" => reader.GetAttribute("val"),
            "sysClr" => reader.GetAttribute("lastClr"),
            _ => null,
        };
        return value is { Length: 6 } && uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb) ? 0xFF000000u | rgb : null;
    }
}
