using System.Globalization;
using Raffica.Hosting;
using Raffica.Hosting.Cards;
using Raffica.Hosting.Recovery;
using Raffica.Sheets.Dialogs;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets;

/// <summary>
/// The recovery copies of the workbooks with changes, and the offer of those that a crash left behind. Nothing of it is there before the first change. A copy goes when its workbook is
/// saved, has no changes any more, or was closed with Save or Don't save; it stays when the window goes any other way.
/// </summary>
internal sealed partial class SheetsWindow
{
    private readonly Dictionary<SheetsTab, SheetsRecoverySubject> _recoverySubjects = [];

    // The copies that nobody wants any more and that were being written when their workbook was closed, each with the end of its write.
    private readonly List<(string Id, Task Idle)> _lateCopies = [];

    /// <summary>The autosave of the window, null until a workbook had changes for the first time.</summary>
    internal AutosaveScheduler? Autosave { get; private set; }

    /// <summary>Makes the clock of the autosave (tests have one of their own). Called on the UI thread.</summary>
    internal Func<IRecoveryClock> RecoveryClockFactory { get; set; } = static () => new DispatcherRecoveryClock();

    /// <summary>The folder of the copies, beside the settings file. The other apps have others.</summary>
    internal string RecoveryFolder => AppFiles.Sheets.RecoveryFolderFor(_options.SettingsFile);

    /// <summary>How many times the wiring of the copies failed, which nobody is told.</summary>
    internal int RecoveryWiringFailures { get; private set; }

    /// <summary>The one of the process, which the app sets: the first window that asks shows the offer. A window without one never does.</summary>
    internal RecoveryCoordinator? RecoveryOffer { get; set; }

    /// <summary>Knows whether another process of the app is alive (tests replace it).</summary>
    internal IProcessProbe RecoveryProbe { get; set; } = new SystemProcessProbe();

    /// <summary>The id of this process (tests replace it).</summary>
    internal int SelfProcessId { get; set; } = Environment.ProcessId;

    /// <summary>The offer that this window made, from the look into the folder to the last workbook; null without one.</summary>
    internal Task? RecoveryOfferTask { get; private set; }

    /// <summary>The age from which on a file is swept away that no offer lists (tests shorten it).</summary>
    internal TimeSpan RecoverySweepAge { get; set; } = TimeSpan.FromHours(24);

    /// <summary>The sweep behind the offer, null before; its result is the number of the files that went.</summary>
    internal Task<int>? RecoverySweepTask { get; private set; }

    private RecoveryStore NewRecoveryStore() => new(RecoveryFolder, AppFiles.Sheets.RecoveryExtension);

    private AutosaveScheduler EnsureAutosave() => Autosave ??= new AutosaveScheduler(NewRecoveryStore(), RecoveryClockFactory(), () => _settings.KeepsCopies);

    private void AttachRecovery() => Deactivated += (_, _) => Autosave?.TickNow();

