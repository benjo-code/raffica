using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Raffica.Write.Printing.Windows;

/// <summary><c>LOGFONTW</c> from <c>wingdi.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct LogFont
{
    public int Height;
    public int Width;
    public int Escapement;
    public int Orientation;
    public int Weight;
    public byte Italic;
    public byte Underline;
    public byte StrikeOut;
    public byte CharSet;
    public byte OutPrecision;
    public byte ClipPrecision;
    public byte Quality;
    public byte PitchAndFamily;
    public fixed char FaceName[32];
}

/// <summary><c>XFORM</c> from <c>wingdi.h</c>: x' = x·M11 + y·M21 + Dx, y' = x·M12 + y·M22 + Dy.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GdiTransform
{
    public float M11;
    public float M12;
    public float M21;
    public float M22;
    public float Dx;
    public float Dy;
}

/// <summary><c>RECT</c> from <c>windef.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GdiRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

/// <summary><c>POINT</c> from <c>windef.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GdiPoint
{
    public int X;
    public int Y;
}

/// <summary><c>BITMAPINFOHEADER</c> from <c>wingdi.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct BitmapInfoHeader
{
    public uint Size;
    public int Width;
    public int Height;
    public ushort Planes;
    public ushort BitCount;
    public uint Compression;
    public uint SizeImage;
    public int XPelsPerMeter;
    public int YPelsPerMeter;
    public uint ClrUsed;
    public uint ClrImportant;
}

/// <summary>
/// The drawing side of GDI that Write's printing needs (the job calls are <c>Raffica.Hosting.Printing.Windows.Gdi</c>): the world transform, fonts and glyph output,
/// paths, brushes, pens and bitmaps. Windows only.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class GdiNative
{
    /// <summary><c>GM_ADVANCED</c>: world transforms, rotated text.</summary>
    public const int AdvancedGraphics = 2;

    /// <summary><c>MWT_LEFTMULTIPLY</c>.</summary>
    public const int LeftMultiply = 2;

    /// <summary><c>ETO_GLYPH_INDEX</c>: the string is glyph indices, not characters.</summary>
    public const uint GlyphIndex = 0x0010;

    /// <summary><c>TA_BASELINE</c>: the reference point is on the baseline.</summary>
    public const uint AlignBaseline = 24;

    /// <summary><c>TRANSPARENT</c> background mode.</summary>
    public const int TransparentBackground = 1;

    /// <summary><c>WINDING</c> fill mode.</summary>
    public const int Winding = 2;

    /// <summary><c>HALFTONE</c> stretch mode.</summary>
    public const int Halftone = 4;

    /// <summary><c>NULL_BRUSH</c>.</summary>
    public const int NullBrush = 5;

    /// <summary><c>NULL_PEN</c>.</summary>
    public const int NullPen = 8;

    /// <summary><c>SYSTEM_FONT</c>.</summary>
    public const int SystemFont = 13;

    /// <summary><c>PS_SOLID</c> | <c>PS_GEOMETRIC</c> | <c>PS_ENDCAP_FLAT</c> | <c>PS_JOIN_MITER</c>.</summary>
    public const int GeometricSolidPen = 0x00010000 | 0x00000200 | 0x00002000;

    /// <summary><c>DEFAULT_CHARSET</c>.</summary>
    public const byte DefaultCharSet = 1;

    /// <summary><c>OUT_TT_ONLY_PRECIS</c>: only TrueType (and OpenType) fonts.</summary>
    public const byte TrueTypeOnly = 7;

    /// <summary><c>GDI_ERROR</c> of <c>GetFontData</c>.</summary>
    public const uint FontDataError = 0xFFFFFFFF;

    /// <summary><c>DIB_RGB_COLORS</c>.</summary>
    public const uint RgbColors = 0;

    /// <summary><c>SRCCOPY</c>.</summary>
    public const uint SourceCopy = 0x00CC0020;

    /// <summary><c>LOGBRUSH</c> from <c>wingdi.h</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct LogBrush
    {
        public uint Style;
        public uint Color;
        public nuint Hatch;
    }

    [LibraryImport("gdi32.dll")]
    public static partial int SaveDC(nint dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RestoreDC(nint dc, int saved);

    [LibraryImport("gdi32.dll")]
    public static partial int SetGraphicsMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWorldTransform(nint dc, GdiTransform* transform);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ModifyWorldTransform(nint dc, GdiTransform* transform, int mode);

    [LibraryImport("gdi32.dll")]
    public static partial int IntersectClipRect(nint dc, int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    public static partial nint SelectObject(nint dc, nint obj);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(nint obj);

    [LibraryImport("gdi32.dll")]
    public static partial nint GetStockObject(int index);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    public static partial nint ExtCreatePen(int style, uint width, LogBrush* brush, uint styleCount, uint* styles);

    [LibraryImport("user32.dll")]
    public static partial int FillRect(nint dc, GdiRect* rect, nint brush);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Rectangle(nint dc, int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool MoveToEx(nint dc, int x, int y, GdiPoint* previous);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool LineTo(nint dc, int x, int y);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PolyBezierTo(nint dc, GdiPoint* points, uint count);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BeginPath(nint dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EndPath(nint dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AbortPath(nint dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseFigure(nint dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FillPath(nint dc);

    [LibraryImport("gdi32.dll")]
    public static partial int SetPolyFillMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    public static partial int SetBkMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    public static partial uint SetTextAlign(nint dc, uint align);

    [LibraryImport("gdi32.dll")]
    public static partial uint SetTextColor(nint dc, uint color);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ExtTextOutW(nint dc, int x, int y, uint options, GdiRect* rect, ushort* glyphs, uint count, int* dx);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateFontIndirectW(LogFont* font);

    [LibraryImport("gdi32.dll")]
    public static partial uint GetFontData(nint dc, uint table, uint offset, byte* buffer, uint length);

    [LibraryImport("gdi32.dll")]
    public static partial nint AddFontMemResourceEx(byte* font, uint length, nint reserved, uint* fonts);

    [LibraryImport("gdi32.dll")]
    public static partial int SetStretchBltMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetBrushOrgEx(nint dc, int x, int y, GdiPoint* previous);

    [LibraryImport("gdi32.dll")]
    public static partial int StretchDIBits(
        nint dc, int xDestination, int yDestination, int widthDestination, int heightDestination, int xSource, int ySource, int widthSource, int heightSource,
        void* bits, BitmapInfoHeader* info, uint usage, uint operation);
}
