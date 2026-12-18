using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The folders of recent files in the left index of Start (plan call 5).</summary>
public sealed class StartFoldersTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "start-folders-tests");

    private static string Folder(params string[] parts) => Path.Combine([Root, .. parts]);

    private static RecentFile File(string name, string folder, int day, bool pinned = false) =>
        new(name, folder, new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero), pinned);

    [Fact]
    public void FoldersAreCountedByExactPath()
    {
        var files = new List<RecentFile>
        {
            File("a.docx", Folder("Garden"), 1),
            File("b.docx", Folder("Garden"), 2, pinned: true),
            File("c.docx", Folder("Garden", "Letters"), 3),
        };

        var folders = StartFolders.Of(files);

        Assert.Equal(2, folders.Count);
        Assert.Equal(new StartFolder(Folder("Garden"), "Garden", 2), folders[0]);
        Assert.Equal(new StartFolder(Folder("Garden", "Letters"), "Letters", 1), folders[1]);
    }

    [Fact]
    public void AtMostFiveByCountThenNewest()
    {
        var files = new List<RecentFile>();
        for (var i = 1; i <= 7; i++)
        {
            files.Add(File("x.docx", Folder("F" + i), i));
        }

        files.Add(File("y.docx", Folder("F2"), 20));
        files.Add(File("z.docx", Folder("F6"), 21));
        files.Add(File("w.docx", Folder("F6"), 8));

        var folders = StartFolders.Of(files);

        Assert.Equal(5, folders.Count);
        // F6 has 3 entries, F2 has 2 entries; the rest have one and go by their newest entry.
        Assert.Equal(["F6", "F2", "F7", "F5", "F4"], folders.Select(f => f.Name).ToArray());
        Assert.Equal([3, 2, 1, 1, 1], folders.Select(f => f.Count).ToArray());
        Assert.Equal(2, StartFolders.Of(files, 2).Count);
    }

    [Fact]
    public void SameNamesNameTheirParent()
    {
        var files = new List<RecentFile>
        {
            File("a.docx", Folder("Garden", "Letters"), 5),
            File("b.docx", Folder("Office", "Letters"), 4),
            File("c.docx", Folder("Other"), 3),
        };

        var folders = StartFolders.Of(files);

        Assert.Equal(["Letters – Garden", "Letters – Office", "Other"], folders.Select(f => f.Name).ToArray());
    }

    [Fact]
    public void NoEntriesNoFolders()
    {
        Assert.Empty(StartFolders.Of([]));
    }
}
