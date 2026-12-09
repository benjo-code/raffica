using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Raffica.Gallery.Sections;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

/// <summary>
/// Renders the small-type specimen of the gallery (<see cref="TypeSpecimen"/>) at 100, 125 and 150 % (96, 120 and 144 dpi) in
/// both themes. The pictures are for a person to read (plan of milestone 1.3.1, task 9: is the dot of the i apart from its stem);
/// they are written only when <c>RAFFICA_TYPE_SPECIMEN_DIR</c> names a folder and are never committed. Without the variable the
/// test still renders every scale and checks that the specimen shows what it promises.
/// </summary>
public sealed class TypeSpecimenRenderTests
{
    private static readonly double[] Scales = [1.0, 1.25, 1.5];
    private static readonly FontWeight[] IndexWeights = [FontWeight.Medium, FontWeight.SemiBold];

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheSpecimenRendersAtEveryScale(ThemeMode mode)
    {
        ShellTheme.Apply(Application.Current!, mode, AppInk.Write, forceHighContrast: false);
        var specimen = new TypeSpecimen
        {
            Background = new SolidColorBrush(ControlHarness.Token("Raffica.Brush.Surface.Band")),
            Width = 1240,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        };
        var window = new Window { Width = 1280, Height = 900, Content = specimen };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        AssertTheRowsAreThePromisedOnes(specimen);

        var folder = Environment.GetEnvironmentVariable("RAFFICA_TYPE_SPECIMEN_DIR");
        foreach (var scale in Scales)
        {
            var size = new PixelSize((int)Math.Ceiling(specimen.Bounds.Width * scale), (int)Math.Ceiling(specimen.Bounds.Height * scale));
            using var bitmap = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
            bitmap.Render(specimen);

            Assert.True(InkedPixels(bitmap) > 1000, $"the specimen drew almost nothing at {scale:P0}");
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
                var dpi = (int)Math.Round(96 * scale);
                bitmap.Save(Path.Combine(folder, $"type-specimen-{mode.ToString().ToLowerInvariant()}-{dpi}dpi.png"), new PngBitmapEncoderOptions());
            }
        }

        window.Close();
    }

    private static void AssertTheRowsAreThePromisedOnes(TypeSpecimen specimen)
    {
        var samples = specimen.Children.OfType<Grid>().Select(row => row.Children.OfType<TextBlock>().Single(t => t.Name == "Sample")).ToList();
        var labels = specimen.Children.OfType<Grid>().Select(row => row.Children.OfType<TextBlock>().Single(t => t.Name != "Sample")).ToList();

        // Every index style twice (its own weight and the other one), the two text styles once.
        Assert.Equal((TypeSpecimen.TypeClasses.Count * 2) - 2, samples.Count);
        Assert.All(samples, s => Assert.Equal(TypeSpecimen.Words, s.Text));
        Assert.All(labels, l => Assert.False(string.IsNullOrEmpty(l.Text)));
        Assert.Contains(TypeSpecimen.Words, c => c == 'ä');
        Assert.Contains("1", TypeSpecimen.Words, StringComparison.Ordinal);

        var index = 0;
        foreach (var classes in TypeSpecimen.TypeClasses)
        {
            var styled = samples[index++];
            if (classes[0] is "ui" or "secondary")
            {
                continue;
            }

            var other = samples[index++];
            Assert.Equal(styled.FontSize, other.FontSize);
            Assert.Equal(styled.FontFamily, other.FontFamily);
            Assert.Contains(styled.FontWeight, IndexWeights);
            Assert.Contains(other.FontWeight, IndexWeights);
            Assert.NotEqual(styled.FontWeight, other.FontWeight);
        }
    }

    /// <summary>The number of pixels that differ from the top left one (the sheet behind the first row).</summary>
    private static int InkedPixels(RenderTargetBitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var bytes = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), bytes.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        var inked = 0;
        for (var i = 0; i < bytes.Length; i += 4)
        {
            if (bytes[i] != bytes[0] || bytes[i + 1] != bytes[1] || bytes[i + 2] != bytes[2])
            {
                inked++;
            }
        }

        return inked;
    }
}
