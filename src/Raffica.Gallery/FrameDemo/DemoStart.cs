using Raffica.Shell.Frame;

namespace Raffica.Gallery.FrameDemo;

/// <summary>
/// What the Start of the frame demo shows: nine recent files (two pinned, two from today, five earlier) in three folders of a made-up home, and the three places of that
/// home. The paths exist nowhere; the demo only records what Start asks for.
/// </summary>
internal static class DemoStart
{
    private static readonly string s_home = OperatingSystem.IsWindows() ? @"C:\Users\demo" : "/home/demo";

    /// <summary>The three places Start offers as locations; they answer at once.</summary>
    public static IStartPlaces Places { get; } = new DemoPlaces();

    /// <summary>The documents folder of the made-up home.</summary>
    public static string DocumentsFolder => Path.Combine(s_home, "Documents");

    private static string Downloads => Path.Combine(s_home, "Downloads");

    /// <summary>
    /// The recent list, newest first as the app keeps it: the dates carry the local offset, so they read as local dates; "today" is a time after midnight of the local day
    /// (whatever the hour), "earlier" one day or more ago, the last file in the year before.
    /// </summary>
    public static IReadOnlyList<RecentFile> Recent()
    {
        var now = DateTimeOffset.Now;
        var midnight = new DateTimeOffset(now.Date, now.Offset);
        var garden = Path.Combine(DocumentsFolder, "Garden");
        return
        [
            new RecentFile(GalleryStrings.RecentName1, DocumentsFolder, midnight + ((now - midnight) / 4), Pinned: true),
            new RecentFile(GalleryStrings.RecentName4, Downloads, now.AddDays(-30), Pinned: true),
            new RecentFile(GalleryStrings.RecentName2, DocumentsFolder, midnight + ((now - midnight) / 2)),
            new RecentFile(GalleryStrings.RecentName5, garden, midnight + ((now - midnight) / 3)),
            new RecentFile(GalleryStrings.RecentName3, garden, now.AddDays(-1)),
            new RecentFile(GalleryStrings.RecentName6, DocumentsFolder, now.AddDays(-4)),
            new RecentFile(GalleryStrings.RecentName7, Downloads, now.AddDays(-12)),
            new RecentFile(GalleryStrings.RecentName8, garden, now.AddDays(-40)),
            new RecentFile(GalleryStrings.RecentName9, Downloads, now.AddDays(-400)),
        ];
    }

    private sealed class DemoPlaces : IStartPlaces
    {
        public Task<IReadOnlyList<StartPlace>> ResolveAsync() => Task.FromResult<IReadOnlyList<StartPlace>>(
        [
            new StartPlace(StartPlaceKind.Documents, DocumentsFolder),
            new StartPlace(StartPlaceKind.Desktop, Path.Combine(s_home, "Desktop")),
            new StartPlace(StartPlaceKind.Downloads, Downloads),
        ]);
    }
}
