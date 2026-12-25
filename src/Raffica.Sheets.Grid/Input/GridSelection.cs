using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What is selected: the active cell, the corner opposite to it, and the ranges selected besides.</summary>
public sealed record GridSelection(CellRef Active, CellRef Anchor, IReadOnlyList<CellRange> Others)
{
    /// <summary>The range between the anchor and the active cell.</summary>
    public CellRange Primary => new(
        new CellRef(Math.Min(Active.Row, Anchor.Row), Math.Min(Active.Col, Anchor.Col)),
        new CellRef(Math.Max(Active.Row, Anchor.Row), Math.Max(Active.Col, Anchor.Col)));

    /// <summary>
    /// The cell that the selection was begun in, which keeps the input while the active corner moves and which Enter and Tab move inside a selection.
    /// Null when nobody said: a move then begins at the anchor, and the active cell is the one that is shown.
    /// </summary>
    public CellRef? Start { get; init; }

    /// <summary>The cell that has the input: what a formula bar shows.</summary>
    public CellRef Input => Start ?? Active;

    /// <summary>The corner opposite to <see cref="Start"/> before the selection grew over merges; null when it is the active cell.</summary>
    internal CellRef? Reach { get; init; }

    /// <summary>
    /// The range Enter or Tab went to last, counted through <see cref="Others"/> and then the primary one; null before that. The cell alone does not say it where
    /// ranges overlap.
    /// </summary>
    internal int? Area { get; init; }

    /// <summary>Whether the primary range is a single cell or the whole of one merge, which counts as one.</summary>
    public bool IsOneCell(GridSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var range = Primary;
        return range.First == range.Last || sheet.MergeAt(range.First) == range;
    }

    public static GridSelection At(CellRef cell) => new(cell, cell, []);
}
