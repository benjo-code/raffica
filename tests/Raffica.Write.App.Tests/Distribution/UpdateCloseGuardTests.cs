using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Raffica.Core.Updates;
using Raffica.Distribution;
using Raffica.Distribution.Updating;
using Raffica.Hosting;
using Raffica.Hosting.Recovery;
using Raffica.Hosting.Saving;
using Raffica.Shell.Localization;
using Raffica.TestSupport;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Recovery;
using Raffica.WriteApp.Tests.Documents;
using Raffica.WriteApp.Tests.Recovery;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

/// <summary>An update ends the process and restarts the app: no unsaved work may be lost on the way (milestone 4.9).</summary>
public sealed class UpdateCloseGuardTests
{
    private static string SessionPath(WindowFixture fixture) => Path.Combine(WriteUpdateKit.UpdateDirectoryOf(fixture), SessionStore.FileName);

    private static (WindowFixture Fixture, WriteWindow Window, WriteUpdateKit Kit) Start()
    {
        var kit = new WriteUpdateKit();
        var fixture = new WindowFixture();
        var window = fixture.Show();
        kit.Attach(fixture, window);
        return (fixture, window, kit);
    }

    private static string[] Copies(WriteWindow window) =>
        Directory.Exists(window.RecoveryFolder) ? Directory.GetFiles(window.RecoveryFolder, "*.docx") : [];

    private static async Task<WriteTab> UntitledDirtyAsync(WriteWindow window)
    {
        var untitled = (await window.NewDocumentAsync())!;
        await WindowFixture.WaitAsync(() => untitled.Runner.FullModelReady);
        SaveHarness.Edit(untitled);
        return untitled;
    }

