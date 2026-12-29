using System.Xml;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The formulas of a chart follow the cells they read: names and values of its series, titles, error bars, labels from cells, and the full ranges behind filtered ones.
/// The values that the chart keeps beside them stay; Excel reads the cells anew.
/// </summary>
internal static class ChartPatch
{
    public static PlaceMap Chart { get; } = new FormulaMap();

    public static MovingItem Begin(PlacedItem formula) => new Formula(formula, formula.Places[0].Text);

    private sealed record Formula(PlacedItem Original, string Text) : MovingItem(Original)
    {
        public override PlacedItem Now => Original.With(_ => Text);

        // A chart always names the sheet, and what one without means is not known.
        public override MovingItem? Follow(CellStep step, int? sheet, int? home) =>
            step.Follow(Text, null) is not { } now ? null : now == Text ? this : this with { Text = now };
    }

    private sealed class FormulaMap : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == "chartSpace";

        // The three names that a formula has in the namespaces of charts, the newer ones too.
        public override string? TextAt(XmlReader reader, string parent) => reader.LocalName is "f" or "sqref" or "nf" ? "formula" : null;
    }
}
