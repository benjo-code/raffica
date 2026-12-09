using Avalonia.Media;
using Raffica.Shell.Theming;
using Xunit;

namespace Raffica.Shell.Tests.Tokens;

/// <summary>The colour mixes of the B1 spec (4.1): CSS color-mix in sRGB, each channel rounded half away from zero, as the design canvas computed them.</summary>
public sealed class InkMixTests
{
    private static readonly Color LightSheet = Color.Parse("#FCFBF9");
    private static readonly Color DarkSheet = Color.Parse("#272521");
    private static readonly Color WriteBrand = Color.Parse("#1D4F91");
    private static readonly Color WriteDarkAccent = Color.Parse("#8DB4EE");

    [Fact]
    public void TheWriteTintsAreThoseOfTheCanvas()
    {
        Assert.Equal(Color.Parse("#E8ECF0"), InkMix.Tint(WriteBrand, LightSheet, dark: false));
        Assert.Equal(Color.Parse("#D8DFE8"), InkMix.TintStrong(WriteBrand, LightSheet, dark: false));
        Assert.Equal(Color.Parse("#33363A"), InkMix.Tint(WriteDarkAccent, DarkSheet, dark: true));
        Assert.Equal(Color.Parse("#3D444E"), InkMix.TintStrong(WriteDarkAccent, DarkSheet, dark: true));
    }

    [Fact]
    public void ThePrimaryButtonColoursAreThoseOfTheCanvas()
    {
        Assert.Equal(Color.Parse("#628ECB"), InkMix.PrimaryEdge(WriteDarkAccent, WriteBrand));
        Assert.Equal(Color.Parse("#19437B"), InkMix.PrimaryHover(WriteBrand));
    }

    [Fact]
    public void TheReviewTintIsTheVioletMixedLikeTheAppTints()
    {
        Assert.Equal(Color.Parse("#F0E9F4"), InkMix.Tint(Color.Parse("#7B2FBE"), LightSheet, dark: false));
        Assert.Equal(Color.Parse("#38313A"), InkMix.Tint(Color.Parse("#B48CF0"), DarkSheet, dark: true));
    }

    [Fact]
    public void AColourMixedWithItselfIsItselfAndTheSharesGiveTheEnds()
    {
        Assert.Equal(WriteBrand, InkMix.Mix(WriteBrand, 0.37, WriteBrand));
        Assert.Equal(WriteBrand, InkMix.Mix(WriteBrand, 1, LightSheet));
        Assert.Equal(LightSheet, InkMix.Mix(WriteBrand, 0, LightSheet));
    }

    [Fact]
    public void AHalfIsRoundedAwayFromZero()
    {
        // 0.5 * 1 + 0.5 * 0 = 0.5 rounds to 1, 0.5 * 3 + 0.5 * 0 = 1.5 rounds to 2 (banker's rounding would give 0 and 2).
        Assert.Equal(Color.FromRgb(1, 2, 0), InkMix.Mix(Color.FromRgb(1, 3, 0), 0.5, Colors.Black));
    }
}
