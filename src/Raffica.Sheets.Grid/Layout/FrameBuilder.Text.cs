using System.Runtime.CompilerServices;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

// What stands in a cell and where.
public sealed partial class FrameBuilder
{
    // Pixels at zoom 1.
    private const float LeftPadding = 2;
    private const float RightPadding = ValueFitter.Padding - LeftPadding;
    private const float IndentStep = 9;

    /// <summary>Text below this size in pixels cannot be read and is not worked out: that would cost seconds for the many cells of the smallest zooms.</summary>
    private const float SmallestText = 3;

    /// <summary>The least height of a cell with text, in pixels.</summary>
    private const float LowestText = 3;

    private const float SmallestShrink = 0.05f;
    private const int MaxLines = 512;

    /// <summary>The least that shows of the last line of a wrapped text, in pixels: less is the noise of a place in the view.</summary>
    private const float LeastLine = 0.25f;

    // The width a running text is shaped for goes in steps, so that scrolling finds it in the cache.
    private const float RunStep = 512;

    /// <summary>Where a cell or merge stands. <paramref name="Ordinal"/> is its place among the shown columns, -1 for a merge, whose text never runs out.</summary>
    private readonly record struct Place(CellRef Cell, CellRange Merge, SKRect Bounds, Part Across, int Ordinal);

    private readonly FrameCache<FitKey, Fit> _fits = new(FitKeyComparer.Instance);

    /// <summary>What decides how a value is shown that stays in its cell. Never a text; the look is compared as an instance, which <see cref="CellStyles"/> keeps.</summary>
    private readonly record struct FitKey(CellValue Value, CellLook Look, float Width);

    /// <summary>The text of a value, and the look with the colour of its format.</summary>
    private readonly record struct Fit(string Text, ShapedText Shaped, CellLook Look);

    /// <summary>The least width in which something of a text can be recognized: that of a narrow letter.</summary>
    private static float NarrowestText(float size) => Math.Max(3, size / 4);

    /// <summary>A width without the noise of its place in the view, which would make the same cell another one after each scroll.</summary>
    private static float Steady(float width) => MathF.Round(width * 64) / 64;

    private float FontSize(CellLook look) => (float)(look.Font.SizePt * 96 / 72) * _zoom;

    /// <summary>Whether a text with this look may run over its neighbours.</summary>
    private static bool RunsOut(CellLook look) => !look.Wrap && !look.Shrink && look.Horizontal is not (HAlign.Fill or HAlign.Justify);

    /// <summary>A cell with its value and, beside it, the icon of a colour rule: the value has only the room that the icon leaves.</summary>
    private CellBox Box(in Place place, in CellValue value, CellLook look, CellDecoration? decoration)
    {
        if (decoration?.Icon is null)
        {
            return ValueBox(place, value, look, decoration);
        }

        var bounds = place.Bounds;
        var side = Math.Max(0, Math.Min(FontSize(look), Math.Min(bounds.Height, bounds.Width) - (2 * _zoom)));
        var left = decoration.HidesValue
            ? look.Horizontal switch
            {
                HAlign.Center or HAlign.CenterAcross => bounds.MidX - (side / 2),
                HAlign.Right => bounds.Right - (LeftPadding * _zoom) - side,
                _ => bounds.Left + (LeftPadding * _zoom),
            }
            : bounds.Left + (LeftPadding * _zoom);
        left = Math.Clamp(left, bounds.Left, Math.Max(bounds.Left, bounds.Right - side));
        var top = look.Vertical switch
        {
            VAlign.Top => bounds.Top + _zoom,
            VAlign.Center => bounds.MidY - (side / 2),
            _ => bounds.Bottom - (2 * _zoom) - side,
        };
        var icon = SKRect.Create(left, Math.Max(bounds.Top, top), side, side);
        var rest = decoration.HidesValue ? bounds : bounds with { Left = Math.Min(bounds.Right, icon.Right) };
        return ValueBox(place with { Bounds = rest }, value, look, decoration) with { Bounds = bounds, IconBounds = icon };
    }

