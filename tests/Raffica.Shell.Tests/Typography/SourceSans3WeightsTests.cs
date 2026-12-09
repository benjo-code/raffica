using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

/// <summary>
/// The text face ships two static weights (B1 spec 4.2: Source Sans 3 400 and 600). A variable font or a missing file would make
/// Avalonia draw one weight for both, with one width.
/// </summary>
public sealed class SourceSans3WeightsTests
{
    private const string Sample = "Save the document as a new file";

    [AvaloniaFact]
    public void Weights400And600HaveDifferentAdvanceWidths()
    {
        var regular = FaceWidths.Of("Raffica.Font.Ui", FontWeight.Normal, Sample, 14);
        var semiBold = FaceWidths.Of("Raffica.Font.Ui", FontWeight.SemiBold, Sample, 14);

        Assert.True(regular < semiBold, $"{regular} < {semiBold}");
    }
}
