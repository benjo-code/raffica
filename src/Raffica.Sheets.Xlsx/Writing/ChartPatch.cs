using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The formulas of a chart follow the cells they read: names and values of its series, titles, error bars, labels from cells, and the full ranges behind filtered ones.
/// The values that the chart keeps beside them stay; Excel reads the cells anew.
/// </summary>
internal static class ChartPatch
{
    private const string OfSeries = "series";

    public static PlaceMap Chart { get; } = new FormulaMap();

    public static MovingItem Begin(PlacedItem formula) => new Formula(formula, formula.Places[0].Text);

    private sealed record Formula(PlacedItem Original, string Text) : MovingItem(Original)
    {
        public override PlacedItem Now => Original.With(_ => Text);

        // A chart always names the sheet, and what one without means is not known.
        public override MovingItem? Follow(CellStep step, SheetId? sheet, SheetId? home) =>
            step.Follow(Text, null, Original.Kind == OfSeries) is not { } now ? null : now == Text ? this : this with { Text = now };
    }

    private sealed class FormulaMap : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == "chartSpace";

        // The three names that a formula has in the namespaces of charts, the newer ones too.
        // Excel keeps a series whose name or values are gone, with a lost reference in their place. It takes others out of the chart.
        public override string? TextAt(XmlReader reader, string parent, IReadOnlyList<string> above) => reader.LocalName switch
        {
            "f" when above is [.., "ser", "tx" or "val", _] => OfSeries,
            "f" or "sqref" or "nf" => "formula",
            _ => null,
        };
    }
}
