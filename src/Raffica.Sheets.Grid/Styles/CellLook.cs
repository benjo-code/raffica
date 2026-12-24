using Raffica.Sheets.Engine.Formats;

namespace Raffica.Sheets.Grid;

/// <summary>Where the content of a cell stands from left to right. General depends on the kind of the value.</summary>
public enum HAlign
{
    General,
    Left,
    Center,
    Right,
    Fill,
    Justify,
    CenterAcross,
}

public enum VAlign
{
    Top,
    Center,
    Bottom,
}

public enum BorderStyle
{
    None,
    Hair,
    Thin,
    Medium,
    Thick,
    DoubleLine,
    Dotted,
    Dashed,
    DashDot,
    DashDotDot,
    MediumDashed,
    MediumDashDot,
    MediumDashDotDot,
    SlantDashDot,
}

/// <summary>One side of the border of a cell; the colour is 0xAARRGGBB, 0 where there is no line.</summary>
public readonly record struct Edge(BorderStyle Style, uint Color);

public readonly record struct CellBorders(Edge Left, Edge Top, Edge Right, Edge Bottom);

public sealed record FontSpec(string Family, double SizePt, bool Bold, bool Italic, bool Underline, bool Strike, uint Color);

/// <summary>How a cell looks. <paramref name="Fill"/> is null for none; <paramref name="Indent"/> counts in steps as the file does.</summary>
public sealed record CellLook(
    FontSpec Font,
    uint? Fill,
    CellBorders Borders,
    HAlign Horizontal,
    VAlign Vertical,
    bool Wrap,
    int Indent,
    bool Shrink,
    NumberFormat Format);
