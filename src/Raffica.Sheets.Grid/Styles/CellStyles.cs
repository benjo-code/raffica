using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The looks of the cells of a workbook. An entry of the styles is read when a look first needs it and then kept; an entry that cannot be read counts as not
/// there. May be used from several threads, also while the thread that owns the workbook adds to the styles: what is added is known after <see cref="Take"/>.
/// </summary>
public sealed class CellStyles
{
    /// <summary>More changed looks than a view needs at once; a hostile file could have any number.</summary>
    private const int MaxChanged = 65_536;

    private static readonly FontSpec s_font = new("Calibri", 11, false, false, false, false, 0xFF000000);

    private readonly StyleTable _styles;
    private readonly WorkbookTheme? _theme;
    private readonly ColorResolver _colors;
    private readonly CellLook _plain = new(s_font, null, default, HAlign.General, VAlign.Bottom, false, 0, false, NumberFormat.General);
    private readonly ConcurrentDictionary<int, CellLook> _looks = new();

    // Many formats share an entry, so the entries are kept too and a large one is read only once.
    private readonly ConcurrentDictionary<int, FontSpec> _fonts = new();
    private readonly ConcurrentDictionary<int, uint?> _fills = new();
    private readonly ConcurrentDictionary<int, CellBorders> _borders = new();
    private readonly ConcurrentDictionary<int, Differential> _differentials = new();
    private readonly ConcurrentDictionary<Change, CellLook> _changed = new();
    private int _changedCount;

    // What the lists held when they were taken. Entries are only ever added, so what was read from an older one is still right.
    private volatile Entries _entries;

    public CellStyles(StyleTable styles, WorkbookTheme? theme, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(styles);
        ArgumentNullException.ThrowIfNull(culture);
        _styles = styles;
        _entries = Entries.Of(styles);
        _theme = theme;
        Culture = culture;
        _colors = new ColorResolver(styles.Unknown.Elements, theme);
        Default = _entries.CellFormats.Length > 0 ? Look(0) : _plain;
    }

    public CultureInfo Culture { get; }

    /// <summary>The look of a cell without a style of its own: that of the first cell format.</summary>
    public CellLook Default { get; }

    /// <summary>Takes in what was added to the styles. Call on the thread that owns the workbook, before a cell with a new style is shown.</summary>
    public void Take()
    {
        if (!_entries.IsOf(_styles))
        {
            _entries = Entries.Of(_styles);
        }
    }

    public CellLook Look(int styleIndex) =>
        styleIndex >= 0 && styleIndex < _entries.CellFormats.Length ? _looks.GetOrAdd(styleIndex, Read) : Default;

    /// <summary>
    /// The look with what a differential format changes; the same look for an index without one. The same look and index give the same instance.
    /// </summary>
    public CellLook WithDifferential(CellLook look, int dxfId)
    {
        ArgumentNullException.ThrowIfNull(look);
        return dxfId < 0 || dxfId >= _entries.Differentials.Length ? look : Changed(new Change(look, dxfId, 0));
    }

    /// <summary>The look with another fill. The same look and colour give the same instance.</summary>
    internal CellLook WithFill(CellLook look, uint fill) => look.Fill == fill ? look : Changed(new Change(look, -1, fill));

    /// <summary>The colour of an element, null for an automatic one and for one that cannot be told.</summary>
    internal uint? ColorOf(StyleXml color) => _colors.Resolve(color);

    private CellLook Changed(in Change key)
    {
        if (_changed.TryGetValue(key, out var changed))
        {
            return changed;
        }

        if (Interlocked.Increment(ref _changedCount) > MaxChanged)
        {
            Interlocked.Exchange(ref _changedCount, 1);
            _changed.Clear();
        }

        return _changed.GetOrAdd(key, key.DxfId < 0 ? key.Look with { Fill = key.Fill } : With(key.Look, _differentials.GetOrAdd(key.DxfId, ReadDifferential)));
    }

    private CellLook With(CellLook look, Differential change)
    {
        var borders = look.Borders;
        var alignment = change.Alignment;
        return look with
        {
            Font = change.Font is null ? look.Font : Apply(look.Font, change.Font),
            Fill = change.HasFill ? change.Fill : look.Fill,
            Borders = change.Border is null ? borders : new(
                EdgeOf(change.Border, "left", "start") ?? borders.Left,
                EdgeOf(change.Border, "top") ?? borders.Top,
                EdgeOf(change.Border, "right", "end") ?? borders.Right,
                EdgeOf(change.Border, "bottom") ?? borders.Bottom),
            Horizontal = alignment?["horizontal"] is { } horizontal ? HorizontalOf(horizontal) : look.Horizontal,
            Vertical = alignment?["vertical"] is { } vertical ? VerticalOf(vertical) : look.Vertical,
            Wrap = alignment?.Flag("wrapText", look.Wrap) ?? look.Wrap,
            Indent = alignment?.Integer("indent") is { } indent ? IndentOf(indent) : look.Indent,
            Shrink = alignment?.Flag("shrinkToFit", look.Shrink) ?? look.Shrink,
            Format = change.Format ?? look.Format,
        };
    }

