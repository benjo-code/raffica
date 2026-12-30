using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>The status bar: the figures of the selection and, at its right end, the zoom of the sheet that is shown.</summary>
internal sealed partial class SheetsWindow
{
    private const int NormalZoom = 100;

    private SelectionFigures _figures = null!;

    /// <summary>Calculates the figures of a selection, on the pool (tests replace it).</summary>
    internal Func<GridSheet, GridSelection, CancellationToken, SelectionStats> CalculateStats { get; set; } = SelectionStats.Of;

    /// <summary>Average, count, least, greatest and sum.</summary>
    internal StatusItem[] Figures => _figures.Items;

    private StatusBar CreateStatusBar()
    {
        var bar = new StatusBar
        {
            Zoom = NormalZoom,
            ZoomText = TextOfZoom(NormalZoom),
            ZoomCommands = [DefinitionOf(SheetsCommandIds.ZoomReset)],
            LargestZoom = ZoomSteps.Most,
            NextZoom = static (zoom, isUp) => isUp ? ZoomSteps.Next((int)zoom) : ZoomSteps.Previous((int)zoom),
        };
        _figures = new SelectionFigures(bar, (run, after) => RunLater(run, after), (sheet, selection, token) => CalculateStats(sheet, selection, token));

        // The key tips take the hint away when they end; what stood there before them still holds.
        bar.PropertyChanged += (_, e) =>
        {
            if (e.Property == StatusBar.HintProperty && bar.Hint is null && (_isWorkingShown ? SheetsStrings.StatusWorking : _counts) is { } hint)
            {
                bar.Hint = hint;
            }
        };

        // The bar shows what was chosen already. When no sheet took it, it is put back.
        bar.ZoomChanged += (_, zoom) => ZoomTo((int)Math.Round(zoom));

        // The pointer is done with the bar: the keyboard goes back to the document.
        bar.FocusReleased += () =>
        {
            _paneFocus.Follow(DocumentPane);
            DocumentPane.FocusFirst(_paneFocus.LastInput);
        };
        return bar;
    }

    private void AttachStatus(SheetsTab tab)
    {
        tab.View.Cells.PositionChanged += () =>
        {
            if (ReferenceEquals(Workspace.Active, tab))
            {
                ShowZoom();
            }
        };
        tab.View.Cells.SelectionChanged += Update;
        tab.Changed += Update;

        void Update()
        {
            if (ReferenceEquals(Workspace.Active, tab))
            {
                ShowFigures();
            }
        }
    }

    private void ShowFigures() => _figures.Update(Workspace.Active);

    private void ZoomTo(int percent)
    {
        Workspace.Active?.View.Cells.ZoomTo(percent);
        ShowZoom();
    }

    private void ZoomByStep(bool isUp)
    {
        var zoom = ZoomOfSheet();
        ZoomTo(isUp ? ZoomSteps.Next(zoom) : ZoomSteps.Previous(zoom));
    }

    /// <summary>The zoom of the sheet that is shown; the normal one while there is none.</summary>
    private int ZoomOfSheet() => Workspace.Active?.View.Cells is { Scene: not null } cells ? cells.Position.Zoom : NormalZoom;

    // Asked at every scroll, so the commands are asked only when it is another one.
    private void ShowZoom()
    {
        var zoom = ZoomOfSheet();
        Status.Zoom = zoom;
        var text = TextOfZoom(zoom);
        if (Status.ZoomText != text)
        {
            Status.ZoomText = text;
            RefreshCommandStates();
        }
    }

    private static string TextOfZoom(int zoom) => $"{zoom}%";

    private string? ReasonOfZoom(SheetsTab tab, string id) =>
        tab.View.Cells.Scene is null ? tab.View.Statement ?? SheetsStrings.SheetLoading
        : (id, ZoomOfSheet()) switch
        {
            (SheetsCommandIds.ZoomIn, ZoomSteps.Most) => SheetsStrings.ReasonZoomMax,
            (SheetsCommandIds.ZoomOut, ZoomSteps.Least) => SheetsStrings.ReasonZoomMin,
            (SheetsCommandIds.ZoomReset, NormalZoom) => SheetsStrings.ReasonZoomIsNormal,
            _ => null,
        };
}
