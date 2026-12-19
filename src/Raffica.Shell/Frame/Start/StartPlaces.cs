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

/// <summary>The operating systems whose path rules differ (the test seam of <see cref="StartPaths"/>).</summary>
internal enum StartPathSystem
{
    Windows,
    Linux,
    MacOS,
}

/// <summary>
/// How Start compares paths. The shell does not reference Core, so this follows Core's <c>PathRules</c> (Raffica.Core.Saving) and
/// <c>StartPathsTests</c> pins the two together: Windows ignores the case, Linux keeps it, macOS ignores the case and takes the precomposed
/// and the decomposed spelling of a name (NFC and NFD) as one name.
/// </summary>
internal static class StartPaths
{
    internal static StartPathSystem Current { get; } = OperatingSystem.IsWindows() ? StartPathSystem.Windows
        : OperatingSystem.IsMacOS() ? StartPathSystem.MacOS
        : StartPathSystem.Linux;

    /// <summary>The comparer for dictionaries and sets of paths and folder names on this system.</summary>
    public static StringComparer Comparer { get; } = new PathComparer(Current);

    internal static StringComparer ComparerFor(StartPathSystem system) => new PathComparer(system);

    /// <summary>The path without a trailing separator (a root such as <c>C:\</c> stays as it is).</summary>
    public static string Trimmed(string path) => Path.TrimEndingDirectorySeparator(path);

    /// <summary>The trimmed path in the spelling that is compared (NFC on macOS), so that lengths of a prefix and its path agree.</summary>
    public static string Key(string path) => Key(path, Current);

    internal static string Key(string path, StartPathSystem system) =>
        system == StartPathSystem.MacOS ? Normalize(Trimmed(path)) : Trimmed(path);

    /// <summary>Whether <paramref name="path"/> begins with <paramref name="root"/> on this system; both are <see cref="Key(string)"/> spellings.</summary>
    public static bool StartsWith(string path, string root) => StartsWith(path, root, Current);

    internal static bool StartsWith(string path, string root, StartPathSystem system) =>
        path.StartsWith(root, system == StartPathSystem.Linux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    public static bool IsSeparator(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;

    private static string Normalize(string value)
    {
        foreach (var c in value)
        {
            if (c > 0x7F)
            {
                return value.Normalize(System.Text.NormalizationForm.FormC);
            }
        }

        return value;
    }

    private sealed class PathComparer(StartPathSystem system) : StringComparer
    {
        public override int Compare(string? x, string? y) => system switch
        {
            StartPathSystem.Windows => string.Compare(x, y, StringComparison.OrdinalIgnoreCase),
            StartPathSystem.Linux => string.CompareOrdinal(x, y),
            _ => x is null || y is null
                ? string.CompareOrdinal(x, y)
                : string.Compare(Normalize(x), Normalize(y), StringComparison.OrdinalIgnoreCase),
        };

        public override bool Equals(string? x, string? y)
        {
            if (x is null || y is null)
            {
                return x is null && y is null;
            }

            return system switch
            {
                StartPathSystem.Windows => string.Equals(x, y, StringComparison.OrdinalIgnoreCase),
                StartPathSystem.Linux => string.Equals(x, y, StringComparison.Ordinal),
                _ => string.Equals(x, y, StringComparison.Ordinal)
                    || string.Equals(Normalize(x), Normalize(y), StringComparison.OrdinalIgnoreCase),
            };
        }

        public override int GetHashCode(string obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            return system switch
            {
                StartPathSystem.Windows => StringComparer.OrdinalIgnoreCase.GetHashCode(obj),
                StartPathSystem.Linux => StringComparer.Ordinal.GetHashCode(obj),
                _ => StringComparer.OrdinalIgnoreCase.GetHashCode(Normalize(obj)),
            };
        }
    }
}
