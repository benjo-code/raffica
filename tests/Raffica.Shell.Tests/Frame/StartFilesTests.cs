using System.Globalization;
using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>What the file table of Start shows: the groups, the dates, the folder text and the filter (plan calls 3, 4 and 9).</summary>
public sealed class StartFilesTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly TimeZoneInfo UtcPlus2 = TimeZoneInfo.CreateCustomTimeZone("Plus2", TimeSpan.FromHours(2), "Plus2", "Plus2");

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "start-files-tests");
    private static readonly string Documents = Path.Combine(Root, "Documents");
    private static readonly string Desktop = Path.Combine(Root, "Desktop");

    private static readonly IReadOnlyList<StartPlace> Places =
    [
        new(StartPlaceKind.Documents, Documents),
        new(StartPlaceKind.Desktop, Desktop),
    ];

    private static RecentFile File(string name, string folder, DateTimeOffset modified, bool pinned = false) =>
        new(name, folder, modified, pinned);

    private static DateTimeOffset At(int year, int month, int day, int hour = 9, int minute = 40) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void RowsArePinnedThenTodayThenEarlier()
    {
        var now = At(2026, 12, 18, 12, 0);
        var files = new List<RecentFile>
        {
            File("today1.docx", Documents, At(2026, 12, 18, 11, 0)),
            File("old1.docx", Documents, At(2026, 12, 1)),
            File("pinnedOld.docx", Documents, At(2025, 1, 1), pinned: true),
            File("today2.docx", Documents, At(2026, 12, 18, 8, 0)),
            File("pinnedNew.docx", Documents, At(2026, 12, 18, 10, 0), pinned: true),
            File("old2.docx", Documents, At(2026, 11, 1)),
        };

        var rows = StartFiles.Rows(files, null, now, Utc, Places, En);

        Assert.Equal(
            ["pinnedOld.docx", "pinnedNew.docx", "today1.docx", "today2.docx", "old1.docx", "old2.docx"],
            rows.Select(r => r.File.Name).ToArray());
        Assert.Equal(
            [StartGroup.Pinned, StartGroup.Pinned, StartGroup.Today, StartGroup.Today, StartGroup.Earlier, StartGroup.Earlier],
            rows.Select(r => r.Group).ToArray());
    }

    [Fact]
    public void AnEmptyGroupIsLeftOut()
    {
        var now = At(2026, 12, 18, 12, 0);
        var files = new List<RecentFile> { File("old.docx", Documents, At(2026, 12, 1)) };

        var rows = StartFiles.Rows(files, null, now, Utc, Places, En);

        Assert.Single(rows);
        Assert.All(rows, r => Assert.Equal(StartGroup.Earlier, r.Group));
        Assert.Empty(StartFiles.Rows([], null, now, Utc, Places, En));
    }

    [Fact]
    public void TodayIsTheLocalDate()
    {
        // 23:30 UTC on the 17th is 01:30 on the 18th in UTC+2; now is 08:00 local on the 18th.
        var modified = new DateTimeOffset(2026, 12, 17, 23, 30, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.FromHours(2));

        var inPlus2 = StartFiles.Rows([File("late.docx", Documents, modified)], null, now, UtcPlus2, Places, En);
        var inUtc = StartFiles.Rows([File("late.docx", Documents, modified)], null, now, Utc, Places, En);

        Assert.Equal(StartGroup.Today, Assert.Single(inPlus2).Group);
        Assert.Equal(StartGroup.Earlier, Assert.Single(inUtc).Group);
        Assert.Contains("1:30", inPlus2[0].DateText, StringComparison.Ordinal);
    }

    [Fact]
    public void DatesFollowTheCulture()
    {
        var now = At(2026, 12, 18, 12, 0);
        var files = new List<RecentFile>
        {
            File("a.docx", Documents, At(2026, 12, 18, 9, 40)),
            File("b.docx", Documents, At(2026, 2, 2, 9, 40)),
            File("c.docx", Documents, At(2025, 12, 12, 9, 40)),
        };

        var de = StartFiles.Rows(files, null, now, Utc, Places, De);
        var en = StartFiles.Rows(files, null, now, Utc, Places, En);

        Assert.Equal("09:40", de[0].DateText);
        Assert.Equal("2. Februar", de[1].DateText);
        Assert.Equal("12.12.2025", de[2].DateText);
        Assert.Contains("9:40", en[0].DateText, StringComparison.Ordinal);
        Assert.Equal("February 2", en[1].DateText);
        Assert.Equal("12/12/2025", en[2].DateText);
    }

    [Fact]
    public void TheFolderIsRelativeToTheNearestPlace()
    {
        var deep = Path.Combine(Documents, "Garden", "Letters");
        var nested = new List<StartPlace>(Places) { new(StartPlaceKind.Downloads, Path.Combine(Documents, "Garden")) };

        Assert.Equal("Documents › Garden › Letters", StartFiles.FolderText(deep, Places, En));
        Assert.Equal("Documents", StartFiles.FolderText(Documents, Places, En));
        Assert.Equal("Documents", StartFiles.FolderText(Documents + Path.DirectorySeparatorChar, Places, En));
        Assert.Equal("Desktop › Pics", StartFiles.FolderText(Path.Combine(Desktop, "Pics"), Places, En));
        var elsewhere = Path.Combine(Root, "Elsewhere", "Deep");
        Assert.Equal(elsewhere, StartFiles.FolderText(elsewhere, Places, En));
        // A place that only shares a name prefix is not a parent.
        var sibling = Documents + "2";
        Assert.Equal(sibling, StartFiles.FolderText(sibling, Places, En));
        // The nearest place wins.
        Assert.Equal("Downloads › Letters", StartFiles.FolderText(deep, nested, En));
        // The place name follows the language.
        Assert.Equal("Dokumente › Garden › Letters", StartFiles.FolderText(deep, Places, De));
    }

    [Fact]
    public void TheFilterMatchesNameOrFolderIgnoringCase()
    {
        var now = At(2026, 12, 18, 12, 0);
        // The names are matched in folders whose text has no "a" ("Documents", "Desktop", "Desktop › Briefe"), so a match of "ä" can only come from the name;
        // the folder is matched on its own by "notes.docx", whose name has none of the letters looked for.
        var files = new List<RecentFile>
        {
            File("Bericht.docx", Documents, At(2026, 12, 1)),
            File("Äpfel.docx", Desktop, At(2026, 12, 2)),
            File("plan.docx", Path.Combine(Desktop, "Briefe"), At(2026, 12, 3)),
            File("notes.docx", Path.Combine(Documents, "Garden", "Letters"), At(2026, 12, 4)),
        };

        Assert.Equal(["Bericht.docx"], Names(files, "bericht"));
        // IgnoreCase | IgnoreNonSpace (call 9): "ä" finds the "Ä" of the name and, ignoring the accent, the "a" of the name "plan.docx" too; the folder
        // "Documents › Garden › Letters" holds an "a" as well and is found by it.
        Assert.Equal(["Äpfel.docx", "plan.docx", "notes.docx"], Names(files, "ä"));
        Assert.Equal(["Äpfel.docx"], Names(files, "ÄP"));
        Assert.Equal(["plan.docx"], Names(files, "PLAN"));

        // The folder text alone.
        Assert.Equal(["notes.docx"], Names(files, "garden"));
        Assert.Equal(["plan.docx"], Names(files, "briefe"));
        Assert.Equal(["Bericht.docx", "Äpfel.docx", "plan.docx", "notes.docx"], Names(files, "  "));
        Assert.Equal(["Bericht.docx", "Äpfel.docx", "plan.docx", "notes.docx"], Names(files, null));
        Assert.Equal(["notes.docx"], Names(files, "  letters "));

        string[] Names(List<RecentFile> source, string? filter) =>
            StartFiles.Rows(source, filter, now, Utc, Places, En).Select(r => r.File.Name).ToArray();
    }

    [Fact]
    public void APlaceWithAnEmptyPathIsNoPlace()
    {
        var folder = Path.Combine(Documents, "Garden");
        IReadOnlyList<StartPlace> places = [new(StartPlaceKind.Downloads, string.Empty), .. Places];

        Assert.Equal("Documents › Garden", StartFiles.FolderText(folder, places, En));
        Assert.Equal(folder, StartFiles.FolderText(folder, [new(StartPlaceKind.Downloads, string.Empty)], En));
    }

    [Fact]
    public void NoMatchIsAnEmptyList()
    {
        var now = At(2026, 12, 18, 12, 0);
        var files = new List<RecentFile> { File("Bericht.docx", Documents, At(2026, 12, 1)) };

        Assert.Empty(StartFiles.Rows(files, "zzz", now, Utc, Places, En));
    }
}
