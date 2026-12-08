using Raffica.Core.Updates;
using Raffica.Distribution.Platform;

namespace Raffica.Distribution.Updating;

/// <summary>
/// The files of the session the app wrote before an update restarted it, for the start with <c>--restore-session</c>: the session file is read once and
/// deleted at once, files that are gone are dropped, and the files open in their order.
/// </summary>
internal static class SessionRestore
{
    /// <summary>
    /// Takes the session of <paramref name="updateDirectory"/>. <c>Files</c> are the files of the session followed by <paramref name="commandLineFiles"/>
    /// (empty when there is neither); <c>Active</c> is the file that was active, or <see langword="null"/> when a file was given on the command line (that is
    /// the one the user just asked for: it stays the last opened, so it is the active one) or there is no session.
    /// </summary>
    public static (IReadOnlyList<string> Files, string? Active) Take(string updateDirectory, IReadOnlyList<string> commandLineFiles)
    {
        ArgumentNullException.ThrowIfNull(commandLineFiles);
        var store = new SessionStore(UpdateApplierSupport.SessionPath(updateDirectory));
        var session = store.Load().KeepFiles(File.Exists);
        store.Delete();
        var files = session.Windows.SelectMany(window => window.Tabs.Select(tab => tab.Path)).Concat(commandLineFiles).ToList();
        var active = commandLineFiles.Count == 0 && session.Windows.Count > 0 ? session.Windows[0].Active.Path : null;
        return (files, active);
    }
}
