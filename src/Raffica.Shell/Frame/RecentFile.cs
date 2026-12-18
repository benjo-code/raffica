using System.Globalization;

namespace Raffica.Shell.Frame;

/// <summary>One entry of the recent list of the start view: the file name, its folder, when it was last opened and whether it is pinned.</summary>
public sealed record RecentFile(string Name, string Folder, DateTimeOffset Modified, bool Pinned = false)
{
    /// <summary>The full path of the file: <see cref="Folder"/> and <see cref="Name"/> combined by the platform's rule.</summary>
    public string Path => System.IO.Path.Combine(Folder, Name);

    /// <summary>The short date in the given UI culture (German <c>03.11.2026</c>), taken from <see cref="Modified"/> in its own offset.</summary>
    public string DateText(CultureInfo ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        return Modified.ToString("d", ui);
    }
}
