using System.ComponentModel;
using System.Diagnostics;
using Raffica.Core.Distribution;

namespace Raffica.Distribution.Platform.Windows;

/// <summary>What is known of a running process; <paramref name="ExecutablePath"/> is <see langword="null"/> when it cannot be read.</summary>
internal sealed record ProcessFacts(string? ExecutablePath);

/// <summary>
/// The other app of the suite. On Windows one installer puts both apps into one folder with shared libraries, so an update of one must not run while the other
/// runs from that folder. The setup program is run with <c>/CLOSEAPPLICATIONS</c>: this check is what protects the other app's unsaved work. It only reads the
/// process list; nothing here or in its callers closes or ends a process.
/// </summary>
internal static class SiblingApp
{
    /// <summary>The other app: Write for PDF, PDF for Write.</summary>
    public static SuiteApp Of(SuiteApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app == SuiteApp.Pdf ? SuiteApp.Write : SuiteApp.Pdf;
    }

    /// <summary>
    /// Whether a process of <paramref name="other"/> runs a program that lies in <paramref name="programDirectory"/> (paths compare without case, this is about
    /// Windows), or one whose program cannot be read (another user's or an elevated one): what cannot be ruled out counts as running.
    /// </summary>
    /// <param name="programDirectory">The folder the update replaces.</param>
    /// <param name="other">The app looked for (the other one; the update helper also asks for the updated app itself).</param>
    /// <param name="processesByName">The running processes of a name; tests pass a fake.</param>
    public static bool IsRunning(string programDirectory, SuiteApp other, Func<string, IReadOnlyList<ProcessFacts>>? processesByName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(programDirectory);
        ArgumentNullException.ThrowIfNull(other);
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programDirectory));
        return (processesByName ?? RunningProcesses)(other.ExecutableName).Any(process =>
            process.ExecutablePath is not { Length: > 0 } path
            || string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), folder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The question <paramref name="app"/> asks before it updates: whether the other app runs from the folder of <paramref name="processPath"/>;
    /// <see langword="null"/> when the program's own folder is unknown (then there is no installer either).
    /// </summary>
    public static Func<bool>? CheckFor(SuiteApp app, string? processPath, Func<string, IReadOnlyList<ProcessFacts>>? processesByName = null)
    {
        var other = Of(app);
        return Path.GetDirectoryName(processPath) is { Length: > 0 } folder ? () => IsRunning(folder, other, processesByName) : null;
    }

    private static List<ProcessFacts> RunningProcesses(string name)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(name);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // The list itself cannot be read: as unknown as one unreadable process.
            return [new ProcessFacts(null)];
        }

        var facts = new List<ProcessFacts>(processes.Length);
        foreach (var process in processes)
        {
            using (process)
            {
                facts.Add(new ProcessFacts(ExecutableOf(process)));
            }
        }

        return facts;
    }

    private static string? ExecutableOf(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }
}
