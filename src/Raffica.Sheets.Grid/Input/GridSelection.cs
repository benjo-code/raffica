using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What is selected: the active cell, the corner opposite to it, and the ranges selected besides.</summary>
public sealed record GridSelection(CellRef Active, CellRef Anchor, IReadOnlyList<CellRange> Others)
{
    /// <summary>The range between the anchor and the active cell.</summary>
    public CellRange Primary => new(
        new CellRef(Math.Min(Active.Row, Anchor.Row), Math.Min(Active.Col, Anchor.Col)),
        new CellRef(Math.Max(Active.Row, Anchor.Row), Math.Max(Active.Col, Anchor.Col)));

    public static GridSelection At(CellRef cell) => new(cell, cell, []);
}
