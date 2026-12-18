using Raffica.Core.Settings;
using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Hosting.Tests;

/// <summary>The shell does not reference Core, so Start keeps its own pin limit: this keeps it equal to the limit of the recent list.</summary>
public sealed class StartPinLimitTests
{
    [Fact]
    public void TheShellPinLimitIsTheCoreLimit()
    {
        Assert.Equal(RecentFiles.MaxPinned, StartView.MaxPinned);
        Assert.Equal(20, StartView.MaxPinned);
    }
}
