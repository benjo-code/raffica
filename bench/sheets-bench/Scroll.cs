using System.Diagnostics;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using SkiaSharp;

namespace SheetsBench;

/// <summary>What a frame costs while a sheet is scrolled: built and painted by the processor into a picture of 1920 by 1080 pixels at a scale of 1.25.</summary>
internal static class Scroll
{
    private const float Scale = 1.25f;
    private const int WheelSteps = 500;
    private const double WheelStep = 48;
    private const int Jumps = 500;

    /// <summary>One sample. Nothing is drawn before the first frame that counts, so the frames that fill the caches count too.</summary>
    public static int Sample(string file, TextWriter output)
    {
        using var sheet = OpenSheet.Read(file, null);
        using var surface = SKSurface.Create(new SKImageInfo((int)(OpenSheet.Width * Scale), (int)(OpenSheet.Height * Scale), SKColorType.Bgra8888, SKAlphaType.Premul));
        var most = GridScroll.Clamp(sheet.Geometry, sheet.Sheet, new GridViewport(OpenSheet.Width, OpenSheet.Height, 0, sheet.Geometry.Rows.Total)).Y;
        var times = new List<double>(WheelSteps + Jumps);
        foreach (var place in Places(most))
        {
            var start = Stopwatch.GetTimestamp();
            sheet.Draw(surface.Canvas, 0, Math.Min(place, most), default, Scale);
            surface.Canvas.Flush();
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        double[] all = [.. times];
        Samples.Say(output, $"scroll-p95={Samples.Percentile(all, 95):0.000}");
        Samples.Say(output, $"scroll-p99={Samples.Percentile(all, 99):0.000}");
        return 0;
    }

    /// <summary>The places of a sample: the wheel from the top on, then the thumb from there to the end of the sheet.</summary>
    internal static IEnumerable<double> Places(double most) =>
    [
        .. Enumerable.Range(1, WheelSteps).Select(i => i * WheelStep),
        .. Enumerable.Range(1, Jumps).Select(i => most * i / Jumps),
    ];
}
