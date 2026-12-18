using Avalonia.Media;
using Raffica.Shell.Theming;
using Xunit;

namespace Raffica.Shell.Tests.Tokens;

public sealed class ContrastTests
{
    public static readonly TheoryData<string> Themes = ["Light", "Dark"];

    public static readonly TheoryData<string> ThemesWithHighContrast = ["Light", "Dark", "HighContrast"];

    private static readonly string[] Apps = ["Write", "Sheets", "Pdf", "Slides"];

    [Theory]
    [MemberData(nameof(Themes))]
    public void EveryTokenIsClassified(string theme)
    {
        var tokens = TokenFile.Load(theme).Keys.ToHashSet();
        var classified = ContrastPolicy.Tokens.Keys.ToHashSet();

        Assert.Empty(tokens.Except(classified));
        Assert.Empty(classified.Except(tokens));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void PairingsMeetTheirThreshold(string theme)
    {
        var colors = TokenFile.Load(theme);
        var failures = new List<string>();

        foreach (var (name, (kind, _)) in ContrastPolicy.Tokens)
        {
            if (kind is not (ContrastKind.Text or ContrastKind.Ui))
            {
                continue;
            }

            foreach (var background in ContrastPolicy.Backgrounds)
            {
                if (ContrastPolicy.IsExempt(name, background, theme))
                {
                    continue;
                }

                var ratio = WcagContrast.Ratio(colors[name], colors[background]);
                if (ratio < ContrastPolicy.Threshold(kind))
                {
                    failures.Add($"{theme} {name} on {background}: {ratio:0.00} < {ContrastPolicy.Threshold(kind)}");
                }
            }
        }

        Assert.Empty(failures);
    }

    [Theory]
    [MemberData(nameof(ThemesWithHighContrast))]
    public void FilledPairingsMeetTheirThreshold(string theme)
    {
        var c = TokenFile.Load(theme);
        var failures = new List<string>();

        void Check(string foreground, string background, double threshold)
        {
            var ratio = WcagContrast.Ratio(c[foreground], c[background]);
            if (ratio < threshold)
            {
                failures.Add($"{theme} {foreground} on {background}: {ratio:0.00} < {threshold}");
            }
        }

        foreach (var fill in new[] { "Ink.Write", "Ink.Sheets", "Ink.Slides", "Ink.Pdf", "Review.Violet", "Danger" })
        {
            Check("Text.OnInk", fill, 4.5);
        }

        foreach (var app in Apps)
        {
            Check("Text.OnBrand", "Brand." + app, 4.5);

            // The caret of the Blank preview on Start is the brand ink on the paper of the preview: a UI part.
            Check("Brand." + app, "Surface.Paper", 3.0);
        }

        Check("Text.Primary", "Review.Tint", 4.5);
        Check("Review.Violet", "Review.Tint", 3.0);

        Assert.Empty(failures);
    }

    /// <summary>
    /// The run-time colours of every app (B1 spec 4.1 and appendix A), made by <see cref="InkMix"/> exactly as
    /// <see cref="ShellTheme"/> makes them: the accent and the text on both tints, secondary text on the tint of a selected
    /// row (tint 2 marks text selections and pressed states, which hold primary text), the brand text on the brand and on its
    /// hover, and in dark the edge of the primary button on the sheet.
    /// </summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void AppPairingsMeetTheirThreshold(string theme)
    {
        var c = TokenFile.Load(theme);
        var dark = theme == "Dark";
        var sheet = c["Surface.Band"];
        var failures = new List<string>();

        void Check(string what, Color foreground, Color background, double threshold)
        {
            var ratio = WcagContrast.Ratio(foreground, background);
            if (ratio < threshold)
            {
                failures.Add($"{theme} {what}: {ratio:0.00} < {threshold}");
            }
        }

        foreach (var app in Apps)
        {
            var accent = c["Ink." + app];
            var brand = c["Brand." + app];
            var tint = InkMix.Tint(accent, sheet, dark);
            var strong = InkMix.TintStrong(accent, sheet, dark);

            Check(app + " accent on tint", accent, tint, 4.5);
            Check(app + " accent on tint 2", accent, strong, 4.5);
            Check(app + " text on tint", c["Text.Primary"], tint, 4.5);
            Check(app + " text on tint 2", c["Text.Primary"], strong, 4.5);
            Check(app + " text 2 on tint", c["Text.Secondary"], tint, 4.5);
            Check(app + " accent on sheet", accent, sheet, 4.5);
            Check(app + " accent on board", accent, c["Surface.Desk"], 4.5);
            Check(app + " accent on field", accent, c["Surface.Field"], 4.5);
            Check(app + " brand text on brand", c["Text.OnBrand"], brand, 4.5);
            Check(app + " brand text on brand hover", c["Text.OnBrand"], InkMix.PrimaryHover(brand), 4.5);
            if (dark)
            {
                Check(app + " primary edge on sheet", InkMix.PrimaryEdge(accent, brand), sheet, 3.0);
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void AFewRatiosAreThoseOfAppendixA()
    {
        var light = TokenFile.Load("Light");
        var dark = TokenFile.Load("Dark");

        static double R(Color a, Color b) => Math.Round(WcagContrast.Ratio(a, b), 2);

        Assert.Equal(16.61, R(light["Text.Primary"], light["Surface.Band"]));
        Assert.Equal(12.97, R(dark["Text.Primary"], dark["Surface.Band"]));
        Assert.Equal(5.91, R(light["Text.Secondary"], light["Surface.Desk"]));
        Assert.Equal(3.08, R(light["Border.Control"], light["Surface.Desk"]));
        Assert.Equal(5.20, R(dark["Border.Control"], dark["Surface.Field"]));
        Assert.Equal(11.63, R(light["Text.Primary"], light["Surface.DeskHover"]));
        Assert.Equal(8.14, R(light["Text.OnBrand"], light["Brand.Write"]));
        Assert.Equal(7.59, R(dark["Text.OnBrand"], dark["Brand.Write"]));
        Assert.Equal(4.55, R(InkMix.PrimaryEdge(dark["Ink.Write"], dark["Brand.Write"]), dark["Surface.Band"]));
        Assert.Equal(4.10, R(InkMix.PrimaryEdge(dark["Ink.Pdf"], dark["Brand.Pdf"]), dark["Surface.Band"]));
        Assert.Equal(4.86, R(light["Ink.Slides"], light["Surface.Desk"]));
    }

    /// <summary>
    /// The streaks of the spine label are the app's dark ink on its brand ink in both themes (B1 spec, appendix A): UI parts, at
    /// least 3 : 1; the four ratios are those of the appendix (Slides is the closest, 3.05).
    /// </summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void StreaksOnBrandPassForEveryApp(string theme)
    {
        var dark = TokenFile.Load("Dark");
        var c = TokenFile.Load(theme);
        var appendix = new Dictionary<string, double> { ["Write"] = 3.84, ["Sheets"] = 3.36, ["Pdf"] = 6.17, ["Slides"] = 3.05 };

        foreach (var app in Apps)
        {
            var ratio = WcagContrast.Ratio(dark["Ink." + app], c["Brand." + app]);
            Assert.True(ratio >= 3.0, $"{theme} {app} streaks on brand: {ratio:0.00} < 3");
            Assert.Equal(appendix[app], Math.Round(ratio, 2));
        }
    }

    /// <summary>The spine word (<c>Text.OnBrand</c>, author's call 14) on each brand ink: text, at least 4.5 : 1.</summary>
    [Theory]
    [MemberData(nameof(ThemesWithHighContrast))]
    public void TheSpineWordPassesOnBrand(string theme)
    {
        var c = TokenFile.Load(theme);

        foreach (var app in Apps)
        {
            var ratio = WcagContrast.Ratio(c["Text.OnBrand"], c["Brand." + app]);
            Assert.True(ratio >= 4.5, $"{theme} {app} word on brand: {ratio:0.00} < 4.5");
        }

        if (theme == "Light")
        {
            var appendix = new Dictionary<string, double> { ["Write"] = 8.14, ["Sheets"] = 6.46, ["Pdf"] = 12.40, ["Slides"] = 6.28 };
            foreach (var app in Apps)
            {
                Assert.Equal(appendix[app], Math.Round(WcagContrast.Ratio(c["Text.OnBrand"], c["Brand." + app]), 2));
            }
        }
    }

    [Theory]
    [MemberData(nameof(ThemesWithHighContrast))]
    public void OnPaperTokensMeetTheirThresholdAgainstWhite(string theme)
    {
        var c = TokenFile.Load(theme);
        var paper = Color.Parse(ContrastPolicy.PaperWhite);
        var failures = new List<string>();

        foreach (var name in ContrastPolicy.Tokens.Where(t => t.Value.Kind == ContrastKind.OnPaper).Select(t => t.Key).Where(n => n != "Paper.OnSelection"))
        {
            var ratio = WcagContrast.Ratio(c[name], paper);
            if (ratio < 3.0)
            {
                failures.Add($"{theme} {name} on paper white: {ratio:0.00} < 3");
            }
        }

        var text = WcagContrast.Ratio(c["Paper.OnSelection"], c["Paper.Selection"]);
        if (text < 4.5)
        {
            failures.Add($"{theme} Paper.OnSelection on Paper.Selection: {text:0.00} < 4.5");
        }

        // Fixed pair: the same in every theme.
        foreach (var name in new[] { "Paper.Caret", "Paper.Edge", "Paper.Selection", "Paper.OnSelection" })
        {
            Assert.Equal(TokenFile.Load("Light")[name], c[name]);
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void ForbiddenPairingsReallyFail()
    {
        foreach (var (foreground, background, theme) in ContrastPolicy.Forbidden)
        {
            var colors = TokenFile.Load(theme);
            var kind = ContrastPolicy.Tokens[foreground].Kind;

            Assert.True(
                WcagContrast.Ratio(colors[foreground], colors[background]) < ContrastPolicy.Threshold(kind),
                $"{theme} {foreground} on {background} now passes: take it off the forbidden list.");
        }
    }

    [Fact]
    public void ExemptPairingsReallyFail()
    {
        foreach (var (foreground, background, _) in ContrastPolicy.ExemptPairings)
        {
            foreach (var theme in new[] { "Light", "Dark" })
            {
                var colors = TokenFile.Load(theme);
                var kind = ContrastPolicy.Tokens[foreground].Kind;

                Assert.True(
                    WcagContrast.Ratio(colors[foreground], colors[background]) < ContrastPolicy.Threshold(kind),
                    $"{theme} {foreground} on {background} now passes: drop the exemption.");
            }
        }
    }
}
