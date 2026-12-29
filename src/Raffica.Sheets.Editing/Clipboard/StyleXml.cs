using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Editing.Structure;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>
/// Entries of the styles in a form of their own: only what the file format knows, in its order, with values that Excel takes. Two entries that say the same are the same
/// text, and what comes from elsewhere brings nothing else into a workbook.
/// </summary>
internal static class StyleXml
{
    // More is no look of a cell: a gradient of Excel has three stops at most.
    private const int MostStops = 32;

    // A colour in a stop of a gradient in the list of parts is 5 deep; what an extension of a file has inside is not looked at.
    private const int MaxDepth = 32;

    private static readonly Dictionary<string, Func<string, bool>> s_color = new()
    {
        ["auto"] = IsFlag,
        ["indexed"] = value => IsWhole(value, 0, 65),
        ["rgb"] = value => value.Length == 8 && value.All(char.IsAsciiHexDigit),
        ["theme"] = value => IsWhole(value, 0, 11),
        ["tint"] = value => IsNumber(value, -1, 1),
    };

    private static readonly Rule s_font = new("font", [],
    [
        Flag("b"), Flag("i"), Flag("strike"), Flag("condense"), Flag("extend"), Flag("outline"), Flag("shadow"),
        new("u", With("val", OneOf("single", "double", "singleAccounting", "doubleAccounting", "none")), []) { IsKeptEmpty = true },
        Value("vertAlign", OneOf("baseline", "superscript", "subscript")), Value("sz", value => IsNumber(value, 1, 409)), new("color", s_color, []),
        Value("name", value => value.Length is > 0 and <= 31), Value("family", value => IsWhole(value, 0, 14)), Value("charset", value => IsWhole(value, 0, 255)),
        Value("scheme", OneOf("major", "minor", "none")),
    ]);

    private static readonly Rule s_fill = new("fill", [],
    [
        new("patternFill", With("patternType", OneOf("none", "solid", "mediumGray", "darkGray", "lightGray", "darkHorizontal", "darkVertical", "darkDown", "darkUp", "darkGrid",
            "darkTrellis", "lightHorizontal", "lightVertical", "lightDown", "lightUp", "lightGrid", "lightTrellis", "gray125", "gray0625")),
            [new("fgColor", s_color, []), new("bgColor", s_color, [])]),
        new("gradientFill", new()
        {
            ["type"] = OneOf("linear", "path"),
            ["degree"] = value => IsNumber(value, -360, 360),
            ["left"] = IsPart,
            ["right"] = IsPart,
            ["top"] = IsPart,
            ["bottom"] = IsPart,
        }, [new("stop", With("position", IsPart), [new("color", s_color, [])]) { Most = MostStops }]),
    ]);

    private static readonly Rule s_border = new("border", new() { ["diagonalUp"] = IsFlag, ["diagonalDown"] = IsFlag },
        [Side("left"), Side("right"), Side("top"), Side("bottom"), Side("diagonal")]);

    private static readonly Rule s_look = new("xf", With("quotePrefix", IsFlag),
    [
        new("alignment", new()
        {
            ["horizontal"] = OneOf("general", "left", "center", "right", "fill", "justify", "centerContinuous", "distributed"),
            ["vertical"] = OneOf("top", "center", "bottom", "justify", "distributed"),
            ["textRotation"] = value => IsWhole(value, 0, 180) || value == "255",
            ["wrapText"] = IsFlag,
            ["indent"] = value => IsWhole(value, 0, 250),
            ["justifyLastLine"] = IsFlag,
            ["shrinkToFit"] = IsFlag,
            ["readingOrder"] = value => IsWhole(value, 0, 2),
        }, []),
        new("protection", new() { ["locked"] = IsFlag, ["hidden"] = IsFlag }, []),
    ]);

    /// <summary>A font, empty for one that says nothing or cannot be read.</summary>
    public static string Font(XElement? xml) => TextOf(Clean(xml, s_font));

