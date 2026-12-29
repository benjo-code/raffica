using System.Xml;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The formulas of a chart follow the cells they read: names and values of its series, titles, error bars, labels from cells, and the full ranges behind filtered ones.
/// The values that the chart keeps beside them stay; Excel reads the cells anew.
/// </summary>
internal static class ChartPatch
{
    public static PlaceMap Chart { get; } = new FormulaMap();

    /// <summary>The formulas afterwards, null when one cannot be followed.</summary>
    public static List<PlacedItem?>? Follow(IReadOnlyList<PlacedItem> formulas, CellMoves moves)
    {
        var after = new List<PlacedItem?>(formulas.Count);
        foreach (var formula in formulas)
        {
            if (moves.Follow(formula.Places[0].Text) is not { } now)
            {
                return null;
            }

            after.Add(formula.With(_ => now));
        }

        return after;
    }

    private sealed class FormulaMap : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == "chartSpace";

        // The three names that a formula has in the namespaces of charts, the newer ones too.
        public override string? TextAt(XmlReader reader, string parent) => reader.LocalName is "f" or "sqref" or "nf" ? "formula" : null;
    }
}