    private CellBox ValueBox(in Place place, in CellValue value, CellLook look, CellDecoration? decoration)
    {
        var bounds = place.Bounds;
        if (value.Kind == CellKind.Empty || decoration is { HidesValue: true })
        {
            return new CellBox(place.Cell, place.Merge, bounds, bounds, string.Empty, null, look, default, decoration, false);
        }

        var size = FontSize(look);
        var box = new CellBox(place.Cell, place.Merge, bounds, bounds, string.Empty, null, look, default, decoration, false);
        if (size < SmallestText || bounds.Height < LowestText || (bounds.Width < NarrowestText(size) && !HasRoomBeside(place, value, look, NarrowestText(size))))
        {
            return box with { HasTinyText = true };
        }

        var align = look.Horizontal switch
        {
            HAlign.General => value.Kind switch
            {
                CellKind.Number => look.Format.IsText ? HAlign.Left : HAlign.Right,
                CellKind.Text => HAlign.Left,
                _ => HAlign.Center,
            },
            HAlign.Fill or HAlign.Justify => HAlign.Left,
            HAlign.CenterAcross => HAlign.Center,
            var own => own,
        };
        var indent = look.Horizontal is HAlign.Left or HAlign.Right or HAlign.Justify ? look.Indent * IndentStep * _zoom : 0;
        if (value.Kind == CellKind.Text)
        {
            var shown = look.Format.Format(value, _context);
            look = Coloured(look, shown);
            box = box with { Text = shown.Text, Look = look };
            if (shown.FillAt < 0 && look.Horizontal != HAlign.Fill)
            {
                return look.Wrap || look.Horizontal == HAlign.Justify ? Wrapped(box, value.Text!, align, size, indent)
                    : look.Shrink ? Shrunk(box, align, size, indent)
                    : Running(box, place, align, size, indent);
            }

            // Only a value must not be cut: a text that is too wide to be repeated or filled shows its start.
            if (OneLine(shown.Text, look, size, bounds.Width - indent - (ValueFitter.Padding * _zoom)) is { } cut)
            {
                return Placed(box, cut, align, indent);
            }

            var filled = _fitter.Fit(value, shown, look, size, Steady(bounds.Width - indent));
            return Placed(box with { Text = filled.Text }, filled.Shaped, align, indent);
        }

        var fit = FitOf(value, look, size, Steady(bounds.Width - indent));
        return Placed(box with { Text = fit.Text, Look = fit.Look }, fit.Shaped, align, indent);
    }

    private static CellLook Coloured(CellLook look, in FormattedValue shown) =>
        shown.Color is { } color && color != look.Font.Color ? look with { Font = look.Font with { Color = color } } : look;

    /// <summary>A number, logical value or error in its cell. Kept, so that a cell that stays in view is formatted and fitted once.</summary>
    private Fit FitOf(in CellValue value, CellLook look, float size, float width)
    {
        var key = new FitKey(value, look, width);
        if (_fits.TryGet(key, out var fit))
        {
            return fit;
        }

        var shown = look.Format.Format(value, _context);
        var coloured = Coloured(look, shown);
        var fitted = _fitter.Fit(value, shown, coloured, size, width);
        fit = new Fit(fitted.Text, fitted.Shaped, coloured);
        if (fit.Shaped.IsComplete)
        {
            _fits.Add(key, fit);
        }

        return fit;
    }

    /// <summary>Whether the text of a cell too narrow for it shows over the empty cells beside.</summary>
    private bool HasRoomBeside(in Place place, in CellValue value, CellLook look, float needed)
    {
        if (value.Kind != CellKind.Text || place.Ordinal < 0 || !RunsOut(look))
        {
            return false;
        }

        var (bounds, row, shift) = (place.Bounds, place.Cell.Row, place.Across.Shift);
        var left = look.Horizontal is HAlign.General or HAlign.Left ? bounds.Left : Reach(row, place.Ordinal, -1, bounds.Left, bounds.Right - needed, shift);
        var right = look.Horizontal == HAlign.Right ? bounds.Right : Reach(row, place.Ordinal, 1, bounds.Right, bounds.Left + needed, shift);
        return right - left >= needed;
    }

    /// <summary>The start of a text that does not fit, null for one that does.</summary>
    private ShapedText? OneLine(string text, CellLook look, float size, float room)
    {
        var shaped = _shaper.Shape(text, look.Font, size, room);
        return shaped.IsCut || shaped.Width > room ? shaped : null;
    }

    /// <summary>One line inside its cell. One that needs more than the padding leaves takes from the padding on the other side.</summary>
    private CellBox Placed(CellBox box, ShapedText shaped, HAlign align, float indent)
    {
        var bounds = box.Bounds;
        var x = align switch
        {
            HAlign.Right => Math.Max(bounds.Left, bounds.Right - Math.Max(_zoom, Math.Min(RightPadding * _zoom, bounds.Width - indent - shaped.Width)) - indent - shaped.Width),
            HAlign.Center => bounds.MidX - (shaped.Width / 2),
            _ => bounds.Left + indent + Math.Clamp(bounds.Width - indent - _zoom - shaped.Width, 0, LeftPadding * _zoom),
        };
        return box with { Shaped = shaped, TextOrigin = new SKPoint(x, Baseline(box, shaped.Ascent, shaped.Descent)) };
    }

