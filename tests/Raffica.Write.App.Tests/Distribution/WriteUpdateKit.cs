using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Core.Distribution;
using Raffica.Core.Tests.Updates;
using Raffica.Core.Updates;
using Raffica.Distribution;
using Raffica.Distribution.Updating;
using Raffica.Hosting.Cards;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

/// <summary>An applier that records what the window had written when it was handed the update; it starts nothing.</summary>
internal sealed class RecordingApplier : IUpdateApplier
{
    public int Calls { get; private set; }

    public ApplyResult Result { get; set; } = ApplyResult.Restarting;

    public Action? OnApply { get; set; }

    public Task<ApplyResult> ApplyAsync(StagedUpdate staged, CancellationToken ct)
    {
        Calls++;
        OnApply?.Invoke();
        return Task.FromResult(Result);
    }
}

/// <summary>A signed release of the suite from a fake source, and Write flows whose files lie in a given update folder. Nothing touches the network.</summary>
internal sealed class WriteUpdateKit : IDisposable
{
    public FakeUpdateSource Source { get; } = new();

    public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

    public RecordingApplier Applier { get; } = new();

    public WriteUpdateKit()
    {
        var payload = RandomNumberGenerator.GetBytes(2000);
        var json = "{\"format\":1,\"version\":\"99.0.0\",\"files\":[{\"kind\":\"" + UpdateFileKinds.WindowsSetup + "\",\"name\":\"Raffica-99.0.0-win-x64-setup.exe\",\"size\":" + payload.Length
            + ",\"sha256\":\"" + Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant() + "\"}]}";
        Source.Documents = Source.Sign(Encoding.UTF8.GetBytes(json));
        Source.DownloadBytes = payload;
    }

    public static string UpdateDirectoryOf(WindowFixture fixture) => SuiteApp.Write.UpdateDirectory(fixture.Folder);

    public UpdateFlow Flow(string updateDirectory, Func<bool>? enabled = null)
    {
        Assert.True(UpdateVersion.TryParse("0.1.0", out var running));
        var checker = new UpdateChecker(Source, new UpdateStatusStore(Path.Combine(updateDirectory, UpdateStatusStore.FileName)), Clock, running, Source.Keys);
        return new UpdateFlow(SuiteApp.Write, checker, Source, Applier, PackageForm.WindowsInstaller, enabled ?? (() => true), Clock, updateDirectory);
    }

    public void Attach(WindowFixture fixture, WriteWindow window) => window.UpdateFlows = enabled => Flow(UpdateDirectoryOf(fixture), enabled);

    /// <summary>The command, then "Install and restart" on the offer; returns the task of the whole flow of cards.</summary>
    public static async Task<Task> ChooseInstallAsync(WriteWindow window)
    {
        var run = window.CheckForUpdatesAsync();
        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog?.Title == DistributionStrings.UpdateTitle);
        await Task.Delay(ArmingLock.DelayMilliseconds + 100, TestContext.Current.CancellationToken);
        WindowFixture.Pump();
        ClickIn(window, "PART_Install");
        return run;
    }

    public static void ClickIn(WriteWindow window, string name)
    {
        window.Host.ActiveDialog!.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
    }

    /// <summary>Waits for the "Save changes?" card of the document <paramref name="title"/> and answers it.</summary>
    public static async Task AnswerAsync(WriteWindow window, string title, string button)
    {
        await WindowFixture.WaitAsync(() => window.Host.IsOpen && window.Host.ActiveDialog!.Title == ShellStrings.UnsavedTitle
            && WindowFixture.CardTexts(window).Contains(ShellStrings.UnsavedMessage(title)));
        SaveHarness.Click(window, button);
    }

    public void Dispose() => Source.Dispose();
}
