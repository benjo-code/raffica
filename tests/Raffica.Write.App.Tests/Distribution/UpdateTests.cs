using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Core.Distribution;
using Raffica.Core.Updates;
using Raffica.Distribution;
using Raffica.Distribution.Platform;
using Raffica.Distribution.Platform.MacOS;
using Raffica.Distribution.Platform.Windows;
using Raffica.Distribution.Updating;
using Raffica.Hosting;
using Raffica.Write.Commands;
using Raffica.Write.Platform.MacOS;
using Raffica.Write.Settings;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

public sealed class UpdateTests
{
    [AvaloniaFact]
    public async Task TheCheckComesAfterTheFirstSharpPageAndShowsTheTitleBarButton()
    {
        using var kit = new WriteUpdateKit();
        var made = 0;
        var madeAtFirstPage = -1;
        using var fixture = new WindowFixture();
        fixture.BeforeShow = w =>
        {
            w.UpdateFlows = enabled =>
            {
                made++;
                return kit.Flow(WriteUpdateKit.UpdateDirectoryOf(fixture), enabled);
            };
            w.FirstSharpPageDrawn += _ => madeAtFirstPage = made;
        };

        var window = fixture.Show(files: WindowFixture.Poi);
        await WindowFixture.WaitAsync(() => window.UpdateState.Stage == UpdateStage.Available);

        Assert.Equal(0, madeAtFirstPage);
        Assert.Equal(1, made);
        Assert.True(window.UpdateButton!.IsVisible);
        Assert.False(window.Host.IsOpen);
    }

    [AvaloniaTheory]
    [InlineData(false, null)]
    [InlineData(true, "--measure-startup")]
    public async Task NoCheckWhenSwitchedOffAndNeverWhenMeasuring(bool check, string? measure)
    {
        var made = 0;
        using var fixture = new WindowFixture { MeasureSwitch = measure };
        fixture.BeforeShow = w => w.UpdateFlows = _ =>
        {
            made++;
            throw new InvalidOperationException("no flow may be made");
        };

        var window = fixture.ShowWith(WriteSettings.Default with { Spelling = false, UpdateCheck = check }, files: WindowFixture.Poi);
        await WindowFixture.WaitAsync(() => window.ActiveView is not null);
        await window.CheckForUpdateAtStartAsync();
        if (measure is not null)
        {
            window.CheckForUpdates();
        }

        WindowFixture.Pump();
        Assert.Equal(0, made);
        Assert.False(window.UpdateFlowCreated);
    }

    [AvaloniaFact]
    public async Task TheCommandChecksAlsoWithTheBackgroundCheckOff()
    {
        using var kit = new WriteUpdateKit();
        using var fixture = new WindowFixture();
        var window = fixture.ShowWith(WriteSettings.Default with { UpdateCheck = false });
        kit.Attach(fixture, window);
        Assert.True(((IWriteMenuWindow)window).CanRun(WriteCommandIds.Update));

        window.RunCommand(WriteCommandIds.Update);

        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog?.Title == DistributionStrings.UpdateTitle);
    }

    [AvaloniaFact]
    public async Task SettingsRowStoresTheAutomaticCheck()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();

        window.Settings.Open();
        WindowFixture.Pump();
        var box = window.Host.ActiveDialog!.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "PART_UpdateCheck");
        Assert.True(box.IsChecked);
        box.IsChecked = false;
        SaveHarness.Click(window, "PART_Ok");
        await window.Settings.FlushAsync();

        Assert.False(window.Settings.App.UpdateCheck);
        Assert.False(new WriteSettingsStore(AppFiles.Write.AppSettingsPathFor(fixture.SettingsFile)).Load().UpdateCheck);
    }

    [AvaloniaFact]
    public async Task TheWindowAsksForRafficaPdfBeforeItUpdates()
    {
        using var kit = new WriteUpdateKit();
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        kit.Attach(fixture, window);
        var asked = new List<string>();
        window.UpdateProcesses = name =>
        {
            asked.Add(name);
            return [new ProcessFacts(null)];
        };

        var run = await WriteUpdateKit.ChooseInstallAsync(window);
        await WindowFixture.WaitAsync(() => window.Host.IsOpen && WindowFixture.CardTexts(window)
            .Contains(DistributionStrings.Fill(DistributionStrings.UpdateCloseOtherAppFormat, SuiteApp.Pdf.ProductName)));
        WriteUpdateKit.ClickIn(window, "PART_Ok");
        await SaveHarness.AwaitAsync(run);

        Assert.Equal([SuiteApp.Pdf.ExecutableName], asked);
        Assert.Equal(0, kit.Source.DownloadCalls);
    }

    [Fact]
    public async Task RunsFromTheImageRefusesWithRafficaWrite()
    {
        using var fixture = new WindowFixture();
        var updates = SuiteApp.Write.UpdateDirectory(fixture.Folder);
        var applier = new MacAppUpdater(new MacAppUpdaterSetup(
            SuiteApp.Write, "/Volumes/Raffica Write/Raffica Write.app", PackageForm.MacAppArm64, updates, [], default, 1, new NoRunner(), new NoStarter(), () => { }));
        Assert.True(UpdateVersion.TryParse("99.0.0", out var version));
        var file = new UpdateFile(SuiteApp.Write.MacArm64Kind, "RafficaWrite-99.0.0-macos-arm64.dmg", 1, new string('0', 64));

        var result = await applier.ApplyAsync(new StagedUpdate(updates, version, file, PackageForm.MacAppArm64), TestContext.Current.CancellationToken);

        Assert.False(result.IsRestarting);
        Assert.Contains("Raffica Write", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("PDF", result.Message, StringComparison.Ordinal);
    }

    private sealed class NoRunner : IProcessRunner
    {
        public Task<ProcessOutcome?> RunAsync(string file, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("nothing may run");
    }

    private sealed class NoStarter : IUpdateProcessStarter
    {
        public bool Start(string file, IReadOnlyList<string> arguments) => throw new InvalidOperationException("nothing may start");

        public Task WaitForExitAsync(int processId, TimeSpan timeout, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
