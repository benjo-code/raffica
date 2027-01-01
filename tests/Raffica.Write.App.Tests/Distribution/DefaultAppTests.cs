using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Core.Distribution;
using Raffica.Core.Settings;
using Raffica.Distribution;
using Raffica.Distribution.Platform;
using Raffica.Distribution.Platform.MacOS;
using Raffica.Hosting;
using Raffica.Hosting.Recovery;
using Raffica.Write.Commands;
using Raffica.Write.Recovery;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Documents;
using Raffica.WriteApp.Tests.Recovery;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

public sealed class DefaultAppTests
{
    private static string Title => DistributionStrings.For(DistributionStrings.DefaultAppTitle, SuiteApp.Write);

    private static WriteSettings Stored(WindowFixture fixture) =>
        new WriteSettingsStore(AppFiles.Write.AppSettingsPathFor(fixture.SettingsFile)).Load();

    private static (WindowFixture Fixture, FakeDefaultAppService Service) With(FakeDefaultAppService? service = null)
    {
        var fake = service ?? new FakeDefaultAppService();
        var fixture = new WindowFixture { BeforeShow = window => window.DefaultAppServices = () => fake };
        return (fixture, fake);
    }

    [AvaloniaFact]
    public async Task OfferComesOncePerRunAndNotNowSnoozes30Days()
    {
        var (fixture, fake) = With();
        using var _ = fixture;
        var window = fixture.Show();
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);
        Assert.Equal(Title, window.Host.ActiveDialog!.Title);

        SaveHarness.Click(window, "PART_NotNow");
        var today = DateOnly.FromDateTime(DateTime.Now);
        Assert.Equal(today.AddDays(30), window.Settings.App.DefaultAppPromptSnoozedUntil);
        await window.Settings.FlushAsync();
        Assert.Equal(today.AddDays(30), Stored(fixture).DefaultAppPromptSnoozedUntil);