    private CellLook Read(int index)
    {
        var entries = _entries;
        var format = entries.CellFormats[index];
        var alignment = StyleXml.Parse(format.Xml)?.Child("alignment");
        return new CellLook(
            Entry(_fonts, entries.Fonts, format.FontId, ReadFont, s_font),
            Entry(_fills, entries.Fills, format.FillId, ReadFill, null),
            Entry(_borders, entries.Borders, format.BorderId, ReadBorders, default),
            HorizontalOf(alignment?["horizontal"]),
            VerticalOf(alignment?["vertical"]),
            alignment?.Flag("wrapText") ?? false,
            IndentOf(alignment?.Integer("indent") ?? 0),
            alignment?.Flag("shrinkToFit") ?? false,
            FormatOf(format.NumberFormatId));
    }

    private static T Entry<T>(ConcurrentDictionary<int, T> cache, StyleEntry[] entries, int id, Func<StyleXml, T> read, T missing) =>
        id >= 0 && id < entries.Length
            ? cache.GetOrAdd(id, i => StyleXml.Parse(entries[i].Xml) is { } xml ? read(xml) : missing)
            : missing;

    private NumberFormat FormatOf(int id)
    {
        var code = _entries.NumberFormats.GetValueOrDefault(id) ?? BuiltInFormats.CodeOf(id, Culture);
        return code is null or "General" ? NumberFormat.General : NumberFormat.Parse(code);
    }

    private FontSpec ReadFont(StyleXml font) => Apply(s_font, font);

    /// <summary>The font with what the element says.</summary>
    private FontSpec Apply(FontSpec font, StyleXml change)
    {
        // A font of the theme has its name from there; the name of the file is what it was when the file was written.
        var scheme = change.Child("scheme")?["val"] switch
        {
            "major" => _theme?.MajorFont,
            "minor" => _theme?.MinorFont,
            _ => null,
        };
        var name = string.IsNullOrEmpty(scheme) ? change.Child("name")?["val"] : scheme;
        var size = change.Child("sz")?.Number("val");
        var underline = change.Child("u");
        var color = change.Child("color");
        return new FontSpec(
            string.IsNullOrEmpty(name) ? font.Family : name,
            size is >= 1 and <= 409 ? size.Value : font.SizePt,
            change.Child("b")?.Flag("val", true) ?? font.Bold,
            change.Child("i")?.Flag("val", true) ?? font.Italic,
            underline is null ? font.Underline : underline["val"] != "none",
            change.Child("strike")?.Flag("val", true) ?? font.Strike,
            color is null ? font.Color : _colors.Resolve(color) ?? (color.Flag("auto") ? s_font.Color : font.Color));
    }

    private uint? ReadFill(StyleXml fill)
    {
        if (fill.Child("gradientFill") is { } gradient)
        {
            return _colors.Resolve(gradient.Child("stop")?.Child("color"));
        }

        var pattern = fill.Child("patternFill");
        var type = pattern?["patternType"];
        var foreground = _colors.Resolve(pattern?.Child("fgColor"));
        if (type == "solid")
        {
            return foreground;
        }

        var density = type switch
        {
            "gray0625" => 0.0625,
            "gray125" => 0.125,
            "lightGray" or "lightHorizontal" or "lightVertical" or "lightDown" or "lightUp" => 0.25,
            "lightTrellis" => 0.375,
            "lightGrid" => 0.4375,
            "mediumGray" or "darkHorizontal" or "darkVertical" or "darkDown" or "darkUp" => 0.5,
            "darkGray" or "darkGrid" or "darkTrellis" => 0.75,
            _ => 0,
        };
        return density == 0 ? null : Blend(foreground ?? 0xFF000000, _colors.Resolve(pattern?.Child("bgColor")) ?? 0xFFFFFFFF, density);
    }

    private static uint Blend(uint foreground, uint background, double density)
    {
        var result = 0xFF000000u;
        for (var shift = 0; shift < 24; shift += 8)
        {
            var (front, back) = ((foreground >> shift) & 0xFF, (background >> shift) & 0xFF);
            result |= (uint)Math.Round(back + ((front - (double)back) * density), MidpointRounding.AwayFromZero) << shift;
        }

        return result;
    }

    private CellBorders ReadBorders(StyleXml border) => new(
        EdgeOf(border, "left", "start") ?? default,
        EdgeOf(border, "top") ?? default,
        EdgeOf(border, "right", "end") ?? default,
        EdgeOf(border, "bottom") ?? default);

