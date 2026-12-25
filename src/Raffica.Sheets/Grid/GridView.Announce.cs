using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Raffica.Hosting;

namespace Raffica.Sheets.Grid;

// What a screen reader hears. The cells are drawn and no control holds them, so each move of the user is said through a hidden live region.
internal sealed partial class GridView
{
    private Control? _liveRegion;

    /// <summary>Says the moves of the user, the newest one. Nothing is said for a scroll, a newer capture or another sheet in the view.</summary>
    internal LiveAnnouncer Announcer { get; }

    protected override AutomationPeer OnCreateAutomationPeer() => new GridViewPeer(this);

    private void Announce(GridSelection before)
    {
        if (Scene is { } scene)
        {
            var input = _selection.Input;
            Announcer.Say(CellAnnouncer.Describe(scene.Sheet, scene.Styles, before, _selection, scene.Sheet.Cells.Formula(input.Row, input.Col) >= 0));
        }
    }

    // Below the scroll bars, one pixel in size. The peer tells a reader of every new child.
    private void AttachLiveRegion(Control region)
    {
        VisualChildren.Insert(0, region);
        LogicalChildren.Add(region);
        _liveRegion = region;
        InvalidateMeasure();
    }

    // A control has no peer that a reader stops at unless it makes one.
    private sealed class GridViewPeer(GridView owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }
}
