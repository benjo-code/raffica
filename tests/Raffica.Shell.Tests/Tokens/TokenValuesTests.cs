using Avalonia.Media;
using Xunit;

namespace Raffica.Shell.Tests.Tokens;

/// <summary>
/// Every colour token, copied from table 4.1 of Docs/superpowers/specs/2026-12-09-shell-redesign-b1-design.md (the B1 values)
/// and, for the keys B1 keeps as they were, from appendix A of the Direction D spec.
/// </summary>
public sealed class TokenValuesTests
{
    // 8-digit values are #AARRGGBB in Avalonia (the spec writes CSS alpha): the light scrim is the B1 text colour at 32 %.
    // The dark scrim is black at 50 % (a decision of milestone 1.1).
    public static readonly TheoryData<string, string, string> Rows = new()
    {
        // B1 neutrals (spec 4.1): board, board hover, sheet, field, fill, sheet hover, rule, sheet edge, control edge, text.
        { "Surface.Desk", "#E5E2DC", "#151412" },
        { "Surface.DeskHover", "#D8D4CC", "#24221F" },
        { "Surface.Band", "#FCFBF9", "#272521" },
        { "Surface.Field", "#FFFFFF", "#1B1A17" },
        { "Surface.Fill", "#F1EEE8", "#32302B" },

        // The page of a preview on Start (a Blank tile): white in both themes, as the page is (spec 4.1).
        { "Surface.Paper", "#FFFFFF", "#FFFFFF" },
        { "State.Hover", "#EBE8E1", "#36342E" },
        { "Rule", "#DDD9D0", "#3B3933" },
        { "Grid.Line", "#DDD9D0", "#3B3933" },
        { "Edge.Sheet", "#C8C3B8", "#4A4740" },
        { "Border.Control", "#847F75", "#918C82" },
        { "Text.Primary", "#1D1B18", "#EFECE6" },
        { "Text.Secondary", "#57534C", "#B7B2A8" },
        { "Text.Disabled", "#9E9D9B", "#7B7974" },

        // Text on an accent fill (the on state of a toggle) and on a brand fill (the primary button, spec 4.1).
        { "Text.OnInk", "#FFFFFF", "#1B1A17" },
        { "Text.OnBrand", "#FFFFFF", "#F7F7F5" },
        { "Scrim", "#521D1B18", "#80000000" },

        // Brand inks: the light ink of each app in both themes (spec 4.1). The accents (Ink.*) are unchanged.
        { "Brand.Write", "#1D4F91", "#1D4F91" },
        { "Brand.Sheets", "#1E6B47", "#1E6B47" },
        { "Brand.Pdf", "#5E1A3E", "#5E1A3E" },
        { "Brand.Slides", "#A3420F", "#A3420F" },
        { "Ink.Write", "#1D4F91", "#8DB4EE" },
        { "Ink.Sheets", "#1E6B47", "#7CCBA2" },
        { "Ink.Slides", "#A3420F", "#F0A374" },
        { "Ink.Pdf", "#5E1A3E", "#E5A4C5" },

        // Review violet is unchanged; its tint is the violet mixed into the sheet like the app tints (9 % light, 12 % dark).
        { "Review.Violet", "#7B2FBE", "#B48CF0" },
        { "Review.Tint", "#F0E9F4", "#38313A" },
        { "Danger", "#B21F2D", "#FF6F66" },
        { "Warning.Icon", "#8A6A00", "#D9A93A" },

        // On paper (M2.7): the same in every theme, because the thing they colour sits on white paper (an editor over a page).
        { "Paper.Caret", "#000000", "#000000" },
        { "Paper.Edge", "#1A1D21", "#1A1D21" },
        { "Paper.Selection", "#5F6670", "#5F6670" },
        { "Paper.OnSelection", "#FFFFFF", "#FFFFFF" },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void TokenValuesMatchTheSpec(string token, string light, string dark)
    {
        Assert.Equal(Color.Parse(light), TokenFile.Load("Light")[token]);
        Assert.Equal(Color.Parse(dark), TokenFile.Load("Dark")[token]);
    }

    [Fact]
    public void NoTokenOutsideTheSpecExists()
    {
        var known = Rows.Select(r => r.Data.Item1).ToHashSet();

        Assert.Empty(TokenFile.Load("Light").Keys.Except(known));
        Assert.Empty(TokenFile.Load("Dark").Keys.Except(known));
    }

    [Fact]
    public void TheKeysThatB1ReplacedAreGone()
    {
        foreach (var gone in new[] { "Surface.Page", "Selection.Tint", "Selection.Field", "Button.Primary.Fill", "Button.Primary.Hover" })
        {
            Assert.False(TokenFile.Load("Light").ContainsKey(gone), gone);
        }
    }

    [Fact]
    public void ThePageShadowIsLightOnly()
    {
        Assert.Equal("0 1 2 0 #241A1D21, 0 8 24 0 #1A1A1D21", TokenFile.LoadText("Light", "Raffica.Shadow.Page"));
        Assert.Equal("none", TokenFile.LoadText("Dark", "Raffica.Shadow.Page"));
    }
}
