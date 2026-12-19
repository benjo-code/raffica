using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Core.Pdf;
using Raffica.Hosting.Crash;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Documents;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;

namespace Raffica.Pdf;

/// <summary>
/// The parts of the title bar and the File tab (milestone 1.3.2) and Start while documents are open (call 2), as in Write: the File tab and the spine label show today's start view in the
/// document slot; the tab row, the band, the panes, the notification row (the find bar) and the status bar leave as when no document is open, quick access hides, and the chips stay with
/// none current as the way back. Esc, a click on any chip, Ctrl+Tab and a document that arrives (an open from Start, a drop, a recent entry, a hand-over, "+") return. The workspace keeps
/// its active document behind Start, and a mode of a document (a page plan, a redaction plan, an annotate tool, a text edit, a text recognition) waits there: Start applies, discards and
/// ends none of them. It does move the focus, which commits or parks an open draft (a text box, a field, a text edit) as a switch to another document does. A command that acts on the
/// document (a key, the macOS menu, the command search) leaves Start first (<see cref="RunOverStart"/>).
/// Nothing of it exists before the first use: Start is the view the window has anyway.
/// </summary>
internal sealed partial class PdfWindow
{
    private const string StartKeyTip = "S";

    private bool _startShown;

    // The window sets the current chip itself (it follows the workspace); a change it makes is no choice of the user.
    private bool _settingChip;

    // The find bar was open when Start came: it comes back with the document.
    private bool _searchBehindStart;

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

        // The part that had the focus (the page, the File tab, a pane) left the window: Open takes it, so Esc and the keys of Start still reach it.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_startShown && FocusManager?.GetFocusedElement() is not Control { IsEffectivelyVisible: true })
                {
                    Start.FocusFirst();
                }
            },
            DispatcherPriority.Background);
    }

    /// <summary>Leaves Start for <paramref name="select"/> (null: the active document of the workspace); does nothing while Start does not show, except selecting the document.</summary>
    internal void HideStart(PdfTab? select = null)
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

        // The page view of the active document goes back into the slot with its panes, and takes the focus.
        ShowActiveView();
    }

    /// <summary>What a choice in the command search does: <see cref="RunOverStart"/>.</summary>
    internal void ChooseFromSearch(CommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        RunOverStart(command);
    }

    /// <summary>
    /// Runs a command chosen while Start may show, from the command search, a shortcut or the macOS menu: a command that acts on the active document
    /// leaves Start first, so what it changes is what shows (<see cref="KeepsStart"/> names the others). The caller has checked that the command is enabled.
    /// </summary>
    internal void RunOverStart(CommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var startShowed = _startShown;
        if (!KeepsStart(command.Id))
        {
            HideStart();
        }

        // The pane of the command came back with the document: the choice asked for it, so the switch is not turned off.
        if (startShowed && PaneOf(command.Id) is { } pane && command.IsChecked)
        {
            EnterPane(pane);
            return;
        }

        command.Run?.Invoke();
    }

    // The one rule of the commands that keep Start: they act on the window and not on the document behind Start (open a file, the settings, the help card,
    // About, the default app, the update check). Close tab keeps it while a chip has the keyboard focus: it closes that chip's document, as the chip's close
    // button does. Every other command reads the active document (undo, a mark, a mode, a save, print, copy, zoom, a pane, the next or the previous
    // document), so Start gives way to it.
    private bool KeepsStart(string id) =>
        id is PdfCommandIds.Open or PdfCommandIds.Settings or PdfCommandIds.Help or PdfCommandIds.About or PdfCommandIds.MakeDefaultApp or PdfCommandIds.Update
        || (id == PdfCommandIds.CloseTab && FocusManager?.GetFocusedElement() is DocumentTabItem);

    // The parts of the title bar and the tab row: the spine label (Start), quick access (Save, Undo and Redo of Home), "+" (a file, as before), the moves of the chips, File and "tabs only".
    private void AttachTitleBar(ShellSettings settings)
    {
        Bar.Spine.Word = SuiteWord.Pdf;
        Bar.Spine.AppName = PdfStrings.SpineName;
        Bar.Spine.Click += (_, _) => ShowStart();
        Bar.QuickAccess.Commands = PdfRibbon.QuickAccess(Ribbon.Definition!);

        // The PDF app has no new document: "+" opens a file and keeps its name "Open file" (call 4).
        Tabs.NewButtonLabel = PdfStrings.OpenFileButton;
        Tabs.NewRequested += () => _ = GuardAsync(() => OpenFromDialogAsync());
        Tabs.MoveRequested += (chip, index) =>
        {
            if (FindDocument(chip) is { } document)
            {
                Workspace.Move(document, index);
            }
        };
        Workspace.Selected += document =>
        {
            // A document chosen while Start shows (a file that is open already, opened again; the palette; a close question) returns to it.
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
            // S is Start on the File tab, 1, 2 and 3 are the quick-access buttons (call 3); none is a tab letter (H, A, F, P, R, E, V).
            FieldCodeBadge.SetCode(Ribbon.FileTab!, StartKeyTip);
            var buttons = Bar.QuickAccess.Children.OfType<Button>().ToList();
            for (var i = 0; i < buttons.Count; i++)
            {
                FieldCodeBadge.SetCode(buttons[i], QuickAccessKeyTip(i));
            }
        }
    }

    // The targets of the title bar for the field codes: S for Start and 1, 2, 3 for quick access.
    private FieldCodeTarget[] TitleBarKeyTips() =>
    [
        new(StartKeyTip, ShowStart),
        new(QuickAccessKeyTip(0), () => RunQuickAccess(0)),
        new(QuickAccessKeyTip(1), () => RunQuickAccess(1)),
        new(QuickAccessKeyTip(2), () => RunQuickAccess(2)),
    ];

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

    // The keys of Start: Esc returns to the active document (a text box, the command search, keeps its Esc; so do the key tips), Ctrl+Tab and Ctrl+Shift+Tab choose the next or the previous
    // one and return. They come before the keys of the modes: an annotate tool waits behind Start, so Esc there does not end it.
    private bool HandleStartKey(KeyEventArgs e)
    {
        if (!_startShown)
        {
            return false;
        }

        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && !Ribbon.ShowFieldCodes && FocusManager?.GetFocusedElement() is not TextBox)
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
            ShowOpenError(entry.Path, PdfOpenError.FileNotFound);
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

    // The find bar that left with Start comes back with the document, over the search of the active one (once its view exists).
    private void RestoreSearchBar()
    {
        if (!_searchBehindStart || !DocumentsShown || _searchBar is null || ActiveSearch is not { } search)
        {
            return;
        }

        _searchBehindStart = false;
        _searchBar.Session = search;
        Frame.Notification = _searchBar;
    }
}
