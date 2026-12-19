using System.Globalization;
using Raffica.Core.Saving;
using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>Start compares paths by Core's rule (<see cref="PathRules"/>), which the shell cannot reference.</summary>
public sealed class StartPathsTests
{
    private static readonly string[][] Pairs =
    [
        [@"C:\A\Bericht.pdf", @"c:\a\bericht.pdf"],
        ["/a/Bericht.pdf", "/a/bericht.pdf"],
        ["/Users/x/Bericht.pdf", "/Users/x/Bericht.pdf"],
        ["/x/\u00dcbersicht.pdf", "/x/U\u0308bersicht.pdf"],
        ["/x/\u00fcbersicht.pdf", "/x/U\u0308bersicht.pdf"],
        ["/x/\u00dcbersicht.pdf", "/x/Ubersicht.pdf"],
        ["/x/a.pdf", "/x/b.pdf"],
    ];

    [Fact]
    public void TheComparerOfStartAgreesWithPathRulesOnThisSystem()
    {
        foreach (var pair in Pairs)
        {
            var expected = PathRules.AreEqual(pair[0], pair[1]);
            Assert.True(expected == StartPaths.Comparer.Equals(pair[0], pair[1]), $"{pair[0]} | {pair[1]}");
            if (expected)
            {
                Assert.Equal(StartPaths.Comparer.GetHashCode(pair[0]), StartPaths.Comparer.GetHashCode(pair[1]));
            }
        }

        Assert.Equal(PathRules.IsCaseInsensitive, StartPaths.StartsWith(StartPaths.Key("/a/DOCUMENTS/x"), StartPaths.Key("/a/Documents")));
    }

    [Fact]
    public void WindowsIgnoresTheCase()
    {
        var comparer = StartPaths.ComparerFor(StartPathSystem.Windows);
        Assert.True(comparer.Equals(@"C:\A\Bericht.pdf", @"c:\a\bericht.pdf"));
        Assert.Equal(comparer.GetHashCode(@"C:\A"), comparer.GetHashCode(@"c:\a"));
        Assert.True(StartPaths.StartsWith(@"c:\users\x\documents\garden", @"C:\Users\x\Documents", StartPathSystem.Windows));
    }

    [Fact]
    public void LinuxKeepsTheCase()
    {
        var comparer = StartPaths.ComparerFor(StartPathSystem.Linux);
        Assert.False(comparer.Equals("/a/Bericht.pdf", "/a/bericht.pdf"));
        Assert.False(StartPaths.StartsWith("/home/x/documents/garden", "/home/x/Documents", StartPathSystem.Linux));
    }

    [Fact]
    public void MacOsIgnoresTheCaseAndTheSpellingOfAccents()
    {
        var comparer = StartPaths.ComparerFor(StartPathSystem.MacOS);
        Assert.True(comparer.Equals("/Users/x/Bericht.pdf", "/Users/x/bericht.pdf"));
        Assert.True(comparer.Equals("/x/\u00dcbersicht", "/x/U\u0308bersicht"));
        Assert.False(comparer.Equals("/x/\u00dcbersicht", "/x/Ubersicht"));
        Assert.Equal(comparer.GetHashCode("/x/\u00dcbersicht"), comparer.GetHashCode("/x/u\u0308bersicht"));

        // A recent folder spelled decomposed and in another case lies under the place, and the prefix length is that of the compared spelling.
        var root = StartPaths.Key("/Users/x/Do\u0308kumente", StartPathSystem.MacOS);
        var path = StartPaths.Key("/users/x/D\u00f6kumente/Garten/", StartPathSystem.MacOS);
        Assert.True(StartPaths.StartsWith(path, root, StartPathSystem.MacOS));
        Assert.Equal("/Garten", path[root.Length..]);
    }

    [Fact]
    public void AFolderInAnotherCaseIsUnderItsPlaceWhereTheSystemIgnoresTheCase()
    {
        var documents = Path.Combine(Path.GetTempPath(), "start-paths-tests", "Documents");
        var folder = Path.Combine(Path.GetTempPath(), "start-paths-tests", "DOCUMENTS", "Garden");
        var text = StartFiles.FolderText(folder, [new StartPlace(StartPlaceKind.Documents, documents)], CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal(PathRules.IsCaseInsensitive ? "Documents › Garden" : folder, text);
    }
}