    private float Baseline(CellBox box, float ascent, float descent) => box.Look.Vertical switch
    {
        VAlign.Top => box.Bounds.Top + ascent,
        VAlign.Center => box.Bounds.MidY + ((ascent - descent) / 2),
        _ => box.Bounds.Bottom - _zoom - descent,
    };

    private CellBox Shrunk(CellBox box, HAlign align, float size, float indent)
    {
        var font = box.Look.Font;
        var room = Math.Max(0, box.Bounds.Width - indent - (ValueFitter.Padding * _zoom));
        var shaped = _shaper.Shape(box.Text, font, size, room / SmallestShrink);
        if (shaped.Width > room)
        {
            var factor = Math.Max(SmallestShrink, room / shaped.Width * 0.999f);
            shaped = _shaper.Shape(box.Text, font, size * factor, room + _zoom);
        }

        return Placed(box, shaped, align, indent);
    }

    private CellBox Wrapped(CellBox box, string value, HAlign align, float size, float indent)
    {
        var (bounds, look) = (box.Bounds, box.Look);
        var room = Math.Max(1, Steady(bounds.Width - indent - (ValueFitter.Padding * _zoom)));
        var wanted = (int)Math.Clamp((bounds.Height / (size * 0.8f)) + 1, 1, MaxLines);
        var ranges = _wrapper.Wrap(value, look.Format, box.Text, look.Font, size, room, wanted);
        var lines = new List<ShapedText>(ranges.Length);
        var tops = new List<float>(ranges.Length);
        var (next, height, pitch) = (0f, 0f, 0f);

        // A cell takes the lines from the first one on that begin inside it, and then aligns these: at the bottom the first of them can be cut.
        for (var i = 0; i < ranges.Length && (i == 0 || next < bounds.Height - (LeastLine * _zoom)); i++)
        {
            var line = _shaper.Shape(box.Text.AsSpan(ranges[i].Start, ranges[i].Length), look.Font, size, float.PositiveInfinity);
            lines.Add(line);
            tops.Add(next);
            height = next + line.Ascent + line.Descent;
            pitch = i == 0 ? ExcelLinePitch.Of(look.Font, line.Ascent / size, line.Descent / size) : pitch;

            // A line with characters of a higher font needs more.
            next += Math.Max(pitch, MathF.Floor((line.Ascent + line.Descent) / _zoom)) * _zoom;
        }

        var top = Baseline(box, 0, 0) - look.Vertical switch { VAlign.Top => 0, VAlign.Center => height / 2, _ => height };
        var placed = new List<TextLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            placed.Add(new TextLine(lines[i], new SKPoint(Placed(box, lines[i], align, indent).TextOrigin.X, top + tops[i] + lines[i].Ascent)));
        }

