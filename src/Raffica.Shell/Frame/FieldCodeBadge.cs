using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace Raffica.Shell.Frame;

/// <summary>
/// The small ink label that shows a field code while the Alt mode is on (18 px high, at least 18 px wide, 3 px radius, ink fill with
/// on-ink text). A badge lives in the adorner layer of the window and sits at the bottom right of the control it names (4 px
/// beyond its right edge, 6 px below its bottom edge; a pane and a side index carry it at their top), so it never takes part in the layout of the frame; at rest there are none.
/// Controls that name a code without the ribbon (the search field, the panes) carry it as <see cref="CodeProperty"/>.
/// </summary>
public class FieldCodeBadge : TemplatedControl
{
    // How far a badge beside a small button reaches over the button's right edge (its padding is 6 px, so the text is not touched).
    private const double BesideOverlap = 4;

    // How far a badge beside a button without text reaches beyond its right edge: a picker may follow, 2 px away, with its text 8 px in.
    private const double IconBeyond = 8;

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<FieldCodeBadge, string?>(nameof(Text));

    /// <summary>The field code a control shows while the Alt mode is on (for example "Q" on the search field); null for none.</summary>
    public static readonly AttachedProperty<string?> CodeProperty = AvaloniaProperty.RegisterAttached<FieldCodeBadge, Control, string?>("Code");

    /// <summary>Whether a badge stands on the control now (set by <see cref="Show"/>, cleared by <see cref="RemoveAll"/>), so a control can make room for it.</summary>
    internal static readonly AttachedProperty<bool> HasBadgeProperty = AvaloniaProperty.RegisterAttached<FieldCodeBadge, Control, bool>("HasBadge");

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public static string? GetCode(Control control) => control.GetValue(CodeProperty);

    public static void SetCode(Control control, string? code) => control.SetValue(CodeProperty, code);

    internal static bool GetHasBadge(Control control) => control.GetValue(HasBadgeProperty);

    /// <summary>
    /// Puts a badge with <paramref name="text"/> on <paramref name="target"/>; null when the target is not in a window yet. The
    /// <paramref name="placement"/> says where; the default is the bottom right corner of the spec (4 px beyond the right edge, 6 px below the
    /// bottom edge). The ribbon uses the other places so that a tip never covers text.
    /// </summary>
    internal static FieldCodeBadge? Show(Control target, string text, BadgePlacement placement = BadgePlacement.BottomRight)
    {
        if (AdornerLayer.GetAdornerLayer(target) is not { } layer)
        {
            return null;
        }

        var (vertical, margin) = placement switch
        {
            // Over the icon of a small button, at its left edge: for a button that a picker follows closely (the picker's text would be under a badge beside the button; the icon is no text, the label starts after it).
            BadgePlacement.OverIcon => (VerticalAlignment.Center, new Thickness(2, 0, 0, 0)),

            // Inside the right edge, vertically centred (the items of a menu, whose popup would clip a badge that hangs over the edge; a group label).
            BadgePlacement.InsideRight => (VerticalAlignment.Center, new Thickness(0, 0, 6, 0)),

            // The group digit in the 20 px slot at the right end of a group's name row: 1 px in from its right edge, vertically centred (an 18 px badge fills the slot; the corner arrow hides meanwhile).
            BadgePlacement.GroupLabel => (VerticalAlignment.Center, new Thickness(0, 0, 1, 0)),

            // The top right corner inside a large tile: over the icon, never over the label below it.
            BadgePlacement.TileCorner => (VerticalAlignment.Top, new Thickness(0, 2, 2, 0)),

            // Beside a small button: vertically centred on it, 4 px over its right edge and the rest beyond it (over the padding and the icon
            // of the next button, not its text); the margin follows the width of the badge, which a long code widens.
            BadgePlacement.BesideRight => (VerticalAlignment.Center, new Thickness(0, 0, -14, 0)),

            // Beside a button that has no text of its own: 8 px beyond its right edge, the rest over its icon. The next control may be a picker, which stands 2 px away and starts its text 8 px in.
            BadgePlacement.BesideIcon => (VerticalAlignment.Center, new Thickness(0, 0, -IconBeyond, 0)),

            // Over the drop-down arrow of a picker, inside its right edge: pickers stand 2 px apart and the text of the next one starts 8 px in, so a badge beside one would cover it; the arrow is no text.
            BadgePlacement.OverPicker => (VerticalAlignment.Center, new Thickness(0, 0, 2, 0)),

            // In the header of a pane (38 high inside a 1 px edge), vertically centred, left of the close button (28 wide, 5 from the edge) with 4 px between.
            BadgePlacement.PaneHeader => (VerticalAlignment.Top, new Thickness(0, 10, 38, 0)),

            // At the top edge of a side index, centred on the strip: the first tab starts 6 px down and its icon 12 px further, so the badge ends where the icon starts.
            BadgePlacement.IndexTop => (VerticalAlignment.Top, default),
            _ => (VerticalAlignment.Bottom, new Thickness(0, 0, -4, -6)),
        };
        var badge = new FieldCodeBadge
        {
            Text = text,
            HorizontalAlignment = placement switch
            {
                BadgePlacement.OverIcon => HorizontalAlignment.Left,
                BadgePlacement.IndexTop => HorizontalAlignment.Center,
                _ => HorizontalAlignment.Right,
            },
            VerticalAlignment = vertical,
            Margin = margin,
        };
        if (placement == BadgePlacement.BesideRight)
        {
            badge.SizeChanged += (_, e) => badge.Margin = new Thickness(0, 0, BesideOverlap - e.NewSize.Width, 0);
        }

        AdornerLayer.SetAdornedElement(badge, target);
        AdornerLayer.SetIsClipEnabled(badge, false);
        layer.Children.Add(badge);
        target.SetValue(HasBadgeProperty, true);
        return badge;
    }

    /// <summary>Takes every badge in <paramref name="badges"/> off its layer and empties the list.</summary>
    internal static void RemoveAll(List<FieldCodeBadge> badges)
    {
        foreach (var badge in badges)
        {
            (badge.Parent as Panel)?.Children.Remove(badge);
            if (AdornerLayer.GetAdornedElement(badge) is Control target)
            {
                target.ClearValue(HasBadgeProperty);
            }
        }

        badges.Clear();
    }
}

/// <summary>Where <see cref="FieldCodeBadge"/> puts a badge on its control.</summary>
internal enum BadgePlacement
{
    /// <summary>4 px beyond the right edge, 6 px below the bottom edge (the spec's place, for tabs and the search field).</summary>
    BottomRight,

    /// <summary>Inside the right edge, vertically centred.</summary>
    InsideRight,

    /// <summary>In the slot at the right end of a group's name row, 1 px in from its right edge, vertically centred.</summary>
    GroupLabel,

    /// <summary>The top right corner inside a large tile, over its icon.</summary>
    TileCorner,

    /// <summary>Beside a small button, vertically centred, 14 px beyond its right edge.</summary>
    BesideRight,

    /// <summary>Over the icon of a small button, at its left edge, vertically centred (a picker follows the button too closely for a badge beside it).</summary>
    OverIcon,

    /// <summary>Beside a button without a label, vertically centred, 8 px beyond its right edge (the rest over its icon).</summary>
    BesideIcon,

    /// <summary>Inside the right edge of a picker, over its arrow, vertically centred.</summary>
    OverPicker,

    /// <summary>In the header of a pane, left of its close button.</summary>
    PaneHeader,

    /// <summary>At the top edge of a side index, above the icon of its first tab.</summary>
    IndexTop,
}
