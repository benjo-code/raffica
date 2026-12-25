using Raffica.Sheets.Commands;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>The side index at the left window edge. Its tab runs the same command as the button of the ribbon.</summary>
internal sealed partial class SheetsWindow
{
    /// <summary>The index at the left window edge: the navigator.</summary>
    internal SideIndex LeftIndex { get; }

    private SideIndex CreateLeftIndex()
    {
        var navigator = DefinitionOf(SheetsCommandIds.Navigator);
        return new SideIndex { Side = PaneSide.Left, Tabs = [new SideTabDefinition(SheetsStrings.CmdNavigator, navigator.IconKey, navigator)] };
    }
}
