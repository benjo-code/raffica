using Avalonia.Platform.Storage;

namespace Raffica.Hosting;

/// <summary>
/// Finds the folder a file dialog starts in. The existence check runs off the UI thread (a folder on an offline share can stall for seconds) and a folder that is not there gives no start
/// location, so the dialog opens where the system chooses.
/// </summary>
internal static class PickerStart
{
    /// <summary>The start folder of a file dialog for <paramref name="folder"/>, or null when it is null, empty or not a folder that exists.</summary>
    public static Task<IStorageFolder?> ResolveAsync(IStorageProvider provider, string? folder)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return ResolveAsync(folder, Directory.Exists, provider.TryGetFolderFromPathAsync);
    }

    /// <summary>The same with the two steps given (the seam of the tests): <paramref name="exists"/> runs on the pool, <paramref name="open"/> only for a folder that exists.</summary>
    internal static async Task<IStorageFolder?> ResolveAsync(string? folder, Func<string, bool> exists, Func<string, Task<IStorageFolder?>> open)
    {
        ArgumentNullException.ThrowIfNull(exists);
        ArgumentNullException.ThrowIfNull(open);
        if (folder is not { Length: > 0 })
        {
            return null;
        }

        if (!await Task.Run(() => exists(folder)))
        {
            return null;
        }

        return await open(folder);
    }
}
