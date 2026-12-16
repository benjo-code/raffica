using Avalonia;
using Avalonia.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The left part of a pane header: the title and, directly behind it, the count badge. The badge keeps its size and the title takes what is
/// left of the width, so a long title is the one that shrinks (and ends in an ellipsis) while the badge stays next to it. The first child is
/// the title, the second the badge.
/// </summary>
internal sealed class TitleBadgeRow : Panel
{
    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var (title, badge) = Parts();
        var badgeSize = default(Size);
        if (badge is not null)
        {
            badge.Measure(Size.Infinity);
            badgeSize = badge.DesiredSize;
        }

        var titleSize = default(Size);
        if (title is not null)
        {
            title.Measure(new Size(Math.Max(0, availableSize.Width - badgeSize.Width), availableSize.Height));
            titleSize = title.DesiredSize;
        }

        return new Size(titleSize.Width + badgeSize.Width, Math.Max(titleSize.Height, badgeSize.Height));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (title, badge) = Parts();
        var x = 0.0;
        if (title is not null)
        {
            var width = Math.Min(title.DesiredSize.Width, finalSize.Width);
            title.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width;
        }

        badge?.Arrange(new Rect(x, 0, badge.DesiredSize.Width, finalSize.Height));
        return finalSize;
    }

    private (Control? Title, Control? Badge) Parts() =>
        (Children.Count > 0 ? Children[0] : null, Children.Count > 1 ? Children[1] : null);
}
