using Avalonia.Headless.XUnit;
using Raffica.Distribution.Updating;
using Raffica.WriteApp.Tests.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

/// <summary>Start-cost guard of milestone 4.9: a window makes nothing of About or the default app before the first sharp page or first use.</summary>
public sealed class StartupCreatesNoDistributionWorkTests
{
    [AvaloniaFact]
    public async Task StartupCreatesNoDistributionWork()
    {
        var made = 0;
        var reads = 0;
        var madeAtFirstPage = -1;
        var clients = GitHubUpdateSource.ClientsCreated;
        using var fixture = new WindowFixture
        {
            BeforeShow = window =>
            {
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
                window.FirstSharpPageDrawn += _ => madeAtFirstPage = made;
            },
        };

        var window = fixture.Show(files: WindowFixture.Thesis);
        Assert.False(window.DefaultAppFlowCreated);
        await WindowFixture.WaitAsync(() => madeAtFirstPage >= 0);
        await WindowFixture.WaitAsync(() => made == 1);

        Assert.Equal(0, madeAtFirstPage);
        Assert.Equal(0, reads);
        Assert.Equal(clients, GitHubUpdateSource.ClientsCreated);
    }
}
