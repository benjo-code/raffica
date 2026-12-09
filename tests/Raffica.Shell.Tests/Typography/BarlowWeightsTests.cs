using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

/// <summary>The index face ships 500 and 600 (B1 spec 4.2: Barlow Semi Condensed Medium and SemiBold).</summary>
public sealed class BarlowWeightsTests
{
    private const string Sample = "Einfügen Seite 11 von 111";

    [AvaloniaFact]
    public void Weights500And600HaveDifferentAdvanceWidths()
    {
        var medium = FaceWidths.Of("Raffica.Font.Index", FontWeight.Medium, Sample, 13.5);
        var semiBold = FaceWidths.Of("Raffica.Font.Index", FontWeight.SemiBold, Sample, 13.5);

        Assert.True(medium < semiBold, $"{medium} < {semiBold}");
    }

    [AvaloniaFact]
    public void TheFieldCodeKeyNamesTheIndexFace()
    {
        var app = Application.Current!;
        Assert.True(app.TryGetResource("Raffica.Font.Index", app.ActualThemeVariant, out var index));
        Assert.True(app.TryGetResource("Raffica.Font.FieldCode", app.ActualThemeVariant, out var fieldCode));

        Assert.Equal(((FontFamily)index!).Name, ((FontFamily)fieldCode!).Name);
    }
}
