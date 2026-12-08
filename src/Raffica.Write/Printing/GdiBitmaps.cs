using SkiaSharp;

namespace Raffica.Write.Printing;

/// <summary>Pictures for GDI's <c>StretchDIBits</c>, which knows no transparency.</summary>
internal static class GdiBitmaps
{
    /// <summary>The picture as an opaque 32-bit BGRA bitmap at its own size, composited onto white (a transparent pixel prints as paper). The caller disposes it.</summary>
    public static SKBitmap OnWhite(SKImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return OnWhite(image, image.Width, image.Height);
    }

    /// <summary>
    /// The picture scaled to <paramref name="width"/> by <paramref name="height"/> pixels (at least one each), composited onto white, as an opaque 32-bit BGRA bitmap. A
    /// printer gets no more pixels than it can show. The caller disposes it.
    /// </summary>
    public static SKBitmap OnWhite(SKImage image, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(image);
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        try
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { IsAntialias = true };
            var down = width < image.Width || height < image.Height;
            var sampling = down ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear) : new SKSamplingOptions(SKFilterMode.Linear);
            canvas.DrawImage(image, new SKRect(0f, 0f, image.Width, image.Height), new SKRect(0f, 0f, width, height), sampling, paint);
            canvas.Flush();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }
}
