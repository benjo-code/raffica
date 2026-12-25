using Raffica.Sheets.Commands;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>The status bar: the zoom at its right end.</summary>
internal sealed partial class SheetsWindow
{
    private StatusBar CreateStatusBar()
    {
        var bar = new StatusBar { Zoom = 100, ZoomText = "100%", ZoomCommands = [DefinitionOf(SheetsCommandIds.ZoomReset)] };

        // The pointer is done with the bar: the keyboard goes back to the document.
        bar.FocusReleased += () =>
        {
            _paneFocus.Follow(DocumentPane);
            DocumentPane.FocusFirst(_paneFocus.LastInput);
        };
        return bar;
    }
}
