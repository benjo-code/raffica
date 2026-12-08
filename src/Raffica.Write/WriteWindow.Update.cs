using Avalonia.Threading;
using Raffica.Core.Distribution;
using Raffica.Core.Text;
using Raffica.Core.Updates;
using Raffica.Distribution.Platform.Windows;
using Raffica.Distribution.Updating;
using Raffica.Hosting;
using Raffica.Shell.Frame;
using Raffica.Write.Documents;

namespace Raffica.Write;

/// <summary>
/// The update check and installation (M4.9). Nothing of it exists before it is used: the flow (and with it the source, whose HTTP client is made only by the first request)
/// is made by the first check after the first sharp page, only while the setting allows it and only where the app gave the window a factory, or by the command "Check for updates".
/// An update ends the process, so it never loses work: it refuses while a save, a print, an export or the recovery offer runs, asks about every unsaved document before the
/// installer starts (nothing is written before the last answer), and releases the recovery copies only once the installer took over. Raffica Write has one window per process
/// (the macOS host makes a window only when none exists), so the documents of this window are all the documents of the process.
/// </summary>
internal sealed partial class WriteWindow : IUpdateHost
{
    // How long the end of the app waits for a recovery copy that is being written.
    private static readonly TimeSpan RecoveryIdleTimeout = TimeSpan.FromSeconds(5);

    private UpdateFlow? _updateFlow;
    private CancellationTokenSource? _updateCancel;
    private bool _updateCheckStarted;
    private UpdateWindowFlow? _updateCards;
    private UpdateButton? _updateButton;

    // The documents as the user answered for them before an install, with their revision: only these may lose their recovery copy when the app ends.
    private Dictionary<WriteTab, int>? _answeredForUpdate;

    /// <summary>
    /// What makes the update flow (it gets "is the background check switched on"). The app sets it (<see cref="UpdateServices.Create"/>, not in a measurement run);
    /// while it is null the window checks nothing and the command does nothing, so a test window never touches the network. Called on first use only.
    /// </summary>
    internal Func<Func<bool>, UpdateFlow>? UpdateFlows { get; set; }

    /// <summary>The title bar button of an offer, made together with the flow (null before the first check or command).</summary>
    internal UpdateButton? UpdateButton => _updateButton;

    /// <summary>Whether the flow exists (for tests).</summary>
    internal bool UpdateFlowCreated => _updateFlow is not null;

    /// <summary>Where the update is; nothing newer is known while the flow does not exist.</summary>
    internal UpdateState UpdateState => _updateFlow?.State ?? UpdateState.None;

    /// <summary>
    /// How the processes of a name are read for the question "does Raffica PDF run from this program's folder" (asked for the Windows installer form only).
    /// Tests replace it; null reads the processes of the system.
    /// </summary>
    internal Func<string, IReadOnlyList<ProcessFacts>>? UpdateProcesses { get; set; }

    private UpdateFlow? UpdateFlow
    {
        get
        {
            if (_updateFlow is null && UpdateFlows is { } make)
            {
                _updateFlow = make(() => Settings.App.UpdateCheck);

                // The helper window of the installer opens where this window is (a maximized or minimized window is no place for a small one: it centres itself).
                _updateFlow.ProgressWindowBounds = () => WindowState == Avalonia.Controls.WindowState.Normal ? (Position.X, Position.Y, ClientSize.Width, ClientSize.Height) : null;

                // The title bar button follows the flow; it is made now because the flow is, never at startup.
                _updateButton = new UpdateButton(SuiteApp.Write, OpenUpdateOffer);
                _updateButton.Apply(_updateFlow.State);
                _updateFlow.Changed += _updateButton.Apply;
                if (Frame.TitleBar is TitleBar bar)
                {
                    bar.Trailing = _updateButton;
                }
            }

            return _updateFlow;
        }
    }

    private CancellationToken UpdateToken => (_updateCancel ??= new CancellationTokenSource()).Token;

    // A check or download is cancelled and a staged update nobody installed is deleted when the window closes.
    private void EndUpdates()
    {
        _updateCancel?.Cancel();
        _updateFlow?.Dispose();
    }