    /// <summary>The side an element of a border says something about, null when it says nothing.</summary>
    private Edge? EdgeOf(StyleXml border, string name, string? otherName = null)
    {
        var side = border.Child(name) ?? (otherName is null ? null : border.Child(otherName));
        var style = side?["style"] switch
        {
            null => (BorderStyle?)null,
            "hair" => BorderStyle.Hair,
            "thin" => BorderStyle.Thin,
            "medium" => BorderStyle.Medium,
            "thick" => BorderStyle.Thick,
            "double" => BorderStyle.DoubleLine,
            "dotted" => BorderStyle.Dotted,
            "dashed" => BorderStyle.Dashed,
            "dashDot" => BorderStyle.DashDot,
            "dashDotDot" => BorderStyle.DashDotDot,
            "mediumDashed" => BorderStyle.MediumDashed,
            "mediumDashDot" => BorderStyle.MediumDashDot,
            "mediumDashDotDot" => BorderStyle.MediumDashDotDot,
            "slantDashDot" => BorderStyle.SlantDashDot,
            _ => BorderStyle.None,
        };
        return style switch
        {
            null => null,
            BorderStyle.None => default(Edge),
            { } line => new Edge(line, _colors.Resolve(side!.Child("color")) ?? 0xFF000000),
        };
    }

    private Differential ReadDifferential(int id)
    {
        var dxf = StyleXml.Parse(_entries.Differentials[id].Xml);
        var fill = dxf?.Child("fill");
        var (hasFill, color) = fill is null ? (false, null) : DifferentialFill(fill);
        var number = dxf?.Child("numFmt");
        var code = number?["formatCode"];
        var format = code is not null ? NumberFormat.Parse(code)
            : number?.Integer("numFmtId") is { } numberId ? FormatOf(numberId)
            : null;
        return new Differential(dxf?.Child("font"), hasFill, color, dxf?.Child("border"), dxf?.Child("alignment"), format);
    }

    // Excel writes the fill of a differential as the background colour of a pattern, solid or not named; other patterns are as in a cell. A fill that
    // says nothing, or names a colour that cannot be told, leaves the one of the cell.
    private (bool HasFill, uint? Color) DifferentialFill(StyleXml fill)
    {
        var pattern = fill.Child("patternFill");
        var type = pattern?["patternType"];
        if (pattern is not null && type is not (null or "solid"))
        {
            return (IsUsable(pattern.Child("fgColor")) && IsUsable(pattern.Child("bgColor")), ReadFill(fill));
        }

        var color = pattern is null ? fill.Child("gradientFill")?.Child("stop")?.Child("color") : pattern.Child("bgColor") ?? pattern.Child("fgColor");
        var resolved = _colors.Resolve(color);
        return (color is not null && IsUsable(color), resolved);

        bool IsUsable(StyleXml? said) => said is null || said.Flag("auto") || _colors.Resolve(said) is not null;
    }

    private static HAlign HorizontalOf(string? value) => value switch
    {
        "left" => HAlign.Left,
        "center" => HAlign.Center,
        "right" => HAlign.Right,
        "fill" => HAlign.Fill,
        "justify" or "distributed" => HAlign.Justify,
        "centerContinuous" => HAlign.CenterAcross,
        _ => HAlign.General,
    };

    private static VAlign VerticalOf(string? value) => value switch
    {
        "top" or "justify" => VAlign.Top,
        "center" or "distributed" => VAlign.Center,
        _ => VAlign.Bottom,
    };

    private static int IndentOf(int indent) => Math.Clamp(indent, 0, 250);

    private sealed record Entries(
        long Revision,
        CellFormat[] CellFormats,
        StyleEntry[] Fonts,
        StyleEntry[] Fills,
        StyleEntry[] Borders,
        StyleEntry[] Differentials,
        IReadOnlyDictionary<int, string> NumberFormats)
    {
        // A reader adds without raising the revision.
        public bool IsOf(StyleTable styles) => Revision == styles.Revision
            && (CellFormats.Length, Fonts.Length, Fills.Length, Borders.Length, Differentials.Length, NumberFormats.Count)
                == (styles.CellFormats.Count, styles.Fonts.Count, styles.Fills.Count, styles.Borders.Count, styles.Differentials.Count, styles.NumberFormats.Count);

        public static Entries Of(StyleTable styles) => new(
            styles.Revision,
            [.. styles.CellFormats],
            [.. styles.Fonts],
            [.. styles.Fills],
            [.. styles.Borders],
            [.. styles.Differentials],
            new Dictionary<int, string>(styles.NumberFormats));
    }

    private sealed record Differential(StyleXml? Font, bool HasFill, uint? Fill, StyleXml? Border, StyleXml? Alignment, NumberFormat? Format);

    /// <summary>A look, compared as an instance, and the differential that changes it, or -1 and a fill.</summary>
    private readonly record struct Change(CellLook Look, int DxfId, uint Fill)
    {
        public bool Equals(Change other) => ReferenceEquals(Look, other.Look) && DxfId == other.DxfId && Fill == other.Fill;

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Look), DxfId, Fill);
    }
}
