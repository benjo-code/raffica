using System.Runtime.InteropServices;
using HarfBuzzSharp;
using SkiaSharp;

namespace Raffica.Fonts;

/// <summary>
/// One font face: the Skia typeface that draws and measures, the HarfBuzz font that shapes, and the vertical metrics.
/// A face lives as long as its catalog (the process, in practice); it is never disposed while layout can use it.
/// </summary>
public sealed class FontFace : IDisposable
{
    // The font bytes are shared by Skia and HarfBuzz without a copy. They are either part of the loaded assembly (never moves,
    // never unloads) or a pinned array that this field keeps alive; the SKData and the Blob stay referenced for the same reason.
    private readonly byte[]? _pinnedBytes;
    private readonly SKData _data;
    private readonly Blob _blob;
    private readonly Face _face;

#pragma warning disable
    private FontFace(string family, bool bold, bool italic, SKTypeface typeface)
    {
        Family = family;
        Bold = bold;
        Italic = italic;
        Typeface = typeface;
        _face = new Face((_, tag) =>
        {
            uint name = tag;
            if (name is 0x73626978 or 0x43424454 or 0x53564720)
            {
                return Blob.Empty;
            }

            var size = typeface.GetTableSize(name);
            if (size <= 0)
            {
                return Blob.Empty;
            }

            var at = System.Diagnostics.Stopwatch.GetTimestamp();
            var memory = Marshal.AllocCoTaskMem(size);
            var ok = typeface.TryGetTableData(name, 0, size, memory);
            TmpTrace.Mark($"font table {tag} {size} bytes ok={ok} {System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds:0.00} ms");
            return ok ? new Blob(memory, size, MemoryMode.ReadOnly, () => Marshal.FreeCoTaskMem(memory)) : Blob.Empty;
        });
        _face.UnitsPerEm = typeface.UnitsPerEm;
        _face.GlyphCount = typeface.GlyphCount;
        Shaper = new Font(_face);
        const float probe = 1000f;
        using var font = new SKFont(Typeface, probe);
        font.GetFontMetrics(out var metrics);
        Ascent = -metrics.Ascent / probe;
        Descent = metrics.Descent / probe;
        LineGap = Math.Max(0f, metrics.Leading / probe);
    }

    internal static FontFace? FromTypefaceAs(string way, SKTypeface typeface, string family, bool bold, bool italic)
    {
        var at = System.Diagnostics.Stopwatch.GetTimestamp();
        if (way == "tables")
        {
            var face = new FontFace(family, bold, italic, typeface);
            TmpTrace.Mark($"font face by tables {System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds:0.00} ms");
            return face;
        }

        using var stream = typeface.OpenStream(out var faceIndex);
        var opened = System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        if (stream is null || stream.Length <= 0)
        {
            return null;
        }

        FontFace made;
        double read;
        if (way == "old")
        {
            var bytes = new byte[stream.Length];
            if (stream.Read(bytes, bytes.Length) != bytes.Length)
            {
                return null;
            }

            read = System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds - opened;
            made = FromBytes(family, bold, italic, bytes, faceIndex, (data, index) => SKTypeface.FromData(data, index) ?? typeface);
        }
        else
        {
            var pinned = GC.AllocateUninitializedArray<byte>(stream.Length, pinned: true);
            if (stream.Read(pinned, pinned.Length) != pinned.Length)
            {
                return null;
            }

            read = System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds - opened;
            made = FromPinned(family, bold, italic, pinned, faceIndex, (data, index) => SKTypeface.FromData(data, index) ?? typeface);
        }

        var total = System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        TmpTrace.Mark($"font file way={way} {stream.Length} bytes open={opened:0.00} read={read:0.00} make={total - opened - read:0.00} total={total:0.00} ms");
        return made;
    }

    private FontFace(string family, bool bold, bool italic, IntPtr memory, int length, byte[]? pinnedBytes, int faceIndex, Func<SKData, int, SKTypeface?>? load = null)
    {
        Family = family;
        Bold = bold;
        Italic = italic;
        _pinnedBytes = pinnedBytes;
        _data = SKData.Create(memory, length) ?? throw new InvalidDataException("Skia cannot hold the font data of " + family);
        Typeface = (load ?? SKTypeface.FromData)(_data, faceIndex) ?? throw new InvalidDataException("Skia cannot load the font " + family);
        _blob = new Blob(memory, length, MemoryMode.ReadOnly, null);
        _face = new Face(_blob, faceIndex);
        Shaper = new Font(_face);

        // Metrics at a large size, divided back, so hinting and rounding do not matter.
        const float probe = 1000f;
        using var font = new SKFont(Typeface, probe);
        font.GetFontMetrics(out var metrics);
        Ascent = -metrics.Ascent / probe;
        Descent = metrics.Descent / probe;
        LineGap = Math.Max(0f, metrics.Leading / probe);
    }

