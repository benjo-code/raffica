using Raffica.Core.Distribution;

namespace Raffica.WriteApp.Tests.Distribution;

/// <summary>A default app service that answers what the test says and counts what it was asked; it starts no process and reads no registry.</summary>
internal sealed class FakeDefaultAppService : IDefaultAppService
{
    public bool IsSupported { get; init; } = true;

    public DefaultAppStatus Status { get; set; } = DefaultAppStatus.NotDefault;

    public int StatusCalls { get; private set; }

    public int MakeCalls { get; private set; }

    public Task<DefaultAppStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        StatusCalls++;
        return Task.FromResult(Status);
    }

    public Task<DefaultAppResult> MakeDefaultAsync(CancellationToken cancellationToken)
    {
        MakeCalls++;
        return Task.FromResult(DefaultAppResult.Done);
    }
}