        return box with { Shaped = placed[0].Shaped, TextOrigin = placed[0].Origin, MoreLines = placed.Count > 1 ? placed[1..] : [] };
    }

    /// <summary>One line that runs over the empty cells beside its own as far as it needs.</summary>
    private CellBox Running(CellBox box, in Place place, HAlign align, float size, float indent)
    {
        var (font, bounds, row) = (box.Look.Font, box.Bounds, box.Cell.Row);
        var (firstOrdinal, lastOrdinal) = (place.Ordinal, place.Ordinal);
        if (box.Look.Horizontal == HAlign.CenterAcross && place.Ordinal >= 0)
        {
            lastOrdinal = LastAcross(row, place.Ordinal);
            bounds.Right = (float)ColumnEdges(lastOrdinal, place.Across.Shift).Right;
        }

        var room = Math.Max(0, bounds.Width - indent - ((align == HAlign.Right ? RightPadding : LeftPadding) * _zoom));
        var shaped = _shaper.Shape(box.Text, font, size, room);
        var (left, right) = (bounds.Left, bounds.Right);
        if (shaped.IsCut || shaped.Width > room)
        {
            // As far as there is room and something to see.
            var (most, least) = (right, left);
            if (place.Ordinal >= 0)
            {
                least = align == HAlign.Left ? left : Reach(row, firstOrdinal, -1, left, (float)place.Across.Start, place.Across.Shift);
                most = align == HAlign.Right ? right : Reach(row, lastOrdinal, 1, right, (float)place.Across.End, place.Across.Shift);
            }

            var width = most - least;
            shaped = align switch
            {
                HAlign.Left => width > bounds.Width ? _shaper.Shape(box.Text, font, size, MathF.Ceiling(width / RunStep) * RunStep) : shaped,
                HAlign.Right => ShapeEnd(box.Text, font, size, width),
                _ => ShapeMiddle(box.Text, font, size, width),
            };

            // Then only the columns that the text touches.
            var start = LineStart(bounds, align, indent, shaped.Width);
            if (place.Ordinal >= 0)
            {
                left = least < left ? Reach(row, firstOrdinal, -1, left, Math.Max(start, least), place.Across.Shift) : left;
                right = most > right ? Reach(row, lastOrdinal, 1, right, Math.Min(start + shaped.Width, most), place.Across.Shift) : right;
            }
        }

        return box with
        {
            Shaped = shaped,
            TextClip = new SKRect(left, bounds.Top, right, bounds.Bottom),
            TextOrigin = new SKPoint(LineStart(bounds, align, indent, shaped.Width), Baseline(box, shaped.Ascent, shaped.Descent)),
        };
    }

    private float LineStart(SKRect bounds, HAlign align, float indent, float width) => align switch
    {
        HAlign.Right => bounds.Right - (RightPadding * _zoom) - indent - width,
        HAlign.Center => bounds.MidX - (width / 2),
        _ => bounds.Left + (LeftPadding * _zoom) + indent,
    };

    /// <summary>The last of the empty cells behind a text centred across them that have the same alignment.</summary>
    private int LastAcross(int row, int ordinal)
    {
        var rowStyle = RowStyle(row);
        var last = ordinal;
        while (last + 1 < _shown.Length && last - ordinal < MaxNeighbours && !IsFilled(row, _shown[last + 1])
            && PlainLook(new CellRef(row, _shown[last + 1]), rowStyle).Horizontal == HAlign.CenterAcross)
        {
            last++;
        }

        return last;
    }

    /// <summary>The edge of the last empty column on one side that is needed to reach <paramref name="target"/>. Hidden columns do not stop a text.</summary>
    private float Reach(int row, int ordinal, int direction, float edge, float target, double shift)
    {
        for (var i = 0; i < MaxNeighbours && (direction > 0 ? edge < target : edge > target); i++)
        {
            ordinal += direction;
            if ((uint)ordinal >= (uint)_shown.Length || IsFilled(row, _shown[ordinal]))
            {
                break;
            }

            var (left, right) = ColumnEdges(ordinal, shift);
            edge = (float)(direction > 0 ? right : left);
        }

        return edge;
    }

    // Of a long text only the part that shows is shaped; its place is that of the whole for the end, and close to it for the middle.
    private ShapedText ShapeEnd(string text, FontSpec font, float size, float width)
    {
        var start = Math.Max(0, text.Length - Characters(width, size));
        return _shaper.Shape(text.AsSpan(start < text.Length && char.IsLowSurrogate(text[start]) ? start + 1 : start), font, size, float.PositiveInfinity);
    }

    private ShapedText ShapeMiddle(string text, FontSpec font, float size, float width)
    {
        // Twice as many, because the characters on one side may be wider than on the other.
        var count = Characters(width, size) * 2;
        if (text.Length <= count)
        {
            return _shaper.Shape(text, font, size, float.PositiveInfinity);
        }

        var start = (text.Length - count) / 2;
        start += char.IsLowSurrogate(text[start]) ? 1 : 0;
        return _shaper.Shape(text.AsSpan(start, count - 1), font, size, float.PositiveInfinity);
    }

    /// <summary>More characters than show in a width: the narrow ones are a quarter of the size wide.</summary>
    private static int Characters(float width, float size) => (int)Math.Min(4000, (width / size * 4) + 64);

    private sealed class FitKeyComparer : IEqualityComparer<FitKey>
    {
        public static readonly FitKeyComparer Instance = new();

        public bool Equals(FitKey x, FitKey y) =>
            BitConverter.DoubleToInt64Bits(x.Value.Number) == BitConverter.DoubleToInt64Bits(y.Value.Number) && x.Value.Kind == y.Value.Kind
            && x.Value.Error == y.Value.Error && ReferenceEquals(x.Look, y.Look) && x.Width.Equals(y.Width);

        public int GetHashCode(FitKey obj) => HashCode.Combine(obj.Value.Number, obj.Value.Kind, obj.Value.Error, RuntimeHelpers.GetHashCode(obj.Look), obj.Width);
    }
}
