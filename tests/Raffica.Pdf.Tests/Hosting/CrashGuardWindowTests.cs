using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Raffica.Hosting.Crash;
using Raffica.Pdf.Tests.Viewing;
using Xunit;

namespace Raffica.Pdf.Tests.Hosting;

/// <summary>The crash guard in front of a real PDF window; the guard's own rules are pinned by the Hosting tests.</summary>
public sealed class CrashGuardWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-crash-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [AvaloniaFact]
    public async Task AFailingUiThreadDelegateLeavesTheWindowOpenTheOtherTabDirtyAndShowsOneCard()
    {
        using var window = WindowFixture.Create();
        var dirty = await window.OpenAsync("hello_world.pdf");
        dirty.MarkDirty();
        await window.OpenAsync("outline.pdf");
        var cards = 0;
        var exits = 0;
        var ui = Dispatcher.UIThread;
        CrashGuard? guard = null;
        guard = new CrashGuard(
            _folder,
            TimeProvider.System,
            _ =>
            {
                cards++;
                ui.Post(() => window.Window.ShowCrashCard(_folder, _ => { }, () => guard!.CardClosed()));
            },
            () => exits++);
        using var attached = CrashGuardHost.AttachUi(guard, ui);

        // The path a ribbon click takes: a delegate the dispatcher runs. No ribbon command throws on demand, so the delegate fails by itself.
        ui.Post(() => throw new InvalidOperationException(@"command failed for C:\Users\x\y.pdf"));
        ui.Post(() => throw new InvalidOperationException("second failure"));
        ViewFixture.Pump();

        Assert.True(window.Window.IsVisible);
        Assert.True(dirty.IsDirty);
        Assert.True(window.Window.Host.IsOpen);
        Assert.Equal(1, cards);
        Assert.Equal(2, window.Window.Workspace.Tabs.Count);
        var log = File.ReadAllText(Path.Combine(_folder, "crash.log"));
        Assert.DoesNotContain("y.pdf", log, StringComparison.Ordinal);
        Assert.Contains("second failure", log, StringComparison.Ordinal);
        Assert.Equal(0, exits);
    }
}