        // A tab's first page later in the same run asks nothing again. The "Not now" is over first, so it is not the snooze that keeps the card away.
        window.Settings.SnoozeDefaultAppPrompt(today.AddDays(-1));
        // Not awaited before the asserts: a second offer would wait for its card to be answered.
        var again = window.OfferDefaultAppAsync();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        WindowFixture.Pump();
        Assert.False(window.Host.IsOpen);
        Assert.Equal(1, fake.StatusCalls);
        await SaveHarness.AwaitAsync(again);
        Assert.Equal(0, fake.MakeCalls);
    }

    [AvaloniaFact]
    public async Task AFileIsOfferedAfterItsFirstSharpPage()
    {
        var (fixture, _) = With();
        using var __ = fixture;
        var pages = 0;
        var before = fixture.BeforeShow!;
        var openAtFirstPage = true;
        fixture.BeforeShow = window =>
        {
            before(window);
            window.FirstSharpPageDrawn += _ =>
            {
                pages++;
                openAtFirstPage = window.Host.IsOpen;
            };
        };
        var window = fixture.Show(files: WindowFixture.Poi);
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);
        Assert.True(pages > 0);
        Assert.False(openAtFirstPage);
        Assert.Equal(Title, window.Host.ActiveDialog!.Title);
    }

    [AvaloniaFact]
    public async Task TheRecoveryCardComesBeforeTheDefaultAppCard()
    {
        var (fixture, fake) = With();
        using var _ = fixture;
        var store = new RecoveryStore(AppFiles.Write.RecoveryFolderFor(fixture.SettingsFile), ".docx");
        var id = RecoveryStore.NewId();
        store.EnsureFolder();
        File.Copy(WindowFixture.Poi, store.CopyPathOf(id));
        await store.WriteSidecarAsync(new RecoveryEntry(id, "a.docx", null, DateTimeOffset.UtcNow.AddMinutes(-5), 10, 4_000_001, DateTimeOffset.UtcNow.AddHours(-1)));
        var before = fixture.BeforeShow!;
        fixture.BeforeShow = window =>
        {
            before(window);
            window.RecoveryOffer = new RecoveryCoordinator();
            window.RecoveryProbe = new NoProcess();
        };

        var window = fixture.Show();
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);
        Assert.Contains(window.Host.ActiveDialog!.GetVisualDescendants().OfType<Button>(), b => b.Name == "PART_Restore");
        Assert.Equal(0, fake.StatusCalls);

        SaveHarness.Click(window, "PART_Cancel");
        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog?.Title == Title);
    }

    private sealed class NoProcess : IProcessProbe
    {
        public DateTimeOffset? StartTimeOf(int processId) => null;
    }

    [AvaloniaFact]
    public async Task NeverInAMeasurementRun()
    {
        var (fixture, fake) = With();
        using var _ = fixture;
        fixture.MeasureSwitch = "--measure-startup";
        var made = 0;
        fixture.BeforeShow = window => window.DefaultAppServices = () =>
        {
            made++;
            return fake;
        };
        var window = fixture.Show(files: WindowFixture.Poi);
        await WindowFixture.WaitAsync(() => window.ActiveView is not null);
        await window.OfferDefaultAppAsync();
        window.MakeDefaultApp();
        WindowFixture.Pump();

        Assert.False(window.Host.IsOpen);
        Assert.False(window.DefaultAppFlowCreated);
        Assert.Equal(0, made);
        Assert.Equal(0, fake.StatusCalls);
    }

    [AvaloniaFact]
    public async Task TheCommandMakesTheDefaultAndTellsTheResult()
    {
        var (fixture, fake) = With(new FakeDefaultAppService { Status = DefaultAppStatus.IsDefault });
        using var _ = fixture;
        var window = fixture.Show();
        Assert.True(((Raffica.Write.Platform.MacOS.IWriteMenuWindow)window).CanRun(WriteCommandIds.MakeDefaultApp));

        window.RunCommand(WriteCommandIds.MakeDefaultApp);
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);

        Assert.Equal(1, fake.MakeCalls);
        Assert.Contains(DistributionStrings.For(DistributionStrings.DefaultAppDone, SuiteApp.Write), WindowFixture.CardTexts(window));
    }

    [AvaloniaFact]
    public async Task SettingsRowStoresAskOrNever()
    {
        var (fixture, fake) = With(new FakeDefaultAppService { Status = DefaultAppStatus.IsDefault });
        using var _ = fixture;
        var window = fixture.Show();

        CheckBox Box(string name) => window.Host.ActiveDialog!.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == name);

        window.Settings.Open();
        WindowFixture.Pump();
        Assert.True(Box("PART_DefaultAppAsk").IsChecked);
        Box("PART_DefaultAppAsk").IsChecked = false;
        SaveHarness.Click(window, "PART_Ok");
        await window.Settings.FlushAsync();
        Assert.Equal(DefaultAppPromptSetting.Never, Stored(fixture).DefaultAppPrompt);

        window.Settings.Open();
        WindowFixture.Pump();
        Assert.False(Box("PART_DefaultAppAsk").IsChecked);
        Box("PART_DefaultAppAsk").IsChecked = true;
        SaveHarness.Click(window, "PART_Ok");
        await window.Settings.FlushAsync();
        Assert.Equal(DefaultAppPromptSetting.Ask, Stored(fixture).DefaultAppPrompt);
        Assert.Equal(0, fake.MakeCalls);

        window.Settings.Open();
        WindowFixture.Pump();
        Box("PART_DefaultAppNow").IsChecked = true;
        SaveHarness.Click(window, "PART_Ok");
        await WindowFixture.WaitAsync(() => fake.MakeCalls == 1);
    }

    [AvaloniaTheory]
    [InlineData("/Volumes/Raffica Write/Raffica Write.app")]
    [InlineData("/private/var/folders/x/AppTranslocation/1234/d/Raffica Write.app")]
    public async Task MacImageOrTranslocatedCopyOffersNothing(string bundle)
    {
        var launchServices = new CountingLaunchServices();
        var service = new MacDefaultAppService(SuiteApp.Write, launchServices, bundle);
        Assert.False(service.IsSupported);
        using var fixture = new WindowFixture { BeforeShow = window => window.DefaultAppServices = () => service };
        var window = fixture.Show();

        // The window offers by itself once it has opened; the flow is made then and asks the system on the pool.
        await WindowFixture.WaitAsync(() => window.DefaultAppFlowCreated);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        WindowFixture.Pump();

        Assert.False(window.Host.IsOpen);
        Assert.Equal(0, launchServices.Calls);
    }

    private sealed class CountingLaunchServices : ILaunchServices
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public string? DefaultHandlerOf(string contentType)
        {
            Interlocked.Increment(ref _calls);
            return "com.example.other";
        }

        public int SetDefaultHandler(string contentType, string bundleId)
        {
            Interlocked.Increment(ref _calls);
            return 0;
        }
    }

    [Fact]
    public void RegistrationSwitchesParse()
    {
        Assert.Equal(RegistrationScope.User, WriteOptions.Parse(["--register-file-types=user"]).RegisterFileTypes);
        Assert.Equal(RegistrationScope.Machine, WriteOptions.Parse(["--unregister-file-types=machine"]).UnregisterFileTypes);
        Assert.Equal(RegistrationScope.User, WriteOptions.Parse(["--register-file-types=user"]).WithFiles(["a.docx"]).RegisterFileTypes);
        Assert.Equal(RegistrationScope.Machine, WriteOptions.Parse(["--unregister-file-types=machine"]).WithFiles(["a.docx"]).UnregisterFileTypes);
        Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--register-file-types"]));
        Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--register-file-types=all"]));
        Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--unregister-file-typesx=user"]));
    }

    [Fact]
    public void RegisterAndUnregisterCannotBeCombined() =>
        Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--register-file-types=user", "--unregister-file-types=user"]));

    [Fact]
    public void RegistrationRunsBeforeTheInstanceLock()
    {
        var source = File.ReadAllText(RepoPaths.Combine("src", "Raffica.Write", "Program.cs"));
        var registration = source.IndexOf("return RunRegistration(options);", StringComparison.Ordinal);
        Assert.InRange(registration, 0, source.IndexOf("SingleInstance.TryBecomePrimary", StringComparison.Ordinal));
        Assert.Contains("RegistrationCommand.Run(SuiteApp.Write,", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEarlierSettingsFileKeepsTheNewDefaults()
    {
        using var fixture = new WindowFixture();
        var path = fixture.Write("earlier.json", "{ \"DefaultView\": \"Writing\" }"u8.ToArray());

        var loaded = new WriteSettingsStore(path).Load();

        Assert.Equal(WriteView.Writing, loaded.DefaultView);
        Assert.Equal(DefaultAppPromptSetting.Ask, loaded.DefaultAppPrompt);
        Assert.Null(loaded.DefaultAppPromptSnoozedUntil);
        Assert.True(loaded.UpdateCheck);
    }

    [Fact]
    public void TheSettingsDefaultToAskAndRepairAnUnknownValue()
    {
        Assert.Equal(DefaultAppPromptSetting.Ask, WriteSettings.Default.DefaultAppPrompt);
        Assert.Null(WriteSettings.Default.DefaultAppPromptSnoozedUntil);
        Assert.True(WriteSettings.Default.UpdateCheck);
        Assert.Equal(DefaultAppPromptSetting.Ask, (WriteSettings.Default with { DefaultAppPrompt = (DefaultAppPromptSetting)42 }).Normalized().DefaultAppPrompt);
    }
}
