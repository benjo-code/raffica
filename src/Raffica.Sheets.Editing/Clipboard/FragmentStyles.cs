using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>
/// A cell format with its parts in the form of <see cref="StyleXml"/>, each empty when it is that of a cell without a format.
/// </summary>
/// <param name="Id">Its index in the workbook it comes from.</param>
/// <param name="NumberFormat">The number of a format that is built in, when <paramref name="Code"/> is null.</param>
/// <param name="Code">The code of a number format of the workbook.</param>
/// <param name="Font">The font; empty also for the one of the first format, so that a cell without a look of its own takes the one of the other workbook.</param>
/// <param name="Fill">The fill.</param>
/// <param name="Border">The border.</param>
/// <param name="Look">Alignment and protection.</param>
internal sealed record FragmentStyle(int Id, int NumberFormat, string? Code, string Font, string Fill, string Border, string Look)
{
    /// <summary>Whether it shows days or times. The numbers of dates in eastern languages have no code here, and are dates all the same.</summary>
    public bool IsDate => (Code is null && NumberFormat is (>= 27 and <= 36) or (>= 50 and <= 58) or (>= 71 and <= 81))
        || Engine.Formats.NumberFormat.Parse(Code ?? BuiltInFormats.CodeOf(NumberFormat, CultureInfo.InvariantCulture) ?? "0").IsDate;

    /// <summary>Whether it is the look of a cell in a workbook that says nothing about its cells.</summary>
    public bool IsPlain => this is { NumberFormat: 0, Code: null, Font: "", Fill: "", Border: "", Look: "" };

    public bool HasPaletteColor => StyleXml.HasPaletteColor(Font) || StyleXml.HasPaletteColor(Fill) || StyleXml.HasPaletteColor(Border);
}

/// <summary>The cell formats of a fragment: taken from a workbook, written as one XML text, read again, and added to another workbook.</summary>
internal static class FragmentStyles
{
    /// <summary>The most characters of the text.</summary>
    public const int MaxLength = 1 << 21;

    /// <summary>The first number of a format that is not built in.</summary>
    private const int FirstCustom = 164;

    // The most characters of a format code in Excel.
    private const int MaxCode = 255;

    /// <summary>The formats at some indices of a workbook. Null when one cannot be said.</summary>
    public static List<FragmentStyle>? Of(StyleTable styles, IReadOnlyCollection<int> ids)
    {
        var (fonts, fills, borders) = (new Dictionary<int, string>(), new Dictionary<int, string>(), new Dictionary<int, string>());
        var usual = PartOf(fonts, styles.Fonts, styles.CellFormats.Count > 0 ? styles.CellFormats[0].FontId : 0, StyleXml.Font);
        var taken = new List<FragmentStyle>(ids.Count);
        foreach (var id in ids)
        {
            if (id >= styles.CellFormats.Count)
            {
                taken.Add(new FragmentStyle(id, 0, null, string.Empty, string.Empty, string.Empty, string.Empty));
                continue;
            }

            var format = styles.CellFormats[id];
            var code = styles.NumberFormats.GetValueOrDefault(format.NumberFormatId);
            if (code is null ? format.NumberFormatId is < 0 or >= FirstCustom : !IsCode(code))
            {
                return null;
            }

            var font = PartOf(fonts, styles.Fonts, format.FontId, StyleXml.Font);
            taken.Add(new FragmentStyle(id, code is null ? format.NumberFormatId : 0, code, font == usual ? string.Empty : font,
                PartOf(fills, styles.Fills, format.FillId, StyleXml.Fill), PartOf(borders, styles.Borders, format.BorderId, StyleXml.Border), StyleXml.Look(StyleXml.Read(format.Xml))));
        }

        return taken;
    }

