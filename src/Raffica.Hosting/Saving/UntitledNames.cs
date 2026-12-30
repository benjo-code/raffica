using Raffica.Shell.Localization;

namespace Raffica.Hosting.Saving;

/// <summary>The title of a new document: "Untitled", then "Untitled 2" and so on, the smallest number no untitled tab of the window has (German: "Unbenannt", "Unbenannt 2").</summary>
internal static class UntitledNames
{
    /// <summary>The title for the next untitled tab; <paramref name="used"/> are the titles of the tabs that belong to no file.</summary>
    public static string Next(IEnumerable<string> used)
    {
        ArgumentNullException.ThrowIfNull(used);
        var taken = used.ToHashSet(StringComparer.Ordinal);
        for (var number = 1; ; number++)
        {
            var title = ShellStrings.Untitled(number);
            if (!taken.Contains(title))
            {
                return title;
            }
        }
    }
}
