using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

internal enum ThresholdKind
{
    Min,
    Max,

    /// <summary>The lowest number, or 0 when all are higher.</summary>
    AutoMin,

    /// <summary>The highest number, or 0 when all are lower.</summary>
    AutoMax,
    Number,
    Percent,
    Percentile,
}

/// <summary>A place on a scale. <paramref name="Inclusive"/> says whether a value that equals it has reached it; only icons ask.</summary>
internal readonly record struct Threshold(ThresholdKind Kind, double Value, bool Inclusive);

/// <summary>A rule that draws a number by its place between thresholds, which may depend on all numbers of the ranges.</summary>
internal abstract record ScaleRule(Threshold[] Thresholds) : StatisticRule
{
    /// <summary>The extension with which a file says that a data bar has more to it than the first version of the format can hold.</summary>
    private const string BarExtension = "{B025F937-C7B1-47D3-B67F-A62EFF666E3E}";

    /// <summary>Whether the test can be made without the numbers of the ranges.</summary>
    public bool IsConstant => Array.TrueForAll(Thresholds, t => t.Kind == ThresholdKind.Number);

    /// <summary>The test for thresholds with these values, null when nothing can be said with them.</summary>
    public abstract RuleTest? TestOf(double[] limits);

    /// <summary>The test of a rule whose thresholds are all constants.</summary>
    public RuleTest? ConstantTest() => TestOf([.. Thresholds.Select(t => t.Value)]);

    public static bool IsScale(string type) => type is "colorScale" or "dataBar" or "iconSet";

    /// <summary>Reads what a rule keeps as XML, null for everything that cannot be told, a formula and an unknown icon set included.</summary>
    public static ScaleRule? Parse(ConditionalRule rule, CellStyles styles)
    {
        // What the rule keeps is one element or more, without one around them.
        if (rule.ChildXml is null || StyleXml.Parse("<rule>" + rule.ChildXml + "</rule>") is not { } root || root.Child(rule.Type) is not { } scale)
        {
            return null;
        }

        var thresholds = new List<Threshold>();
        foreach (var child in scale.Children)
        {
            if (child.Name == "cfvo")
            {
                if (ThresholdOf(child) is not { } threshold)
                {
                    return null;
                }

                thresholds.Add(threshold);
            }
        }

        return rule.Type switch
        {
            "colorScale" => ColorScale([.. thresholds], scale, styles),
            "dataBar" => DataBar([.. thresholds], scale, root, styles),
            _ => IconSets.RuleOf([.. thresholds], scale),
        };
    }

    private static Threshold? ThresholdOf(StyleXml element)
    {
        var kind = element["type"] switch
        {
            "min" => ThresholdKind.Min,
            "max" => ThresholdKind.Max,
            "num" or "formula" => ThresholdKind.Number,
            "percent" => ThresholdKind.Percent,
            "percentile" => ThresholdKind.Percentile,
            _ => (ThresholdKind?)null,
        };
        var isInclusive = element.Flag("gte", true);
        return kind switch
        {
            null => null,
            ThresholdKind.Min or ThresholdKind.Max => new Threshold(kind.Value, 0, isInclusive),

            // Each of them may be a formula.
            _ => element["val"] is { } text && Operand.Parse(text) is { Kind: CellKind.Number } operand ? new Threshold(kind.Value, operand.Number, isInclusive) : null,
        };
    }

    private static ColorScaleRule? ColorScale(Threshold[] thresholds, StyleXml scale, CellStyles styles)
    {
        uint?[] colors = [.. scale.Children.Where(c => c.Name == "color").Select(styles.ColorOf)];
        return thresholds.Length is 2 or 3 && colors.Length == thresholds.Length && Array.TrueForAll(colors, c => c is not null)
            ? new ColorScaleRule(thresholds, [.. colors.Select(c => c!.Value)])
            : null;
    }

