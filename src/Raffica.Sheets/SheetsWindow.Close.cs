using Avalonia.Controls;
using Raffica.Hosting.Cards;
using Raffica.Hosting.Saving;
using Raffica.Sheets.Documents;

namespace Raffica.Sheets;

/// <summary>The way out of a file, the window and the app. Changes that are in no file are asked about once, and entries that are on their way are waited for.</summary>
internal sealed partial class SheetsWindow
{
    private readonly CloseGuard<SheetsTab> _closeGuard;

    // The files that are being closed on their own, and the state of those that the window may drop: a change after the answer is asked about.
    private readonly Dictionary<SheetsTab, Task> _closingTabs = [];
    private readonly Dictionary<SheetsTab, long> _discarded = [];

    // Whether the questions of a close of the window are under way, and whether the app is to end with it.
    private bool _isAskingToClose;
    private bool _isQuitWanted;

    /// <summary>Whether something of the file would be lost, or is still being written. Nobody is there to answer in a measurement.</summary>
    private bool NeedsWord(SheetsTab tab) =>
        !tab.IsClosed && !_options.IsMeasuring && (tab.IsDirty || tab.IsSaving || tab.EntriesIfMade?.HasAny == true);

    // A file without changes goes at once. While the window asks about its files, none goes on its own.
    private void CloseTab(SheetsTab tab)
    {
        if (_isAskingToClose || _closingTabs.ContainsKey(tab))
        {
            return;
        }

        LeaveRename(tab);
        if (!NeedsWord(tab))
        {
            CloseForGood(tab);
            return;
        }

        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _closingTabs.Add(tab, over.Task);
        _ = GuardAsync(async () =>
        {
            try
            {
                if (await MayCloseAsync(tab))
                {
                    CloseForGood(tab);
                }
            }
            finally
            {
                _closingTabs.Remove(tab);
                over.SetResult();
                _handover.Drain();
            }
        });
    }

    // Nothing of it is wanted any more, so its copy goes with it.
    private void CloseForGood(SheetsTab tab)
    {
        Workspace.Close(tab);
        ReleaseRecovery(tab);
    }

    // Again as long as something was entered during a save or a question: what the answer was about is not all there is.
    private async Task<bool> MayCloseAsync(SheetsTab tab)
    {
        do
        {
            if (!await EndEntriesAsync(tab))
            {
                return false;
            }

            if (!tab.IsClosed && !await _closeGuard.CanCloseAsync(tab))
            {
                return false;
            }
        }
        while (!tab.IsClosed && tab.EntriesIfMade?.HasAny == true);
        return true;
    }

    private Task<CloseChoice> AskCloseAsync(SheetsTab tab)
    {
        ShowTab(tab);
        return Dialogs.ShowAsync<CloseChoice>(done => UnsavedChangesCard.Create(ShownName(tab), done));
    }

    // The window closes when there is nothing to ask. Otherwise it stays, asks, and closes itself behind the last answer. A quit that comes during the questions is the same wish.
    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (Workspace.Active is { } active)
        {
            LeaveRename(active);
        }

        _isQuitWanted |= e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_isAskingToClose && _closingTabs.Count == 0 && !Workspace.Tabs.Any(IsToBeAsked))
        {
            QuitRequested = _isQuitWanted;
            IsClosing = true;
            return;
        }

        e.Cancel = true;
        if (!_isAskingToClose)
        {
            _isAskingToClose = true;
            _ = GuardAsync(AskAndCloseAsync);
        }
    }

    private bool IsToBeAsked(SheetsTab tab) =>
        NeedsWord(tab) && (tab.IsSaving || tab.EntriesIfMade?.HasAny == true || !_discarded.TryGetValue(tab, out var state) || state != StateOf(tab));

    private static long StateOf(IClosableDocument tab) => tab.Revision;

    private async Task AskAndCloseAsync()
    {
        var mayClose = false;
        try
        {
            mayClose = await MayCloseAllAsync();
        }
        finally
        {
            _isAskingToClose = false;
            if (!mayClose)
            {
                _isQuitWanted = false;
                _discarded.Clear();
                _handover.Drain();
            }
        }

        if (mayClose)
        {
            // Posted: without a question all of this ran inside the event of the close. That one asks again about whatever has changed since.
            Dispatcher.Post(Close);
        }
    }

    private async Task<bool> MayCloseAllAsync()
    {
        // The question about a file that is closed on its own comes first. If it stays, the window stays with it.
        foreach (var (tab, over) in _closingTabs.ToList())
        {
            await over;
            if (!tab.IsClosed)
            {
                return false;
            }
        }

        foreach (var tab in Workspace.Tabs.ToList())
        {
            if (!IsToBeAsked(tab))
            {
                continue;
            }

            if (!await MayCloseAsync(tab))
            {
                return false;
            }

            _discarded[tab] = StateOf(tab);
        }

        return true;
    }
}
