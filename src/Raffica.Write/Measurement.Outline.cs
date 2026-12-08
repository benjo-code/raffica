using Raffica.Write.Commands;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The typing run with the Outline pane open (<c>--measure-typing-outline</c>) of <see cref="Measurement"/>: the typing rows of <see cref="TypingPlaces"/> in both views, with the left pane of the outline open
/// on the thesis (its list is read, and every edit starts its refresh timer, as for a user who types with the outline beside the page). The pane is opened with the command of the ribbon and the keyboard focus goes
/// back to the page, where a user types. As in the other pane runs the debounced read of the list never fires while keys arrive one per frame, so it is run at the end of each job (<c>typing-refresh</c> row,
/// recorded and never judged). The rows are <c>typing/outline-&lt;case&gt;-&lt;view&gt;-p95</c> and count into the judged metric <c>typing</c> (16.0 ms).
/// </summary>
internal sealed partial class Measurement
{
    private readonly bool _typingOutlineRun;

    // Opens the pane and takes the focus back to the page view (the command puts it on the outline list).
    private void OpenOutlinePane(PageView view)
    {
        _window.RunCommand(WriteCommandIds.Outline);
        view.Focus();
    }
}

/// <summary>The places of <c>--measure-typing-outline</c>: those of the typing run (<c>WriteRun.TypingOutlinePlaces</c> of <c>measure.cs</c> has the same list, a test reads it: change the two together).</summary>
internal static class TypingOutlinePlaces
{
    public static IReadOnlyList<string> Names => TypingPlaces.Names;
}
