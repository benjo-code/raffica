using System.Text.RegularExpressions;
using Xunit;

// The namespace is the project's root one: a namespace named after the folder would hide the type Measurement from the other tests of this project.
namespace Raffica.WriteApp.Tests;

/// <summary>The typing run with the Outline pane open (<c>--measure-typing-outline</c>, milestone 4.8): its places are the ones <c>measure.cs</c> expects, and they are the places of the typing run.</summary>
public sealed class TypingOutlineTests
{
    [Fact]
    public void TypingOutlinePlacesAreTheSameInAppAndTool()
    {
        // The app's list is the typing run's list (the run types at the same places, only the Outline pane is open as well).
        Assert.Equal(["middle", "page-break", "section-break", "chapter-end", "table-cell", "footnote", "header", "footer"], TypingOutlinePlaces.Names);
        Assert.Equal(TypingPlaces.Names, TypingOutlinePlaces.Names);

        // measure.cs is a script and cannot be referenced: its list is read from the source, in the order of the app.
        var source = File.ReadAllText(RepoPaths.Combine("bench", "shell-probe", "measure.cs"));
        var match = Regex.Match(source, @"TypingOutlinePlaces\s*=\s*\[(?<names>[^\]]*)\]");
        Assert.True(match.Success, "measure.cs has no TypingOutlinePlaces list");
        var tool = Regex.Matches(match.Groups["names"].Value, "\"([^\"]+)\"").Select(m => m.Groups[1].Value);
        Assert.Equal(TypingOutlinePlaces.Names, tool);
    }
}
