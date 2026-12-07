using Avalonia.Threading;
using Raffica.Core;
using Raffica.Core.Distribution;
using Raffica.Core.Updates;
using Raffica.Distribution.Platform;
using Raffica.Distribution.Platform.Windows;
using Raffica.Hosting;
using Raffica.Hosting.Cards;

namespace Raffica.Distribution.Updating;

/// <summary>What the cards of an update need of the window that shows them; each window of the suite implements it. Used on the UI thread.</summary>
internal interface IUpdateHost
{
    /// <summary>Gets the app of the window.</summary>
    SuiteApp App { get; }

    /// <summary>Gets the queue of cards of the window.</summary>
    DialogQueue Cards { get; }

    /// <summary>Whether a job that works on a file runs: an update does not start the installer meanwhile.</summary>
    bool FileJobRunning();

    /// <summary>
    /// Asks about the unsaved work of every document and saves what the user chose. <paramref name="afterLastAnswer"/> runs once, after the last answer
    /// and the saves, before the answer is <see langword="true"/>. <see langword="false"/>: cancelled or a save failed.
    /// </summary>
    Task<bool> AskAllDocumentsAsync(Action afterLastAnswer);

    /// <summary>The documents to open again after the restart; <see cref="SessionSnapshot.Empty"/>: nothing to restore.</summary>
    SessionSnapshot CaptureSession();

    /// <summary>Opens the download page of the releases (after the card that confirms the address).</summary>
    Task OpenDownloadPageAsync();
}

/// <summary>
/// The cards of an update in a window: the offer, "up to date" and "could not check", and "Install and restart" with its progress card, the question
/// about unsaved documents and the session of the restart. Used on the UI thread.
/// </summary>
/// <param name="host">The window.</param>
/// <param name="flow">The check and installation behind the cards.</param>
/// <param name="updateDirectory">The folder of the update files (<see cref="SuiteApp.UpdateDirectory"/>), which takes the session.</param>
/// <param name="otherAppRunning">Whether the other app of the suite runs from the same folder; asked for <see cref="PackageForm.WindowsInstaller"/> only.</param>
/// <param name="time">The clock of the cards' arming; tests drive it.</param>
internal sealed class UpdateWindowFlow(IUpdateHost host, UpdateFlow flow, string updateDirectory, Func<bool>? otherAppRunning = null, TimeProvider? time = null)
{
    private CancellationToken _token;

    /// <summary>Gets whether the cards of a check or installation are running (a second command is ignored meanwhile).</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets what says whether the other app of the suite runs, or <see langword="null"/>.</summary>
    internal Func<bool>? OtherAppRunning { get; } = otherAppRunning;

