namespace Raffica.Sheets.Grid;

/// <summary>The icon sets of a file and the icons that stand for them.</summary>
internal static class IconSets
{
    // The colours Excel draws them in.
    private const uint Red = 0xFFD65532;
    private const uint Yellow = 0xFFEAC282;
    private const uint Green = 0xFF68A490;
    private const uint Gray = 0xFF808080;
    private const uint Black = 0xFF505050;

    /// <summary>The rule for an element of a file. Null for a set that is not known or has icons there is no kind for, and for a wrong number of thresholds.</summary>
    public static IconSetRule? RuleOf(Threshold[] thresholds, StyleXml element)
    {
        var icons = IconsOf(element["iconSet"] ?? "3TrafficLights1");
        if (icons is null || icons.Length != thresholds.Length)
        {
            return null;
        }

        if (element.Flag("reverse"))
        {
            Array.Reverse(icons);
        }

        var hidesValue = !element.Flag("showValue", true);
        return new IconSetRule(thresholds, Array.ConvertAll(icons, i => new CellDecoration(null, null, i.Color, i.Kind) { HidesValue = hidesValue }), hidesValue);
    }

    /// <summary>
    /// The icons of a set for the lowest numbers first. Left out are 3Signs (a diamond), 4RedToBlack (a gray and a pink circle) and the sets that show a
    /// share (4Rating, 5Rating, 5Quarters): one kind for all of them would say something else.
    /// </summary>
    private static (IconKind Kind, uint Color)[]? IconsOf(string name) => name switch
    {
        "3Arrows" => [(IconKind.ArrowDown, Red), (IconKind.ArrowRight, Yellow), (IconKind.ArrowUp, Green)],
        "3ArrowsGray" => [(IconKind.ArrowDown, Gray), (IconKind.ArrowRight, Gray), (IconKind.ArrowUp, Gray)],
        "3Flags" => [(IconKind.Flag, Red), (IconKind.Flag, Yellow), (IconKind.Flag, Green)],
        "3TrafficLights1" or "3TrafficLights2" => [(IconKind.CircleRed, Red), (IconKind.CircleYellow, Yellow), (IconKind.CircleGreen, Green)],
        "3Symbols" or "3Symbols2" => [(IconKind.Cross, Red), (IconKind.Exclamation, Yellow), (IconKind.Check, Green)],
        "4Arrows" => [(IconKind.ArrowDown, Red), (IconKind.ArrowDownRight, Yellow), (IconKind.ArrowUpRight, Yellow), (IconKind.ArrowUp, Green)],
        "4ArrowsGray" => [(IconKind.ArrowDown, Gray), (IconKind.ArrowDownRight, Gray), (IconKind.ArrowUpRight, Gray), (IconKind.ArrowUp, Gray)],
        "4TrafficLights" => [(IconKind.CircleBlack, Black), (IconKind.CircleRed, Red), (IconKind.CircleYellow, Yellow), (IconKind.CircleGreen, Green)],
        "5Arrows" =>
        [
            (IconKind.ArrowDown, Red), (IconKind.ArrowDownRight, Yellow), (IconKind.ArrowRight, Yellow), (IconKind.ArrowUpRight, Yellow), (IconKind.ArrowUp, Green),
        ],
        "5ArrowsGray" =>
        [
            (IconKind.ArrowDown, Gray), (IconKind.ArrowDownRight, Gray), (IconKind.ArrowRight, Gray), (IconKind.ArrowUpRight, Gray), (IconKind.ArrowUp, Gray),
        ],
        _ => null,
    };
}
