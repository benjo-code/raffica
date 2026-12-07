using Xunit;

namespace Raffica.WriteApp.Tests;

/// <summary>
/// The hidden <c>--simulate-crash</c> switch of the live pass (milestone 4.8) makes the app throw on the UI thread so that the real crash card shows. It exists in a Debug build only:
/// a Release (and so every Native AOT) build knows no such switch, and no line that mentions it may sit outside an <c>#if DEBUG</c> region.
/// </summary>
public sealed class SimulateCrashSwitchTests
{
    [Fact]
    public void TheSwitchIsKnownInADebugBuildAndAnUnknownSwitchInAReleaseBuild()
    {
#if DEBUG
        Assert.True(WriteOptions.Parse(["--simulate-crash"]).SimulateCrash);
        Assert.True(WriteOptions.Parse(["--simulate-crash"]).WithFiles(["a.docx"]).SimulateCrash);
#else
        var error = Assert.Throws<ArgumentException>(() => WriteOptions.Parse(["--simulate-crash"]));
        Assert.Contains("unknown switch", error.Message, StringComparison.Ordinal);
#endif
    }

    [Fact]
    public void EveryLineThatMentionsTheSwitchSitsInsideAnIfDebugRegion()
    {
        var mentions = 0;
        foreach (var file in Directory.EnumerateFiles(RepoPaths.Combine("src", "Raffica.Write"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            // One entry per open #if: true when that #if is "#if DEBUG".
            var open = new Stack<bool>();
            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                var trimmed = line.Trim();
                if (trimmed.StartsWith("#if", StringComparison.Ordinal))
                {
                    open.Push(trimmed is "#if DEBUG");
                }
                else if (trimmed.StartsWith("#endif", StringComparison.Ordinal))
                {
                    open.Pop();
                }
                else if (trimmed.StartsWith("#else", StringComparison.Ordinal) || trimmed.StartsWith("#elif", StringComparison.Ordinal))
                {
                    // The other branch of an "#if DEBUG" is not a Debug region.
                    var wasDebug = open.Pop();
                    open.Push(false);
                    Assert.False(wasDebug && line.Contains("simulate", StringComparison.OrdinalIgnoreCase), "no #else branch of the switch");
                }

                if (line.Contains("simulate-crash", StringComparison.OrdinalIgnoreCase) || line.Contains("SimulateCrash", StringComparison.Ordinal))
                {
                    mentions++;
                    Assert.True(open.Contains(true), $"{Path.GetFileName(file)}:{lineNumber} mentions the simulated crash outside an #if DEBUG region");
                }
            }

            Assert.Empty(open);
        }

        // The scan must see the switch (an empty scan proves nothing): the option, its parsing, its copy in WithFiles and the app's use of it.
        Assert.True(mentions >= 6, $"expected at least 6 mentions of the simulated crash switch, found {mentions}");
    }
}
