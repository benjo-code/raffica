using Raffica.Core.Distribution;

namespace Raffica.Distribution.Platform;

/// <summary>
/// <c>--register-file-types=user|machine</c> and <c>--unregister-file-types=user|machine</c>, run by the installer. Writes only
/// what <see cref="FileTypeRegistration"/> names (never <c>UserChoice</c> or <c>FileExts</c>) and never opens a window.
/// </summary>
internal static class RegistrationCommand
{
    /// <summary>The exit code of a failed registry write.</summary>
    public const int WriteFailed = 2;

    /// <summary>Runs the requested registration or removal.</summary>
    /// <returns>0 on success (also when no switch was given), 2 if a write failed.</returns>
    public static int Run(SuiteApp app, RegistrationScope? register, RegistrationScope? unregister, IRegistryWriter writer, string exePath)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(writer);
        try
        {
            if (register is { } write)
            {
                writer.Write(write, FileTypeRegistration.Entries(app, exePath));
            }
            else if (unregister is { } remove)
            {
                writer.Remove(remove, FileTypeRegistration.Removals(app));
            }

            return 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ArgumentException)
        {
            Console.Error.WriteLine($"error: the file type registration failed: {ex.GetType().Name}: {ex.Message}");
            return WriteFailed;
        }
    }

    /// <summary>The writer of this platform, or null where there is no registry (the installer of the platform does the work).</summary>
    public static IRegistryWriter? CreateWriter() =>
        OperatingSystem.IsWindows() ? new Windows.WindowsFileTypeRegistry() : null;
}
