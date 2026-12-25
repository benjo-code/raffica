using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Hosting.Tests;

/// <summary>The node that Windows needs before a live region is heard is made by a method inside Avalonia, so an update of Avalonia that moves it must fail here and not fall silent.</summary>
public sealed class ReaderNodeTests
{
    [AvaloniaFact]
    public void TheMethodOfAvaloniaThatMakesTheNodeIsThere()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "UI Automation exists on Windows only.");
        var peer = ControlAutomationPeer.CreatePeerForElement(new TextBlock());

        Assert.True(ReaderNode.Make(peer));
        Assert.True(ReaderNode.Make(peer));
    }
}
