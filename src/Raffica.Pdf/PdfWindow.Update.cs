using Avalonia.Threading;
using Raffica.Core.Distribution;
using Raffica.Core.Text;
using Raffica.Core.Updates;
using Raffica.Distribution.Platform.Windows;
using Raffica.Distribution.Updating;
using Raffica.Hosting;
using Raffica.Hosting.Cards;
using Raffica.Pdf.Settings;
using Raffica.Pdf.Updating;
using Raffica.Shell.Frame;

namespace Raffica.Pdf;

/// <summary>
/// The update check and installation (M2.6). Nothing of it exists before it is used: the flow (and with it the source, whose HTTP client is made only
/// by the first request) is made by the first check after the first sharp page, only while the setting allows it and only where the app gave the window a
/// factory, or by the command "Check for updates". With the setting off nothing is made and no connection is opened, until the user asks.
/// </summary>
internal sealed partial class PdfWindow : IUpdateHost
{
    private UpdateFlow? _updateFlow;
    private UpdateInstallGuard? _updateGuard;
    private CancellationTokenSource? _updateCancel;
    private bool _updateCheckStarted;
    private UpdateWindowFlow? _updateCards;
    private UpdateButton? _updateButton;

    /// <summary>
    /// What makes the update flow (it gets "is the background check switched on"). The app sets it (<see cref="UpdateServices.Create"/>, not in a measurement run);
    /// while it is null the window checks nothing and the command does nothing, so a test window never touches the network. Called on first use only.
    /// </summary>
    internal Func<Func<bool>, UpdateFlow>? UpdateFlows { get; set; }

    /// <summary>Raised when the state of the update flow changed (the title bar button follows it).</summary>
    internal event Action<UpdateState>? UpdateStateChanged;

    /// <summary>The title bar button of an offer, made together with the flow (null before the first check or command); tests click it.</summary>
    internal UpdateButton? UpdateButton => _updateButton;

    /// <summary>Whether the flow exists (it is made by the first check or command; for tests).</summary>
    internal bool UpdateFlowCreated => _updateFlow is not null;

    /// <summary>Where the update is; nothing newer is known while the flow does not exist.</summary>
    internal UpdateState UpdateState => _updateFlow?.State ?? UpdateState.None;

