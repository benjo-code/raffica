using System.Runtime.Versioning;
using Raffica.Write.Layout;

namespace Raffica.Write.Printing.Windows;

/// <summary>
/// The GDI fonts of one print job on one device context. Each face's bytes are added to the process once (<c>AddFontMemResourceEx</c>: private to the process, never
/// removed), so GDI can draw Write's shipped faces without an installation. A face is used only when the font GDI selects for it is the very file Write shaped with: its
/// <c>head</c> table (version, checksum adjustment, dates) must equal the face's; an installed font of the same name in another version has other glyph ids, and
/// <see cref="TrySelect"/> is then false, so the caller draws the glyph outlines instead and never the wrong letters.
/// </summary>
/// <remarks>Used by the one thread that owns the device context. Logical units are 1/20 pt (see <see cref="GdiPageDrawer"/>).</remarks>
[SupportedOSPlatform("windows")]
internal sealed unsafe class GdiFonts : IDisposable
{
    private const int MaxFonts = 128;
    private const int FaceNameLength = 32;
    private const float UnitsPerPoint = 20f;

    // The 'head' table tag: big-endian for Skia, the same four bytes read as a little-endian number for GetFontData.
    private const uint HeadTagSkia = 0x68656164;
    private const uint HeadTagGdi = 0x64616568;

    private static readonly Lock s_gate = new();
    private static readonly HashSet<FontFace> s_added = [];

    private readonly nint _context;
    private readonly Dictionary<(FontFace Face, int Height), nint> _fonts = [];
    private readonly Dictionary<FontFace, bool> _matches = [];
    private bool _disposed;

    /// <param name="deviceContext">The printer <c>HDC</c> the fonts are selected into.</param>
    public GdiFonts(nint deviceContext) => _context = deviceContext;

    /// <summary>Test seam: a face for which this answers true is treated as an installed font that differs (the outlines are drawn).</summary>
    internal static Func<FontFace, bool>? ForceMismatch { get; set; }

    /// <summary>
    /// Selects the GDI font of <paramref name="face"/> at <paramref name="size"/> points into the device context. False when no GDI font is the face's file (another
    /// version installed, a family name GDI cannot take, a font that cannot be made); the device context may then hold any font.
    /// </summary>
    public bool TrySelect(FontFace face, float size, out nint font)
    {
        ArgumentNullException.ThrowIfNull(face);
        ObjectDisposedException.ThrowIf(_disposed, this);
        font = 0;
        if (!(size > 0f) || !float.IsFinite(size) || size > 10_000f || ForceMismatch?.Invoke(face) == true)
        {
            return false;
        }

        if (_matches.TryGetValue(face, out var match) && !match)
        {
            return false;
        }

        var height = (int)MathF.Round(size * UnitsPerPoint);
        if (height < 1)
        {
            return false;
        }

        if (!_fonts.TryGetValue((face, height), out font))
        {
            AddToProcess(face);
            font = Create(face, height);
            if (font == 0)
            {
                _matches[face] = false;
                return false;
            }

            if (_fonts.Count >= MaxFonts)
            {
                Clear();
            }

            _fonts[(face, height)] = font;
        }

        GdiNative.SelectObject(_context, font);
        if (!_matches.TryGetValue(face, out match))
        {
            match = SameHead(face);
            _matches[face] = match;
        }

        return match;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Clear();
    }

    // Deletes every font; the stock font is selected first, so none of them is selected while it is deleted.
    private void Clear()
    {
        GdiNative.SelectObject(_context, GdiNative.GetStockObject(GdiNative.SystemFont));
        foreach (var font in _fonts.Values)
        {
            GdiNative.DeleteObject(font);
        }

        _fonts.Clear();
    }

    private static void AddToProcess(FontFace face)
    {
        lock (s_gate)
        {
            if (!s_added.Add(face))
            {
                return;
            }
        }

        // A face whose bytes cannot be read or added stays unregistered: an installed font may still match it by its head table, else the outlines are drawn.
        using var stream = face.Typeface.OpenStream(out _);
        if (stream is null || stream.Length <= 0)
        {
            return;
        }

        var bytes = new byte[stream.Length];
        if (stream.Read(bytes, bytes.Length) != bytes.Length)
        {
            return;
        }

        // GDI copies the font data, so the array need not outlive the call.
        uint count = 0;
        fixed (byte* pointer = bytes)
        {
            GdiNative.AddFontMemResourceEx(pointer, (uint)bytes.Length, 0, &count);
        }
    }

    private static nint Create(FontFace face, int height)
    {
        var typeface = face.Typeface;
        var family = typeface.FamilyName;
        if (string.IsNullOrEmpty(family) || family.Length >= FaceNameLength)
        {
            return 0;
        }

        var logFont = new LogFont
        {
            Height = -height,
            Weight = Math.Clamp(typeface.FontWeight, 1, 1000),
            Italic = (byte)(typeface.FontSlant == SkiaSharp.SKFontStyleSlant.Upright ? 0 : 1),
            CharSet = GdiNative.DefaultCharSet,
            OutPrecision = GdiNative.TrueTypeOnly,
        };
        for (var i = 0; i < family.Length; i++)
        {
            logFont.FaceName[i] = family[i];
        }

        return GdiNative.CreateFontIndirectW(&logFont);
    }

    // Whether the selected font's head table is the face's, byte for byte.
    private bool SameHead(FontFace face)
    {
        var expected = face.Typeface.GetTableData(HeadTagSkia);
        if (expected is null || expected.Length == 0)
        {
            return false;
        }

        var size = GdiNative.GetFontData(_context, HeadTagGdi, 0, null, 0);
        if (size == GdiNative.FontDataError || size != expected.Length)
        {
            return false;
        }

        var actual = new byte[size];
        fixed (byte* pointer = actual)
        {
            if (GdiNative.GetFontData(_context, HeadTagGdi, 0, pointer, size) != size)
            {
                return false;
            }
        }

        return actual.AsSpan().SequenceEqual(expected);
    }
}
