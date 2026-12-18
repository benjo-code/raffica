using System.Globalization;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>The group of a row in the file table of Start.</summary>
public enum StartGroup
{
    Pinned,
    Today,
    Earlier,
}

/// <summary>A row of the file table: the entry, its group, the folder text and the date text.</summary>
public sealed record StartRow(RecentFile File, StartGroup Group, string FolderText, string DateText);

/// <summary>What the file table of Start shows (plan calls 3, 4 and 9): groups, dates, folder text and the filter. Pure; nothing here reads the disk.</summary>
public static class StartFiles
{
    private const string Separator = " › ";

    /// <summary>
    /// The rows for <paramref name="files"/> (newest first, as the recent list gives them): Pinned, then Today (the local date of <paramref name="now"/>),
    /// then Earlier; a group without rows adds none. A <paramref name="filter"/> that is not white space keeps the rows whose name or shown folder text contains it,
    /// ignoring case and accents in the language <paramref name="ui"/>.
    /// </summary>
    public static IReadOnlyList<StartRow> Rows(
        IReadOnlyList<RecentFile> files,
        string? filter,
        DateTimeOffset now,
        TimeZoneInfo zone,
        IReadOnlyList<StartPlace> places,
        CultureInfo ui)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(ui);

        var needle = filter?.Trim();
        var today = TimeZoneInfo.ConvertTime(now, zone);
        var pinned = new List<StartRow>();
        var todays = new List<StartRow>();
        var earlier = new List<StartRow>();
        foreach (var file in files)
        {
            var folderText = FolderText(file.Folder, places, ui);
            if (!string.IsNullOrEmpty(needle) && !Matches(file, folderText, needle, ui))
            {
                continue;
            }

            var local = TimeZoneInfo.ConvertTime(file.Modified, zone);
            var isToday = local.Date == today.Date;
            var group = file.Pinned ? StartGroup.Pinned : isToday ? StartGroup.Today : StartGroup.Earlier;
            var row = new StartRow(file, group, folderText, DateText(local, today, isToday, ui));
            (group switch { StartGroup.Pinned => pinned, StartGroup.Today => todays, _ => earlier }).Add(row);
        }

        return [.. pinned, .. todays, .. earlier];
    }

    /// <summary>The folder text in the current UI language of the shell strings.</summary>
    public static string FolderText(string folder, IReadOnlyList<StartPlace> places) =>
        FolderText(folder, places, ShellStrings.Culture);

    /// <summary>
    /// The folder relative to the nearest place, joined with " › " ("Documents › Garden"); the place itself is its name; a folder under no place is its full path.
    /// The place's name is taken in <paramref name="ui"/>, the folder names stay as they are.
    /// </summary>
    public static string FolderText(string folder, IReadOnlyList<StartPlace> places, CultureInfo ui)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(ui);

        var path = StartPaths.Trimmed(folder);
        StartPlace? nearest = null;
        var nearestLength = -1;
        foreach (var place in places)
        {
            var root = StartPaths.Trimmed(place.Path);
            if (root.Length > nearestLength && IsUnder(path, root))
            {
                nearest = place;
                nearestLength = root.Length;
            }
        }

        if (nearest is null)
        {
            return folder;
        }

        var name = NameOf(nearest.Kind, ui);
        var rest = path[nearestLength..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (rest.Length == 0)
        {
            return name;
        }

        var parts = rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        return string.Join(Separator, [name, .. parts]);
    }

    private static bool IsUnder(string path, string root)
    {
        // A place with no path is no place (every path would start with it).
        if (root.Length == 0 || !path.StartsWith(root, StartPaths.Comparison))
        {
            return false;
        }

        return path.Length == root.Length
            || StartPaths.IsSeparator(root[^1])
            || StartPaths.IsSeparator(path[root.Length]);
    }

    private static string NameOf(StartPlaceKind kind, CultureInfo ui) => kind switch
    {
        StartPlaceKind.Documents => ShellStrings.GetIn("StartDocuments", ui),
        StartPlaceKind.Desktop => ShellStrings.GetIn("StartDesktop", ui),
        StartPlaceKind.Downloads => ShellStrings.GetIn("StartDownloads", ui),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static bool Matches(RecentFile file, string folderText, string needle, CultureInfo ui)
    {
        const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = ui.CompareInfo;
        return compare.IndexOf(file.Name, needle, Options) >= 0 || compare.IndexOf(folderText, needle, Options) >= 0;
    }

    /// <summary>Today the short time, earlier this year the month and day, other years the short date; all in the local time of the zone.</summary>
    private static string DateText(DateTimeOffset local, DateTimeOffset today, bool isToday, CultureInfo ui)
    {
        if (isToday)
        {
            return local.ToString("t", ui);
        }

        return local.Year == today.Year ? local.ToString("m", ui) : local.ToString("d", ui);
    }
}
