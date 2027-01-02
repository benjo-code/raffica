using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using Raffica.Hosting.Crash;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;

namespace Raffica.Sheets;

/// <summary>
/// Start and the title bar. Start stands in the document slot when the window opens and whenever File or the spine label is chosen; the ribbon, quick access, the side index with its pane and the status bar leave with
/// the document, the chips stay as the way back. Its tile and "+" make a new workbook.
/// </summary>
internal sealed partial class SheetsWindow
{
    private const string StartKeyTip = "S";

    /// <summary>Opens a folder in the file manager, false when it is not there (tests replace it).</summary>
    internal Func<string, Task<bool>> FolderOpener { get; set; } = static folder => Task.Run(() =>
    {
        var exists = Directory.Exists(folder);
        if (exists)
        {
            FolderLauncher.Open(folder);
        }

        return exists;
    });

    /// <summary>Whether Start is on screen.</summary>
    internal bool IsStartShown { get; private set; } = true;

    /// <summary>Shows Start in front of the documents.</summary>
    internal void ShowStart()
    {
        if (IsStartShown || IsClosing)
        {
            return;
        }

        IsStartShown = true;
        Ribbon.EndPeek();
        Tabs.Selected = null;
        ShowParts();
        UpdateTitle();
        FocusStart();
    }

    // When the part that had the focus left the window, Start takes it, so its keys still reach it.
    private void FocusStart() => Dispatcher.Post(
        () =>
        {
            if (IsStartShown && !Host.IsOpen && FocusedElement() is not Control { IsEffectivelyVisible: true })
            {
                Start.FocusFirst();
            }
        },
        DispatcherPriority.Background);

    /// <summary>Leaves Start for the document slot.</summary>
    internal void HideStart()
    {
        if (IsStartShown)
        {
            IsStartShown = false;
            ShowParts();
            ShowCurrentChip();
            UpdateTitle();
            FocusDocument(evenFromAnotherPart: false);
            TellNameLeftForStart();
        }
    }

    // The parts of the frame: Start alone, or the document with the ribbon, the side index and the status bar.
    private void ShowParts()
    {
        var document = !IsStartShown;
        Bar.ShowQuickAccess = document;
        Frame.TabRow = document ? Ribbon.TabRow : null;
        Frame.Band = document ? Ribbon.Band : null;
        Frame.LeftIndex = document ? LeftIndex : null;
        PlaceNavigator();
        Frame.StatusBar = document ? Status : null;
        Frame.Document = document ? DocumentPane : Start;
        DocumentPane.IsOpen = document;
        if (document)
        {
            StartRibbonReleaseTimer();
        }
    }

    // The recent list of Start stays null until the service has loaded, so its table is not made before it is shown with a list.
    private StartView CreateStart()
    {
        var start = new StartView
        {
            OpenCommand = DefinitionOf(SheetsCommandIds.Open),
            Tiles = [new StartTile(SheetsStrings.StartBlankWorkbook, DefinitionOf(SheetsCommandIds.New))],
            SettingsCommand = DefinitionOf(SheetsCommandIds.Settings),
            AboutCommand = DefinitionOf(SheetsCommandIds.About),
        };
        start.OpenRequested += entry => _ = GuardAsync(() => OpenFilesAsync([entry.Path]));
        start.OpenInRequested += folder => _ = GuardAsync(() => OpenFromDialogAsync(folder));
        start.PinRequested += (entry, pinned) => _recent.SetPinned(entry.Path, pinned);
        start.RemoveRequested += entry => _recent.Remove(entry.Path);
        start.OpenFolderRequested += entry => _ = GuardAsync(() => OpenFolderOfAsync(entry));
        _recent.Changed += () => start.Recent = _recent.ForStartView();
        return start;
    }

    // A file whose folder is gone is a file that is gone.
    private async Task OpenFolderOfAsync(RecentFile entry)
    {
        if (!await FolderOpener(entry.Folder) && !IsClosing)
        {
            ReportFailures([new OpenFailure(entry.Path, OpenError.NotFound)]);
        }
    }

    private void AttachTitleBar(ShellSettings settings)
    {
        Bar.Spine.Word = SuiteWord.Sheets;
        Bar.Spine.AppName = SheetsStrings.SpineName;
        Bar.Spine.Click += (_, _) => ShowStart();
        Tabs.NewButtonLabel = SheetsStrings.CmdNew;
        Bar.QuickAccess.Commands = [DefinitionOf(SheetsCommandIds.Save), DefinitionOf(SheetsCommandIds.Undo), DefinitionOf(SheetsCommandIds.Redo)];
        Tabs.NewRequested += () => RunCommand(SheetsCommandIds.New);

        Ribbon.FileTabName = ShellStrings.RibbonFile;
        Ribbon.FileRequested += ShowStart;
        Ribbon.IsTabsOnly = settings.TabsOnly;
        Ribbon.TabsOnlyChanged += _settings.SaveTabsOnly;
    }

    /// <summary>The key tip of a button of quick access: 1, 2 and 3.</summary>
    private static string QuickAccessKeyTip(int index) => (index + 1).ToString(CultureInfo.InvariantCulture);

    private void RunQuickAccess(int index)
    {
        if (Bar.ShowQuickAccess)
        {
            RunCommand(Bar.QuickAccess.Commands[index].Id);
        }
    }
}
