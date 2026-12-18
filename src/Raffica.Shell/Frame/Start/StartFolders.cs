namespace Raffica.Shell.Frame;

/// <summary>A folder of recent files: its path, the name shown and how many entries lie directly in it.</summary>
public sealed record StartFolder(string Path, string Name, int Count);

/// <summary>The folders of recent files in the left index of Start (plan call 5).</summary>
public static class StartFolders
{
    /// <summary>
    /// The folders of all entries (pinned too) by exact path, at most <paramref name="max"/>, most entries first and then the folder with the newest entry.
    /// Two shown folders with the same name show "name – parent".
    /// </summary>
    public static IReadOnlyList<StartFolder> Of(IReadOnlyList<RecentFile> files, int max = 5)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (max <= 0 || files.Count == 0)
        {
            return [];
        }

        var groups = new Dictionary<string, Group>(StartPaths.Comparer);
        var order = new List<Group>();
        foreach (var file in files)
        {
            var key = StartPaths.Trimmed(file.Folder);
            if (!groups.TryGetValue(key, out var group))
            {
                group = new Group(file.Folder, file.Modified);
                groups.Add(key, group);
                order.Add(group);
            }

            group.Count++;
            if (file.Modified > group.Newest)
            {
                group.Newest = file.Modified;
            }
        }

        var shown = order
            .OrderByDescending(g => g.Count)
            .ThenByDescending(g => g.Newest)
            .Take(max)
            .ToList();

        var names = shown.Select(g => NameOf(g.Folder)).ToList();
        var result = new List<StartFolder>(shown.Count);
        for (var i = 0; i < shown.Count; i++)
        {
            var name = names[i];
            if (names.Count(n => string.Equals(n, name, StartPaths.Comparison)) > 1 && ParentNameOf(shown[i].Folder) is { Length: > 0 } parent)
            {
                name = $"{name} – {parent}";
            }

            result.Add(new StartFolder(shown[i].Folder, name, shown[i].Count));
        }

        return result;
    }

    private static string NameOf(string folder)
    {
        var trimmed = StartPaths.Trimmed(folder);
        var name = Path.GetFileName(trimmed);
        return name.Length > 0 ? name : trimmed;
    }

    private static string ParentNameOf(string folder)
    {
        var parent = Path.GetDirectoryName(StartPaths.Trimmed(folder));
        return string.IsNullOrEmpty(parent) ? string.Empty : NameOf(parent);
    }

    private sealed class Group(string folder, DateTimeOffset newest)
    {
        public string Folder { get; } = folder;

        public DateTimeOffset Newest { get; set; } = newest;

        public int Count { get; set; }
    }
}