    // A dirty tab with a recovery copy on disk.
    private static async Task<WriteTab> DirtyWithCopyAsync(WindowFixture fixture, WriteWindow window)
    {
        window.RecoveryClockFactory = () => new ManualRecoveryClock();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window, "doc.docx");
        SaveHarness.Edit(tab);
        window.Autosave!.TickNow();
        await SaveHarness.AwaitAsync(window.Autosave.WhenIdleAsync());
        Assert.NotEmpty(Copies(window));
        return tab;
    }

    private static async Task<RecoveryEntry> LeftoverCopyAsync(string recoveryFolder, string folder)
    {
        var store = new RecoveryStore(recoveryFolder, ".docx");
        var id = RecoveryStore.NewId();
        store.EnsureFolder();
        File.Copy(WindowFixture.Poi, store.DocxPathOf(id));
        var entry = new RecoveryEntry(id, "lost.docx", Path.Combine(folder, "lost.docx"), DateTimeOffset.UtcNow.AddMinutes(-5), 10, 4_000_001, DateTimeOffset.UtcNow.AddHours(-1));
        await store.WriteSidecarAsync(entry);
        return entry;
    }

    // The Save as dialog that stays open until the test picks a file.
    private static HeldPicker HoldPicker(WriteWindow window)
    {
        var held = new HeldPicker();
        window.SavePicker = _ =>
        {
            held.Asked = true;
            return held.Answer.Task;
        };
        return held;
    }

    private sealed class HeldPicker
    {
        public bool Asked { get; set; }

        public TaskCompletionSource<SavePick?> Answer { get; } = new();

        public void Pick(string path) => Answer.SetResult(new SavePick(path, false));
    }

    [AvaloniaFact]
    public async Task CancelOnTheSecondDocumentSavesNothing()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (first, firstPath) = await SaveHarness.OpenCopyAsync(fixture, window, "first.docx");
        var (second, secondPath) = await SaveHarness.OpenCopyAsync(fixture, window, "second.docx");
        SaveHarness.Edit(first);
        SaveHarness.Edit(second);
        var before = (File.ReadAllBytes(firstPath), File.ReadAllBytes(secondPath));

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, "first.docx", "PART_Save");
        await WriteUpdateKit.AnswerAsync(window, "second.docx", "PART_Cancel");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(before.Item1, File.ReadAllBytes(firstPath));
        Assert.Equal(before.Item2, File.ReadAllBytes(secondPath));
        Assert.True(first.IsDirty);
        Assert.True(second.IsDirty);
        Assert.Equal(0, kit.Applier.Calls);
        Assert.False(File.Exists(SessionPath(fixture)));
        Assert.False(window.IsClosing);
    }

    [AvaloniaFact]
    public async Task AnUntitledDocumentIsAskedAndDontSaveIsNotRestored()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (_, path) = await SaveHarness.OpenCopyAsync(fixture, window);
        var untitled = await UntitledDirtyAsync(window);
        SessionSnapshot? written = null;
        kit.Applier.OnApply = () => written = new SessionStore(SessionPath(fixture)).Load();

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, untitled.Title, "PART_DontSave");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(1, kit.Applier.Calls);
        Assert.Equal([path], Assert.Single(written!.Windows).Tabs.Select(t => t.Path));
    }

    [AvaloniaFact]
    public async Task SaveOnAnUntitledDocumentWithACancelledPickerStopsTheUpdate()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        window.SavePicker = _ => Task.FromResult<SavePick?>(null);
        var untitled = await UntitledDirtyAsync(window);

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, untitled.Title, "PART_Save");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(0, kit.Applier.Calls);
        Assert.True(untitled.IsDirty);
        Assert.False(File.Exists(SessionPath(fixture)));
        Assert.False(window.IsClosing);
    }

    [AvaloniaFact]
    public async Task SaveOnADocumentWhoseEditingFailedIsSaveAs()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (tab, path) = await SaveHarness.OpenCopyAsync(fixture, window);
        SaveHarness.Edit(tab);
        var before = File.ReadAllBytes(path);
        tab.Runner.FailEdit(new InvalidOperationException("an edit failed"));
        WindowFixture.Pump();
        var target = Path.Combine(fixture.Folder, "kept.docx");
        window.SavePicker = _ => Task.FromResult<SavePick?>(new SavePick(target, Existed: false));

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, tab.Title, "PART_Save");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(1, kit.Applier.Calls);
        Assert.Contains(SaveHarness.Typed, SaveHarness.TextOf(target), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [AvaloniaFact]
    public async Task ADocumentThatCannotBeSavedStopsTheUpdate()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var untitled = await UntitledDirtyAsync(window);
        untitled.Runner.Fail(new InvalidOperationException("layout"));
        WindowFixture.Pump();

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, untitled.Title, "PART_Save");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(0, kit.Applier.Calls);
        Assert.True(untitled.IsDirty);
        Assert.False(window.IsClosing);
    }

    [AvaloniaFact]
    public async Task ADontSaveDocumentChangedWhileAnotherIsSavedStopsTheUpdate()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (discarded, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        SaveHarness.Edit(discarded);
        var untitled = await UntitledDirtyAsync(window);
        var picker = HoldPicker(window);

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, discarded.Title, "PART_DontSave");
        await WriteUpdateKit.AnswerAsync(window, untitled.Title, "PART_Save");
        await WindowFixture.WaitAsync(() => picker.Asked);
        SaveHarness.Edit(discarded);
        picker.Pick(Path.Combine(fixture.Folder, "new.docx"));
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(0, kit.Applier.Calls);
        Assert.True(discarded.IsDirty);
        Assert.False(window.IsClosing);
    }

    [AvaloniaFact]
    public async Task ADocumentStartedWhileAnotherIsSavedStopsTheUpdate()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var untitled = await UntitledDirtyAsync(window);
        var picker = HoldPicker(window);

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, untitled.Title, "PART_Save");
        await WindowFixture.WaitAsync(() => picker.Asked);
        var started = await UntitledDirtyAsync(window);
        picker.Pick(Path.Combine(fixture.Folder, "new.docx"));
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(0, kit.Applier.Calls);
        Assert.True(started.IsDirty);
        Assert.False(window.IsClosing);
    }

    [AvaloniaFact]
    public async Task ADocumentChangedAfterItsAnswerKeepsItsRecoveryCopy()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var tab = await DirtyWithCopyAsync(fixture, window);
        var ended = 0;
        kit.Applier.OnApply = () =>
        {
            SaveHarness.Edit(tab, "typed after the answer");
            window.EndForUpdate(() => ended++);
        };

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, tab.Title, "PART_DontSave");
        await WindowFixture.WaitAsync(() => ended == 1);

        var copy = Assert.Single(Copies(window));
        Assert.Contains("typed after the answer", SaveHarness.TextOf(copy), StringComparison.Ordinal);
        await SaveHarness.AwaitAsync(run);
    }

    [AvaloniaFact]
    public async Task ACancelledQuestionPutsTheViewedDocumentBack()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (viewed, _) = await SaveHarness.OpenCopyAsync(fixture, window, "a.docx");
        var (other, _) = await SaveHarness.OpenCopyAsync(fixture, window, "b.docx");
        SaveHarness.Edit(other);
        window.Workspace.Select(viewed);

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, other.Title, "PART_Cancel");
        await SaveHarness.AwaitAsync(run);

        Assert.Same(viewed, window.Workspace.Active);
    }

    [AvaloniaFact]
    public async Task ADocumentChangedWhileAnotherIsSavedStopsTheUpdate()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (clean, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        var untitled = await UntitledDirtyAsync(window);
        var picked = new TaskCompletionSource<SavePick?>();
        var asked = false;
        window.SavePicker = _ =>
        {
            asked = true;
            return picked.Task;
        };

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, untitled.Title, "PART_Save");
        await WindowFixture.WaitAsync(() => asked);
        SaveHarness.Edit(clean);
        picked.SetResult(new SavePick(Path.Combine(fixture.Folder, "new.docx"), false));
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(0, kit.Applier.Calls);
        Assert.True(clean.IsDirty);
        Assert.False(window.IsClosing);
    }

    [AvaloniaFact]
    public async Task ACloseDuringTheUpdateQuestionIsNotASecondQuestion()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        SaveHarness.Edit(tab);

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog?.Title == ShellStrings.UnsavedTitle);
        window.Close();
        WindowFixture.Pump();
        SaveHarness.Click(window, "PART_Cancel");
        await SaveHarness.AwaitAsync(run);

        Assert.True(window.IsVisible);
        Assert.False(window.Host.IsOpen);
        Assert.False(window.QuitRequested);
    }

    [AvaloniaFact]
    public async Task ARestoredRecoveryCopyIsAskedAndDontSaveLeavesNoSessionEntry()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        window.RecoveryClockFactory = () => new ManualRecoveryClock();
        var entry = await LeftoverCopyAsync(window.RecoveryFolder, fixture.Folder);
        var restored = (await window.OpenRecoveredAsync(entry))!;
        WindowFixture.Pump();
        var sessionWritten = true;
        kit.Applier.OnApply = () => sessionWritten = File.Exists(SessionPath(fixture));

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, restored.Title, "PART_DontSave");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal(1, kit.Applier.Calls);
        Assert.False(sessionWritten);
    }

    [AvaloniaFact]
    public async Task DontSaveDocumentsLeaveNoRecoveryCopyAfterTheInstallStarts()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var tab = await DirtyWithCopyAsync(fixture, window);
        var ended = 0;
        var copiesAtShutdown = -1;

        // As the real applier: it ends the app through the window once the installer took over.
        kit.Applier.OnApply = () => window.EndForUpdate(() =>
        {
            copiesAtShutdown = Copies(window).Length;
            ended++;
        });

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, tab.Title, "PART_DontSave");
        await WindowFixture.WaitAsync(() => ended == 1);

        Assert.Equal(0, copiesAtShutdown);
        Assert.Empty(Copies(window));
        Assert.True(window.IsClosing);
        await SaveHarness.AwaitAsync(run);
    }

    [AvaloniaFact]
    public async Task ACancelledOrFailedInstallKeepsEveryDocumentAsItWas()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var tab = await DirtyWithCopyAsync(fixture, window);
        var copies = Copies(window);
        kit.Applier.Result = ApplyResult.Failed("The installer could not be started.");

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WriteUpdateKit.AnswerAsync(window, tab.Title, "PART_DontSave");
        await WindowFixture.WaitAsync(() => kit.Applier.Calls == 1 && run.IsCompleted || kit.Applier.Calls == 1 && window.Host.IsOpen);

        Assert.True(window.IsVisible);
        Assert.False(window.IsClosing);
        Assert.True(tab.IsDirty);
        Assert.Equal(copies, Copies(window));
        Assert.False(File.Exists(SessionPath(fixture)));
    }

    [AvaloniaFact]
    public async Task TheUpdateQuestionEndsAnInputMethodComposition()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        var view = window.ViewOf(tab)!;
        view.Focus();
        WindowFixture.Pump();
        tab.EnsureEditor();
        WindowFixture.Pump();
        var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        view.RaiseEvent(request);
        request.Client!.SetPreeditText("kana");
        Assert.True(view.IsComposing);

        // Asked directly: a card on the way (the offer) would take the focus and end the composition by itself.
        var asked = ((IUpdateHost)window).AskAllDocumentsAsync(() => { });

        Assert.False(view.IsComposing);
        await SaveHarness.AwaitAsync(asked);
    }

    [AvaloniaFact]
    public async Task NoInstallWhileASaveOrPrintRuns()
    {
        var (fixture, window, kit) = Start();
        using var _ = fixture;
        using var __ = kit;
        await UntitledDirtyAsync(window);

        async Task AssertRefusedAsync()
        {
            var run = await WriteUpdateKit.ChooseInstallAsync(window);
            await WindowFixture.WaitAsync(() => window.Host.IsOpen && WindowFixture.CardTexts(window).Contains(DistributionStrings.UpdateBusyNote));
            WriteUpdateKit.ClickIn(window, "PART_Ok");
            await SaveHarness.AwaitAsync(run);
        }

        // A save that waits at its picker.
        var picked = new TaskCompletionSource<SavePick?>();
        window.SavePicker = _ => picked.Task;
        var saving = window.SaveAsActiveAsync();
        await AssertRefusedAsync();
        picked.SetResult(null);
        await SaveHarness.AwaitAsync(saving);

        // An export (the print job of the window) that waits at its picker.
        var target = new TaskCompletionSource<string?>();
        window.ExportPicker = _ => target.Task;
        var exporting = window.ExportActiveAsync();
        await WindowFixture.WaitAsync(() => window.PrintJobRunning);
        await AssertRefusedAsync();
        target.SetResult(null);
        await SaveHarness.AwaitAsync(exporting);

        Assert.Equal(0, kit.Source.DownloadCalls);
        Assert.Equal(0, kit.Applier.Calls);
    }

    [AvaloniaFact]
    public async Task ARecoveryOfferThatIsNotAnsweredCountsAsAFileJob()
    {
        using var fixture = new WindowFixture
        {
            BeforeShow = w =>
            {
                w.RecoveryOffer = new RecoveryCoordinator();
                w.RecoveryProbe = new NoProcess();
            },
        };
        await LeftoverCopyAsync(AppFiles.Write.RecoveryFolderFor(fixture.SettingsFile), fixture.Folder);

        var window = fixture.Show();
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);
        Assert.True(((IUpdateHost)window).FileJobRunning());

        SaveHarness.Click(window, "PART_Cancel");
        await SaveHarness.AwaitAsync(window.RecoveryOfferTask!);
        Assert.False(((IUpdateHost)window).FileJobRunning());
    }

    private sealed class NoProcess : IProcessProbe
    {
        public DateTimeOffset? StartTimeOf(int processId) => null;
    }
}
