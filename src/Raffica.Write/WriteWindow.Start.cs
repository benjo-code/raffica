using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Hosting.Crash;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write.Commands;
using Raffica.Write.Documents;

namespace Raffica.Write;

/// <summary>
/// The parts of the title bar and the File tab (milestone 1.3.2) and Start while documents are open (call 2): the File tab and the spine label show today's start view in the document
/// slot; the tab row, the band, the panes, the notification row and the status bar leave as when no document is open, quick access hides, and the chips stay with none current as the way
/// back. Esc, a click on any chip, Ctrl+Tab and a document that arrives (an open from Start, a drop, a recent entry, a hand-over, "+") return. The workspace keeps its active document
/// behind Start; a command that acts on it (a key, the macOS menu, the command search) leaves Start first (<see cref="LeaveStartFor"/>). Nothing of it exists before the first use: Start is the view the window has anyway.
/// </summary>
internal sealed partial class WriteWindow
{
    private const string StartKeyTip = "S";

    private bool _startShown;

    // The window sets the current chip itself (it follows the workspace); a change it makes is no choice of the user.
    private bool _settingChip;

    /// <summary>
    /// Opens a folder in the file manager; true when it was handed over, false when the folder is not there (tests replace it). Null: the system file manager, started on a pool thread after
    /// the check that the folder exists, so the UI thread does no disk work.
    /// </summary>
    internal Func<string, Task<bool>>? FolderOpener { get; set; }

    /// <summary>The title bar of the frame: the spine label, quick access, the chips and the command search.</summary>
    internal TitleBar Bar { get; }

    /// <summary>Whether Start shows while documents are open (File or the spine label); with no document the window shows Start anyway and this is false.</summary>
    internal bool IsStartShown => _startShown;

    // Whether the document slot shows a document (and with it the ribbon, the panes, the notification row and the status bar).
    private bool DocumentsShown => Tabs.Items.Count > 0 && !_startShown;

