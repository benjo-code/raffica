using Raffica.Sheets.Model;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>The part of the sheet to show, in device independent pixels. The scroll is that of the part that is not frozen.</summary>
public readonly record struct GridViewport(float Width, float Height, double ScrollX, double ScrollY);

public enum RegionKind
{
    Body,
    FrozenRows,
    FrozenColumns,
    Corner,
    ColumnHeaders,
    RowHeaders,
    HeaderCorner,
}

public enum IconKind
{
    ArrowUp,
    ArrowRight,
    ArrowDown,
    ArrowUpRight,
    ArrowDownRight,
    CircleGreen,
    CircleYellow,
    CircleRed,
    CircleBlack,
    Check,
    Exclamation,
    Cross,
    Flag,
    Triangle,
    TriangleDown,
    Dash,
    Star,
    Rating,
}

/// <summary>
/// What colour rules add to a cell: a bar between two shares of its width, an icon, or both. <paramref name="Color"/> is that of the bar, without one that of
/// the icon.
/// </summary>
public sealed record CellDecoration(double? BarFrom, double? BarTo, uint Color, IconKind? Icon)
{
    /// <summary>The colour of the icon, which can stand on a bar with another one.</summary>
    public uint IconColor { get; init; } = Color;

    /// <summary>The cell shows what is added to it in the place of its value.</summary>
    public bool HidesValue { get; init; }
}

/// <summary>What is said of the value of a cell besides the value itself.</summary>
public enum BoxMark
{
    None,

    /// <summary>It is an old one that will be another: its text is quiet.</summary>
    Waits,

    /// <summary>It is not the one it should be and stays so: the cell has a mark in its corner.</summary>
    Wrong,
}

/// <summary>One line of text and where it starts on its baseline.</summary>
public readonly record struct TextLine(ShapedText Shaped, SKPoint Origin);

/// <summary>
/// A cell, a merge or a header with everything that is drawn of it.
/// </summary>
/// <param name="Cell">The cell, the first one of a merge. For a column header (0, column), for a row header (row, 0).</param>
/// <param name="Merge">The merge; a cell without one is its own range.</param>
/// <param name="Bounds">The whole cell or merge, also where it reaches out of the region.</param>
/// <param name="TextClip">
/// Where the text may be drawn. Wider than <paramref name="Bounds"/> when the text runs over empty neighbours, and then as wide as the columns it touches.
/// </param>
/// <param name="Text">
/// What is shown, "####" included; empty while the cell is loading, with <see cref="HasTinyText"/> and where the decoration hides the value.
/// </param>
/// <param name="Shaped">The first line of the text. Null without a text, and in a header too small for its text.</param>
/// <param name="Look">The look with the colour the number format asks for.</param>
/// <param name="TextOrigin">The left end of the first line on its baseline.</param>
/// <param name="Decoration">What a colour rule adds, null for nothing.</param>
/// <param name="IsLoading">The row was not read yet: neither the value nor the look is known.</param>
public sealed record CellBox(
    CellRef Cell,
    CellRange Merge,
    SKRect Bounds,
    SKRect TextClip,
    string Text,
    ShapedText? Shaped,
    CellLook Look,
    SKPoint TextOrigin,
    CellDecoration? Decoration,
    bool IsLoading)
{
    /// <summary>The cell has a value that is not worked out, because the cell or its font is too small to show a character that can be read.</summary>
    public bool HasTinyText { get; init; }

    public BoxMark Mark { get; init; }

    /// <summary>The square of the icon that the decoration has, empty without one. The text stands beside it.</summary>
    public SKRect IconBounds { get; init; }

    /// <summary>The lines of a wrapped text after the first one.</summary>
    public IReadOnlyList<TextLine> MoreLines { get; init; } = [];
}

/// <summary>
/// A part of the view that scrolls as one; everything in it is drawn inside <paramref name="Clip"/>. With frozen columns there are two regions of the kind
/// <see cref="RegionKind.ColumnHeaders"/>, one above each part, and two for the row headers with frozen rows. A region without room is left out.
/// </summary>
/// <param name="Kind">Which part it is.</param>
/// <param name="Clip">The place of the region in the view.</param>
/// <param name="Cells">
/// The visible cells that have something to show and the cells outside whose text runs into the view. An empty cell without fill, border, decoration or mark has no
/// box: which cell is at a place follows from the header boxes, and a merge always has a box.
/// </param>
/// <param name="ColumnLines">The right edges of the visible columns; in a region of cells empty when the sheet hides its grid lines.</param>
/// <param name="RowLines">The bottom edges of the visible rows, likewise.</param>
public sealed record GridRegion(RegionKind Kind, SKRect Clip, IReadOnlyList<CellBox> Cells, IReadOnlyList<float> ColumnLines, IReadOnlyList<float> RowLines)
{
    /// <summary>Where the sheet begins in the view, far outside when it is scrolled. The dashes of the borders keep their places by it.</summary>
    public (double X, double Y) Origin { get; init; }
}

/// <summary>
/// Rows or columns next to each other with something selected in them. <paramref name="IsWhole"/>: the whole row or column of each is selected.
/// </summary>
public readonly record struct LineSpan(int First, int Last, bool IsWhole);

/// <summary>
/// Everything that is drawn of a sheet for one view, relative to the view. Immutable.
/// </summary>
/// <param name="Regions">The parts of the view, which do not overlap.</param>
/// <param name="SelectionRects">
/// The visible part of each selected range, the primary one last. An edge that is scrolled out stands a little outside the cells, so no line shows there.
/// </param>
/// <param name="ActiveRect">The cell the selection was begun in when it is known, else the active cell, or its merge likewise, empty when it is not in view.</param>
/// <param name="Width">The width of the view.</param>
/// <param name="Height">The height of the view.</param>
public sealed record GridFrame(IReadOnlyList<GridRegion> Regions, IReadOnlyList<SKRect> SelectionRects, SKRect ActiveRect, float Width, float Height)
{
    /// <summary>
    /// The rows of the selected ranges, in view or not: ascending, and none is in two spans. Spans that touch or overlap are one when they are of the same kind
    /// (<see cref="LineSpan.IsWhole"/>); a whole row beside rows that are selected in part has a span of its own.
    /// </summary>
    public IReadOnlyList<LineSpan> SelectedRows { get; init; } = [];

    /// <summary>The columns of the selected ranges, likewise.</summary>
    public IReadOnlyList<LineSpan> SelectedColumns { get; init; } = [];
}
