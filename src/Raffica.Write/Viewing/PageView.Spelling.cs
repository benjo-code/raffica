namespace Raffica.Write.Viewing;

/// <summary>The spelling side of the page view: what the check needs to know of the view. The marks themselves are drawn by the editing overlay (milestone 4.6c, Task 7).</summary>
internal sealed partial class PageView
{
    /// <summary>
    /// The first and the last top-level body block the view shows, or null while the view has built nothing; the spell check starts there. It reads the scroll state as it is and changes nothing.
    /// </summary>
    internal (int First, int Last)? VisibleBlocks()
    {
        if (_released || _scroller is not { Count: > 0 } scroller || _scrollerMode != _mode)
        {
            return null;
        }

        var first = scroller.AnchorAt(_offsetY).Block;
        var last = scroller.AnchorAt(_offsetY + _viewport.Height).Block;
        return (Math.Min(first, last), Math.Max(first, last));
    }
}