    private UpdateFlow? UpdateFlow
    {
        get
        {
            if (_updateFlow is null && UpdateFlows is { } make)
            {
                _updateFlow = make(() => Settings.App.UpdateCheck);
                _updateFlow.Changed += state => UpdateStateChanged?.Invoke(state);
                _updateGuard = new UpdateInstallGuard(_closeGuard);

                // The helper window of the installer opens where this window is (a maximized or minimized window is no place for a small one: it centres itself).
                _updateFlow.ProgressWindowBounds = () => WindowState == Avalonia.Controls.WindowState.Normal ? (Position.X, Position.Y, ClientSize.Width, ClientSize.Height) : null;

                // The title bar button follows the flow; it is made now because the flow is, never at startup.
                _updateButton = new UpdateButton(SuiteApp.Pdf, OpenUpdateOffer);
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

    /// <summary>
    /// Whether a job that works on a file runs (a save, a print, Apply, Redact, Extract, Split, Export images or a recognition): an update does not start the
    /// installer meanwhile. Tests replace it; null asks the window's own jobs.
    /// </summary>
    internal Func<bool>? UpdateBusy { get; set; }

    /// <summary>
    /// Whether Raffica Write runs from this program's folder (asked for the Windows installer form only). Tests replace it; null asks the processes.
    /// </summary>
    internal Func<bool>? UpdateOtherAppRunning { get; set; }

    /// <summary>How the processes of a name are read for that question. Tests replace it; null reads the processes of the system.</summary>
    internal Func<string, IReadOnlyList<ProcessFacts>>? UpdateProcesses { get; set; }

    private bool FileJobRunning() => UpdateBusy?.Invoke() ?? (BusyWithFileJob() || OcrBusy);

    private CancellationToken UpdateToken => (_updateCancel ??= new CancellationTokenSource()).Token;

    /// <summary>Ends what runs of the update flow when the window closes: a check or download is cancelled and a staged update nobody installed is deleted.</summary>
    private void EndUpdates()
    {
        _updateCancel?.Cancel();
        _updateFlow?.Dispose();
    }

    /// <summary>
    /// After the first sharp page: checks once per run when the setting asks (at most one real check in 24 hours; the checker decides). Nothing is made in a measurement
    /// run, while the setting is off or without a factory. The check runs on the pool and fails silently.
    /// </summary>
    internal async Task CheckForUpdateAtStartAsync()
    {
        if (_updateCheckStarted || UpdateServices.MeasurementKeepsUpdatesOff(_options.IsMeasuring) || UpdateFlows is null || !Settings.App.UpdateCheck)
        {
            return;
        }

        _updateCheckStarted = true;

        // Behind the work of the page that was just drawn: the first sharp page is never delayed by the check.
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        if (UpdateFlow is { } flow)
        {
            await flow.CheckOnStartAsync(UpdateToken);
        }
    }

    /// <summary>
    /// The command "Check for updates": with an offer already known it shows the offer, otherwise it checks now (also with the background check switched off, the user
    /// asked) and says what it found: an offer, "up to date", or one note "could not check".
    /// </summary>
    internal void CheckForUpdates()
    {
        if (UpdateServices.MeasurementKeepsUpdatesOff(_options.IsMeasuring) || UpdateFlows is null || _updateCards is { IsBusy: true })
        {
            return;
        }

        _ = GuardAsync(CheckForUpdatesAsync);
    }

    // A click on the title bar button: the card of the offer that is known (it does not ask the network again).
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

        _updateCards ??= new UpdateWindowFlow(this, flow, UpdateDirectory(), UpdateOtherAppRunning ?? SiblingApp.CheckFor(SuiteApp.Pdf, Environment.ProcessPath, UpdateProcesses), _time);
        await _updateCards.CheckAndOfferAsync(UpdateToken);
    }

    SuiteApp IUpdateHost.App => SuiteApp.Pdf;

    DialogQueue IUpdateHost.Cards => Dialogs;

    bool IUpdateHost.FileJobRunning() => FileJobRunning();

    Task<bool> IUpdateHost.AskAllDocumentsAsync(Action afterLastAnswer) =>
        _updateGuard is { } guard ? guard.AskAllTabsAsync(Workspace.Tabs.ToList(), afterLastAnswer) : Task.FromResult(false);

    SessionSnapshot IUpdateHost.CaptureSession() => CaptureSession();

    Task IUpdateHost.OpenDownloadPageAsync() => OpenDownloadPageAsync();

    /// <summary>
    /// Ends the app for an installer that took over (the update flow asked about every unsaved tab before it called the installer): the window will not ask again, and
    /// <paramref name="shutdown"/> ends the application on the UI thread. Never throws.
    /// </summary>
    internal void EndForUpdate(Action shutdown)
    {
        ArgumentNullException.ThrowIfNull(shutdown);
        _closeConfirmed = true;
        Dispatcher.Post(shutdown);
    }

    private string UpdateDirectory() => SuiteApp.Pdf.UpdateDirectory(PdfSettingsFiles.ConfigDirectoryFor(_options.SettingsFile));

    // The session of the restart: the open files with their view, the active tab.
    private SessionSnapshot CaptureSession()
    {
        var tabs = Workspace.Tabs.Where(tab => !string.IsNullOrEmpty(tab.Path)).ToList();
        if (tabs.Count == 0)
        {
            return SessionSnapshot.Empty;
        }

        var entries = tabs.Select(tab => new SessionTab(tab.Path!, ViewOf(tab)?.CaptureRemembered())).ToList();
        var active = Math.Max(0, tabs.IndexOf(Workspace.Active!));
        return new SessionSnapshot([new SessionWindow(entries, active)]);
    }

    private async Task OpenDownloadPageAsync() => _ = await OpenAddressAfterConfirmationAsync(UpdateTrust.ReleasesPageUrl);

    // An address of the app (the download page, the project page of the About card) opens only after the card that shows it in full (the same card as for a link in a document).
    // The answer is false only when the user declined the question (the About card then comes back).
    internal async Task<bool> OpenAddressAfterConfirmationAsync(string address)
    {
        if (!ExternalLink.TryParse(address, out var link))
        {
            return true;
        }

        var confirmed = await Dialogs.ShowAsync<bool>(done => LinkCard.Create(link, () => done(true), () => done(false), _time));
        if (!confirmed)
        {
            return false;
        }

        try
        {
            (_launcher ?? SystemLauncher.Open)(new Uri(link.Url, UriKind.Absolute));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No browser, or the system refused: the address is on the card.
        }

        return true;
    }
}