    // Called when a workbook has changes for the first time or none any more, and not with each edit. Whatever goes wrong here must not reach the edit.
    private void FollowRecovery(SheetsTab tab)
    {
        if (IsClosing || tab.IsClosed || _options.IsMeasuring)
        {
            return;
        }

        try
        {
            if (tab.IsDirty)
            {
                if (!_recoverySubjects.TryGetValue(tab, out var subject))
                {
                    _recoverySubjects.Add(tab, subject = new SheetsRecoverySubject(tab));
                }

                EnsureAutosave().Track(subject);
            }
            else if (_recoverySubjects.TryGetValue(tab, out var subject))
            {
                Autosave?.Cleaned(subject);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            RecoveryWiringFailures++;
        }
    }

    /// <summary>
    /// Deletes the copy of a workbook that was closed after every question was answered. One that is being written ends with its session, and the autosave deletes it then: nobody waits
    /// for that here.
    /// </summary>
    private void ReleaseRecovery(SheetsTab closed)
    {
        if (_recoverySubjects.Remove(closed, out var subject))
        {
            if (RecoverySnapshot.WhenIdleAsync(subject.File) is { IsCompleted: false } idle)
            {
                _lateCopies.Add((subject.Id, idle));
            }

            Autosave?.Release(subject);
        }
    }

    /// <summary>
    /// The end of the window, and with it maybe that of the app: then nothing would delete a late copy, and what the user did not want to save would be offered at the next start. So this
    /// is the one place that waits for the writes, for a moment only: they were told to end, and need nothing of this thread. All other copies stay for the next start.
    /// </summary>
    private void EndRecovery()
    {
        // A window that is ended without its questions leaves the copies.
        if (IsClosing)
        {
            foreach (var tab in Workspace.Tabs)
            {
                ReleaseRecovery(tab);
            }
        }

        if (_lateCopies.Count > 0)
        {
            Task.WaitAll([.. _lateCopies.Select(copy => copy.Idle)], FlushTimeout);
            var store = NewRecoveryStore();
            foreach (var (id, _) in _lateCopies.Where(copy => copy.Idle.IsCompleted))
            {
                store.Delete(id);
            }
        }

        Autosave?.Dispose();
        _recoverySubjects.Clear();
    }

    // ---- what a crash left ----

    /// <summary>Offers the copies that are there, once in a process, and never in a measurement. Nothing of the folder is read before.</summary>
    private void RequestRecoveryOffer()
    {
        if (RecoveryOffer is not { } coordinator || _options.IsMeasuring || IsClosing)
        {
            return;
        }

        _ = coordinator.OfferOnce(() => RecoveryOfferTask = GuardAsync(async () =>
        {
            var ui = new RecoveryUi(this);
            try
            {
                await new RecoveryFlow<SheetsTab>(NewRecoveryStore(), RecoveryProbe, ui, SelfProcessId).RunAsync(Workspace.Closed);
            }
            finally
            {
                ui.ReportFailures();
            }

            StartRecoverySweep();
        }));
    }

    // Behind the offer, so once in a process too: files that no offer lists because a crash came in the middle of a write.
    private void StartRecoverySweep()
    {
        if (!IsClosing)
        {
            var (store, clock, age) = (NewRecoveryStore(), RecoveryClockFactory(), RecoverySweepAge);
            RecoverySweepTask = Task.Run(() => store.SweepOrphans(age, clock));
        }
    }

    /// <summary>Opens a copy as a workbook with changes and without a file. It keeps the copy as its own until it is saved or closed. Null when the copy cannot be opened.</summary>
    /// <exception cref="OperationCanceledException">The window closes, which says nothing about the copy.</exception>
    internal async Task<SheetsTab?> OpenRecoveredAsync(RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (IsClosing)
        {
            throw new OperationCanceledException();
        }

        var path = NewRecoveryStore().CopyPathOf(entry.Id);
        var tab = await Flow.OpenRecoveredAsync(
            token => WorkbookSession.RestoreAsync(path, CultureInfo.CurrentCulture, DateOnly.FromDateTime(DateTime.Now), token), entry.OriginalPath);
        if (tab is { IsClosed: false })
        {
            try
            {
                var subject = new SheetsRecoverySubject(tab, entry.Id);
                _recoverySubjects[tab] = subject;
                EnsureAutosave().Adopt(subject, entry.Id);

                // It had changes before anybody listened.
                FollowRecovery(tab);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                RecoveryWiringFailures++;
            }
        }

        return tab;
    }

    private sealed class RecoveryUi(SheetsWindow window) : IRecoveryUi<SheetsTab>
    {
        private readonly List<string> _failed = [];

        public Task<RecoveryChoice> AskAsync(IReadOnlyList<RecoveryEntry> entries) =>
            window.Dialogs.ShowAsync<RecoveryChoice>(done => RecoveryCard.Create(entries, SheetsStrings.WindowTitle, done));

        public Task<SheetsTab?> OpenRecoveredAsync(RecoveryEntry entry) => window.OpenRecoveredAsync(entry);

        public void ShowOpenError(RecoveryEntry entry) => _failed.Add(ShownName(entry.OriginalPath ?? entry.Title));

        /// <summary>One card for all that did not open, however many they are.</summary>
        public void ReportFailures()
        {
            if (_failed.Count > 0)
            {
                window.ShowCard(done => _failed.Count == 1 ? OpenErrorCard.CreateForCopy(_failed[0], done) : OpenFailuresCard.CreateForCopies(_failed, done));
            }
        }
    }
}