    /// <summary>Shows Start in front of the open documents; does nothing with no document, while Start shows already or while the window closes.</summary>
    internal void ShowStart()
    {
        if (_startShown || Workspace.Tabs.Count == 0 || IsClosing)
        {
            return;
        }

        _startShown = true;
        Ribbon.EndPeek();
        SetCurrentChip(null);
        Refresh();
        UpdateViewStatus();

        // The part that had the focus (the page, the File tab, a pane) left the window: the first tile takes it, so Esc and the keys of Start still reach it.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_startShown && FocusedElement() is not Control { IsEffectivelyVisible: true })
                {
                    Start.FocusFirst();
                }
            },
            DispatcherPriority.Background);
    }

    /// <summary>Leaves Start for <paramref name="select"/> (null: the active document of the workspace); does nothing while Start does not show, except selecting the document.</summary>
    internal void HideStart(WriteTab? select = null)
    {
        if (!_startShown)
        {
            if (select is not null)
            {
                Workspace.Select(select);
            }

            return;
        }

        _startShown = false;
        if (select is not null)
        {
            // Start is gone already, so the change of the active document is shown as usual (OnWorkspaceActiveChanged).
            Workspace.Select(select);
        }

        SetCurrentChip(Workspace.Active?.Tab);
        Refresh();
        ShowActiveDocument();
        UpdateViewStatus();
        FocusActiveView();
        StatesChanged?.Invoke();
    }

    /// <summary>
    /// Leaves Start before a command chosen while it may show runs (a key, the macOS menu, the command search): a command that acts on the active document makes Start give way,
    /// so what it changes is what shows; <see cref="KeepsStart"/> names the others. Does nothing while Start does not show.
    /// </summary>
    private void LeaveStartFor(string id)
    {
        if (_startShown && !KeepsStart(id))
        {
            HideStart();
        }
    }

    // The one rule of the commands that keep Start: they act on the window and not on the document behind Start (a new document, open a file, the settings, the command
    // search, About, the default app, the update check). Close tab keeps it while a chip has the keyboard focus: it closes that chip's document, as the chip's close button
    // does. Every other command reads the active document (a save, print, export, find, zoom, a view, a pane, an edit, the next or the previous document), so Start gives way to it.
    private bool KeepsStart(string id) =>
        id is WriteCommandIds.New or WriteCommandIds.Open or WriteCommandIds.Settings or WriteCommandIds.Search or WriteCommandIds.About or WriteCommandIds.MakeDefaultApp
            or WriteCommandIds.Update
        || (id == WriteCommandIds.CloseTab && FocusedElement() is DocumentTabItem);

    // The parts of the title bar and the tab row: the spine label (Start), quick access (Save, Undo and Redo of Home), "+" (a blank document), the moves of the chips, File and "tabs only".
    private void AttachTitleBar(ShellSettings settings)
    {
        Bar.Spine.Word = SuiteWord.Write;
        Bar.Spine.AppName = WriteStrings.SpineName;
        Bar.Spine.Click += (_, _) => ShowStart();
        Bar.QuickAccess.Commands = WriteRibbon.QuickAccess(Ribbon.Definition!);

        // "+" makes a blank document, as Ctrl+N (call 4); its name stays the shell's "New document".
        Tabs.NewRequested += () => _ = GuardAsync(() => NewDocumentAsync());
        Tabs.MoveRequested += (chip, index) =>
        {
            if (FindDocument(chip) is { } document)
            {
                Workspace.Move(document, index);
            }
        };
        Workspace.Selected += document =>
        {
            // A document chosen while Start shows (a file that is open already, opened again) returns to it.
            if (_startShown)
            {
                HideStart(document);
            }
        };

        Ribbon.FileTabName = ShellStrings.RibbonFile;
        Ribbon.FileRequested += ShowStart;
        Ribbon.IsTabsOnly = settings.TabsOnly;
        Ribbon.TabsOnlyChanged += on => Settings.SaveTabsOnly(on);

        if (HasKeyTips)
        {
            // S is Start on the File tab, 1, 2 and 3 are the quick-access buttons (call 3); none is a tab letter.
            FieldCodeBadge.SetCode(Ribbon.FileTab!, StartKeyTip);
            var buttons = Bar.QuickAccess.Children.OfType<Button>().ToList();
            for (var i = 0; i < buttons.Count; i++)
            {
                FieldCodeBadge.SetCode(buttons[i], QuickAccessKeyTip(i));
            }
        }
    }

    // The field code of a quick-access button: 1, 2, 3 from the left.
    private static string QuickAccessKeyTip(int index) => (index + 1).ToString(CultureInfo.InvariantCulture);

    // A quick-access button's field code runs its command as a click does (a disabled command does nothing).
    private void RunQuickAccess(int index)
    {
        if (index < Bar.QuickAccess.Commands.Count && Bar.QuickAccess.Commands[index] is { IsEnabled: true } command)
        {
            command.Run?.Invoke();
        }
    }

    // The keys of Start: Esc returns to the active document (a text box, the command search, keeps its Esc), Ctrl+Tab and Ctrl+Shift+Tab choose the next or the previous one and return.
    private bool HandleStartKey(KeyEventArgs e)
    {
        if (!_startShown)
        {
            return false;
        }

        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && FocusedElement() is not TextBox)
        {
            HideStart();
            return true;
        }

        if (e.Key == Key.Tab && (e.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.Control)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                Workspace.SelectPrevious();
            }
            else
            {
                Workspace.SelectNext();
            }

            HideStart();
            return true;
        }

        return false;
    }

    // What Start asks of the app (the commands it runs itself): a file of the list, the picker in a folder, a pin, a removal and "Open folder".
    private void AttachStartEvents()
    {
        Start.OpenRequested += entry => _ = GuardAsync(() => OpenRecentAsync(entry));
        Start.OpenInRequested += folder =>
        {
            // A click on a location can answer after the window began to close: no picker then.
            if (!IsClosing)
            {
                _ = GuardAsync(() => OpenFromDialogAsync(folder));
            }
        };
        Start.PinRequested += (entry, pinned) => _recent.SetPinned(entry.Path, pinned);
        Start.RemoveRequested += entry => _recent.Remove(entry.Path);
        Start.OpenFolderRequested += entry => _ = GuardAsync(() => OpenFolderOfAsync(entry));
    }

    // "Open folder" of a row. A folder that is gone is answered like a file that is gone (call 7): the open error card names the file and the entry leaves the list.
    private async Task OpenFolderOfAsync(RecentFile entry)
    {
        var opened = await (FolderOpener ?? OpenFolderWithTheSystemAsync)(entry.Folder);
        if (!opened && !IsClosing)
        {
            Flow.Report([new OpenFailure(entry.Path, OpenError.NotFound)]);
            _recent.Remove(entry.Path);
        }
    }

    private static Task<bool> OpenFolderWithTheSystemAsync(string folder) =>
        Task.Run(() =>
        {
            if (!Directory.Exists(folder))
            {
                return false;
            }

            FolderLauncher.Open(folder);
            return true;
        });

    // The current chip follows the workspace; the change is the window's, so OnTabSelected ignores it.
    private void SetCurrentChip(DocumentTab? tab)
    {
        _settingChip = true;
        try
        {
            Tabs.Selected = tab;
        }
        finally
        {
            _settingChip = false;
        }
    }
}