    /// <summary>
    /// With an offer already known it shows the offer, otherwise it checks now and says what it found: an offer, "up to date", or one note "could not check".
    /// A call while one runs does nothing. <paramref name="token"/> ends the check, the download and the installation when the window closes.
    /// </summary>
    public async Task CheckAndOfferAsync(CancellationToken token)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        _token = token;
        try
        {
            var outcome = flow.State.Stage is UpdateStage.Available or UpdateStage.Ready
                ? UpdateCheckOutcome.Available
                : await flow.CheckNowAsync(token);
            switch (outcome)
            {
                case UpdateCheckOutcome.Available:
                    await ShowOfferAsync();
                    break;
                case UpdateCheckOutcome.UpToDate:
                    await ShowNoteAsync(DistributionStrings.Fill(DistributionStrings.UpdateUpToDateFormat, host.App.ProductName, AppInfo.Version));
                    break;
                default:
                    await ShowNoteAsync(DistributionStrings.UpdateCouldNotCheck);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // The window closes: nothing more to show.
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task<bool> ShowNoteAsync(string text) =>
        host.Cards.ShowAsync<bool>(done => NoticeCard.Create(DistributionStrings.UpdateCheckTitle, text, () => done(true)));

    private async Task ShowOfferAsync()
    {
        if (flow.State.Version is not { } version)
        {
            return;
        }

        var choice = await host.Cards.ShowAsync<UpdateChoice>(done => UpdateCard.Create(host.App, version.ToString(), AppInfo.Version, flow.CanInstall, done, time));
        switch (choice)
        {
            case UpdateChoice.Install:
                await InstallAsync();
                break;
            case UpdateChoice.OpenDownloadPage:
                await host.OpenDownloadPageAsync();
                break;
        }
    }

    // "Install and restart": download and check the file (the progress card), then ask about the unsaved work of every document, write the session, and only then
    // hand the staged update to the installer. A Cancel at the question keeps every document and the staged file as they were (the next "Install" uses the file
    // again, checked again).
    private async Task InstallAsync()
    {
        // A running save, print or other file job is not cut off by the restart, and the setup program would close the other app: nothing is downloaded or asked meanwhile.
        if (Obstacle() is { } before)
        {
            await ShowNoteAsync(before);
            return;
        }

        while (true)
        {
            var failedWith = await DownloadWithCardAsync();
            if (failedWith is { } choice)
            {
                flow.Dismiss();
                if (choice == UpdateProgressChoice.TryAgain)
                {
                    continue;
                }

                if (choice == UpdateProgressChoice.OpenDownloadPage)
                {
                    await host.OpenDownloadPageAsync();
                }

                return;
            }

            if (flow.State.Stage != UpdateStage.Ready)
            {
                return;
            }

            // A job or the other app may have started during the download: asked again before anything is written.
            if (Obstacle() is { } afterDownload)
            {
                await ShowNoteAsync(afterDownload);
                return;
            }

            // The question, with nothing written before its last answer; the session of the restart is written right after it.
            if (!await host.AskAllDocumentsAsync(WriteSession))
            {
                return;
            }

            // And once more right before the installer (one may have started while the questions were open or the saves ran): the session is taken back, the staged file stays.
            if (Obstacle() is { } beforeInstall)
            {
                DeleteSession();
                await ShowNoteAsync(beforeInstall);
                return;
            }

            var installFailure = await InstallWithCardAsync();
            if (installFailure is null)
            {
                return;
            }

            flow.Dismiss();
            if (installFailure == UpdateProgressChoice.TryAgain)
            {
                continue;
            }

            if (installFailure == UpdateProgressChoice.OpenDownloadPage)
            {
                await host.OpenDownloadPageAsync();
            }

            return;
        }
    }

    // The note that says why the installation cannot go on now, or null.
    private string? Obstacle()
    {
        if (host.FileJobRunning())
        {
            return DistributionStrings.UpdateBusyNote;
        }

        // Windows only: one installer replaces both apps' files, and it closes what holds them.
        return flow.Form == PackageForm.WindowsInstaller && OtherAppRunning?.Invoke() == true
            ? DistributionStrings.Fill(DistributionStrings.UpdateCloseOtherAppFormat, SiblingApp.Of(host.App).ProductName)
            : null;
    }

    // The progress card in the queue of cards. Closing it is asked through the returned callback at any time: when the flow ends while the card still waits behind
    // another card, the request is kept and applied the moment the card is shown, so no card is left on screen with Cancel disabled and no way out.
    private (Task<UpdateProgressChoice> Shown, Action<UpdateProgressChoice> Close, Action Detach) ShowProgressCard()
    {
        Action<UpdateProgressChoice>? close = null;
        UpdateProgressChoice? requested = null;

        void RequestClose(UpdateProgressChoice choice)
        {
            if (close is { } done)
            {
                done(choice);
            }
            else
            {
                requested ??= choice;
            }
        }

        var card = new UpdateProgressCard(host.App, flow.Cancel, RequestClose);
        void Follow(UpdateState state) => card.Apply(state, flow.FailureMessage, flow.CanRetry, flow.FailureOffersDownloadPage);
        card.Apply(flow.State, flow.FailureMessage, flow.CanRetry, flow.FailureOffersDownloadPage);
        var shown = host.Cards.ShowAsync<UpdateProgressChoice>(done =>
        {
            close = done;
            if (requested is { } early)
            {
                // Shown first, closed right after: the queue shows a card by handing it to the host, so the answer comes in the next turn.
                Dispatcher.UIThread.Post(() => done(early));
            }

            return card.Dialog;
        });
        flow.Changed += Follow;
        return (shown, RequestClose, () => flow.Changed -= Follow);
    }

    // The download and its check with the progress card. Returns null when the update is ready (or the user cancelled), else what the user chose after a failure.
    private async Task<UpdateProgressChoice?> DownloadWithCardAsync()
    {
        var (shown, close, detach) = ShowProgressCard();
        try
        {
            await flow.DownloadAndStageAsync(_token);
            if (flow.State.Stage != UpdateStage.Failed)
            {
                close(UpdateProgressChoice.Close);
                await shown;
                return null;
            }

            // The card shows the failure; the user closes it, tries again or opens the download page.
            return await shown;
        }
        finally
        {
            detach();
        }
    }

    // The installer's step with the progress card; null when it took over (the app ends) or failed without anything to choose.
    private async Task<UpdateProgressChoice?> InstallWithCardAsync()
    {
        var (shown, close, detach) = ShowProgressCard();
        try
        {
            var result = await flow.InstallAsync(_token);
            if (result.IsRestarting)
            {
                // The installer took over and ends this process; the card stays until it does.
                return null;
            }

            // The app goes on running: the session written for the restart must not stay behind for a later restart to find.
            DeleteSession();
            if (flow.State.Stage != UpdateStage.Failed)
            {
                close(UpdateProgressChoice.Close);
                await shown;
                return null;
            }

            return await shown;
        }
        finally
        {
            detach();
        }
    }

    private void DeleteSession() => UpdateApplierSupport.DeleteSession(updateDirectory);

    // The session of the restart. Written only after the last answer of the question about unsaved documents.
    private void WriteSession()
    {
        // Replaced or removed, never left from an earlier attempt: if the capture or the write fails, an old file must not be restored by mistake.
        DeleteSession();
        var session = host.CaptureSession();
        if (session.Windows.Count > 0)
        {
            _ = new SessionStore(UpdateApplierSupport.SessionPath(updateDirectory)).TrySave(session);
        }
    }
}
