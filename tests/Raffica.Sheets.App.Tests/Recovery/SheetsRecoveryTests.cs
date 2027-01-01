using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Hosting;
using Raffica.Hosting.Recovery;
using Raffica.Hosting.Saving;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Localization;
using Raffica.TestSupport;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Recovery;

/// <summary>The recovery copies of a window: when there is one and when it goes, and what is made of those that a crash left.</summary>
public sealed class SheetsRecoveryTests : IDisposable
{
    private const int LivePid = 4_000_002;
    private static readonly DateTimeOffset s_started = new(2026, 11, 17, 8, 0, 0, TimeSpan.Zero);

    private readonly WindowFixture _fixture = new();
    private readonly ManualRecoveryClock _clock = new();
    private readonly RecoveryCoordinator _coordinator = new();
    private readonly Probe _probe = new();
    private readonly ManualResetEventSlim _begun = new();
    private int _copies;

    // Told by the thread that writes a copy, before it begins.
    private Action<CancellationToken>? _beforeCopy;

    public SheetsRecoveryTests() => _fixture.BeforeShow = window =>
    {
        window.RecoveryClockFactory = () => _clock;
        window.RecoveryProbe = _probe;
        window.RecoveryOffer = _coordinator;
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RecoveryStore Store => StoreOf(AppFiles.Sheets);

    public void Dispose()
    {
        _fixture.Dispose();
        _begun.Dispose();
    }

    private RecoveryStore StoreOf(AppFiles app) => new(app.RecoveryFolderFor(_fixture.SettingsFile), app.RecoveryExtension);

    private async Task<EditedSheet> OpenAsync(byte[]? content = null)
    {
        var sheet = await EditedSheet.OpenAsync(_fixture, content ?? SampleFiles.Workbook(3), seams: new SessionSeams
        {
            BeforeCopy = token =>
            {
                Interlocked.Increment(ref _copies);
                _beforeCopy?.Invoke(token);
            },
        });

        // The offer comes behind the first picture and finds nothing.
        await WaitAsync(() => sheet.Window.RecoveryOfferTask is { IsCompleted: true });
        return sheet;
    }

    private static async Task EnterAsync(EditedSheet sheet, string cell, string text)
    {
        sheet.GoTo(cell);
        sheet.Type(text);
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
    }

    private async Task BeatAsync(SheetsWindow window)
    {
        _clock.Fire();
        await WaitAsync(() => window.Autosave!.WhenIdleAsync().IsCompleted);
        Assert.Equal((0, 0), (window.Autosave!.FailureCount, window.RecoveryWiringFailures));
    }

    private static double? NumberIn(string path, string cell)
    {
        using var file = XlsxFile.Open(path);
        file.ReadAll(Token);
        return file.Workbook.Sheets[0].Cells.Get(SheetKit.Cell(cell).Row, SheetKit.Cell(cell).Col).Number;
    }

    private static async Task AnswerAsync(SheetsWindow window, string title, string button)
    {
        await WaitAsync(() => window.Host.ActiveDialog?.Title == title);
        var part = Named<Button>(Card(window), button);
        await WaitAsync(() => part.IsEffectivelyEnabled);
        Click(part);
    }

    private static string[] TextsOf(SheetsWindow window) => [.. Card(window).GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    private string[] Ids(AppFiles? app = null) => [.. StoreOf(app ?? AppFiles.Sheets).List().Entries.Select(e => e.Id).Order(StringComparer.Ordinal)];

    /// <summary>A copy as a crash left it.</summary>
    private async Task<RecoveryEntry> LeaveAsync(string? originalPath, byte[]? content = null, int pid = 4_000_001, string title = "Untitled", int minutesAgo = 5, AppFiles? app = null)
    {
        var store = StoreOf(app ?? AppFiles.Sheets);
        var id = RecoveryStore.NewId();
        store.EnsureFolder();
        await File.WriteAllBytesAsync(store.CopyPathOf(id), content ?? SampleFiles.Workbook(3), Token);
        var entry = new RecoveryEntry(id, title, originalPath, DateTimeOffset.UtcNow.AddMinutes(-minutesAgo), 10, pid, s_started);
        await store.WriteSidecarAsync(entry);
        return entry;
    }

    private async Task<SheetsWindow> RestoreAsync()
    {
        var window = _fixture.Show();
        await AnswerAsync(window, ShellStrings.RecoveryTitle, "PART_Restore");
        await WaitAsync(() => window.RecoveryOfferTask is { IsCompleted: true });
        Layout(window);
        return window;
    }

    // ---- while a workbook is open ----

    [AvaloniaFact]
    public async Task AChangedWorkbookHasOneCopyThatFollowsIt()
    {
        var sheet = await OpenAsync();
        var path = sheet.Tab.Path!;
        var content = await File.ReadAllBytesAsync(path, Token);
        await EnterAsync(sheet, "A1", "10");
        Assert.Equal(TimeSpan.FromSeconds(30), _clock.Interval);
        await BeatAsync(sheet.Window);
        var entry = Assert.Single(Store.List().Entries);
        Assert.Equal(("a.xlsx", path, Environment.ProcessId), (entry.Title, entry.OriginalPath, entry.OwnerProcessId));
        Assert.Equal(10, NumberIn(Store.CopyPathOf(entry.Id), "A1"));

        // Without another change there is no other copy, and one that was taken back leaves none.
        _clock.Now = DateTimeOffset.UtcNow.AddHours(1);
        await BeatAsync(sheet.Window);
        Assert.Equal(1, _copies);
        await EnterAsync(sheet, "A1", "20");
        await BeatAsync(sheet.Window);
        Assert.Equal((2, 20), (_copies, NumberIn(Store.CopyPathOf(entry.Id), "A1")));
        Assert.Equal([entry.Id], Ids());
        Assert.Equal(content, await File.ReadAllBytesAsync(path, Token));
        sheet.Window.RunCommand(SheetsCommandIds.Undo);
        sheet.Window.RunCommand(SheetsCommandIds.Undo);
        await sheet.SettleAsync();
        await WaitAsync(() => !sheet.Tab.IsDirty);
        Assert.Empty(Directory.EnumerateFiles(Store.Folder));
    }

    [AvaloniaFact]
    public async Task AnOpenedCsvHasNoCopyUntilItIsEdited()
    {
        var sheet = await EditedSheet.OpenTextAsync(_fixture);
        var window = sheet.Window;
        Assert.Null(window.Autosave);

        // Other options read it again, which is no change either.
        await sheet.Tab.ReopenCsvAsync(sheet.Tab.Session.Csv!.Options with { Separator = ',' });
        await sheet.SettleAsync();
        Assert.Null(window.Autosave);
        Assert.False(Directory.Exists(window.RecoveryFolder));
        await sheet.Tab.ReopenCsvAsync(sheet.Tab.Session.Csv!.Options with { Separator = ';' });
        await sheet.SettleAsync();

        await EnterAsync(sheet, "A2", "10");
        await BeatAsync(window);
        var entry = Assert.Single(Store.List().Entries);
        Assert.Equal((sheet.Tab.Path, 10, 2), (entry.OriginalPath, NumberIn(Store.CopyPathOf(entry.Id), "A2"), NumberIn(Store.CopyPathOf(entry.Id), "A3")));
    }

    // Its rest would be missing, and nobody would see that in the copy.
    [AvaloniaFact]
    public async Task APartOfATextFileIsNotCopied()
    {
        var path = _fixture.NewFile("a.csv", SampleFiles.Records(10));
        using var session = await WorkbookSession.OpenAsync(path, isCsv: true, new CsvOptions(MaxRows: 3), CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), Token);
        await WaitAsync(() => session.IsIdle);
        using var tab = new SheetsTab(path, "a.csv", session, (_, _, _, _) => throw new InvalidOperationException(), SheetKit.Shaper(), static (run, after) => Avalonia.Threading.DispatcherTimer.RunOnce(run, after));
        Assert.Equal(SnapshotSkip.Prefix, new SheetsRecoverySubject(tab).CannotSnapshotNow);
        tab.Dispose();
        Assert.Equal(SnapshotSkip.Disposed, new SheetsRecoverySubject(tab).CannotSnapshotNow);
    }

    [AvaloniaFact]
    public async Task ALargeWorkbookIsNotCopiedAllTheTime()
    {
        var sheet = await OpenAsync();
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        _clock.Now = now;

        // A copy that takes 0.4 seconds has a pause of four: a beat after 3.9 leaves it out.
        _beforeCopy = _ => Thread.Sleep(400);
        await EnterAsync(sheet, "A1", "10");
        await BeatAsync(sheet.Window);
        Assert.Equal(1, _copies);
        await EnterAsync(sheet, "A1", "20");
        _clock.Now = now.AddSeconds(3.9);
        await BeatAsync(sheet.Window);
        sheet.Window.Autosave!.TickNow();
        await WaitAsync(() => sheet.Window.Autosave.WhenIdleAsync().IsCompleted);
        Assert.Equal((1, 10), (_copies, NumberIn(Store.CopyPathOf(Ids()[0]), "A1")));

        // Nothing is forgotten: once the pause is over the last state is copied.
        _clock.Now = now.AddHours(1);
        await BeatAsync(sheet.Window);
        Assert.Equal((2, 20), (_copies, NumberIn(Store.CopyPathOf(Ids()[0]), "A1")));
    }

    // Behind a long edit the copy waits for the worker, which says nothing about how long the next one takes.
    [AvaloniaFact]
    public async Task TheWaitForTheWorkerIsNoPartOfACopy()
    {
        var sheet = await OpenAsync();
        await EnterAsync(sheet, "A1", "10");
        var subject = new SheetsRecoverySubject(sheet.Tab);
        Assert.Equal(TimeSpan.Zero, subject.MinimumPause);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        Store.EnsureFolder();
        var copy = subject.WriteAsync(Store.CopyPathOf(subject.Id), Token);
        await Task.Delay(2000, Token);
        Assert.False(copy.IsCompleted);
        gate.Set();
        Assert.Null((await copy.WaitAsync(TimeSpan.FromSeconds(60), Token)).Skipped);

        // Ten times the wait would be twenty seconds.
        Assert.InRange(subject.MinimumPause, TimeSpan.FromTicks(1), TimeSpan.FromSeconds(15));
    }

    [AvaloniaFact]
    public async Task ASavedWorkbookHasNoCopy()
    {
        var sheet = await OpenAsync();
        await EnterAsync(sheet, "A1", "10");
        await BeatAsync(sheet.Window);
        Assert.Single(Ids());

        // The second one is being written when the save begins, which gives it up.
        _clock.Now = DateTimeOffset.UtcNow.AddHours(1);
        _beforeCopy = token =>
        {
            _begun.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(60));
        };
        await EnterAsync(sheet, "A1", "20");
        _clock.Fire();
        await WaitAsync(() => _begun.IsSet);
        sheet.Window.RunCommand(SheetsCommandIds.Save);
        await WaitAsync(() => !sheet.Tab.IsDirty && !sheet.Tab.IsSaving && sheet.Window.Autosave!.WhenIdleAsync().IsCompleted);
        Assert.Equal((20, 0), (NumberIn(sheet.Tab.Path!, "A1"), sheet.Window.Autosave!.FailureCount));
        Assert.Empty(Directory.EnumerateFiles(Store.Folder));

        // The next change has one again.
        _beforeCopy = null;
        await EnterAsync(sheet, "A1", "30");
        await BeatAsync(sheet.Window);
        Assert.Equal(30, NumberIn(Store.CopyPathOf(Assert.Single(Ids())), "A1"));
    }

