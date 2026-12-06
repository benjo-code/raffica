using Avalonia.Headless.XUnit;
using Raffica.Write.Documents;
using Raffica.Write.Printing;
using Xunit;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>Start-cost guard of milestone 4.7: a window that opens a file and draws its first sharp page creates nothing of printing or export.</summary>
public sealed class StartupCreatesNoPrintOrExportWorkTests
{
    [AvaloniaFact]
    public async Task StartupCreatesNoPrintOrExportWork()
    {
        using var fixture = new WindowFixture();
        var taken = PrintSnapshot.Taken;
        var detached = PrintSnapshot.DetachedLayouts;
        var window = fixture.Show();

        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Thesis)).Tab;
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is { FirstSharpPageShown: true });
        window.ActiveView!.ScrollByWheel(-3);
        WindowFixture.Pump();

        Assert.Equal(taken, PrintSnapshot.Taken);
        Assert.Equal(detached, PrintSnapshot.DetachedLayouts);
        Assert.Null(window.ExportFlowIfCreated);
        Assert.Null(window.PrintFlowIfCreated);
        Assert.False(window.PrintServiceCreated);
    }
}