    public static string Write(IEnumerable<FragmentStyle> styles)
    {
        var root = new XElement("styles");
        var (parts, codes) = (new Dictionary<string, int>(StringComparer.Ordinal), new Dictionary<string, int>(StringComparer.Ordinal));
        var (partList, codeList, formats) = (new XElement("parts"), new XElement("codes"), new XElement("formats"));
        foreach (var style in styles)
        {
            var xml = style.Look.Length == 0 ? new XElement("xf") : XElement.Parse(style.Look);
            Set(xml, "id", style.Id);
            Set(xml, "font", PartNumber(style.Font));
            Set(xml, "fill", PartNumber(style.Fill));
            Set(xml, "border", PartNumber(style.Border));
            Set(xml, "format", style.NumberFormat);
            if (style.Code is not null)
            {
                if (codes.TryAdd(style.Code, codes.Count + 1))
                {
                    codeList.Add(new XElement("code", new XAttribute("value", style.Code)));
                }

                Set(xml, "code", codes[style.Code]);
            }

            formats.Add(xml);
        }

        root.Add(partList, codeList, formats);
        return root.ToString(SaveOptions.DisableFormatting);

        int PartNumber(string part)
        {
            if (part.Length == 0)
            {
                return 0;
            }

            if (parts.TryAdd(part, parts.Count + 1))
            {
                partList.Add(XElement.Parse(part));
            }

            return parts[part];
        }

        static void Set(XElement xml, string name, int number)
        {
            if (number != 0)
            {
                xml.SetAttributeValue(name, number.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>Reads what <see cref="Write"/> has written, or anything else. Null for what is none.</summary>
    public static List<FragmentStyle>? Read(string text)
    {
        if (StyleXml.Read(text) is not { } root || root.Element("parts") is not { } parts || root.Element("codes") is not { } codes || root.Element("formats") is not { } formats)
        {
            return null;
        }

        var partList = parts.Elements().Select(part => part.Name.LocalName switch
        {
            "font" => StyleXml.Font(part),
            "fill" => StyleXml.Fill(part),
            "border" => StyleXml.Border(part),
            _ => string.Empty,
        }).ToList();
        var codeList = codes.Elements().Select(code => code.Attribute("value")?.Value ?? string.Empty).ToList();
        var read = new List<FragmentStyle>();
        foreach (var xml in formats.Elements())
        {
            var (id, format, code) = (Number(xml, "id"), Number(xml, "format"), Number(xml, "code"));
            var (font, fill, border) = (PartAt(xml, "font"), PartAt(xml, "fill"), PartAt(xml, "border"));
            if (read.Count == SheetLimits.MaxCellFormats || id < 0 || format is < 0 or >= FirstCustom || code < 0 || code > codeList.Count || (code > 0 && !IsCode(codeList[code - 1]))
                || font is null || fill is null || border is null)
            {
                return null;
            }

            read.Add(new FragmentStyle(id, code > 0 ? 0 : format, code > 0 ? codeList[code - 1] : null, font, fill, border, StyleXml.Look(xml)));
        }

        return read;

        string? PartAt(XElement xml, string name) => Number(xml, name) switch
        {
            0 => string.Empty,
            > 0 and var number when number <= partList.Count && (partList[number - 1].Length == 0 || partList[number - 1].StartsWith("<" + name, StringComparison.Ordinal)) => partList[number - 1],
            _ => null,
        };

        static int Number(XElement xml, string name) =>
            xml.Attribute(name)?.Value is not { } value ? 0 : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;
    }

    /// <summary>
    /// Finds formats in a workbook that they do not come from, and adds those that it has not. The first of them is the one of a cell without a format: it takes the usual font
    /// of its new workbook, but a number format, fill or border that it has goes along, or a value would be shown as another one. What was added before a refusal is for the
    /// caller to take back.
    /// </summary>
    public static EditRefusal AddTo(StyleTable styles, List<FragmentStyle> wanted, out int[] ids)
    {
        ids = new int[wanted.Count];
        var isUsualPlain = Of(styles, [0]) is [var usual] && usual.IsPlain;
        if (isUsualPlain && wanted.TrueForAll(style => style.IsPlain))
        {
            return EditRefusal.None;
        }

        // The first entries are those of a cell without a format, whatever is added; Excel takes the first two fills for its own.
        Ensure(styles.Fonts, styles.AddFont, "<font><sz val=\"11\"/><name val=\"Calibri\"/></font>");
        Ensure(styles.Fills, styles.AddFill, "<fill><patternFill patternType=\"none\"/></fill>", "<fill><patternFill patternType=\"gray125\"/></fill>");
        Ensure(styles.Borders, styles.AddBorder, "<border/>");
        if (styles.CellFormats.Count == 0)
        {
            styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        }

        var (fonts, fills, borders) = (
            PlacesOf(styles.Fonts, styles.CellFormats[0].FontId, 0, StyleXml.Font), PlacesOf(styles.Fills, 0, 2, StyleXml.Fill), PlacesOf(styles.Borders, 0, 0, StyleXml.Border));
        var known = new Dictionary<(int, int, int, int), List<int>>();
        for (var i = 0; i < styles.CellFormats.Count; i++)
        {
            // One of a named style changes with that.
            if (styles.CellFormats[i] is { ParentId: 0 } format)
            {
                ListOf((format.NumberFormatId, format.FontId, format.FillId, format.BorderId)).Add(i);
            }
        }

        var found = new Dictionary<((int, int, int, int), string), int>();
        for (var i = 0; i < wanted.Count; i++)
        {
            var style = wanted[i];
            if (isUsualPlain && style.IsPlain)
            {
                continue;
            }

            if (NumberFormatIn(styles, style) is not { } number)
            {
                return EditRefusal.CannotMove;
            }

            var numbers = (number, PlaceOf(fonts, style.Font, styles.AddFont), PlaceOf(fills, style.Fill, styles.AddFill), PlaceOf(borders, style.Border, styles.AddBorder));
            if (known.Remove(numbers, out var same))
            {
                // Those of the workbook with the same numbers, each looked at once.
                same.ForEach(id => found.TryAdd((numbers, StyleXml.Look(StyleXml.Read(styles.CellFormats[id].Xml))), id));
            }

            if (!found.TryGetValue((numbers, style.Look), out ids[i]))
            {
                if (styles.CellFormats.Count == SheetLimits.MaxCellFormats)
                {
                    return EditRefusal.TooLarge;
                }

                found[(numbers, style.Look)] = ids[i] = styles.AddCellFormat(FormatOf(numbers, style.Look));
            }
        }

        return EditRefusal.None;

        List<int> ListOf((int, int, int, int) numbers)
        {
            if (!known.TryGetValue(numbers, out var list))
            {
                known[numbers] = list = [];
            }

            return list;
        }
    }

    private static bool IsCode(string code) => code.Length is > 0 and <= MaxCode && FragmentReader.IsWord(code);

    private static string PartOf(Dictionary<int, string> known, IReadOnlyList<StyleEntry> entries, int id, Func<XElement?, string> clean)
    {
        if (!known.TryGetValue(id, out var part))
        {
            known[id] = part = id >= 0 && id < entries.Count ? clean(StyleXml.Read(entries[id].Xml)) : string.Empty;
        }

        return part;
    }

    private static void Ensure(IReadOnlyList<StyleEntry> entries, Func<string, int> add, params string[] first)
    {
        for (var i = entries.Count; i < first.Length; i++)
        {
            add(first[i]);
        }
    }

    private static Dictionary<string, int> PlacesOf(IReadOnlyList<StyleEntry> entries, int usual, int first, Func<XElement?, string> clean)
    {
        var places = new Dictionary<string, int>(StringComparer.Ordinal) { [string.Empty] = usual };
        for (var i = first; i < entries.Count; i++)
        {
            places.TryAdd(clean(StyleXml.Read(entries[i].Xml)), i);
        }

        return places;
    }

    private static int PlaceOf(Dictionary<string, int> places, string part, Func<string, int> add)
    {
        if (!places.TryGetValue(part, out var place))
        {
            places[part] = place = add(part);
        }

        return place;
    }

    /// <summary>The number of a format in another workbook, which may have given the number of a built-in one another meaning. Null when it cannot be said there.</summary>
    private static int? NumberFormatIn(StyleTable styles, FragmentStyle style)
    {
        if (style.Code is null && !styles.NumberFormats.ContainsKey(style.NumberFormat))
        {
            return style.NumberFormat;
        }

        var code = style.Code ?? BuiltInFormats.CodeOf(style.NumberFormat, CultureInfo.InvariantCulture);
        return code == "General" ? 0
            : code is null || !NumberFormat.Parse(code).IsSupported ? null
            : EntryStyles.IdOf(styles, code) ?? styles.AddNumberFormat(code);
    }

    private static CellFormat FormatOf((int Number, int Font, int Fill, int Border) numbers, string look)
    {
        var xml = look.Length == 0 ? new XElement("xf") : XElement.Parse(look);
        foreach (var (name, isSaid) in ((string, bool)[])[
            ("applyNumberFormat", numbers.Number != 0), ("applyFont", numbers.Font != 0), ("applyFill", numbers.Fill != 0), ("applyBorder", numbers.Border != 0),
            ("applyAlignment", xml.Element("alignment") is not null), ("applyProtection", xml.Element("protection") is not null)])
        {
            if (isSaid)
            {
                xml.SetAttributeValue(name, "1");
            }
        }

        return new CellFormat(numbers.Number, numbers.Font, numbers.Fill, numbers.Border, 0, xml.ToString(SaveOptions.DisableFormatting));
    }
}