    // Both when the copy is there and when it is being written as the question is answered. A tab goes at once and its copy a moment later. The window, with which the app can end, waits for
    // the copy, also for that of a tab that was closed before.
    [AvaloniaTheory]
    [InlineData("chip", false)]
    [InlineData("chip", true)]
    [InlineData("window", false)]
    [InlineData("window", true)]
    [InlineData("chip and window", true)]
    public async Task ACopyStaysAfterCancelAndGoesWithDontSave(string way, bool isBeingWritten)
    {
        using var mayEnd = new ManualResetEventSlim();
        var sheet = await OpenAsync();
        var window = sheet.Window;
        await EnterAsync(sheet, "A1", "10");
        await BeatAsync(window);
        await LeaveAsync();
        await AnswerAsync(window, ShellStrings.UnsavedTitle, "PART_Cancel");
        Assert.Single(Ids());
        await EnterAsync(sheet, "A1", "20");
        _clock.Now = DateTimeOffset.UtcNow.AddHours(1);
        if (isBeingWritten)
        {
            _beforeCopy = token =>
            {
                _begun.Set();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(60));

                // It takes a moment to end, and longer than a tab takes to go that does not wait for it.
                _ = way == "chip" ? mayEnd.Wait(TimeSpan.FromMilliseconds(800), CancellationToken.None) : mayEnd.Wait(200, CancellationToken.None);
            };
            _clock.Fire();
            await WaitAsync(() => _begun.IsSet);
        }

