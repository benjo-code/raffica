using System.Buffers.Binary;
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
    private const uint TagHead = 0x68656164;
    private const uint TagOs2 = 0x4F532F32;
    private const uint TagFvar = 0x66766172;
    private const uint TagHvgl = 0x6876676C;
    private const uint TagSbix = 0x73626978;
    private const uint TagCbdt = 0x43424454;

    // Font bytes are shared by Skia and HarfBuzz without a copy. They are either part of the loaded assembly (never moves,
    // never unloads) or a pinned array that this field keeps alive; the SKData and the Blob stay referenced for the same reason.
    // A face that takes the tables from its typeface has none of the three.
    private readonly byte[]? _pinnedBytes;
    private readonly SKData? _data;
    private readonly Blob? _blob;
    private readonly Face _face;
    private readonly bool _ownsTypeface;

    private FontFace(string family, bool bold, bool italic, IntPtr memory, int length, byte[]? pinnedBytes, int faceIndex, SKTypeface? installed = null, Func<SKData, int, SKTypeface?>? load = null)
    {
        Family = family;
        Bold = bold;
        Italic = italic;
        _pinnedBytes = pinnedBytes;
        _data = SKData.Create(memory, length) ?? throw new InvalidDataException("Skia cannot hold the font data of " + family);
        var made = (load ?? SKTypeface.FromData)(_data, faceIndex);
        Typeface = made ?? installed ?? throw new InvalidDataException("Skia cannot load the font " + family);
        _ownsTypeface = made is not null;
        _blob = new Blob(memory, length, MemoryMode.ReadOnly, null);
        _face = new Face(_blob, faceIndex);
        Shaper = new Font(_face);
        (Ascent, Descent, LineGap) = MetricsOf(Typeface);
    }

    private FontFace(string family, bool bold, bool italic, SKTypeface typeface, bool ownsTypeface)
    {
        Family = family;
        Bold = bold;
        Italic = italic;
        Typeface = typeface;
        _ownsTypeface = ownsTypeface;
        _face = new Face((_, tag) => TableOf(typeface, tag));
        Shaper = new Font(_face);
        (Ascent, Descent, LineGap) = MetricsOf(Typeface);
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
        if (_ownsTypeface)
        {
            Typeface.Dispose();
        }

        _data?.Dispose();
        GC.KeepAlive(_pinnedBytes);
    }

    /// <summary>Makes a face over font bytes that stay valid and unmoved for the life of the process (an embedded resource).</summary>
    internal static FontFace FromStaticMemory(string family, bool bold, bool italic, IntPtr memory, int length) =>
        new(family, bold, italic, memory, length, null, 0);

    /// <summary>Makes a face over a copy of the font bytes in a pinned array that the face keeps alive.</summary>
    internal static FontFace FromBytes(string family, bool bold, bool italic, ReadOnlySpan<byte> bytes)
    {
        var pinned = GC.AllocateUninitializedArray<byte>(bytes.Length, pinned: true);
        bytes.CopyTo(pinned);
        return new(family, bold, italic, Marshal.UnsafeAddrOfPinnedArrayElement(pinned, 0), pinned.Length, pinned, 0);
    }

    /// <summary>
    /// Makes a face for an installed typeface (for an <see cref="ISystemFonts"/> implementation). The face draws with
    /// <paramref name="typeface"/> itself, so the caller must not dispose it, and the shaping reads single tables of it: the file is
    /// not read, because a font for emoji or for Chinese has 10 to 190 MB and the first text that needs it is waited for. Only a
    /// typeface that the system draws differently from its file is read whole (<see cref="FromBytesOf"/>).
    /// </summary>
    public static FontFace? FromTypeface(SKTypeface typeface, string family, bool bold, bool italic)
    {
        ArgumentNullException.ThrowIfNull(typeface);
        ArgumentNullException.ThrowIfNull(family);
        return DrawsAsItsFile(typeface) ? new(family, bold, italic, typeface, ownsTypeface: false) : FromBytesOf(typeface, family, bold, italic);
    }

    /// <summary>Makes a face of the first font of a file. The system maps the file, so only what is drawn and shaped is read. Null when it is not the font <paramref name="like"/> is.</summary>
    internal static FontFace? FromFile(string path, SKTypeface like, string family, bool bold, bool italic)
    {
        if (!File.Exists(path) || SKTypeface.FromFile(path) is not { } typeface)
        {
            return null;
        }

        if (typeface.GlyphCount == like.GlyphCount && string.Equals(typeface.FamilyName, like.FamilyName, StringComparison.Ordinal))
        {
            return new(family, bold, italic, typeface, ownsTypeface: true);
        }

        typeface.Dispose();
        return null;
    }

    /// <summary>
    /// Makes a face of the bytes of an installed typeface, which are read once and whole. Skia refuses the bytes of some fonts that the
    /// system itself draws: such a face draws with <paramref name="typeface"/>, so the caller must not dispose it.
    /// <paramref name="load"/> makes the typeface of the bytes, for a test of a font that Skia refuses.
    /// </summary>
    internal static FontFace? FromBytesOf(SKTypeface typeface, string family, bool bold, bool italic, Func<SKData, int, SKTypeface?>? load = null)
    {
        using var stream = typeface.OpenStream(out var faceIndex);
        if (stream is null || stream.Length <= 0)
        {
            return null;
        }

        var pinned = GC.AllocateUninitializedArray<byte>(stream.Length, pinned: true);
        if (stream.Read(pinned, pinned.Length) != pinned.Length)
        {
            return null;
        }

        return new(family, bold, italic, Marshal.UnsafeAddrOfPinnedArrayElement(pinned, 0), pinned.Length, pinned, faceIndex, typeface, load);
    }

    /// <summary>
    /// Whether the system says a style that the font file has. Windows and Linux answer a font without a bold or italic with one they
    /// thicken or slant while drawing; the shaping and a PDF know nothing of that.
    /// </summary>
    internal static bool HasStyleInFile(int weight, SKFontStyleSlant slant, int fileWeight, int selection, int macStyle)
    {
        const int boldFrom = 600;
        var bold = weight < boldFrom || fileWeight >= boldFrom || (macStyle & 1) != 0;
        var slanted = slant == SKFontStyleSlant.Upright || (selection & 0x201) != 0 || (macStyle & 2) != 0;
        return bold && slanted;
    }

    // Whether the installed typeface gives the glyphs that its tables describe to the shaping.
    private static bool DrawsAsItsFile(SKTypeface typeface)
    {
        if (!typeface.TryGetTableTags(out var tags))
        {
            return false;
        }

        // The outlines of PingFang (macOS, its answer for Chinese and Japanese), which only the system can draw.
        if (tags.Contains(TagHvgl))
        {
            return true;
        }

        // A variable font is drawn in the installed instance and shaped in the default one. macOS enlarges the pictures of small
        // emoji, by a quarter at 11 points, over the advance the font has for them.
        if (tags.Contains(TagFvar) || tags.Contains(TagSbix))
        {
            return false;
        }

        if (!typeface.TryGetTableData(TagHead, out var head) || head.Length < 46)
        {
            return false;
        }

        var (fileWeight, selection) = typeface.TryGetTableData(TagOs2, out var os2) && os2.Length >= 64
            ? (BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(4)), BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(62)))
            : default;
        return HasStyleInFile(typeface.FontWeight, typeface.FontSlant, fileWeight, selection, BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(44)));
    }

    /// <summary>A table for HarfBuzz, which asks for each one when it first needs it, keeps it and frees it itself. Empty when the font has none, and for the pictures of an emoji font.</summary>
    internal static Blob TableOf(SKTypeface typeface, uint tag)
    {
        // The pictures of an emoji font are nearly the whole file. The shaping asks for them only for the extents of a glyph.
        var size = tag is TagSbix or TagCbdt ? 0 : typeface.GetTableSize(tag);
        if (size <= 0)
        {
            return Blob.Empty;
        }

        var memory = Marshal.AllocCoTaskMem(size);
        if (typeface.TryGetTableData(tag, 0, size, memory))
        {
            return new Blob(memory, size, MemoryMode.ReadOnly, () => Marshal.FreeCoTaskMem(memory));
        }

        Marshal.FreeCoTaskMem(memory);
        return Blob.Empty;
    }

    // Metrics at a large size, divided back, so hinting and rounding do not matter.
    private static (float Ascent, float Descent, float LineGap) MetricsOf(SKTypeface typeface)
    {
        const float probe = 1000f;
        using var font = new SKFont(typeface, probe);
        font.GetFontMetrics(out var metrics);
        return (-metrics.Ascent / probe, metrics.Descent / probe, Math.Max(0f, metrics.Leading / probe));
    }
}