    /// <summary>
    /// After the first sharp page: checks once per window when the setting asks (at most one real check in 24 hours; the checker decides). Nothing is made in a measurement
    /// run, while the setting is off or without a factory. The check fails silently.
    /// </summary>
    internal async Task CheckForUpdateAtStartAsync()
    {
        if (_updateCheckStarted || IsClosing || UpdateServices.MeasurementKeepsUpdatesOff(_options.IsMeasuring) || UpdateFlows is null || !Settings.App.UpdateCheck)
        {
            return;
        }

        _updateCheckStarted = true;

        // Behind the work of the page that was just drawn: the first sharp page is never delayed by the check.
        await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Background);
        if (!IsClosing && UpdateFlow is { } flow)
        {
            await flow.CheckOnStartAsync(UpdateToken);
        }
    }

    /// <summary>
    /// The command "Check for updates": with an offer already known it shows the offer, otherwise it checks now (also with the background check switched off, the user
    /// asked) and says what it found.
    /// </summary>
    internal void CheckForUpdates()
    {
        if (UpdateServices.MeasurementKeepsUpdatesOff(_options.IsMeasuring) || UpdateFlows is null || _updateCards is { IsBusy: true })
        {
            return;
        }

        _ = GuardAsync(CheckForUpdatesAsync);
    }

    // A click on the title bar button: the card of the offer that is known.
    private void OpenUpdateOffer()
    {
        if (_updateFlow is { State.Stage: UpdateStage.Available or UpdateStage.Ready })
        {
            CheckForUpdates();
        }
    }

    internal async Task CheckForUpdatesAsync()
    {
        if (UpdateFlow is not { } flow)
        {
            return;
        }

        _updateCards ??= new UpdateWindowFlow(this, flow, UpdateDirectory(), SiblingApp.CheckFor(SuiteApp.Write, Environment.ProcessPath, UpdateProcesses));
        await _updateCards.CheckAndOfferAsync(UpdateToken);
    }

    SuiteApp IUpdateHost.App => SuiteApp.Write;

    DialogQueue IUpdateHost.Cards => Dialogs;

    // A save (also one that waits at its picker), a print or export, or the recovery offer that is still unanswered or restoring.
    bool IUpdateHost.FileJobRunning() => _saves.IsAnyRunning || PrintJobRunning || RecoveryOfferTask is { IsCompleted: false };

    async Task<bool> IUpdateHost.AskAllDocumentsAsync(Action afterLastAnswer)
    {
        ArgumentNullException.ThrowIfNull(afterLastAnswer);
        if (_closeConfirmed || IsCloseRunning || _closingTabs.Count > 0)
        {
            return false;
        }

        // Counts as a close that runs: a window close or quit does not stack a second set of questions, and files handed over wait.
        _closeRuns++;

        // Each question and save brings its document to the front; the one the user was viewing comes back afterwards.
        var viewed = Workspace.Active;
        try
        {
            var tabs = Workspace.Tabs.ToList();

            // Text of an input method that is still composing is in no document yet: it is ended first, so what a platform commits then is asked about.
            foreach (var tab in tabs)
            {
                EndComposition(tab);
            }

            if (!await _closeGuard.AskForUpdateAsync(tabs) || _closeConfirmed || Workspace.Tabs.Any(tab => !tabs.Contains(tab) && tab.IsDirty))
            {
                return false;
            }

            // Before the session is written: it names the viewed document, which also stays in front while the update installs (and after it failed).
            Reselect(viewed);
            afterLastAnswer();
            _answeredForUpdate = Workspace.Tabs.ToDictionary(tab => tab, tab => tab.Docx.Model.Edits.Revision);
            return true;
        }
        finally
        {
            _closeRuns--;
            if (!_closeConfirmed)
            {
                QuitRequested = false;
                Reselect(viewed);
            }

            DrainHandover();
        }
    }

    private void Reselect(WriteTab? tab)
    {
        if (tab is not null && Workspace.Tabs.Contains(tab) && !ReferenceEquals(Workspace.Active, tab))
        {
            Workspace.Select(tab);
        }
    }

    SessionSnapshot IUpdateHost.CaptureSession()
    {
        // The documents with a file (an untitled one the user did not save has nothing to open), then the files that still wait to be opened: they would be lost with the process.
        var tabs = Workspace.Tabs.Where(tab => !string.IsNullOrEmpty(tab.Path)).ToList();
        var entries = tabs.Select(tab => new SessionTab(tab.Path!, null))
            .Concat(_pendingHandover.Select(path => new SessionTab(path, null)))
            .ToList();
        if (entries.Count == 0)
        {
            return SessionSnapshot.Empty;
        }

        // The viewed document; one without a file (untitled and not saved) gives its place to the nearest one with a file to its left, else to the first.
        var all = Workspace.Tabs.ToList();
        var nearest = all.Take(all.IndexOf(Workspace.Active!) + 1).LastOrDefault(tab => !string.IsNullOrEmpty(tab.Path));
        var active = Math.Max(0, tabs.IndexOf(nearest!));
        return new SessionSnapshot([new SessionWindow(entries, active)]);
    }

    async Task IUpdateHost.OpenDownloadPageAsync()
    {
        if (ExternalLink.TryParse(UpdateTrust.ReleasesPageUrl, out var link) && await LinkCards.ConfirmOpenAsync(link))
        {
            try
            {
                AddressLauncher(new Uri(link.Url, UriKind.Absolute));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // No browser, or the system refused: the address is on the card.
            }
        }
    }

    /// <summary>
    /// Ends the app for an installer that took over (the flow asked about every unsaved document before it called the installer): the window will not ask again, the recovery
    /// copies of the documents answered for are deleted as by a confirmed close, and then <paramref name="shutdown"/> ends the application on the UI thread. A document that
    /// changed or appeared after the answers keeps its copy. Called by the installer only, from any thread; never throws.
    /// </summary>
    internal void EndForUpdate(Action shutdown)
    {
        ArgumentNullException.ThrowIfNull(shutdown);
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Post(() => EndForUpdate(shutdown));
            return;
        }

        _ = EndForUpdateAsync(shutdown);
    }

    private async Task EndForUpdateAsync(Action shutdown)
    {
        try
        {
            var answered = _answeredForUpdate;
            var released = Workspace.Tabs
                .Where(tab => answered is not null && answered.TryGetValue(tab, out var revision) && revision == tab.Docx.Model.Edits.Revision)
                .ToList();
            ConfirmClose();
            ReleaseRecovery(released);

            // A copy that is being written for a released document is deleted when it ends, and a document that was not released gets its copy now: both need the process.
            if (_autosave is { } autosave)
            {
                autosave.TickNow();
                await autosave.WhenIdleAsync().WaitAsync(RecoveryIdleTimeout);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The installer runs already: whatever failed, the app ends. A copy left behind is offered at the next start.
        }

        Dispatcher.Post(shutdown);
    }

    private string UpdateDirectory() => SuiteApp.Write.UpdateDirectory(AppFiles.ConfigDirectoryFor(_options.SettingsFile));
}
