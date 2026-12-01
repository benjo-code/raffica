using Xunit;

namespace Raffica.Hosting.Tests;

/// <summary>The gate of the system launcher. Only the way it would start the opener is checked here, nothing is started.</summary>
public sealed class SystemLauncherTests
{
    private const string Docs = "https://example.org/docs";

    [Fact]
    public void OnlyTheValidatedAddressesReachTheDefaultLauncherAndNothingIsRunWithoutAClick()
    {
        Assert.Null(SystemLauncher.CreateStartInfo(new Uri("javascript:alert(1)")));
        Assert.Null(SystemLauncher.CreateStartInfo(new Uri("file:///C:/x.exe")));
        Assert.Null(SystemLauncher.CreateStartInfo(new Uri("ftp://example.org/")));
        Assert.Null(SystemLauncher.CreateStartInfo(new Uri("https://example.org/a b", UriKind.Absolute)));

        var info = SystemLauncher.CreateStartInfo(new Uri(Docs))!;
        if (OperatingSystem.IsWindows())
        {
            Assert.True(info.UseShellExecute);
            Assert.Equal(Docs, info.FileName);
            Assert.Empty(info.Arguments);
        }
        else
        {
            Assert.False(info.UseShellExecute);
            Assert.Equal(Docs, Assert.Single(info.ArgumentList));
            Assert.Empty(info.Arguments);
        }

        // An address with characters that a shell would read as syntax stays one argument: the shape of the address is the gate.
        Assert.Null(SystemLauncher.CreateStartInfo(new Uri("https://example.org/x\" --some-flag \"")));
        var tricky = SystemLauncher.CreateStartInfo(new Uri("https://example.org/x?a=1&b=2;c=$(id)"));
        Assert.NotNull(tricky);
        Assert.Contains("$(id)", tricky!.UseShellExecute ? tricky.FileName : tricky.ArgumentList.Single(), StringComparison.Ordinal);
    }
}
