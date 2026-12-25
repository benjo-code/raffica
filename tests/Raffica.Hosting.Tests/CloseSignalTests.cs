using Xunit;

namespace Raffica.Hosting.Tests;

public sealed class CloseSignalTests
{
    [Fact]
    public void TheTokenIsCancelledOnceAndStaysUsable()
    {
        var signal = new CloseSignal();
        var token = signal.Token;
        var ended = 0;
        using var registration = token.Register(() => ended++);
        Assert.False(token.IsCancellationRequested);

        signal.Cancel();
        signal.Cancel();

        Assert.Equal(1, ended);
        Assert.True(token.IsCancellationRequested);
        Assert.Throws<OperationCanceledException>(token.ThrowIfCancellationRequested);
    }
}
