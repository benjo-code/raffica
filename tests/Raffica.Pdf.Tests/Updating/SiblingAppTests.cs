using System.Diagnostics;
using Raffica.Core.Distribution;
using Raffica.Distribution.Platform.Windows;
using Xunit;

namespace Raffica.Pdf.Tests.Updating;

/// <summary>Whether the other app of the suite runs from the folder an update would replace (Windows: one installer, one folder).</summary>
public sealed class SiblingAppTests
{
    private static readonly string s_folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Raffica Suite"));

    private static Func<string, IReadOnlyList<ProcessFacts>> Processes(params string?[] paths) =>
        name => name == "RafficaWrite" ? [.. paths.Select(path => new ProcessFacts(path))] : [];

    [Fact]
    public void TheOtherAppOfEachAppIsTheOther()
    {
        Assert.Same(SuiteApp.Write, SiblingApp.Of(SuiteApp.Pdf));
        Assert.Same(SuiteApp.Pdf, SiblingApp.Of(SuiteApp.Write));
    }

    [Fact]
    public void SameFolderIsRunning()
    {
        var exe = Path.Combine(s_folder, "RafficaWrite.exe");

        Assert.True(SiblingApp.IsRunning(s_folder, SuiteApp.Write, Processes(exe)));
        Assert.True(SiblingApp.IsRunning(s_folder + Path.DirectorySeparatorChar, SuiteApp.Write, Processes(exe)));
        Assert.True(SiblingApp.IsRunning(s_folder.ToUpperInvariant(), SuiteApp.Write, Processes(exe.ToLowerInvariant())));
    }

    [Fact]
    public void AnotherFolderIsNotRunning()
    {
        var elsewhere = Path.Combine(s_folder + " old", "RafficaWrite.exe");
        var below = Path.Combine(s_folder, "copy", "RafficaWrite.exe");

        Assert.False(SiblingApp.IsRunning(s_folder, SuiteApp.Write, Processes(elsewhere, below)));
    }

    [Fact]
    public void UnreadableProcessCountsAsRunning() =>
        Assert.True(SiblingApp.IsRunning(s_folder, SuiteApp.Write, Processes(Path.Combine(s_folder + " old", "RafficaWrite.exe"), null)));

    [Fact]
    public void NoProcessIsNotRunning() => Assert.False(SiblingApp.IsRunning(s_folder, SuiteApp.Write, Processes()));

    [Fact]
    public void TheRealProcessListFindsARunningProgramInItsFolder()
    {
        using var current = Process.GetCurrentProcess();
        var self = SuiteApp.Write with { ExecutableName = current.ProcessName };

        Assert.True(SiblingApp.IsRunning(Path.GetDirectoryName(Environment.ProcessPath)!, self));
        Assert.False(SiblingApp.IsRunning(s_folder, SuiteApp.Write with { ExecutableName = "raffica-no-such-program" }));
    }

    [Fact]
    public void TheCheckOfAnAppAsksForTheOtherAppInItsOwnFolder()
    {
        var check = SiblingApp.CheckFor(SuiteApp.Pdf, Path.Combine(s_folder, "RafficaPdf.exe"), Processes(Path.Combine(s_folder, "RafficaWrite.exe")));

        Assert.NotNull(check);
        Assert.True(check());
        Assert.Null(SiblingApp.CheckFor(SuiteApp.Pdf, null));
    }
}
