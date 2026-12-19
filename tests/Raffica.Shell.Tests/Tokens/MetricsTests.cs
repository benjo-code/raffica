using System.Xml.Linq;
using Xunit;

namespace Raffica.Shell.Tests.Tokens;

/// <summary>The sizes, spacing and radii of appendix A section 4 of the spec, read from Metrics.axaml.</summary>
public sealed class MetricsTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static readonly TheoryData<string, string, string> Rows = new()
    {
        { "Raffica.Space.2", "Double", "2" },
        { "Raffica.Space.4", "Double", "4" },
        { "Raffica.Space.6", "Double", "6" },
        { "Raffica.Space.8", "Double", "8" },
        { "Raffica.Space.10", "Double", "10" },
        { "Raffica.Space.12", "Double", "12" },
        { "Raffica.Space.16", "Double", "16" },
        { "Raffica.Space.24", "Double", "24" },
        { "Raffica.Radius.Surface", "CornerRadius", "0" },
        { "Raffica.Radius.Checkbox", "CornerRadius", "2" },
        { "Raffica.Radius.Control", "CornerRadius", "3" },
        { "Raffica.Radius.Overlay", "CornerRadius", "3" },
        { "Raffica.Size.Button", "Double", "28" },
        { "Raffica.Size.Dropdown", "Double", "28" },
        { "Raffica.Size.HitTargetMin", "Double", "24" },
        { "Raffica.Size.RowList", "Double", "28" },
        { "Raffica.Size.RowFile", "Double", "36" },
        { "Raffica.Size.DialogWidth", "Double", "520" },
        { "Raffica.Size.DialogHeader", "Double", "44" },
        { "Raffica.Size.DialogFooter", "Double", "52" },
        { "Raffica.Size.NotificationBar", "Double", "40" },
        { "Raffica.Size.Icon.Small", "Double", "16" },
        { "Raffica.Size.Icon.Large", "Double", "20" },
        { "Raffica.Size.TitleBar", "Double", "36" },
        { "Raffica.Size.TabRow", "Double", "32" },
        { "Raffica.Size.Ribbon", "Double", "92" },
        { "Raffica.Size.RibbonCompact", "Double", "40" },
        { "Raffica.Size.StatusBar", "Double", "26" },
        { "Raffica.Size.PanelHeader", "Double", "38" },
        { "Raffica.Size.SearchField", "Double", "26" },
        { "Raffica.Size.CaptionButton", "Double", "46" },
        { "Raffica.Size.SpineLabel", "Double", "92" },
        { "Raffica.Size.Chip", "Double", "26" },
        { "Raffica.Size.ChipMin", "Double", "120" },
        { "Raffica.Size.ChipMax", "Double", "232" },
        { "Raffica.Size.IndexTab", "Double", "29" },
        { "Raffica.Size.IndexClip", "Double", "10" },
        { "Raffica.Size.GroupLabel", "Double", "22" },
        { "Raffica.Size.Launcher", "Double", "18" },
        { "Raffica.Size.SheetGap", "Double", "6" },
        { "Raffica.Size.TileLarge", "Double", "60" },
        { "Raffica.Size.TileLargeMin", "Double", "54" },
        { "Raffica.Size.FieldCode", "Double", "18" },
        { "Raffica.Size.StatusCell", "Double", "25" },
        { "Raffica.Size.ZoomButton", "Double", "26" },
        { "Raffica.Size.ZoomButtonHeight", "Double", "20" },
        { "Raffica.Size.ZoomSlider", "Double", "96" },
        { "Raffica.Size.SideIndex", "Double", "28" },
        { "Raffica.Size.SideTab", "Double", "25" },
        { "Raffica.Size.PaneLeft", "Double", "232" },
        { "Raffica.Size.PaneRight", "Double", "300" },
        { "Raffica.Rule.Width", "Double", "1" },
        { "Raffica.Focus.RingWidth", "Double", "2" },
        { "Raffica.Focus.RingOffset", "Double", "2" },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void MetricHasItsPinnedValue(string key, string type, string value)
    {
        var element = Load().Elements().Single(e => (string?)e.Attribute(X + "Key") == key);

        Assert.Equal(type, element.Name.LocalName);
        Assert.Equal(value, element.Value.Trim());
    }

    // The chip row and the title bar measure the chips with the constants of TitleBarMetrics, the style with the tokens: one value.
    [Theory]
    [InlineData("Raffica.Size.ChipMin", Raffica.Shell.Frame.TitleBarMetrics.ChipMin)]
    [InlineData("Raffica.Size.ChipMax", Raffica.Shell.Frame.TitleBarMetrics.ChipMax)]
    [InlineData("Raffica.Size.Button", Raffica.Shell.Frame.TitleBarMetrics.ChipButton)]
    public void TheChipTokensAreTheConstantsOfTheTitleBar(string key, double value)
    {
        var element = Load().Elements().Single(e => (string?)e.Attribute(X + "Key") == key);

        Assert.Equal(value, double.Parse(element.Value.Trim(), System.Globalization.CultureInfo.InvariantCulture));
    }

    // The windows set the widths of the panes with the constants of PaneMetrics: one value with the tokens.
    [Theory]
    [InlineData("Raffica.Size.PaneLeft", Raffica.Shell.Frame.PaneMetrics.LeftWidth)]
    [InlineData("Raffica.Size.PaneRight", Raffica.Shell.Frame.PaneMetrics.RightWidth)]
    public void ThePaneTokensAreTheConstantsOfThePanes(string key, double value)
    {
        var element = Load().Elements().Single(e => (string?)e.Attribute(X + "Key") == key);

        Assert.Equal(value, double.Parse(element.Value.Trim(), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("Raffica.Size.RibbonButton")]
    [InlineData("Raffica.Size.DocumentTab")]
    [InlineData("Raffica.Size.DocumentTabMax")]
    [InlineData("Raffica.Size.StatusCellGap")]
    public void TheMetricsOfTheOldFrameAreGone(string key)
    {
        Assert.DoesNotContain(Load().Elements(), e => (string?)e.Attribute(X + "Key") == key);
    }

    [Fact]
    public void NoMetricOutsideTheTableExists()
    {
        var known = Rows.Select(r => r.Data.Item1).ToHashSet();
        var keys = Load().Elements().Select(e => (string)e.Attribute(X + "Key")!);

        Assert.Empty(keys.Except(known));
    }

    private static XElement Load() => XDocument.Load(TokenFile.StylesPath("Metrics.axaml")).Root!;
}