    private static DataBarRule? DataBar(Threshold[] thresholds, StyleXml bar, StyleXml root, CellStyles styles)
    {
        if (thresholds.Length != 2 || bar.Child("color") is not { } element || styles.ColorOf(element) is not { } color)
        {
            return null;
        }

        var hasAxis = root.Children.Any(l => l.Name == "extLst" && l.Children.Any(e => string.Equals(e["uri"], BarExtension, StringComparison.OrdinalIgnoreCase)));
        var hidesValue = !bar.Flag("showValue", true);
        if (hasAxis)
        {
            // Only the extension, which is not read, tells an automatic end from "lowest value".
            // The automatic one is what a bar has unless somebody chose otherwise.
            Threshold[] ends = Array.ConvertAll(thresholds, t => t.Kind switch
            {
                ThresholdKind.Min => t with { Kind = ThresholdKind.AutoMin },
                ThresholdKind.Max => t with { Kind = ThresholdKind.AutoMax },
                _ => t,
            });
            return new DataBarRule(ends, color, 0, 100, true, hidesValue);
        }

        var shortest = bar["minLength"] is null ? 10 : bar.Integer("minLength");
        var longest = bar["maxLength"] is null ? 90 : bar.Integer("maxLength");
        return shortest >= 0 && shortest <= longest && longest <= 100 ? new DataBarRule(thresholds, color, shortest.Value, longest.Value, false, hidesValue) : null;
    }
}

internal sealed record ColorScaleRule(Threshold[] Thresholds, uint[] Colors) : ScaleRule(Thresholds)
{
    public override RuleTest? TestOf(double[] limits)
    {
        // Excel puts the thresholds in order but not their colours.
        double[] sorted = [.. limits.Order()];
        return double.IsFinite(sorted[^1] - sorted[0]) ? new ColorScaleTest(sorted, Colors) : null;
    }
}

/// <param name="Thresholds">Where the bar is shortest and longest.</param>
/// <param name="Color">The colour of the bar, with an axis only of numbers that are not negative.</param>
/// <param name="Shortest">The length for the lower threshold in percent of the cell.</param>
/// <param name="Longest">The length for the upper one.</param>
/// <param name="HasAxis">Whether bars begin at an axis where 0 is, those of negative numbers to the left. Without it all begin on the left.</param>
/// <param name="HidesValue">Whether the cell shows no text.</param>
internal sealed record DataBarRule(Threshold[] Thresholds, uint Color, int Shortest, int Longest, bool HasAxis, bool HidesValue) : ScaleRule(Thresholds)
{
    public override RuleTest? TestOf(double[] limits)
    {
        var (low, high) = (limits[0], limits[1]);
        return !double.IsFinite(high - low) ? null
            : HasAxis ? new AxisBarTest(Math.Min(low, high), Math.Max(low, high), Color, HidesValue)
            : new BarTest(low, high, Color, Shortest, Longest, HidesValue);
    }
}

internal sealed record IconSetRule(Threshold[] Thresholds, CellDecoration[] Icons, bool HidesValue) : ScaleRule(Thresholds)
{
    public override RuleTest TestOf(double[] limits) => new IconTest(limits, Array.ConvertAll(Thresholds, t => t.Inclusive), Icons, HidesValue);
}

/// <summary>A rule that colours or decorates every number.</summary>
internal abstract record ScaleTest : RuleTest
{
    public override bool Matches(in CellValue value, System.Globalization.CultureInfo culture) => value.Kind == CellKind.Number;

    /// <summary>How far a number has come from one limit to the other, from 0 to 1. Two equal limits have it in the middle.</summary>
    protected static double Share(double value, double low, double high) =>
        low == high ? value < low ? 0 : value > low ? 1 : 0.5 : Math.Clamp((value - low) / (high - low), 0, 1);
}

/// <summary>A fill between the colours of two or three limits, which are in order.</summary>
internal sealed record ColorScaleTest(double[] Limits, uint[] Colors) : ScaleTest
{
    /// <summary>By what the arrays hold, so that a copy of a rule is known as one.</summary>
    public bool Equals(ColorScaleTest? other) => other is not null && Limits.AsSpan().SequenceEqual(other.Limits) && Colors.AsSpan().SequenceEqual(other.Colors);

