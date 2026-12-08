using Avalonia.Headless.XUnit;
using Raffica.Distribution.Updating;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

/// <summary>Start-cost guard of milestone 4.9: a window makes nothing of About, the default app or the update flow before the first sharp page or first use.</summary>
public sealed class StartupCreatesNoDistributionWorkTests
{
    [AvaloniaFact]
    public async Task StartupCreatesNoDistributionWork()
    {
        var made = 0;
        var reads = 0;
        var madeAtFirstPage = -1;
        var updateFlows = 0;
        var updateFlowsAtFirstPage = -1;
        var flowAtFirstPage = true;
        using var kit = new WriteUpdateKit();
        var clients = GitHubUpdateSource.ClientsCreated;
        using var fixture = new WindowFixture();
        fixture.BeforeShow = window =>
        {
            window.UpdateFlows = enabled =>
            {
                updateFlows++;
                return kit.Flow(WriteUpdateKit.UpdateDirectoryOf(fixture), enabled);
            };
            window.DefaultAppServices = () =>
            {
                made++;
                return new FakeDefaultAppService { Status = Raffica.Core.Distribution.DefaultAppStatus.IsDefault };
            };
            window.NoticesSource = () =>
            {
                reads++;
                return string.Empty;
            };

            // Read at the first sharp page, not after Show: in a warm process the page is drawn inside Show.
            window.FirstSharpPageDrawn += _ =>
            {
                madeAtFirstPage = made;
                updateFlowsAtFirstPage = updateFlows;
                flowAtFirstPage = window.DefaultAppFlowCreated || window.UpdateFlowCreated;
            };
        };

        fixture.Show(files: WindowFixture.Thesis);
        await WindowFixture.WaitAsync(() => madeAtFirstPage >= 0);
        await WindowFixture.WaitAsync(() => made == 1 && updateFlows == 1);

        Assert.Equal(0, madeAtFirstPage);
        Assert.Equal(0, updateFlowsAtFirstPage);
        Assert.False(flowAtFirstPage);
        Assert.Equal(0, reads);
        Assert.Equal(clients, GitHubUpdateSource.ClientsCreated);
    }
}
