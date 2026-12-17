using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;

namespace Raffica.Shell.Tests.Frame;

/// <summary>
/// Finds field-code badges (key tips) that sit badly in the ribbon band: a badge must cover no visible text of any control of the band
/// (its own button, the buttons around it, the group labels) and must lie inside the band vertically (a tip that hangs out of the band
/// lands on the document). Text is the rectangle of every visible <see cref="TextBlock"/> with a text. The digit of a group stands in the
/// 20 px slot at the right end of the group's name row (class <c>ribbon-group-slot</c>), and the corner arrow that shares the slot
/// (class <c>ribbon-launcher</c>) is hidden while the digits show.
/// </summary>
internal static class BadgeFit
{
    private const double Tolerance = 0.5;

    /// <summary>The offenders, one line each.</summary>
    public static IReadOnlyList<string> Find(Window window, Control band)
    {
        var bandOrigin = band.TranslatePoint(default, window) ?? default;
        var bandRect = new Rect(bandOrigin, band.Bounds.Size);
        var texts = band.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => !string.IsNullOrEmpty(t.Text) && t.IsEffectivelyVisible && t.Bounds.Width > 0)
            .Select(t => (Text: t.Text!, Rect: new Rect(t.TranslatePoint(default, window) ?? default, t.Bounds.Size)))
            .ToList();

        var offenders = new List<string>();
        var groupDigits = 0;
        foreach (var badge in window.GetVisualDescendants().OfType<FieldCodeBadge>())
        {
            var rect = new Rect(badge.TranslatePoint(default, window) ?? default, badge.Bounds.Size);
            if (rect.Width <= 0)
            {
                continue;
            }

            // Only the badges of the band are judged here (the tab letters belong to the tab row).
            if (AdornerLayer.GetAdornedElement(badge) is not { } adorned || !band.IsVisualAncestorOf(adorned))
            {
                continue;
            }

            foreach (var (text, textRect) in texts)
            {
                if (rect.Inflate(-Tolerance).Intersects(textRect.Inflate(-Tolerance)))
                {
                    offenders.Add($"badge '{badge.Text}' {rect} covers the text '{text}' {textRect}");
                }
            }

            if (rect.Top < bandRect.Top - Tolerance || rect.Bottom > bandRect.Bottom + Tolerance)
            {
                offenders.Add($"badge '{badge.Text}' lies outside the band vertically ({rect.Top:F1} to {rect.Bottom:F1}, band {bandRect.Top:F1} to {bandRect.Bottom:F1})");
            }

            if (adorned.Classes.Contains("ribbon-group-slot"))
            {
                groupDigits++;
                var slot = new Rect(adorned.TranslatePoint(default, window) ?? default, adorned.Bounds.Size);
                if (rect.Left < slot.Left - Tolerance || rect.Right > slot.Right + Tolerance || rect.Top < slot.Top - Tolerance || rect.Bottom > slot.Bottom + Tolerance)
                {
                    offenders.Add($"group digit '{badge.Text}' {rect} leaves its slot {slot}");
                }
            }
        }

        if (groupDigits > 0)
        {
            foreach (var launcher in band.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("ribbon-launcher") && b.IsEffectivelyVisible))
            {
                offenders.Add($"the corner arrow '{Avalonia.Automation.AutomationProperties.GetName(launcher)}' shows beside the group digits");
            }
        }

        return offenders;
    }

    /// <summary>
    /// The badges on <paramref name="control"/> (or on a control inside it) that cover a visible text of it: the code of a control outside
    /// the band, such as the search field, must not hide what the control says (its placeholder, its keycap).
    /// </summary>
    public static IReadOnlyList<string> FindOn(Window window, Control control)
    {
        // A field's placeholder is a text block as wide as the field: only the drawn text counts here, not the empty rest of the block.
        var texts = control.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => !string.IsNullOrEmpty(t.Text) && t.IsEffectivelyVisible && t.Bounds.Width > 0)
            .Select(t => (Text: t.Text!, Rect: DrawnText(window, t)))
            .ToList();
        var offenders = new List<string>();
        foreach (var badge in window.GetVisualDescendants().OfType<FieldCodeBadge>())
        {
            var rect = new Rect(badge.TranslatePoint(default, window) ?? default, badge.Bounds.Size);
            if (rect.Width <= 0 || AdornerLayer.GetAdornedElement(badge) is not { } adorned || (!ReferenceEquals(adorned, control) && !control.IsVisualAncestorOf(adorned)))
            {
                continue;
            }

            foreach (var (text, textRect) in texts)
            {
                if (rect.Inflate(-Tolerance).Intersects(textRect.Inflate(-Tolerance)))
                {
                    offenders.Add($"badge '{badge.Text}' {rect} covers the text '{text}' {textRect}");
                }
            }
        }

        return offenders;
    }

    /// <summary>
    /// What is wrong with the key tip of one side of the frame: with the pane open it must stand in the header of the pane, over neither the title, the count nor
    /// the close button; with the pane closed at the top of the index, over neither the icon nor the name of a tab.
    /// </summary>
    public static IReadOnlyList<string> FindOnSide(Window window, Pane pane, SideIndex index)
    {
        Control target = pane.IsOpen ? pane : index;
        Control area = pane.IsOpen
            ? pane.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_Header")
            : index.GetVisualDescendants().OfType<SideTab>().First();
        if (window.GetVisualDescendants().OfType<FieldCodeBadge>().SingleOrDefault(b => ReferenceEquals(AdornerLayer.GetAdornedElement(b), target)) is not { } badge)
        {
            return [$"no badge on {target}"];
        }

        var offenders = FindOn(window, target).ToList();
        var rect = RectOf(window, badge);
        var top = RectOf(window, target).Top;
        var place = RectOf(window, area);
        if (rect.Top < top - Tolerance || rect.Bottom > place.Bottom + Tolerance || rect.Left < place.Left - BesideIndex || rect.Right > place.Right + BesideIndex)
        {
            offenders.Add($"badge '{badge.Text}' {rect} does not stand at the top of {target} {place}");
        }

        foreach (var control in target.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && (c is StrokeIcon || (pane.IsOpen && c is Button))))
        {
            if (rect.Inflate(-Tolerance).Intersects(RectOf(window, control)))
            {
                offenders.Add($"badge '{badge.Text}' {rect} covers {control} {RectOf(window, control)}");
            }
        }

        return offenders;
    }

    // A tab is 25 wide in a strip of 28: a badge centred on the strip may stand this far beside the tab.
    private const double BesideIndex = 3;

    private static Rect RectOf(Window window, Control control) => new(control.TranslatePoint(default, window) ?? default, control.Bounds.Size);

    // The rectangle of the text a block draws: as wide as its laid-out text, placed by its alignment inside its padding.
    private static Rect DrawnText(Window window, TextBlock block)
    {
        var origin = block.TranslatePoint(default, window) ?? default;
        var inner = block.Bounds.Size.Deflate(block.Padding);
        var width = Math.Min(block.TextLayout.WidthIncludingTrailingWhitespace, inner.Width);
        var left = block.TextAlignment switch
        {
            Avalonia.Media.TextAlignment.Right or Avalonia.Media.TextAlignment.End => inner.Width - width,
            Avalonia.Media.TextAlignment.Center => (inner.Width - width) / 2,
            _ => 0,
        };
        return new Rect(origin.X + block.Padding.Left + left, origin.Y + block.Padding.Top, width, inner.Height);
    }
}