    /// <summary>A fill, empty for none.</summary>
    public static string Fill(XElement? xml) =>
        Clean(xml, s_fill) is { } fill && fill.Element("patternFill")?.Attribute("patternType")?.Value != "none" && fill.Elements().Count() == 1 ? TextOf(fill) : string.Empty;

    /// <summary>A border, empty for none.</summary>
    public static string Border(XElement? xml) => TextOf(Clean(xml, s_border));

    /// <summary>What a cell format says besides its numbers: alignment, protection and the mark of a quoted text.</summary>
    public static string Look(XElement? xml) => TextOf(Clean(xml, s_look));

    /// <summary>An entry of a workbook, null when it is not there or cannot be read.</summary>
    public static XElement? Read(string? xml) => xml is not null && KeptXml.TryParse(xml, MaxDepth, out var element) ? element : null;

    /// <summary>Whether a colour is one of the palette, which a workbook may have changed.</summary>
    public static bool HasPaletteColor(string xml)
    {
        const string attribute = "indexed=\"";
        for (var at = xml.IndexOf(attribute, StringComparison.Ordinal); at >= 0; at = xml.IndexOf(attribute, at, StringComparison.Ordinal))
        {
            at += attribute.Length;
            if (int.Parse(xml.AsSpan(at, xml.IndexOf('"', at) - at), CultureInfo.InvariantCulture) < 64)
            {
                return true;
            }
        }

        return false;
    }

    private static string TextOf(XElement? element) => element is null || element.IsEmpty && !element.HasAttributes ? string.Empty : element.ToString(SaveOptions.DisableFormatting);

    private static XElement? Clean(XElement? from, Rule rule)
    {
        if (from is null)
        {
            return null;
        }

        var element = new XElement(rule.Name);
        foreach (var (name, isValid) in rule.Attributes)
        {
            if (from.Attribute(name)?.Value is { } value && isValid(value))
            {
                element.SetAttributeValue(name, value);
            }
        }

        if (rule.IsFlag && element.Attribute("val") is { } flag)
        {
            if (flag.Value is "0" or "false")
            {
                return null;
            }

            flag.Remove();
        }

        foreach (var child in rule.Children)
        {
            element.Add(from.Elements().Where(each => each.Name == child.Name || each.Name == KeptXml.Main + child.Name).Take(child.Most).Select(each => Clean(each, child)));
        }

        return element.HasAttributes || element.HasElements || rule.IsKeptEmpty || rule.IsFlag ? element : null;
    }

    private static bool IsFlag(string value) => value is "0" or "1" or "true" or "false";

    private static bool IsPart(string value) => IsNumber(value, 0, 1);

    private static bool IsWhole(string value, int min, int max) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max;

    private static bool IsNumber(string value, double min, double max) =>
        double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var number)
        && number >= min && number <= max;

    private static Func<string, bool> OneOf(params string[] words) => words.Contains;

    private static Dictionary<string, Func<string, bool>> With(string name, Func<string, bool> isValid) => new() { [name] = isValid };

    private static Rule Flag(string name) => new(name, With("val", IsFlag), []) { IsFlag = true };

    private static Rule Value(string name, Func<string, bool> isValid) => new(name, With("val", isValid), []);

    private static Rule Side(string name) => new(name, With("style", OneOf("none", "thin", "medium", "dashed", "dotted", "thick", "double", "hair", "mediumDashed", "dashDot",
        "mediumDashDot", "dashDotDot", "mediumDashDotDot", "slantDashDot")), [new("color", s_color, [])]);

    /// <summary>What an element may have.</summary>
    private sealed record Rule(string Name, Dictionary<string, Func<string, bool>> Attributes, Rule[] Children)
    {
        /// <summary>How many of them there may be.</summary>
        public int Most { get; init; } = 1;

        /// <summary>Whether it is there to say yes, and no only with a value.</summary>
        public bool IsFlag { get; init; }

        /// <summary>Whether it says something without an attribute.</summary>
        public bool IsKeptEmpty { get; init; }
    }
}
