using Raffica.Write.Model;
using SkiaSharp;

namespace Raffica.Write.Layout;

/// <summary>
/// The pictures of one PDF export: each image id is read and judged once, kept for the export and disposed with it. The header is probed before anything is
/// decoded (<see cref="ImageHeaderProbe"/>): only a PNG, JPEG, GIF or BMP within the pixel cap is a picture. A JPEG is kept encoded, so Skia embeds its bytes as they
/// are (<c>DCTDecode</c>); the other three are decoded. Everything else (EMF, WMF, TIFF, bytes with no known header, a picture over the cap, a read or decode that
/// fails) is null, which the renderer draws as the marked box. Never throws (but for out of memory); one thread at a time.
/// </summary>
internal sealed class PdfImages : IDisposable
{
    private readonly Func<string, ReadOnlyMemory<byte>> _bytes;
    private readonly long _maxPixels;
    private readonly Dictionary<string, SKImage?> _images = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <param name="bytes">The bytes of a picture by image id; it may throw for a missing part (the picture is then a placeholder).</param>
    /// <param name="maxPixels">The largest picture, in pixels; by default the cap of <see cref="ImageCacheLimits.Default"/>.</param>
    public PdfImages(Func<string, ReadOnlyMemory<byte>> bytes, long? maxPixels = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        _bytes = bytes;
        _maxPixels = maxPixels ?? ImageCacheLimits.Default.MaxPixels;
    }

    /// <summary>The picture, or null for the marked box. The image belongs to this object: do not dispose it.</summary>
    public SKImage? Get(ImageRef image)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (image.Id is null)
        {
            return null;
        }

        if (!_images.TryGetValue(image.Id, out var known))
        {
            known = Decode(image.Id);
            _images[image.Id] = known;
        }

        return known;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var image in _images.Values)
        {
            image?.Dispose();
        }

        _images.Clear();
    }

    private bool TooLarge(long width, long height) => width * height > _maxPixels;

    private SKImage? Decode(string id)
    {
        SKImage? image = null;
        try
        {
            var bytes = _bytes(id);
            if (ImageHeaderProbe.Read(bytes.Span) is not { } header || TooLarge(header.Width, header.Height))
            {
                return null;
            }

            using var data = SKData.CreateCopy(bytes.Span);
            if (header.ContentType == "image/jpeg")
            {
                // Kept encoded: the PDF embeds the JPEG's own bytes.
                image = SKImage.FromEncodedData(data);
            }
            else
            {
                using var encoded = SKImage.FromEncodedData(data);
                image = encoded?.ToRasterImage(true);
            }

            if (image is null || TooLarge(image.Width, image.Height))
            {
                // The codec's size can differ from the header's: refuse like any other oversized picture.
                image?.Dispose();
                return null;
            }

            return image;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            image?.Dispose();
            return null;
        }
    }
}
