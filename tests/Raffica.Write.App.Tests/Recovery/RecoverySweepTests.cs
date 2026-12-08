using Avalonia.Headless.XUnit;
using Raffica.Write.Recovery;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Recovery;

/// <summary>The sweep of what a crash leaves in the recovery folder (Task 7 of milestone 4.8): an aged DOCX with no sidecar and an aged temporary file go, nothing else does.</summary>
public sealed class RecoverySweepTests : IDisposable
{
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("raffica-sweep-").FullName;
    private readonly ManualRecoveryClock _clock = new() { Now = Now };

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private RecoveryStore Store => new(Path.Combine(_root, "recovery"));

    private static string Put(RecoveryStore store, string name, TimeSpan age, string content = "x")
    {
        store.EnsureFolder();
        var path = Path.Combine(store.Folder, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, (Now - age).UtcDateTime);
        return path;
    }

    private static string NewId() => RecoveryStore.NewId();

    [Fact]
    public void AnAgedOrphanDocxIsDeleted()
    {
        var store = Store;
        var orphan = Put(store, NewId() + ".docx", TimeSpan.FromHours(25));

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.Equal(1, deleted);
        Assert.False(File.Exists(orphan));
    }

    [Fact]
    public void AnAgedTempFileIsDeleted()
    {
        var store = Store;
        var docx = Put(store, ".pw-0123456789ab.tmp", TimeSpan.FromDays(3));
        var sidecar = Put(store, ".pw-fedcba987654.tmp", TimeSpan.FromHours(30));

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.Equal(2, deleted);
        Assert.False(File.Exists(docx));
        Assert.False(File.Exists(sidecar));
    }

