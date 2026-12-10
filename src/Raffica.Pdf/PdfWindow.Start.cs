using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Pdf.Documents;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;

namespace Raffica.Pdf;

/// <summary>
/// The parts of the title bar and the File tab (milestone 1.3.2) and Start while documents are open (call 2), as in Write: the File tab and the spine label show today's start view in the
/// document slot; the tab row, the band, the panes, the notification row (the find bar) and the status bar leave as when no document is open, quick access hides, and the chips stay with
/// none current as the way back. Esc, a click on any chip, Ctrl+Tab and a document that arrives (an open from Start, a drop, a recent entry, a hand-over, "+") return. The workspace keeps
/// its active document behind Start, and a mode of a document (a page plan, a redaction plan, an annotate tool, a text edit, a text recognition) waits there unchanged: Start ends nothing.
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

        // The part that had the focus (the page, the File tab, a pane) left the window: the first tile takes it, so Esc and the keys of Start still reach it.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_startShown && FocusManager?.GetFocusedElement() is not Control { IsEffectivelyVisible: true })
                {
                    Start.FocusFirstTile();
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

    /// <summary>What a choice in the command search does: the command runs on the active document, so Start gives way to it first (as in Write).</summary>
    internal void ChooseFromSearch(CommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        HideStart();
        command.Run?.Invoke();
    }

    // The parts of the title bar and the tab row: the spine label (Start), quick access (Save, Undo and Redo of Home), "+" (a file, as before), the moves of the chips, File and "tabs only".
    private void AttachTitleBar(ShellSettings settings)
    {
        Bar.Spine.Word = SuiteWord.Pdf;
        Bar.Spine.AppName = PdfStrings.SpineName;
        Bar.Spine.Click += (_, _) => ShowStart();
        Bar.QuickAccess.Commands = PdfRibbon.QuickAccess(Ribbon.Definition!);

        // The PDF app has no new document: "+" opens a file and keeps its name "Open file" (call 4).
        Tabs.NewButtonLabel = PdfStrings.OpenFileButton;
        Tabs.NewRequested += () => _ = GuardAsync(OpenFromDialogAsync);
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
