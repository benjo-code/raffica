using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Raffica.Shell.Frame;

/// <summary>The well-known folders Start offers as locations and uses to shorten the folder text of a row.</summary>
public enum StartPlaceKind
{
    Documents,
    Desktop,
    Downloads,
}

/// <summary>A well-known folder resolved to a local path.</summary>
public sealed record StartPlace(StartPlaceKind Kind, string Path);

/// <summary>Finds the places of the system; a place that does not resolve is left out.</summary>
public interface IStartPlaces
{
    /// <summary>The places that exist for this user, in the order Documents, Desktop, Downloads.</summary>
    Task<IReadOnlyList<StartPlace>> ResolveAsync();
}

/// <summary>The places of the window's storage provider (Avalonia's well-known folders); no disk work beyond what the provider does.</summary>
internal sealed class StoragePlaces(TopLevel top) : IStartPlaces
{
    private static readonly (StartPlaceKind Kind, WellKnownFolder Folder)[] Wanted =
    [
        (StartPlaceKind.Documents, WellKnownFolder.Documents),
        (StartPlaceKind.Desktop, WellKnownFolder.Desktop),
        (StartPlaceKind.Downloads, WellKnownFolder.Downloads),
    ];

    private readonly TopLevel _top = top ?? throw new ArgumentNullException(nameof(top));

    public async Task<IReadOnlyList<StartPlace>> ResolveAsync()
    {
        var provider = _top.StorageProvider;
        var places = new List<StartPlace>(Wanted.Length);
        foreach (var (kind, folder) in Wanted)
        {
            IStorageFolder? found;
            try
            {
                found = await provider.TryGetWellKnownFolderAsync(folder);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or IOException or UnauthorizedAccessException
                or System.Runtime.InteropServices.ExternalException)
            {
                continue;
            }

            using (found)
            {
                if (found?.TryGetLocalPath() is { Length: > 0 } path)
                {
                    places.Add(new StartPlace(kind, path));
                }
            }
        }

        return places;
    }
}

/// <summary>How Start compares paths: the platform's rule, owned here because the shell does not reference Core (Windows ignores case, Linux and macOS compare ordinally).</summary>
internal static class StartPaths
{
    public static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The path without a trailing separator (a root such as <c>C:\</c> stays as it is).</summary>
    public static string Trimmed(string path) => Path.TrimEndingDirectorySeparator(path);

    public static bool IsSeparator(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;
}
