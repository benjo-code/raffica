namespace Raffica.Shell.Frame;

/// <summary>
/// The widths of the side panes in device-independent pixels, one per side and the same in every app; the tokens <c>Raffica.Size.PaneLeft</c> and <c>Raffica.Size.PaneRight</c> have the same values.
/// </summary>
public static class PaneMetrics
{
    /// <summary>The width of a pane at the left side (outline, pages, bookmarks).</summary>
    public const double LeftWidth = 232;

    /// <summary>The width of a pane at the right side (comments, changes, marks and the like).</summary>
    public const double RightWidth = 300;
}
