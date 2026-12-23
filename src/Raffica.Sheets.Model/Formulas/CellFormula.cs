namespace Raffica.Sheets.Model;

/// <summary>How a formula belongs to its cells.</summary>
public enum FormulaKind
{
    /// <summary>A formula of one cell.</summary>
    Normal,

    /// <summary>One formula for a group of cells; each reads it shifted from the anchor.</summary>
    Shared,

    /// <summary>One formula whose result fills a range.</summary>
    Array,

    /// <summary>A what-if data table.</summary>
    DataTable,
}

/// <summary>A formula without its equals sign, as it stands in the cell <paramref name="Anchor"/>. <paramref name="Range"/> is the range of a shared, array or data table formula.</summary>
public sealed record CellFormula(FormulaKind Kind, string Text, CellRef Anchor, CellRange? Range, IReadOnlyList<RawAttr> OtherAttributes);