        await LeaveAsync();
        var left = -1;
        window.Workspace.TabsChanged += _ => Avalonia.Threading.Dispatcher.UIThread.Post(
            () =>
            {
                if (way == "chip and window")
                {
                    window.Close();
                }
                else
                {
                    left = Directory.EnumerateFiles(Store.Folder).Count();
                }
            },
            Avalonia.Threading.DispatcherPriority.Send);
        window.Closed += (_, _) => left = Directory.EnumerateFiles(Store.Folder).Count();
        await AnswerAsync(window, ShellStrings.UnsavedTitle, "PART_DontSave");
        await WaitAsync(() => left >= 0);
        if (way == "chip and window")
        {
            await WaitAsync(() => _clock.Stopped);
        }

        // The tab has gone while its copy is still being written, beside the one before.
        Assert.Equal(way == "chip" && isBeingWritten ? 2 : 0, left);
        mayEnd.Set();
        await WaitAsync(() => window.Autosave!.WhenIdleAsync().IsCompleted);
        Assert.Empty(Directory.EnumerateFiles(Store.Folder));
        Assert.Equal(way != "chip", _clock.Stopped);

        Task LeaveAsync()
        {
            if (way == "window")
            {
                window.Close();
            }
            else
            {
                window.RunCommand(SheetsCommandIds.CloseTab);
            }

            return Task.CompletedTask;
        }
    }

    // The tab, or the window with it, goes without a question.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyStaysWhenNobodyWasAsked(bool isWindow)
    {
        var sheet = await OpenAsync();
        var window = sheet.Window;
        await EnterAsync(sheet, "A1", "10");
        await BeatAsync(window);
        if (isWindow)
        {
            // As when the system takes it away: there is no Closing before it.
            var isClosed = false;
            window.Closed += (_, _) => isClosed = true;
            ((IDisposable)window.PlatformImpl!).Dispose();
            Assert.Equal((true, false, true), (isClosed, window.IsClosing, _clock.Stopped));
        }
        else
        {
            sheet.Tab.Dispose();
            await BeatAsync(window);
        }

        Assert.Single(Ids());
    }

    [AvaloniaFact]
    public async Task TheSettingEndsAndBeginsTheCopies()
    {
        var sheet = await OpenAsync();
        await EnterAsync(sheet, "A1", "10");
        Choose(false);
        await BeatAsync(sheet.Window);
        Assert.Equal(0, _copies);
        Choose(true);
        await BeatAsync(sheet.Window);
        Assert.Single(Ids());

        void Choose(bool isOn)
        {
            sheet.Window.RunCommand(SheetsCommandIds.Settings);
            Named<CheckBox>(Card(sheet.Window), "PART_Autosave").IsChecked = isOn;
            Click(Named<Button>(Card(sheet.Window), "PART_Ok"));
        }
    }

    // ---- what a crash left ----

    [AvaloniaTheory]
    [InlineData("PART_Restore")]
    [InlineData("PART_Discard")]
    [InlineData("PART_Cancel")]
    [InlineData("Escape")]
    public async Task RestoreDiscardAndLater(string answer)
    {
        var old = Path.Combine(_fixture.Folder, "old");
        var budget = await LeaveAsync(Path.Combine(old, "Budget.xlsx"), SampleFiles.Workbook(4), title: "Budget.xlsx", minutesAgo: 3);
        var list = await LeaveAsync(Path.Combine(old, "list.csv"), title: "list.csv", minutesAgo: 2);
        var none = await LeaveAsync(null, minutesAgo: 1);
        var live = await LeaveAsync(Path.Combine(old, "live.xlsx"), pid: LivePid, title: "live.xlsx");
        string[] offered = [.. new[] { budget.Id, list.Id, none.Id }.Order(StringComparer.Ordinal)];
        var window = _fixture.Show();
        await WaitAsync(() => window.Host.IsOpen);
        var texts = TextsOf(window);
        Assert.Contains(texts, t => t.Contains("Raffica Sheets", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.StartsWith("Budget.xlsx", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.StartsWith("live.xlsx", StringComparison.Ordinal));
        if (answer == "Escape")
        {
            Press(window, PhysicalKey.Escape);
        }
        else
        {
            await AnswerAsync(window, ShellStrings.RecoveryTitle, answer);
        }

        await WaitAsync(() => window.RecoveryOfferTask is { IsCompleted: true });
        if (answer != "PART_Restore")
        {
            Assert.Empty(window.Workspace.Tabs);
            Assert.True(window.IsStartShown);
            Assert.Null(window.Autosave);
            Assert.Equal(answer == "PART_Discard" ? [live.Id] : [.. offered.Append(live.Id).Order(StringComparer.Ordinal)], Ids());
            return;
        }

        // The newest first, as the card lists them.
        Assert.Equal(
            [("Untitled", "Untitled.xlsx", null), ("list.csv", "list.xlsx", list.OriginalPath), ("Budget.xlsx", "Budget.xlsx", budget.OriginalPath)],
            window.Workspace.Tabs.Select(t => (t.Title, t.SuggestedName, t.RestoredFrom)));
        Assert.All(window.Workspace.Tabs, tab => Assert.Equal((null, true, true, true), (tab.Path, tab.IsDirty, tab.Chip.IsDirty, tab.NeedsName)));
        await WaitAsync(() => window.Workspace.Tabs.All(t => t.Session.IsIdle));
        Assert.Equal(4, window.Workspace.Tabs[2].Session.Scene(Nth(0))!.Sheet.Cells.Get(3, 0).Number);

        // The copies are those of the workbooks now: the next beat writes them again in the same place, under this process.
        await BeatAsync(window);
        Assert.Equal([.. offered.Append(live.Id).Order(StringComparer.Ordinal)], Ids());
        Assert.Equal(3, Store.List().Entries.Count(e => e.OwnerProcessId == Environment.ProcessId));
        Assert.Equal(budget.OriginalPath, Store.List().Entries.Single(e => e.Id == budget.Id).OriginalPath);
        Assert.False(Directory.Exists(old));
    }

    [AvaloniaTheory]
    [InlineData("PART_Save")]
    [InlineData("PART_DontSave")]
    [InlineData("PART_Cancel")]
    public async Task ARestoredWorkbookKeepsItsCopyUntilItIsSavedOrDropped(string answer)
    {
        var entry = await LeaveAsync(Path.Combine(_fixture.Folder, "Budget.xlsx"));
        var window = await RestoreAsync();
        var target = Path.Combine(_fixture.Folder, "again.xlsx");
        var asked = new List<string>();
        window.SavePicker = tab =>
        {
            asked.Add(tab.SuggestedName);
            return Task.FromResult<SavePick?>(new SavePick(target, Existed: false));
        };
        Assert.Equal([entry.Id], Ids());
        window.RunCommand(SheetsCommandIds.CloseTab);
        await AnswerAsync(window, ShellStrings.UnsavedTitle, answer);
        await WaitAsync(() => !window.Host.IsOpen && (answer == "PART_Cancel" || window.Workspace.Tabs.Count == 0));
        Assert.Equal(answer == "PART_Cancel" ? [entry.Id] : [], Ids());
        Assert.Equal(answer == "PART_Save" ? ["Budget.xlsx"] : [], asked);
        Assert.Equal(answer == "PART_Save", File.Exists(target));
    }

    [AvaloniaFact]
    public async Task ASavedRestoredWorkbookHasAFileAndNoCopy()
    {
        await LeaveAsync(Path.Combine(_fixture.Folder, "Budget.xlsx"));
        var window = await RestoreAsync();
        var tab = window.Workspace.Active!;
        var target = Path.Combine(_fixture.Folder, "again.xlsx");
        window.SavePicker = _ => Task.FromResult<SavePick?>(new SavePick(target, Existed: false));
        window.RunCommand(SheetsCommandIds.Save);
        await WaitAsync(() => !tab.IsDirty && !tab.IsSaving);
        Assert.Equal((target, "again.xlsx", 3), (tab.Path, tab.SuggestedName, NumberIn(target, "A3")));
        Assert.Empty(Directory.EnumerateFiles(Store.Folder));
    }

    [AvaloniaFact]
    public async Task WriteAndSheetsOfferOnlyTheirOwn()
    {
        var document = await LeaveAsync(null, title: "letter.docx", app: AppFiles.Write);
        var workbook = await LeaveAsync(null, title: "Budget.xlsx");
        Assert.Equal([document.Id], Ids(AppFiles.Write));
        Assert.Equal([workbook.Id], Ids());
        var window = _fixture.Show();
        await WaitAsync(() => window.Host.IsOpen);
        Assert.DoesNotContain(TextsOf(window), t => t.StartsWith("letter.docx", StringComparison.Ordinal));
        await AnswerAsync(window, ShellStrings.RecoveryTitle, "PART_Discard");
        await WaitAsync(() => window.RecoveryOfferTask is { IsCompleted: true });

        // What Sheets discards and sweeps are its own files alone.
        window.RecoverySweepAge = TimeSpan.Zero;
        await window.RecoverySweepTask!.WaitAsync(TimeSpan.FromSeconds(60), Token);
        Assert.Empty(Ids());
        Assert.Equal([document.Id], Ids(AppFiles.Write));

        // And not even a copy of the other in the own folder is one.
        var stray = new RecoveryStore(Store.Folder, AppFiles.Write.RecoveryExtension);
        await File.WriteAllBytesAsync(stray.CopyPathOf(document.Id), [1], Token);
        await stray.WriteSidecarAsync(document);
        Assert.Empty(Ids());
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(7)]
    public async Task CopiesThatDoNotOpenAreSaidOnceAndKept(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await LeaveAsync(Path.Combine(_fixture.Folder, $"bad{i}.xlsx"), [1, 2, 3, 4]);
        }

        await LeaveAsync(Path.Combine(_fixture.Folder, "good.xlsx"));
        var window = _fixture.Show();
        await AnswerAsync(window, ShellStrings.RecoveryTitle, "PART_Restore");
        await WaitAsync(() => window.Host.ActiveDialog?.Title == (count == 1 ? SheetsStrings.RecoveryErrorTitle : SheetsStrings.RecoveryFailuresTitle));

        // Nothing here says that the file of that name is damaged.
        var texts = TextsOf(window);
        Assert.Contains(count == 1 ? SheetsStrings.RecoveryErrorReason : SheetsStrings.RecoveryFailuresMessage, texts);
        Assert.Contains($"bad{count - 1}.xlsx", texts);
        Click(Named<Button>(Card(window), "PART_Ok"));
        Assert.False(window.Host.IsOpen);
        Assert.Equal("good.xlsx", Assert.Single(window.Workspace.Tabs).Title);
        Assert.Equal(count + 1, Ids().Length);
    }

    // The first picture comes first, however long the file takes: until then nobody looks into the folder. Without a workbook there is nothing to wait for.
    [AvaloniaTheory]
    [InlineData("slow")]
    [InlineData("unreadable")]
    [InlineData("missing")]
    public async Task TheOfferComesBehindTheFirstPictureOrTheFailure(string file)
    {
        await LeaveAsync(null);
        using var read = new ManualResetEventSlim();
        _fixture.BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) =>
            WorkbookSession.OpenAsync(path, isCsv, csv, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), null, null, token, seams: new SessionSeams
            {
                BeforeScene = _ =>
                {
                    _begun.Set();
                    read.Wait(TimeSpan.FromSeconds(60), CancellationToken.None);
                    if (file == "unreadable")
                    {
                        throw new InvalidOperationException();
                    }
                },
            });
        var window = _fixture.Show(file == "missing" ? Path.Combine(_fixture.Folder, "missing.xlsx") : _fixture.NewFile("a.xlsx"));
        var wasDrawn = false;
        _probe.Asked = () => wasDrawn = window.Workspace.Active?.View.Cells.CellsDrawnAt > 0;
        if (file != "missing")
        {
            // The window does what it can at its start, and nothing of the workbook is there.
            await WaitAsync(() => _begun.IsSet);
            for (var i = 0; i < 30; i++)
            {
                await Task.Delay(10, Token);
                Pump();
            }

            Assert.Equal((null, 0), (window.RecoveryOfferTask, _probe.Calls));
            read.Set();
        }

        if (file != "slow")
        {
            await AnswerAsync(window, SheetsStrings.ErrorTitle, "PART_Ok");
        }

        await AnswerAsync(window, ShellStrings.RecoveryTitle, "PART_Cancel");
        Assert.Equal((1, file == "slow"), (_probe.Calls, wasDrawn));
    }

    [AvaloniaFact]
    public async Task ThereIsOneOfferInAProcess()
    {
        await LeaveAsync(null);
        var window = _fixture.Show();
        await AnswerAsync(window, ShellStrings.RecoveryTitle, "PART_Cancel");
        var next = await _fixture.ShowWithAsync(_fixture.NewFile("a.xlsx"));
        await WaitAsync(() => next.Workspace.Active!.View.Cells.IsFocused);
        Assert.Equal((false, null, 1), (next.Host.IsOpen, next.RecoveryOfferTask, _probe.Calls));
    }

    [AvaloniaFact]
    public async Task AMeasurementOffersAndCopiesNothing()
    {
        await LeaveAsync(null);
        _fixture.Arguments = ["--measure-startup"];
        var sheet = await EditedSheet.OpenAsync(_fixture, SampleFiles.Workbook(3));
        await EnterAsync(sheet, "A1", "10");
        Assert.True(sheet.Tab.IsDirty);
        Assert.Equal((false, null, null, 0), (_coordinator.WasOffered, sheet.Window.RecoveryOfferTask, sheet.Window.Autosave, _probe.Calls));
        Assert.Single(Ids());
    }

    [AvaloniaFact]
    public async Task AWindowThatClosesRestoresNothingAndSaysNothing()
    {
        var entry = await LeaveAsync(null);
        var window = _fixture.Show();
        await WaitAsync(() => window.Host.IsOpen);
        window.Close();
        Pump();
        Assert.False(window.IsVisible);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => window.OpenRecoveredAsync(entry));
        Assert.Equal([entry.Id], Ids());
    }

    // What a crash leaves in the middle of a write is no copy, and it would stay for good.
    [AvaloniaFact]
    public async Task WhatACrashLeftInTheMiddleOfAWriteIsSweptAway()
    {
        var kept = await LeaveAsync(null);
        var orphan = Store.CopyPathOf(RecoveryStore.NewId());
        await File.WriteAllBytesAsync(orphan, [1], Token);
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-2));
        var window = _fixture.Show();
        await AnswerAsync(window, ShellStrings.RecoveryTitle, "PART_Cancel");
        await WaitAsync(() => window.RecoverySweepTask is { IsCompleted: true });
        Assert.Equal((1, false), (await window.RecoverySweepTask!, File.Exists(orphan)));
        Assert.Equal([kept.Id], Ids());
    }

    private sealed class Probe : IProcessProbe
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        /// <summary>Called by the thread that looks into the folder.</summary>
        public Action? Asked { get; set; }

        public DateTimeOffset? StartTimeOf(int processId)
        {
            Interlocked.Increment(ref _calls);
            Asked?.Invoke();
            return processId == LivePid ? s_started : null;
        }
    }
}
