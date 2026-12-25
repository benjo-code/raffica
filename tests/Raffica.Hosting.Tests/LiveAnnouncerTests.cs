using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Raffica.Hosting.Tests.Printing;
using Xunit;

namespace Raffica.Hosting.Tests;

/// <summary>The hidden live region: what a screen reader is told when the control itself exposes no text.</summary>
public sealed class LiveAnnouncerTests
{
    // The real first delay is 120 ms; a test that must see the state inside it makes it long, so that CPU load cannot let the timer fire early.
    private static readonly TimeSpan LongFirstDelay = TimeSpan.FromSeconds(1);

    [AvaloniaFact]
    public void NothingExistsBeforeTheFirstText()
    {
        var attached = new List<Control>();
        var announcer = new LiveAnnouncer(attached.Add);

        Assert.Equal(TimeSpan.FromMilliseconds(120), announcer.FirstDelay);
        Assert.False(announcer.Exists);
        Assert.Empty(attached);
        Assert.Equal(0, announcer.Count);
        Assert.Equal(0, announcer.Speaks);
        Assert.Null(announcer.Last);
        Assert.Null(announcer.RegionText);
    }

    [AvaloniaFact]
    public async Task TheFirstTextIsSpokenAfterTheDelayAndTheNewestWins()
    {
        var attached = new List<Control>();
        var announcer = new LiveAnnouncer(attached.Add) { FirstDelay = LongFirstDelay };

        announcer.Say("A1");
        announcer.Say("A2");

        // The region is there for a reader to find, and still empty.
        var region = Assert.Single(attached);
        Assert.True(announcer.Exists);
        Assert.Equal((2, 0, "A2"), (announcer.Count, announcer.Speaks, announcer.Last));
        Assert.Null(announcer.RegionText);

        await PrintCardHost.UntilAsync(() => announcer.Speaks > 0);
        Assert.Equal((2, 1, "A2"), (announcer.Count, announcer.Speaks, announcer.RegionText));

        // Only the first text waits, and the region is attached once.
        announcer.Say("A3");
        Assert.Equal((3, 2, "A3"), (announcer.Count, announcer.Speaks, announcer.RegionText));
        Assert.Same(region, Assert.Single(attached));
    }

    [AvaloniaFact]
    public void TheSameTextTwiceIsTwoChanges()
    {
        var attached = new List<Control>();
        var announcer = new LiveAnnouncer(attached.Add) { FirstDelay = TimeSpan.Zero };
        announcer.Say("l");
        var peer = ControlAutomationPeer.CreatePeerForElement(Assert.Single(attached));
        var names = new List<object?>();
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty)
            {
                names.Add(e.NewValue);
            }
        };

        announcer.Say("l");
        announcer.Say("l");

        Assert.Equal(["l ", "l"], names);
        Assert.Equal("l", announcer.RegionText);
        Assert.Equal(3, announcer.Speaks);
    }

    [AvaloniaFact]
    public void TheRegionIsOnePixelHiddenAndAnAssertiveTextElement()
    {
        var attached = new List<Control>();
        new LiveAnnouncer(attached.Add) { FirstDelay = TimeSpan.Zero }.Say("B7");
        var region = Assert.Single(attached);

        Assert.Equal((1d, 1d, 0d), (region.Width, region.Height, region.Opacity));
        Assert.False(region.Focusable);
        Assert.False(region.IsHitTestVisible);
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(region));
        var peer = ControlAutomationPeer.CreatePeerForElement(region);
        Assert.Equal(AutomationControlType.Text, peer.GetAutomationControlType());
        Assert.Equal("B7", peer.GetName());
    }

    [AvaloniaFact]
    public async Task AfterTheReleaseNothingIsSpoken()
    {
        var announcer = new LiveAnnouncer(_ => { }) { FirstDelay = TimeSpan.FromMilliseconds(20) };
        announcer.Say("A1");
        announcer.Release();

        // A timer that starts later and runs longer: once it has fired, the one of the first delay has too.
        var fired = false;
        DispatcherTimer.RunOnce(() => fired = true, TimeSpan.FromMilliseconds(40));
        await PrintCardHost.UntilAsync(() => fired);
        announcer.Say("A2");

        Assert.Equal(0, announcer.Speaks);
        Assert.Null(announcer.RegionText);
        Assert.Equal("A1", announcer.Last);
    }
}