    /// <summary>The family name this face stands for (the shipped family, not the name a document asked for).</summary>
    public string Family { get; }

    public bool Bold { get; }

    public bool Italic { get; }

    public SKTypeface Typeface { get; }

    /// <summary>The HarfBuzz font, at the face's own scale (units per em). Shared: do not change its scale or variations.</summary>
    public Font Shaper { get; }

    /// <summary>Distance from the baseline to the top of a line, per em (positive).</summary>
    public float Ascent { get; }

    /// <summary>Distance from the baseline to the bottom of a line, per em (positive).</summary>
    public float Descent { get; }

    /// <summary>Extra space between two lines, per em.</summary>
    public float LineGap { get; }

    /// <summary>
    /// Releases the native objects. Nothing calls this while a catalog lives; it exists for a face that a caller made itself
    /// and must not run while any layout can still use the face.
    /// </summary>
    public void Dispose()
    {
        Shaper.Dispose();
        _face.Dispose();
        _blob?.Dispose();
        Typeface.Dispose();
        _data?.Dispose();
        GC.KeepAlive(_pinnedBytes);
    }

    /// <summary>Makes a face over font bytes that stay valid and unmoved for the life of the process (an embedded resource).</summary>
    internal static FontFace FromStaticMemory(string family, bool bold, bool italic, IntPtr memory, int length) =>
        new(family, bold, italic, memory, length, null, 0);

    /// <summary>Makes a face over a copy of the font bytes in a pinned array that the face keeps alive.</summary>
    internal static FontFace FromBytes(string family, bool bold, bool italic, ReadOnlySpan<byte> bytes, int faceIndex = 0, Func<SKData, int, SKTypeface?>? load = null)
    {
        var pinned = GC.AllocateUninitializedArray<byte>(bytes.Length, pinned: true);
        bytes.CopyTo(pinned);
        return FromPinned(family, bold, italic, pinned, faceIndex, load);
    }

    /// <summary>
    /// Makes a face for an installed typeface (for an <see cref="ISystemFonts"/> implementation). The font bytes are read once. Skia
    /// refuses the bytes of some fonts that the system itself draws (PingFang on macOS 15, its answer for Chinese and Japanese): such
    /// a face draws with <paramref name="typeface"/> itself, so the caller must not dispose it.
    /// </summary>
    public static FontFace? FromTypeface(SKTypeface typeface, string family, bool bold, bool italic) =>
        FromTypefaceAs(TmpTrace.Font, typeface, family, bold, italic);

    /// <summary>The same with the step that makes a typeface of the bytes as a parameter, for a test of a font it refuses.</summary>
    internal static FontFace? FromTypeface(SKTypeface typeface, string family, bool bold, bool italic, Func<SKData, int, SKTypeface?> load)
    {
        ArgumentNullException.ThrowIfNull(typeface);
        ArgumentNullException.ThrowIfNull(family);
        using var stream = typeface.OpenStream(out var faceIndex);
        if (stream is null || stream.Length <= 0)
        {
            return null;
        }

        // Read straight into the array the face keeps: a font for emoji or for Chinese has 10 MB and more, and the text that needs it is waited for.
        var pinned = GC.AllocateUninitializedArray<byte>(stream.Length, pinned: true);
        if (stream.Read(pinned, pinned.Length) != pinned.Length)
        {
            return null;
        }

        return FromPinned(family, bold, italic, pinned, faceIndex, (data, index) => load(data, index) ?? typeface);
    }

    private static FontFace FromPinned(string family, bool bold, bool italic, byte[] pinned, int faceIndex, Func<SKData, int, SKTypeface?>? load) =>
        new(family, bold, italic, Marshal.UnsafeAddrOfPinnedArrayElement(pinned, 0), pinned.Length, pinned, faceIndex, load);
}
