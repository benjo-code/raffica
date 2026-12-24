using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What stands in a cell that may not run out of it: the text that is shown and its shape.</summary>
internal readonly record struct FittedText(string Text, ShapedText Shaped);

/// <summary>
/// Fits a number, a logical value, an error or a text that fills its cell into the width of the cell. A value is shown whole, a number of the General form
/// with fewer digits, or "####" stands for it; it is never cut.
/// </summary>
internal sealed class ValueFitter(TextShaper shaper, FormatContext context, float zoom)
{
    /// <summary>The pixels at zoom 1 that a column has besides its digits: two on the left, two on the right and one for the grid line.</summary>
    public const float Padding = 5;

    // Rounding to whole pixels makes Excel's text up to this much narrower than ours.
    private const float Tolerance = 0.5f;

    private const int FullGeneralWidth = 11;

    // Longer repetitions belong to merges of many screens.
    private const int MaxRepeated = 4096;

    // Where shrinking to fit ends: smaller text cannot be read anyway.
    private const float SmallestShrink = 0.05f;

    // The width of a digit in each font and size of the sheet.
    private readonly Dictionary<(string Family, bool Bold, bool Italic, float Size), float> _digits = [];

    /// <param name="value">The value of the cell.</param>
    /// <param name="shown">The value in its format, with the full width of the General form.</param>
    /// <param name="look">The look of the cell.</param>
    /// <param name="size">The size of its font in pixels.</param>
    /// <param name="width">The width of the cell less its indent.</param>
    public FittedText Fit(in CellValue value, in FormattedValue shown, CellLook look, float size, float width)
    {
        var font = look.Font;
        if (shown.IsOverflow)
        {
            return Hashes(font, size, width);
        }

        // Widths of a file count whole pixels a digit, as Excel draws them. The digits of the font are a little wider, so the room is measured in Excel's
        // pixels; what then takes more than the cell has is drawn a little smaller.
        var digit = DigitWidth(font, size);
        var ratio = PixelRatio(digit / zoom);
        var room = Math.Max(0, (width - ((Padding - Tolerance) * zoom)) / ratio);
        if (value.Kind == CellKind.Number && !look.Shrink && digit > 0)
        {
            // Excel gives the General form as many characters as digits fit, the sign and the separator included.
            var characters = (int)Math.Clamp(((width - (Padding * zoom)) / ratio / digit) + 0.001f, 0, FullGeneralWidth);
            if (shown.Text.Length > characters && characters < FullGeneralWidth && Shortened(value, shown.Text, look, size, characters, width, room) is { } general)
            {
                return general;
            }
        }

        // With a fill character the text without it is only measured.
        var shaped = shaper.Shape(shown.Text, font, size, room, keep: shown.FillAt < 0);
        if (Fits(shaped, room))
        {
            if (shown.FillAt >= 0)
            {
                return Filled(shown, shaped, font, size, width, room);
            }

            return look.Horizontal == HAlign.Fill && shaped.Width > 0
                ? Repeated(shown.Text, shaped, font, size, width, room)
                : Squeezed(shown.Text, shaped, font, size, width);
        }

        if (look.Shrink)
        {
            var whole = shaper.Shape(shown.Text, font, size, float.PositiveInfinity);
            var factor = room / whole.Width;
            return !whole.IsCut && factor >= SmallestShrink
                ? Squeezed(shown.Text, shaper.Shape(shown.Text, font, size * factor, float.PositiveInfinity), font, size * factor, width)
                : Hashes(font, size, width);
        }

        // A full General form with a sign or other text beside it is wider than its eleven characters.
        return value.Kind == CellKind.Number && Shortened(value, shown.Text, look, size, FullGeneralWidth - 1, width, room) is { } shorter
            ? shorter
            : Hashes(font, size, width);
    }

    private float DigitWidth(FontSpec font, float size)
    {
        var key = (font.Family, font.Bold, font.Italic, size);
        if (!_digits.TryGetValue(key, out var width))
        {
            width = shaper.Shape("0", font, size, float.PositiveInfinity).Width;
            _digits.Add(key, width);
        }

        return width;
    }

    private static bool Fits(ShapedText shaped, float room) => !shaped.IsCut && shaped.Width <= room;

    private static float PixelRatio(float digit) => digit < 1 ? 1 : Math.Clamp(MathF.Round(digit, MidpointRounding.AwayFromZero) / digit, 0.9f, 1);

    /// <summary>
    /// The General form with the most characters up to <paramref name="most"/> that fits, null when the format has none or not one form fits.
    /// </summary>
    private FittedText? Shortened(in CellValue value, string full, CellLook look, float size, int most, float width, float room)
    {
        // The narrowest form shows whether the format depends on the width at all.
        if (look.Format.Format(value, context with { GeneralWidth = 1 }) is { IsOverflow: false } narrowest && narrowest.Text == full)
        {
            return null;
        }

        // Below 11 the sign counts as a character.
        for (var characters = most; characters > 0; characters--)
        {
            var shown = look.Format.Format(value, context with { GeneralWidth = characters });
            if (shown.IsOverflow)
            {
                return null;
            }

            var shaped = shaper.Shape(shown.Text, look.Font, size, room, keep: shown.FillAt < 0);
            if (Fits(shaped, room))
            {
                return shown.FillAt >= 0
                    ? Filled(shown, shaped, look.Font, size, width, room)
                    : Squeezed(shown.Text, shaped, look.Font, size, width);
            }
        }

        return null;
    }

    /// <summary>The text in the cell: a little smaller when it would reach over the grid line.</summary>
    private FittedText Squeezed(string text, ShapedText shaped, FontSpec font, float size, float width)
    {
        var most = width - zoom;
        return new FittedText(
            text,
            shaped.Width <= most || most <= 0 ? shaped : shaper.Shape(text, font, size * most / shaped.Width * 0.999f, float.PositiveInfinity));
    }

    private FittedText Filled(in FormattedValue shown, ShapedText shaped, FontSpec font, float size, float width, float room)
    {
        var one = shaper.Shape([shown.FillChar], font, size, float.PositiveInfinity).Width;
        var text = shown.Text;
        for (var count = Count(room - shaped.Width, one); count > 0; count--)
        {
            // Kerning may make the whole wider than its parts, so one less may be needed.
            var filled = text.Insert(shown.FillAt, new string(shown.FillChar, count));
            var whole = shaper.Shape(filled, font, size, room);
            if (Fits(whole, room))
            {
                return Squeezed(filled, whole, font, size, width);
            }
        }

        return Squeezed(text, shaped, font, size, width);
    }

    private FittedText Repeated(string text, ShapedText shaped, FontSpec font, float size, float width, float room)
    {
        for (var count = Math.Min(Count(room, shaped.Width), MaxRepeated / Math.Max(1, text.Length)); count > 1; count--)
        {
            var repeated = string.Concat(Enumerable.Repeat(text, count));
            var whole = shaper.Shape(repeated, font, size, room);
            if (Fits(whole, room))
            {
                return Squeezed(repeated, whole, font, size, width);
            }
        }

        return Squeezed(text, shaped, font, size, width);
    }

    private FittedText Hashes(FontSpec font, float size, float width)
    {
        var one = shaper.Shape("#", font, size, float.PositiveInfinity).Width;
        var text = new string('#', Math.Max(1, Count(width - (2 * zoom), one)));
        return new FittedText(text, shaper.Shape(text, font, size, float.PositiveInfinity));
    }

    private static int Count(float room, float one) => one > 0 && room > 0 ? (int)Math.Min(MaxRepeated, room / one) : 0;
}
