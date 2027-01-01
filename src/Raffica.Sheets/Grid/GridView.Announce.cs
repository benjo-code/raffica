using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Raffica.Hosting;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Grid;

// What a screen reader hears. The cells are drawn and no control holds them, so each move of the user is said through a hidden live region.
internal sealed partial class GridView
{
    private Control? _liveRegion;

    // Whether the cell that was said last is outside the ones that something is known of.
    private bool _isMarkUnknown;

    /// <summary>Says the moves of the user, the newest one. Nothing is said for a scroll, a newer capture or another sheet in the view.</summary>
    internal LiveAnnouncer Announcer { get; }

    protected override AutomationPeer OnCreateAutomationPeer() => new GridViewPeer(this);

    private void Announce(GridSelection before)
    {
        if (Scene is { } scene)
        {
            Announcer.Say(Describe(scene, before, _selection));
        }
    }

    /// <summary>Says once what became of an entry: the cell with its new value, what there is to say of it, and where the input is now.</summary>
    /// <param name="cell">The cell that something was entered into, on the sheet that is shown.</param>
    /// <param name="more">Anything else, or null.</param>
    public void AnnounceEntry(CellRef cell, string? more)
    {
        if (Scene is { } scene)
        {
            var said = Describe(scene, _selection, GridSelection.At(cell));
            said = more is null ? said : $"{said}. {more}";
            Announcer.Say(_selection != GridSelection.At(cell) ? $"{said}. {Describe(scene, GridSelection.At(cell), _selection)}" : said);
        }
    }

    private string Describe(SheetScene scene, GridSelection before, GridSelection after)
    {
        var input = after.Input;
        _isMarkUnknown = after.IsOneCell(scene.Sheet) && !scene.Facts.Area.Contains(input);

        // #NAME? stands where a formula has no value at all: that is no old one, and what is wrong is said by its name.
        var instead = InsteadOf(input);
        var isOld = instead is null && KnownMarkOf(input) != BoxMark.None && scene.Sheet.Cells.Get(input.Row, input.Col) != CellValue.Err(CellError.Name);
        return CellAnnouncer.Describe(scene.Sheet, scene.Styles, before, after, scene.Sheet.Cells.Formula(input.Row, input.Col) >= 0, instead, isOld);
    }

    /// <summary>A move to a far place is said at once, and only a moment later it is known whether the value there is up to date: if not, the cell is said again.</summary>
    private void AnnounceMark(SheetScene scene)
    {
        if (_isMarkUnknown && scene.Facts.Area.Contains(_selection.Input))
        {
            _isMarkUnknown = false;
            if (_selection.IsOneCell(scene.Sheet) && KnownMarkOf(_selection.Input) != BoxMark.None)
            {
                Announce(_selection);
            }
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