    public override int GetHashCode() => HashCode.Combine(Limits[0], Limits[^1], Colors[0], Colors[^1]);

    /// <summary>The colour of a number. There are no more than some 1,500 of them, because each channel goes in whole steps.</summary>
    public uint ColorAt(double value)
    {
        if (value >= Limits[^1])
        {
            return Colors[^1];
        }

        if (value <= Limits[0])
        {
            return Colors[0];
        }

        var next = value <= Limits[1] ? 1 : 2;
        var (from, to) = (Colors[next - 1], Colors[next]);
        var share = (value - Limits[next - 1]) / (Limits[next] - Limits[next - 1]);
        if (next == 2)
        {
            // Excel takes the place on the whole scale, from 0.5 on for this half, and loses the last digit. It decides where a channel is a whole number.
            share = (0.5 + (0.5 * share) - 0.5) * 2;
        }

        var color = 0xFF000000u;
        for (var shift = 0; shift < 24; shift += 8)
        {
            // Excel cuts the change off, it does not round it.
            var start = (int)((from >> shift) & 0xFF);
            color |= (uint)(start + (int)(((int)((to >> shift) & 0xFF) - start) * share)) << shift;
        }

        return color;
    }
}

/// <summary>A rule that draws something beside the text. Of the bars of a cell the first one shows, and so of its icons.</summary>
internal abstract record DecorationTest(bool HidesValue) : ScaleTest
{
    public abstract CellDecoration? DecorationOf(double value);
}

/// <summary>A bar from the left, longest at <paramref name="High"/>, which may be the lower number.</summary>
internal sealed record BarTest(double Low, double High, uint Color, int Shortest, int Longest, bool HidesValue) : DecorationTest(HidesValue)
{
    public override CellDecoration DecorationOf(double value) =>
        new(0, (Shortest + ((Longest - Shortest) * Share(value, Low, High))) / 100, Color, null) { HidesValue = HidesValue };
}

/// <summary>A bar that begins at an axis where 0 is, or at the edge that is nearest to it. Those of negative numbers are red.</summary>
internal sealed record AxisBarTest(double Low, double High, uint Color, bool HidesValue) : DecorationTest(HidesValue)
{
    /// <summary>What Excel gives them unless the user chooses another colour, which only the extension tells.</summary>
    private const uint NegativeColor = 0xFFFF0000;

    private readonly double _axis = Low == 0 && High == 0 ? 0.5 : Low >= 0 ? 0 : High <= 0 ? 1 : Share(0, Low, High);

    public override CellDecoration DecorationOf(double value)
    {
        var end = Share(value, Low, High);
        return new CellDecoration(Math.Min(_axis, end), Math.Max(_axis, end), value < 0 ? NegativeColor : Color, null) { HidesValue = HidesValue };
    }
}

/// <summary>The icon of the last threshold that a number has reached, none when it has reached none. Every digit counts here.</summary>
internal sealed record IconTest(double[] Limits, bool[] Inclusive, CellDecoration[] Icons, bool HidesValue) : DecorationTest(HidesValue)
{
    /// <summary>By what the arrays hold, so that a copy of a rule is known as one.</summary>
    public bool Equals(IconTest? other) =>
        other is not null
        && HidesValue == other.HidesValue
        && Limits.AsSpan().SequenceEqual(other.Limits)
        && Inclusive.AsSpan().SequenceEqual(other.Inclusive)
        && Icons.AsSpan().SequenceEqual(other.Icons);

    public override int GetHashCode() => HashCode.Combine(Limits.Length, Limits[0], Limits[^1], Icons[0], HidesValue);

    public override CellDecoration? DecorationOf(double value)
    {
        for (var i = Limits.Length - 1; i >= 0; i--)
        {
            if (Inclusive[i] ? value >= Limits[i] : value > Limits[i])
            {
                return Icons[i];
            }
        }

        return null;
    }
}
