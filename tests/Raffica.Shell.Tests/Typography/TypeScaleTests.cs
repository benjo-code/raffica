using System.Globalization;
using System.Xml.Linq;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

/// <summary>
/// The weight rules of the B1 type scale (spec 2026-12-09-shell-redesign-b1-design.md, section 4.2), read from every style of the
/// shell: the index face below 13.5 px is always 600 (owner's decision 3: 500 merges the dot of the i there), the text face has no
/// 500, and nothing is 700 (the spine words are outlines, not text).
/// </summary>
public sealed class TypeScaleTests
{
    private const string IndexFace = "{DynamicResource Raffica.Font.Index}";
    private const string FieldCodeFace = "{DynamicResource Raffica.Font.FieldCode}";
    private const string TextFace = "{DynamicResource Raffica.Font.Ui}";

    [Fact]
    public void TheIndexFaceBelow13Point5IsAlways600()
    {
        var failures = Styles()
            .Where(s => s.Family is IndexFace or FieldCodeFace && s.Size is < 13.5)
            .Where(s => s.Weight != "600")
            .Select(s => $"{s.Where}: {s.Size} px in weight {s.Weight ?? "(none)"}")
            .ToList();

        Assert.Empty(failures);
    }

    [Fact]
    public void TheTextFaceHasNoWeight500()
    {
        var failures = Styles().Where(s => s.Family == TextFace && s.Weight is "500" or "Medium").Select(s => s.Where).ToList();

        Assert.Empty(failures);
    }

    [Fact]
    public void NoStyleSetsWeight700()
    {
        var failures = Styles().Where(s => s.Weight is "700" or "Bold").Select(s => s.Where).ToList();

        Assert.Empty(failures);
    }

    [Fact]
    public void TheIndexClassesHaveTheSizesOfTheSpec()
    {
        var byClass = Styles().Where(s => s.Where.Contains("TextBlock.index-", StringComparison.Ordinal)).ToDictionary(s => s.Where);

        Assert.Equal((16.0, "500"), Of(byClass, "index-tab"));
        Assert.Equal((14.0, "500"), Of(byClass, "index-side"));
        Assert.Equal((13.5, "500"), Of(byClass, "index-figure"));
        Assert.Equal((13.0, "600"), Of(byClass, "index-small"));
    }

    /// <summary>
    /// The index face only in a size and weight whose i kept its dot apart from the stem in the reading of milestone 1.3.1 (Skia,
    /// light and dark, Windows and Linux at 100 to 200 %, macOS at 1x and 2x): 12.5 / 600 merged at 150 % and 15 / 600 at
    /// 125 %, so the small styles are 13 and the command tab 16. The current command tab is checked in its 600 too. 14 / 600
    /// merges the dot on macOS at 1x, so the side tab stays 500 when it is current (milestone 1.3.3). A new size of the index
    /// face needs a new reading first.
    /// </summary>
    [Fact]
    public void TheIndexFaceUsesOnlySizesThatWereReadCleanAtEveryScale()
    {
        (double, string)[] clean = [(13.0, "600"), (13.5, "500"), (14.0, "500"), (14.0, "600"), (16.0, "500"), (16.0, "600")];
        var styles = Styles();
        var failures = styles
            .Where(s => s.Family is IndexFace or FieldCodeFace && s.Size is not null)
            .Where(s => !clean.Contains((s.Size!.Value, s.Weight ?? "(none)")))
            .Select(s => $"{s.Where}: {s.Size} px in weight {s.Weight ?? "(none)"}")
            .ToList();

        // The current command tab sets only the weight; its size is the one of the plain class.
        var current = styles.Single(s => s.Where.Contains("TextBlock.index-tab.current", StringComparison.Ordinal));
        var size = styles.Single(s => s.Where.EndsWith("TextBlock.index-tab", StringComparison.Ordinal)).Size!.Value;
        if (!clean.Contains((size, current.Weight ?? "(none)")))
        {
            failures.Add($"index-tab.current: {size} px in weight {current.Weight}");
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void TheCurrentSideTabStaysAt500()
    {
        var styles = Styles();

        Assert.DoesNotContain(styles, s => s.Where.Contains("index-side.current", StringComparison.Ordinal));
        var side = styles.Single(s => s.Where.EndsWith("TextBlock.index-side", StringComparison.Ordinal));
        Assert.Equal((14.0, "500"), (side.Size, side.Weight));
    }
    [Fact]
    public void TheMediumTextClassIsGone()
    {
        Assert.DoesNotContain(Styles(), s => s.Where.Contains("ui-medium", StringComparison.Ordinal));
    }

    private static (double?, string?) Of(Dictionary<string, FontStyle> byClass, string name)
    {
        var style = byClass.Values.Single(s => s.Where.EndsWith("TextBlock." + name, StringComparison.Ordinal));
        return (style.Size, style.Weight);
    }

    /// <summary>Every place in the shell's styles that sets a font: a Style or ControlTheme by its setters, an element by its attributes.</summary>
    private static List<FontStyle> Styles()
    {
        var root = RepoPaths.Combine("src", "Raffica.Shell", "Styles");
        var found = new List<FontStyle>();
        foreach (var file in Directory.EnumerateFiles(root, "*.axaml", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(root, file);
            foreach (var element in XDocument.Load(file).Descendants())
            {
                if (element.Name.LocalName is "Style" or "ControlTheme")
                {
                    var setters = element.Elements().Where(e => e.Name.LocalName == "Setter")
                        .ToDictionary(e => (string)e.Attribute("Property")!, e => (string?)e.Attribute("Value"));
                    if (setters.ContainsKey("FontFamily") || setters.ContainsKey("FontSize") || setters.ContainsKey("FontWeight"))
                    {
                        var where = $"{name} {(string?)element.Attribute("Selector") ?? (string?)element.Attribute("TargetType")}";
                        found.Add(new FontStyle(where, setters.GetValueOrDefault("FontFamily"), Size(setters.GetValueOrDefault("FontSize")), setters.GetValueOrDefault("FontWeight")));
                    }
                }
                else if (element.Attribute("FontFamily") is { } family)
                {
                    found.Add(new FontStyle($"{name} {element.Name.LocalName}", family.Value, Size((string?)element.Attribute("FontSize")), (string?)element.Attribute("FontWeight")));
                }
            }
        }

        return found;
    }

    private static double? Size(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ? size : null;

    private sealed record FontStyle(string Where, string? Family, double? Size, string? Weight);
}
