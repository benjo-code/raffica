using Avalonia.Threading;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Panes;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>
/// The ways from sheet to sheet: the tabs under the cells, the keys, and the navigator at the left window edge. The tab of the side index, the close button of the pane and the button of the
/// ribbon run the same command.
/// </summary>
internal sealed partial class SheetsWindow
{
    // What the user wants and the settings remember. The pane is open only while a workbook is on screen.
    private bool _isNavigatorWanted;

    // The sheet the navigator knows to be on screen, null while the pane is not open.
    private (SheetsTab Tab, SheetId Sheet)? _marked;

    // A row of the navigator is on its way to its place, and stays marked there.
    private bool _isFollowing;

    /// <summary>The index at the left window edge: the navigator.</summary>
    internal SideIndex LeftIndex { get; }

    /// <summary>The slot of the navigator. It is in no frame and empty before it is opened for the first time.</summary>
    internal Pane NavigatorHost { get; }

    internal NavigatorPane? Navigator { get; private set; }

    private (SideIndex Index, Pane Host) CreateLeftSide()
    {
        var command = DefinitionOf(SheetsCommandIds.Navigator);
        return (
            new SideIndex { Side = PaneSide.Left, Tabs = [new SideTabDefinition(SheetsStrings.CmdNavigator, command.IconKey, command)] },
            new Pane { Title = SheetsStrings.CmdNavigator, Width = PaneMetrics.LeftWidth, IsOpen = false, CloseCommand = command });
    }

    // ---- the navigator ----

    private void ToggleNavigator()
    {
        _isNavigatorWanted = !_isNavigatorWanted;
        _settings.SaveNavigator(_isNavigatorWanted);
        PlaceNavigator();
        RefreshCommandStates();
        if (NavigatorHost.IsOpen)
        {
            FocusNavigator();
        }
        else
        {
            FocusDocument(evenFromAnotherPart: true);
        }
    }

    // Asked at every step of the read, so the rows are asked for only while somebody sees them.
    private void PlaceNavigator()
    {
        var tab = _isNavigatorWanted && !IsStartShown ? Workspace.Active : null;
        NavigatorHost.IsOpen = tab is not null;
        if (tab is not null)
        {
            if (Navigator is null)
            {
                Navigator = new NavigatorPane();
                Navigator.Chosen += Follow;
                NavigatorHost.Content = Navigator;
            }

            Navigator.Show(tab.Outline, tab.IsReading);
            if (_marked != (tab, tab.ActiveSheet) && !_isFollowing)
            {
                Navigator.MarkSheet(tab.ActiveSheet);
            }
        }

        _marked = tab is null ? null : (tab, tab.ActiveSheet);
        if (Workspace.Active is null)
        {
            Navigator?.Clear();
        }

        Frame.LeftPane = Navigator is null || IsStartShown ? null : NavigatorHost;
    }

    // It is laid out only after this turn, and nothing in it can take the keyboard before.
    private void FocusNavigator()
    {
        var input = _paneFocus.LastInput;
        Dispatcher.Post(
            () =>
            {
                if (NavigatorHost.IsOpen && !Host.IsOpen)
                {
                    _paneFocus.Follow(NavigatorHost);
                    Navigator?.FocusRows(input);
                }
            },
            DispatcherPriority.Background);
    }

    private void Follow(NavigatorRow row)
    {
        // Out first, so that the same words again are read out again.
        Status.Message = null;
        if (Workspace.Active is not { } tab)
        {
            return;
        }

        if (row.Target is not { } target)
        {
            Status.Message = row.Reason;
            return;
        }

        _isFollowing = true;
        try
        {
            if (row.Group is NavigatorGroup.Sheets or NavigatorGroup.Drawings)
            {
                ShowSheet(tab, target.Sheet);
            }
            else
            {
                tab.GoTo(target.Sheet, target.Range);
            }
        }
        finally
        {
            _isFollowing = false;
        }

        FocusDocument(evenFromAnotherPart: true);
    }

    // ---- the tabs and the keys ----

    private void AttachSheetTabs(SheetsTab tab)
    {
        var strip = new SheetTabStrip();
        tab.View.SheetTabs = strip;
        strip.SheetChosen += sheet =>
        {
            ShowSheet(tab, sheet);
            FocusDocument(evenFromAnotherPart: true);
        };
        tab.Changed += Show;
        Show();

        // Another session after a text file was read again.
        void Show() => strip.Show(tab.Outline.Sheets, tab.ActiveSheet);
    }

    private static void ShowSheet(SheetsTab tab, SheetId sheet)
    {
        if (sheet != tab.ActiveSheet)
        {
            tab.VisitSheet(sheet);
        }
    }

    private void StepSheet(int step)
    {
        if (Workspace.Active is { } tab && tab.Outline.NeighborOf(tab.ActiveSheet, step) is var sheet && sheet != SheetId.None)
        {
            ShowSheet(tab, sheet);
        }
    }

    // ---- changes of the sheets ----

    private void ChangeActiveSheet(string id)
    {
        if (Workspace.Active is { } tab)
        {
            ChangeSheet(tab, id, tab.ActiveSheet);
        }
    }

    /// <summary>Does what a command does with a sheet of the file on screen. The keyboard is in the cells afterwards, or in the tab that gets another name.</summary>
    private void ChangeSheet(SheetsTab tab, string id, SheetId sheet)
    {
        if (id == SheetsCommandIds.RenameSheet)
        {
            _ = GuardAsync(() => BeginRenameAsync(tab, sheet));
        }
        else if (SheetCommands.Of(tab, id, sheet) is { } command)
        {
            FocusDocument(evenFromAnotherPart: true);
            _ = tab.Entries.ChangeSheetsAsync(command);
        }
    }

    // An entry that is open ends first, as before every other change of the sheets, and one that was refused needs the keyboard itself.
    private async Task BeginRenameAsync(SheetsTab tab, SheetId sheet)
    {
        if (await EndEntriesAsync(tab) && !IsClosing && !IsStartShown && !Host.IsOpen && ReferenceEquals(Workspace.Active, tab))
        {
            (tab.View.SheetTabs as SheetTabStrip)?.BeginRename(sheet);
        }
    }

    private static string? ReasonOfStep(SheetsTab tab, string id)
    {
        var isBack = id == SheetsCommandIds.PreviousSheet;
        return tab.Outline.NeighborOf(tab.ActiveSheet, isBack ? -1 : 1) != SheetId.None ? null
            : tab.ActiveSheet == SheetId.None ? SheetsStrings.NoSheetOfCells
            : isBack ? SheetsStrings.ReasonFirstSheet
            : SheetsStrings.ReasonLastSheet;
    }
}
