using Raffica.Core.Text;
using Raffica.Write.Links;
using Xunit;

namespace Raffica.WriteApp.Tests.Links;

/// <summary>What a typed address becomes before it is written (milestone 4.5c): the gate of Core after the two additions of the link card, nothing repaired silently.</summary>
public sealed class LinkAddressTests
{
    [Theory]
    [InlineData("https://example.org/page", "https://example.org/page")]
    [InlineData("  https://example.org/page  ", "https://example.org/page")]
    [InlineData("\thttp://example.org\r\n", "http://example.org")]
    [InlineData("www.example.org", "https://www.example.org")]
    [InlineData("  WWW.Example.org/a ", "https://WWW.Example.org/a")]
    [InlineData("a@b.org", "mailto:a@b.org")]
    [InlineData(" a@b.org ", "mailto:a@b.org")]
    [InlineData("a@b.org?subject=Hi", "mailto:a@b.org?subject=Hi")]
    [InlineData("mailto:a@b.org", "mailto:a@b.org")]
    [InlineData("https://example.org/%20x#part", "https://example.org/%20x#part")]
    [InlineData("example.org", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("https://example.org/a b", null)]
    [InlineData("www.exa mple.org", null)]
    [InlineData("a b@c.org", null)]
    [InlineData("www.", null)]
    [InlineData("  www.  ", null)]
    [InlineData("WWW.", null)]
    [InlineData("www./path", null)]
    [InlineData("www..", null)]
    [InlineData("www.?q=1", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("javascript:alert('a@b.org')", null)]
    [InlineData("file:///C:/secret.txt", null)]
    [InlineData("file://a@b.org/x", null)]
    [InlineData("ftp://example.org", null)]
    [InlineData("C:\\temp\\a@b.txt", null)]
    [InlineData("@example.org", null)]
    [InlineData("name@", null)]
    [InlineData("example.org/@someone", null)]
    [InlineData("https://", null)]
    public void TypedAddressesFollowTheGate(string typed, string? expected) => Assert.Equal(expected, LinkAddress.Normalize(typed)?.Url);

    [Fact]
    public void AnAddressOfThreeThousandCharactersIsRefusedAndTheLimitIsTheGates()
    {
        Assert.Null(LinkAddress.Normalize("https://example.org/" + new string('a', 3000)));
        Assert.Null(LinkAddress.Normalize("www.example.org/" + new string('a', 3000)));
        Assert.Null(LinkAddress.Normalize(new string('a', 3000) + "@example.org"));

        var longest = "https://example.org/" + new string('a', ExternalLink.MaxLength - "https://example.org/".Length);
        Assert.Equal(longest, LinkAddress.Normalize("  " + longest + "  ")!.Url);

        // The scheme added to a "www." address counts as well.
        Assert.Null(LinkAddress.Normalize("www.example.org/" + new string('a', ExternalLink.MaxLength - "www.example.org/".Length)));
    }
}
