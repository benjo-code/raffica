using System.Xml;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>
/// The formulas of a chart follow the cells they read: names and values of its series, titles, error bars, labels from cells, and the full ranges behind filtered ones.
/// The values that the chart keeps beside them stay; Excel reads the cells anew. Only those of a deleted sheet go, as in Excel: nothing of the sheet is to be left in the file.
/// </summary>
internal static class ChartPatch
{
    // The name or the values of a series.
    private const string OfSeries = "series";

    // Another formula with its values beside it.
    private const string Reference = "reference";
    private const string OfOther = "formula";
    private const string Texts = "strCache";
    private const string Numbers = "numCache";
    private const string Levels = "multiLvlStrCache";

    /// <summary>What becomes of the values beside a formula.</summary>
    private enum Cache
    {
        Kept,

        /// <summary>A name that the formula reads has lost its cells. Excel finds nothing there.</summary>
        Empty,

        /// <summary>The formula has lost its cells. Excel writes an error, or the one value of a series without any.</summary>
        Lost,
    }

    public static PlaceMap Chart { get; } = new FormulaMap();

    public static MovingItem Begin(PlacedItem formula) => new Formula(formula, formula);

    private static string TextOf(string cache, Cache state) => (cache, state) switch
    {
        (_, Cache.Kept) => string.Empty,
        (Texts, Cache.Lost) => "<ptCount val=\"1\"/><pt idx=\"0\"><v>#REF!</v></pt>",
        (Numbers, Cache.Lost) => "<formatCode>General</formatCode><ptCount val=\"1\"/><pt idx=\"0\"><v>1</v></pt>",
        (Numbers, _) => "<formatCode>General</formatCode><ptCount val=\"0\"/>",
        _ => "<ptCount val=\"0\"/>",
    };

    /// <param name="Original">A formula, or what reads cells: a formula, the range behind it when it is filtered, and the values.</param>
    /// <param name="After">What it is now.</param>
    private sealed record Formula(PlacedItem Original, PlacedItem After) : MovingItem(Original)
    {
        private Cache State { get; init; }

        public override PlacedItem Now => After;

        public override MovingItem? Follow(CellStep step, SheetId? sheet, SheetId? home)
        {
            var (texts, state, isSame) = (new string[After.Places.Count], State, true);
            for (var i = 0; i < texts.Length; i++)
            {
                var place = After.Places[i];
                if (place.Name is Texts or Numbers or Levels)
                {
                    continue;
                }

                // A chart always names the sheet, and what one without means is not known.
                if (step.Follow(place.Text, null, place.Name == OfSeries, out var isLost) is not { } now || (isLost && place.Name == OfOther))
                {
                    return null;
                }

                texts[i] = now;
                isSame &= now == place.Text;
                state = !isLost ? state : now != place.Text ? Cache.Lost : state == Cache.Kept ? Cache.Empty : state;
            }

            if (isSame && state == State)
            {
                return this;
            }

            var number = 0;
            return this with { After = After.With(place => texts[number++] ?? TextOf(place.Name, state)), State = state };
        }
    }

    private sealed class FormulaMap : PlaceMap
    {
        public override bool IsRoot(XmlReader reader) => reader.LocalName == "chartSpace";

        public override string? ItemAt(XmlReader reader) => IsReference(reader.LocalName) ? Reference : null;

        // The three names that a formula has in the namespaces of charts, the newer ones too.
        // Excel keeps a series whose name or values are gone, with a lost reference in their place. It takes others out of the chart.
        public override string? TextAt(XmlReader reader, string parent, IReadOnlyList<string> above) => reader.LocalName switch
        {
            "f" when above is [.., "ser", "tx" or "val", _] => OfSeries,
            "f" when IsReference(parent) => Reference,
            "f" or "sqref" or "nf" => OfOther,
            _ => null,
        };

        public override string? BlockAt(XmlReader reader, string parent) =>
            !IsReference(parent) ? null : reader.LocalName switch
            {
                Texts => Texts,
                Numbers => Numbers,
                Levels => Levels,
                _ => null,
            };

        private static bool IsReference(string name) => name is "strRef" or "numRef" or "multiLvlStrRef";
    }
}
