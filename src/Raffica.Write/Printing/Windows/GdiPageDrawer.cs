using System.Runtime.Versioning;
using Raffica.Core.Printing;
using Raffica.Write.Layout;
using SkiaSharp;

namespace Raffica.Write.Printing.Windows;

/// <summary>
/// Draws a <see cref="LaidOutPage"/> into a printer device context with GDI (route a of the print decision, as Word prints): glyph runs with <c>ExtTextOutW</c> and glyph
/// indices (the ids HarfBuzz gave, the positions of the run as <c>lpDx</c>), so the driver gets real text in Write's own fonts; fills and rules as solid rectangles of at
/// least one device pixel; pictures with <c>StretchDIBits</c>, composited onto white; the marked box where the screen draws one. Only the page's items are drawn, in their
/// order: nothing of an overlay can reach the paper.
/// </summary>
/// <remarks>
/// Logical units are 1/20 pt from the top left of the page; the world transform (<c>GM_ADVANCED</c>) puts them where the placement says, turned by a quarter when the
/// page is turned onto the paper. A face whose installed GDI font is not the file Write shaped with (<see cref="GdiFonts.TrySelect"/> false) is drawn as filled glyph
/// outlines. Used by the one thread that owns the device context; content never makes it throw but for out of memory (a bad item is skipped).
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed unsafe class GdiPageDrawer
{
    private const float UnitsPerPoint = 20f;
    private const float MaxCoordinate = 1_000_000f;

    // Outlines are drawn in a finer grid than the 1/20 pt of the page: 1/320 pt, so a small glyph keeps its shape.
    private const float OutlineUnitsPerUnit = 16f;

    // The marked box as the screen draws it (PageRenderer): a light grey fill, a 0.75 pt grey frame and both diagonals.
    private const uint PlaceholderLine = 0xFF8A8A8A;
    private const uint PlaceholderFill = 0x1A808080;
    private const float PlaceholderStroke = 0.75f;

    private readonly nint _context;
    private readonly ImageCache _images;
    private readonly GdiFonts _fonts;
    private readonly Dictionary<FontFace, ushort> _spaceGlyphs = [];
    private readonly Dictionary<uint, nint> _brushes = [];

    // Device pixels per logical unit along the page's width and height (after the turn, the page's own axes).
    private float _pixelsPerUnitX;
    private float _pixelsPerUnitY;

    /// <param name="deviceContext">The printer <c>HDC</c>, on a started page.</param>
    /// <param name="images">Where pictures come from; a null picture is the marked box.</param>
    /// <param name="fonts">The GDI fonts of the job.</param>
    public GdiPageDrawer(nint deviceContext, ImageCache images, GdiFonts fonts)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(fonts);
        _context = deviceContext;
        _images = images;
        _fonts = fonts;
    }

    /// <summary>
    /// Draws <paramref name="page"/> into the device context at <paramref name="placement"/> (device pixels of the printable area). The state of the device context is restored.
    /// False when the page could not be drawn at all (a page size or a placement that makes no world transform): the caller reports the page as failed instead of a blank one.
    /// </summary>
    public bool Draw(LaidOutPage page, DevicePlacement placement)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!(page.Width > 0f) || !(page.Height > 0f) || page.Width > MaxCoordinate || page.Height > MaxCoordinate)
        {
            return false;
        }

        var saved = GdiNative.SaveDC(_context);
        try
        {
            if (!Place(page, placement))
            {
                return false;
            }

            _ = GdiNative.IntersectClipRect(_context, 0, 0, Units(page.Width), Units(page.Height));
            _ = GdiNative.SetBkMode(_context, GdiNative.TransparentBackground);
            _ = GdiNative.SetTextAlign(_context, GdiNative.AlignBaseline);
            _ = GdiNative.SetPolyFillMode(_context, GdiNative.Winding);
            _ = GdiNative.SetStretchBltMode(_context, GdiNative.Halftone);
            GdiNative.SetBrushOrgEx(_context, 0, 0, null);
            foreach (var item in page.Items)
            {
                switch (item)
                {
                    case FillItem fill:
                        Rectangle(fill.X, fill.Y, fill.Width, fill.Height, fill.Color, widen: false);
                        break;
                    case RuleItem rule:
                        Rectangle(rule.X, rule.Y, rule.Width, rule.Height, rule.Color, widen: true);
                        break;
                    case GlyphRunItem run:
                        Run(run);
                        break;
                    case ImageItem picture:
                        Picture(picture);
                        break;
                    case PlaceholderItem box:
                        Placeholder(box.X, box.Y, box.Width, box.Height);
                        break;
                }
            }

            return true;
        }
        finally
        {
            GdiNative.RestoreDC(_context, saved);
            foreach (var brush in _brushes.Values)
            {
                GdiNative.DeleteObject(brush);
            }

            _brushes.Clear();
        }
    }

    // The world transform from logical units of the page to device pixels.
    private bool Place(LaidOutPage page, DevicePlacement placement)
    {
        var turned = placement.QuarterTurns % 2 == 1;
        var pageWidth = page.Width * UnitsPerPoint;
        var pageHeight = page.Height * UnitsPerPoint;
        _pixelsPerUnitX = (turned ? placement.Height : placement.Width) / pageWidth;
        _pixelsPerUnitY = (turned ? placement.Width : placement.Height) / pageHeight;
        if (!(_pixelsPerUnitX > 0f) || !(_pixelsPerUnitY > 0f) || !float.IsFinite(_pixelsPerUnitX) || !float.IsFinite(_pixelsPerUnitY))
        {
            return false;
        }

        // A quarter turn clockwise: the page's top left goes to the paper's top right, x' = X + Width - y·sy, y' = Y + x·sx.
        var transform = turned
            ? new GdiTransform { M11 = 0f, M12 = _pixelsPerUnitX, M21 = -_pixelsPerUnitY, M22 = 0f, Dx = placement.X + placement.Width, Dy = placement.Y }
            : new GdiTransform { M11 = _pixelsPerUnitX, M12 = 0f, M21 = 0f, M22 = _pixelsPerUnitY, Dx = placement.X, Dy = placement.Y };
        return GdiNative.SetGraphicsMode(_context, GdiNative.AdvancedGraphics) != 0 && GdiNative.SetWorldTransform(_context, &transform);
    }

    private static bool Sane(float x, float y, float width, float height) =>
        float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(width) && float.IsFinite(height)
        && Math.Abs(x) < MaxCoordinate && Math.Abs(y) < MaxCoordinate && width > 0f && height > 0f && width < MaxCoordinate && height < MaxCoordinate;

    private static int Units(float points) => (int)MathF.Round(points * UnitsPerPoint);

    private nint Brush(uint argb)
    {
        var color = GdiColor.OnWhite(argb);
        if (!_brushes.TryGetValue(color, out var brush))
        {
            brush = GdiNative.CreateSolidBrush(color);
            _brushes[color] = brush;
        }

        return brush;
    }

    // A solid rectangle. A rule thinner than one device pixel is widened to one pixel about its centre, so a 0.5 pt border never vanishes on a coarse printer.
    private void Rectangle(float x, float y, float width, float height, uint color, bool widen)
    {
        if (!Sane(x, y, width, height) || color >> 24 == 0)
        {
            return;
        }

        var left = x * UnitsPerPoint;
        var top = y * UnitsPerPoint;
        var right = (x + width) * UnitsPerPoint;
        var bottom = (y + height) * UnitsPerPoint;
        if (widen)
        {
            (left, right) = AtLeastOnePixel(left, right, _pixelsPerUnitX);
            (top, bottom) = AtLeastOnePixel(top, bottom, _pixelsPerUnitY);
        }

        var rect = new GdiRect { Left = (int)MathF.Round(left), Top = (int)MathF.Round(top), Right = (int)MathF.Round(right), Bottom = (int)MathF.Round(bottom) };
        if (rect.Right <= rect.Left || rect.Bottom <= rect.Top)
        {
            return;
        }

        _ = GdiNative.FillRect(_context, &rect, Brush(color));
    }

    private static (float Start, float End) AtLeastOnePixel(float start, float end, float pixelsPerUnit)
    {
        var minimum = MathF.Ceiling(1f / pixelsPerUnit);
        if (end - start >= minimum)
        {
            return (start, end);
        }

        var middle = (start + end) / 2f;
        var from = MathF.Round(middle - (minimum / 2f));
        return (from, from + minimum);
    }

    private void Run(GlyphRunItem run)
    {
        var xs = run.Xs.Span;
        var count = Math.Min(run.Glyphs.Length, xs.Length);
        if (count == 0 || !(run.Size > 0f) || run.Size > 10_000f || !float.IsFinite(run.X) || !float.IsFinite(run.Baseline) || Math.Abs(run.Baseline) > MaxCoordinate)
        {
            return;
        }

        for (var i = 0; i < count; i++)
        {
            if (!float.IsFinite(xs[i]) || Math.Abs(run.X + xs[i]) > MaxCoordinate)
            {
                return;
            }
        }

        if (_fonts.TrySelect(run.Face, run.Size, out _))
        {
            Text(run, count);
        }
        else
        {
            Outlines(run, count);
        }
    }

    private void Text(GlyphRunItem run, int count)
    {
        var glyphs = GdiGlyphs.ForPrint(run, SpaceGlyph(run.Face));
        var xs = run.Xs.Span[..count].ToArray();
        if (glyphs.Length > count)
        {
            glyphs = glyphs[..count];
        }

        if (GdiGlyphs.HasLigature(run))
        {
            // A ligature glyph has no character in the font's map, so the driver would write no letters for it: print its letters instead (the text stays whole).
            using var font = new SKFont(run.Face.Typeface, run.Size) { Hinting = SKFontHinting.None, Subpixel = true };
            var typeface = run.Face.Typeface;
            (glyphs, xs) = GdiGlyphs.SplitLigatures(run.Text.Span, run.Clusters.Span, glyphs, xs, c => typeface.GetGlyph(c), g => font.GetGlyphWidths([g])[0]);
            count = glyphs.Length;
        }

        var dx = new int[count];
        var start = Units(run.X + xs[0]);
        var previous = start;
        for (var i = 0; i < count; i++)
        {
            var next = i + 1 < count ? Units(run.X + xs[i + 1]) : previous;
            dx[i] = next - previous;
            previous = next;
        }

        _ = GdiNative.SetTextColor(_context, GdiColor.OnWhite(run.Color));
        fixed (ushort* glyphPointer = glyphs)
        fixed (int* dxPointer = dx)
        {
            GdiNative.ExtTextOutW(_context, start, Units(run.Baseline), GdiNative.GlyphIndex, null, glyphPointer, (uint)count, dxPointer);
        }
    }

    private ushort SpaceGlyph(FontFace face)
    {
        if (!_spaceGlyphs.TryGetValue(face, out var glyph))
        {
            glyph = face.Typeface.GetGlyph(' ');
            _spaceGlyphs[face] = glyph;
        }

        return glyph;
    }

    // The run's glyphs as filled outlines (Skia's glyph paths), for a face GDI cannot draw from the very file Write shaped with.
    private void Outlines(GlyphRunItem run, int count)
    {
        using var font = new SKFont(run.Face.Typeface, run.Size) { Hinting = SKFontHinting.None, Subpixel = true };
        var glyphs = run.Glyphs.Span;
        var xs = run.Xs.Span;
        var saved = GdiNative.SaveDC(_context);
        try
        {
            var finer = new GdiTransform { M11 = 1f / OutlineUnitsPerUnit, M22 = 1f / OutlineUnitsPerUnit };
            GdiNative.ModifyWorldTransform(_context, &finer, GdiNative.LeftMultiply);
            GdiNative.SelectObject(_context, Brush(run.Color));
            GdiNative.SelectObject(_context, GdiNative.GetStockObject(GdiNative.NullPen));
            GdiNative.BeginPath(_context);
            var scale = UnitsPerPoint * OutlineUnitsPerUnit;
            for (var i = 0; i < count; i++)
            {
                using var path = font.GetGlyphPath(glyphs[i]);
                if (path is null || path.IsEmpty)
                {
                    continue;
                }

                AddPath(path, (run.X + xs[i]) * scale, run.Baseline * scale, scale);
            }

            GdiNative.EndPath(_context);
            GdiNative.FillPath(_context);
        }
        finally
        {
            GdiNative.RestoreDC(_context, saved);
        }
    }

    // Adds a Skia path to the open GDI path: lines, quadratic curves raised to cubic ones, cubic curves, conics as quadratic pieces.
    private void AddPath(SKPath path, float originX, float originY, float scale)
    {
        GdiPoint Point(SKPoint p) => new() { X = (int)MathF.Round(originX + (p.X * scale)), Y = (int)MathF.Round(originY + (p.Y * scale)) };

        using var iterator = path.CreateRawIterator();
        var points = new SKPoint[4];
        var open = false;
        SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    if (open)
                    {
                        GdiNative.CloseFigure(_context);
                    }

                    var start = Point(points[0]);
                    GdiNative.MoveToEx(_context, start.X, start.Y, null);
                    open = true;
                    break;
                case SKPathVerb.Line:
                    var end = Point(points[1]);
                    GdiNative.LineTo(_context, end.X, end.Y);
                    break;
                case SKPathVerb.Quad:
                    Quadratic(points[0], points[1], points[2]);
                    break;
                case SKPathVerb.Conic:
                    var quads = SKPath.ConvertConicToQuads(points[0], points[1], points[2], iterator.ConicWeight(), 2);
                    for (var q = 0; q + 2 < quads.Length; q += 2)
                    {
                        Quadratic(quads[q], quads[q + 1], quads[q + 2]);
                    }

                    break;
                case SKPathVerb.Cubic:
                    Bezier(Point(points[1]), Point(points[2]), Point(points[3]));
                    break;
                case SKPathVerb.Close:
                    GdiNative.CloseFigure(_context);
                    open = false;
                    break;
            }
        }

        if (open)
        {
            GdiNative.CloseFigure(_context);
        }

        void Quadratic(SKPoint from, SKPoint control, SKPoint to) =>
            Bezier(Point(Toward(from, control)), Point(Toward(to, control)), Point(to));
    }

    // Two thirds of the way from an end point to the control point of a quadratic curve: a control point of the equal cubic curve.
    private static SKPoint Toward(SKPoint end, SKPoint control) => new(end.X + ((control.X - end.X) * (2f / 3f)), end.Y + ((control.Y - end.Y) * (2f / 3f)));

    private void Bezier(GdiPoint first, GdiPoint second, GdiPoint end)
    {
        var points = stackalloc GdiPoint[3];
        points[0] = first;
        points[1] = second;
        points[2] = end;
        GdiNative.PolyBezierTo(_context, points, 3);
    }

    private void Picture(ImageItem item)
    {
        if (!Sane(item.X, item.Y, item.Width, item.Height))
        {
            return;
        }

        var image = _images.Get(item.Image);
        if (image is null)
        {
            Placeholder(item.X, item.Y, item.Width, item.Height);
            return;
        }

        // No more pixels than the printer shows in the picture's box.
        var deviceWidth = (int)MathF.Ceiling(item.Width * UnitsPerPoint * _pixelsPerUnitX);
        var deviceHeight = (int)MathF.Ceiling(item.Height * UnitsPerPoint * _pixelsPerUnitY);
        using var bitmap = GdiBitmaps.OnWhite(image, Math.Clamp(deviceWidth, 1, image.Width), Math.Clamp(deviceHeight, 1, image.Height));
        var header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader),
            Width = bitmap.Width,
            Height = -bitmap.Height,
            Planes = 1,
            BitCount = 32,
        };
        var left = Units(item.X);
        var top = Units(item.Y);
        var width = Math.Max(1, Units(item.X + item.Width) - left);
        var height = Math.Max(1, Units(item.Y + item.Height) - top);
        _ = GdiNative.StretchDIBits(
            _context, left, top, width, height, 0, 0, bitmap.Width, bitmap.Height, (void*)bitmap.GetPixels(), &header, GdiNative.RgbColors, GdiNative.SourceCopy);
    }

    private void Placeholder(float x, float y, float width, float height)
    {
        if (!Sane(x, y, width, height))
        {
            return;
        }

        Rectangle(x, y, width, height, PlaceholderFill, widen: false);
        var brush = new GdiNative.LogBrush { Style = 0, Color = GdiColor.OnWhite(PlaceholderLine) };
        var pen = GdiNative.ExtCreatePen(GdiNative.GeometricSolidPen, (uint)Math.Max(1, Units(PlaceholderStroke)), &brush, 0, null);
        if (pen == 0)
        {
            return;
        }

        var saved = GdiNative.SaveDC(_context);
        try
        {
            GdiNative.SelectObject(_context, pen);
            GdiNative.SelectObject(_context, GdiNative.GetStockObject(GdiNative.NullBrush));
            int left = Units(x), top = Units(y), right = Units(x + width), bottom = Units(y + height);
            GdiNative.Rectangle(_context, left, top, right, bottom);
            GdiNative.MoveToEx(_context, left, top, null);
            GdiNative.LineTo(_context, right, bottom);
            GdiNative.MoveToEx(_context, left, bottom, null);
            GdiNative.LineTo(_context, right, top);
        }
        finally
        {
            GdiNative.RestoreDC(_context, saved);
            GdiNative.DeleteObject(pen);
        }
    }
}
