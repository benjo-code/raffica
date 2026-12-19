using Avalonia.Controls;
using Raffica.Core.Pdf;
using Raffica.Core.Viewing;
using Raffica.Pdf.Annotating;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Viewing;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;

namespace Raffica.Pdf;

/// <summary>
/// The items of the status bar: the page field (go to a page), the size of the page (opens the document info), the marks (open their pane), and at the other end the fit mode in front of the
/// zoom (opens the menu of the zoom). What is unsaved is the dot of the chip. The marks are never read for the bar: their number shows once the marks pane has read them. The view reports every
/// scrolled frame, so nothing is worded before it changed.
/// </summary>
internal sealed partial class PdfWindow
{
    // Room for "100%", so a step of a free zoom does not move the item.
    private const double FitFigureWidth = 36;

    // What the items show now: the texts are made again only when it is something else.
    private (PageView View, int Page)? _shownPage;
    private PdfPageSize? _shownSize;
    private (ZoomMode Mode, double Zoom)? _shownZoom;

    /// <summary>The items of the status bar by name.</summary>
    internal StatusItems StatusItems { get; private set; } = null!;

    private StatusBar CreateStatusBar()
    {
        // The box and the buttons of the page field are made after the first sharp page (OnFirstSharpPageAsync): until then it holds their room as text, so that frame is not slower.
        var page = new StatusPageField { Previous = _commandsById[PdfCommandIds.PreviousPage], Next = _commandsById[PdfCommandIds.NextPage], IsVisible = false, IsDeferred = true };
        var fit = new StatusItem { FigureMinWidth = FitFigureWidth, IsVisible = false };
        ToolTip.SetTip(fit, ShellStrings.ZoomLevel);
        StatusItems = new StatusItems(page, ItemOf(PdfCommandIds.DocumentInfo), ItemOf(PdfCommandIds.MarksPane), fit);
        var bar = new StatusBar
        {
            Leading = { StatusItems.Page, StatusItems.Size, StatusItems.Marks },
            Trailing = { StatusItems.Fit },
            ZoomCommands = [_commandsById[PdfCommandIds.ActualSize], _commandsById[PdfCommandIds.FitWidth], _commandsById[PdfCommandIds.FitPage]],
        };
        page.PageRequested += number =>
        {
            if (ActiveView is { PageCount: > 0 } view)
            {
                GoToPageNumber(view, number);
                LeaveForDocument();
            }
        };
        page.Refused += reason => bar.Message = reason;
        page.RefusalEnded += () => bar.Message = null;
        fit.Click += (_, _) => bar.OpenZoomMenu(fit);
        bar.FocusReleased += LeaveForDocument;
        return bar;

        StatusItem ItemOf(string id)
        {
            var command = _commandsById[id];
            var item = new StatusItem { Command = command, IsVisible = false };
            ToolTip.SetTip(item, command.Name);
            return item;
        }
    }

    /// <summary>The page, its size, the fit mode and the zoom follow the page view of the active tab (and are hidden without one).</summary>
    private void UpdateViewStatus()
    {
        var (page, size, _, fit) = StatusItems;
        if (ActiveView is not { PageCount: > 0 } view)
        {
            _shownPage = null;
            _shownSize = null;
            _shownZoom = null;
            Status.Message = null;
            page.IsVisible = size.IsVisible = fit.IsVisible = false;
            return;
        }

        var current = view.CurrentPage + 1;
        if (_shownPage != (view, current))
        {
            // Another page or document: the refusal of a number that was typed before is over.
            Status.Message = null;
            if (!ReferenceEquals(_shownPage?.View, view))
            {
                _shownSize = null;
            }

            _shownPage = (view, current);
            page.PageCount = view.PageCount;
            page.Page = current;
        }

        page.IsVisible = true;

        // The size of a page that is not read yet is that of the page before it, so the items beside it stay where they are while the document scrolls.
        if (view.CurrentPageSize is { } known && known != _shownSize)
        {
            _shownSize = known;
            size.Text = ViewCommands.PageSizeText(known, precise: false);
        }

        size.IsVisible = _shownSize is not null;
        if (_shownZoom != (view.ZoomMode, view.Zoom))
        {
            _shownZoom = (view.ZoomMode, view.Zoom);
            var zoom = ViewCommands.ZoomText(view.Zoom);
            var mode = view.ZoomMode switch
            {
                ZoomMode.FitWidth => _commandsById[PdfCommandIds.FitWidth].Name,
                ZoomMode.FitPage => _commandsById[PdfCommandIds.FitPage].Name,
                ZoomMode.ActualSize => _commandsById[PdfCommandIds.ActualSize].Name,
                _ => null,
            };
            fit.Text = mode ?? zoom;
            ToolTip.SetTip(fit, mode is null ? PdfStrings.ZoomModeFree : ShellStrings.ZoomLevel);
            Status.ZoomText = zoom;
            Status.Zoom = view.Zoom * 100;
        }

        fit.IsVisible = true;
    }

    // Called when another document becomes active and when the marks pane of a document has brought its list up to date (which is once per turn, however many marks changed).
    private void UpdateMarksItem()
    {
        var item = StatusItems.Marks;
        item.IsVisible = ActiveView is { PageCount: > 0 };
        item.Text = Workspace.Active is { } active && _marks.TryGetValue(active, out var pane) && pane.Model.KnownCount(MarkFilter.All) is { } marks
            ? MarksText(marks)
            : PdfStrings.StatusMarksUnknown;
    }

    private static string MarksText(int marks) => marks == 1 ? PdfStrings.StatusMarksOne : PdfStrings.Fill(PdfStrings.StatusMarks, marks);
}

/// <summary>The items the PDF window puts into its status bar; all of them are hidden without a document.</summary>
/// <param name="Page">The page field with its two buttons.</param>
/// <param name="Size">"210 × 297 mm".</param>
/// <param name="Marks">"4 marks" once they are read, "Marks" before.</param>
/// <param name="Fit">The name of the zoom mode, or the percentage of a free zoom.</param>
internal sealed record StatusItems(StatusPageField Page, StatusItem Size, StatusItem Marks, StatusItem Fit);