    [Fact]
    public void AYoungOrphanIsKept()
    {
        var store = Store;
        var young = Put(store, NewId() + ".docx", TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59));
        var exactly = Put(store, NewId() + ".docx", Day);
        var tmp = Put(store, ".pw-0123456789ab.tmp", TimeSpan.FromMinutes(5));

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.Equal(0, deleted);
        Assert.True(File.Exists(young));
        Assert.True(File.Exists(exactly));
        Assert.True(File.Exists(tmp));
    }

    [Fact]
    public async Task ALiveOwnersEntryIsKept()
    {
        var store = Store;
        var id = NewId();
        var docx = Put(store, id + ".docx", TimeSpan.FromDays(10));
        await store.WriteSidecarAsync(new RecoveryEntry(id, "Untitled", null, Now - TimeSpan.FromDays(10), 1, Environment.ProcessId, Now - TimeSpan.FromDays(11)));
        File.SetLastWriteTimeUtc(Path.Combine(store.Folder, id + ".json"), (Now - TimeSpan.FromDays(10)).UtcDateTime);

        // A complete pair is an entry of the offer, never an orphan: the owner may be alive, and a dead owner's copy is offered at the next start.
        var deadId = NewId();
        var deadDocx = Put(store, deadId + ".docx", TimeSpan.FromDays(10));
        await store.WriteSidecarAsync(new RecoveryEntry(deadId, "Untitled", null, Now - TimeSpan.FromDays(10), 1, 999_999, Now - TimeSpan.FromDays(11)));

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.Equal(0, deleted);
        Assert.True(File.Exists(docx));
        Assert.True(File.Exists(deadDocx));
        Assert.Equal(2, store.List().Entries.Count);
    }

    [Fact]
    public void ADocxWhoseSidecarCannotBeReadIsKeptWithItsSidecar()
    {
        var store = Store;
        var id = NewId();
        var docx = Put(store, id + ".docx", TimeSpan.FromDays(10));
        var sidecar = Put(store, id + ".json", TimeSpan.FromDays(10), "{ not json");

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.Equal(0, deleted);
        Assert.True(File.Exists(docx));
        Assert.True(File.Exists(sidecar));
    }

    [Fact]
    public void AForeignFileInTheFolderIsKept()
    {
        var store = Store;
        var id = NewId();
        var old = TimeSpan.FromDays(30);
        var kept = new List<string>
        {
            Put(store, "notes.docx", old),
            Put(store, id.ToUpperInvariant() + ".docx", old),
            Put(store, id[..31] + ".docx", old),
            Put(store, id + "0.docx", old),
            Put(store, id + ".docx.bak", old),
            Put(store, id + ".DOCX", old),
            Put(store, "g" + id[1..] + ".docx", old),
            Put(store, ".pw-0123456789a.tmp", old),
            Put(store, ".pw-0123456789abc.tmp", old),
            Put(store, ".pw-0123456789AB.tmp", old),
            Put(store, ".pw-0123456789ab.tmp.old", old),
            Put(store, ".pw-0123456789ab.old", old),
            Put(store, "pw-0123456789ab.tmp", old),
            Put(store, "thesis.pw-0123456789ab.tmp", old),
            Put(store, id + ".json", old),
            Put(store, "crash.log", old),
        };
        var folder = Path.Combine(store.Folder, NewId() + ".docx");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "inside.txt"), "x");
        Directory.SetLastWriteTimeUtc(folder, (Now - old).UtcDateTime);

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.Equal(0, deleted);
        Assert.All(kept, path => Assert.True(File.Exists(path), path));
        Assert.True(File.Exists(Path.Combine(folder, "inside.txt")));
    }

    [Fact]
    public void AYoungDocxWhoseSidecarFollowsIsNeverSwept()
    {
        // The copy being written: its DOCX is in place and the sidecar follows. A young DOCX is never swept.
        var store = Store;
        var docx = Put(store, NewId() + ".docx", TimeSpan.FromSeconds(2));

        Assert.Equal(0, store.SweepOrphans(Day, _clock));
        Assert.True(File.Exists(docx));
    }

    [Fact]
    public void TheSweepNeverThrows()
    {
        // No folder at all.
        Assert.Equal(0, Store.SweepOrphans(Day, _clock));
        Assert.False(Directory.Exists(Store.Folder));

        // A folder that is a file.
        var asFile = Path.Combine(_root, "afile");
        File.WriteAllText(asFile, "x");
        Assert.Equal(0, new RecoveryStore(asFile).SweepOrphans(Day, _clock));

        // A clock that fails, and a negative or silly age.
        var store = Store;
        var orphan = Put(store, NewId() + ".docx", TimeSpan.FromDays(9));
        Assert.Equal(0, store.SweepOrphans(Day, new ThrowingClock()));
        Assert.True(File.Exists(orphan));
        Assert.Equal(0, store.SweepOrphans(TimeSpan.FromDays(-1), _clock));
        Assert.True(File.Exists(orphan));
        Assert.Equal(0, store.SweepOrphans(TimeSpan.MaxValue, _clock));
        Assert.True(File.Exists(orphan));
    }

    [Fact]
    public void AFileThatCannotBeDeletedIsLeftAndTheOthersAreStillSwept()
    {
        var store = Store;
        var locked = Put(store, NewId() + ".docx", TimeSpan.FromDays(9));
        var other = Put(store, NewId() + ".docx", TimeSpan.FromDays(9));
        using var hold = OperatingSystem.IsWindows() ? new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None) : null;

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.False(File.Exists(other));
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 2, deleted);
        Assert.Equal(OperatingSystem.IsWindows(), File.Exists(locked));
    }

    [Fact]
    public void TheSweepDeletesAnOrphanWhateverItHolds()
    {
        var store = Store;
        Put(store, NewId() + ".docx", TimeSpan.FromDays(40), "ZXQSECRET");
        Put(store, NewId() + ".docx", TimeSpan.FromDays(40), "ZXQSECRET");

        var deleted = store.SweepOrphans(Day, _clock);

        Assert.Equal(2, deleted);
        Assert.Empty(Directory.EnumerateFiles(store.Folder));
    }

    private sealed class ThrowingClock : IRecoveryClock
    {
        public DateTimeOffset UtcNow => throw new InvalidOperationException("no time");

        public IDisposable Every(TimeSpan interval, Action tick) => throw new InvalidOperationException("no beat");
    }

    // The window: the sweep belongs after the offer, once per process, and never before it.

    private static async Task WaitForSweepAsync(WriteWindow window)
    {
        await WindowFixture.WaitAsync(() => window.RecoverySweepTask is not null);
        await SaveHarness.AwaitAsync(window.RecoverySweepTask!);
    }

    [AvaloniaFact]
    public async Task TheWindowSweepsOnceAfterTheOffer()
    {
        using var fixture = new WindowFixture();
        var store = new RecoveryStore(Path.Combine(fixture.Folder, "recovery"));
        var orphan = Put(store, NewId() + ".docx", TimeSpan.FromDays(3));
        var clock = new ManualRecoveryClock { Now = Now };
        File.SetLastWriteTimeUtc(orphan, (Now - TimeSpan.FromDays(3)).UtcDateTime);
        var coordinator = new RecoveryCoordinator();
        fixture.BeforeShow = window =>
        {
            window.RecoveryClockFactory = () => clock;
            window.RecoveryOffer = coordinator;
        };

        var window = fixture.Show();
        await WaitForSweepAsync(window);

        Assert.False(File.Exists(orphan));
        Assert.Equal(1, window.RecoverySwept);

        // A second window asks again: the offer was once per process and so is the sweep.
        var second = fixture.Show();
        await Task.Delay(100);
        WindowFixture.Pump();
        Assert.Null(second.RecoverySweepTask);
    }

    [AvaloniaFact]
    public async Task StartupCreatesNoSweepWork()
    {
        using var fixture = new WindowFixture();
        var store = new RecoveryStore(Path.Combine(fixture.Folder, "recovery"));
        var orphan = Put(store, NewId() + ".docx", TimeSpan.FromDays(3));
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-3));
        var made = 0;
        fixture.BeforeShow = window => window.RecoveryClockFactory = () =>
        {
            made++;
            return new ManualRecoveryClock();
        };

        // No coordinator (a window that never offers): opening and viewing a file sweeps nothing.
        var window = fixture.Show();
        var tab = Assert.IsType<Raffica.Write.Documents.Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is not null);
        window.ActiveView!.ScrollByWheel(-3);
        WindowFixture.Pump();

        Assert.Null(window.RecoverySweepTask);
        Assert.Equal(0, made);
        Assert.True(File.Exists(orphan));

        // A measurement run with a coordinator never offers and never sweeps.
        var coordinator = new RecoveryCoordinator();
        var file = fixture.Copy(WindowFixture.Poi, "doc.docx");
        var options = WriteOptions.Parse(["--settings-file", fixture.SettingsFile, "--measure-startup", file]);
        var measuring = new WriteWindow(options, new Raffica.Shell.Frame.SettingsStore(fixture.SettingsFile).Load()) { RecoveryOffer = coordinator };
        try
        {
            measuring.RequestRecoveryOffer();
            WindowFixture.Pump();

            Assert.False(coordinator.WasOffered);
            Assert.Null(measuring.RecoverySweepTask);
            Assert.True(File.Exists(orphan));
        }
        finally
        {
            measuring.Close();
        }
    }

    [AvaloniaFact]
    public async Task AFailingClockFactoryDoesNotBreakTheOffer()
    {
        using var fixture = new WindowFixture();
        var coordinator = new RecoveryCoordinator();
        fixture.BeforeShow = window =>
        {
            window.RecoveryClockFactory = () => throw new InvalidOperationException("no clock");
            window.RecoveryOffer = coordinator;
        };

        var window = fixture.Show();

        // The offer of a window with no file starts after Opened, which the window raises a moment after Show.
        await WindowFixture.WaitAsync(() => window.RecoveryOfferTask is not null);
        await SaveHarness.AwaitAsync(window.RecoveryOfferTask!);

        Assert.True(coordinator.WasOffered);
        Assert.False(window.Host.IsOpen);
        Assert.True(window.RecoveryWiringFailures >= 1);
    }
}
