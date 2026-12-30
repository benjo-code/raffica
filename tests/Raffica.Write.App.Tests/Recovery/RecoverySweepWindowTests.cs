using Avalonia.Headless.XUnit;
using Raffica.Hosting.Recovery;
using Raffica.TestSupport;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Recovery;

/// <summary>The sweep of orphans as the window starts it: after the offer, once per process, never in a measurement run.</summary>
public sealed class RecoverySweepWindowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static string Put(RecoveryStore store, string name, TimeSpan age, string content = "x")
    {
        store.EnsureFolder();
        var path = Path.Combine(store.Folder, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, (Now - age).UtcDateTime);
        return path;
    }

    private static string NewId() => RecoveryStore.NewId();


    private static async Task WaitForSweepAsync(WriteWindow window)
    {
        await WindowFixture.WaitAsync(() => window.RecoverySweepTask is not null);
        await SaveHarness.AwaitAsync(window.RecoverySweepTask!);
    }

    [AvaloniaFact]
    public async Task TheWindowSweepsOnceAfterTheOffer()
    {
        using var fixture = new WindowFixture();
        var store = new RecoveryStore(Path.Combine(fixture.Folder, "recovery"), ".docx");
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
        var store = new RecoveryStore(Path.Combine(fixture.Folder, "recovery"), ".docx");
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
