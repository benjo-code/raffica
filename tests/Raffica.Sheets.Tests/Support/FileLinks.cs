using System.Diagnostics;

namespace Raffica.Sheets.Tests.Support;

/// <summary>Other names of files and folders, made in ways that need no special right.</summary>
internal static class FileLinks
{
    /// <summary>A junction on Windows, a symbolic link elsewhere. Disposing removes it, which deleting the folder it is in cannot do with a junction.</summary>
    public static IDisposable LinkFolder(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            Run(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\""));
        }
        else
        {
            Directory.CreateSymbolicLink(link, target);
        }

        if (!Directory.Exists(link))
        {
            throw new IOException("The folder could not be linked.");
        }

        return new FolderLink(link);
    }

    /// <summary>A hard link: a second name of the file.</summary>
    public static void LinkFile(string link, string target)
    {
        Run(OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{link}\" \"{target}\"")
            : new ProcessStartInfo("ln", ["--", target, link]));
        if (!File.Exists(link))
        {
            throw new IOException("The file could not be linked.");
        }
    }

    private static void Run(ProcessStartInfo start)
    {
        (start.CreateNoWindow, start.UseShellExecute, start.RedirectStandardOutput) = (true, false, true);
        using var process = Process.Start(start) ?? throw new IOException("The link tool could not be started.");
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
    }

    private sealed class FolderLink(string path) : IDisposable
    {
        public void Dispose() => Directory.Delete(path);
    }
}
