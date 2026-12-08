namespace Raffica.Core.Distribution;

/// <summary>Where the file type registration is written: the current user (<c>HKCU</c>) or all users (<c>HKLM</c>).</summary>
public enum RegistrationScope
{
    /// <summary>For the current user, needs no elevation.</summary>
    User,

    /// <summary>For all users, needs elevation.</summary>
    Machine,
}

/// <summary>A registry value to write. <paramref name="ValueName"/> <see langword="null"/> is the default value of the key.</summary>
/// <param name="KeyPath">The key, relative to the root (<c>HKCU</c> or <c>HKLM</c>).</param>
/// <param name="ValueName">The value name, or <see langword="null"/> for the default value.</param>
/// <param name="Value">The string value.</param>
public readonly record struct RegistryEntry(string KeyPath, string? ValueName, string Value);

/// <summary>A registry key or value to remove. <paramref name="ValueName"/> <see langword="null"/> removes the whole key.</summary>
/// <param name="KeyPath">The key, relative to the root.</param>
/// <param name="ValueName">The value to remove, or <see langword="null"/> for the whole key with its subkeys.</param>
/// <param name="OnlyIfEmpty">Removes the key only when it has no subkeys and no values (a key the apps share).</param>
public readonly record struct RegistryRemoval(string KeyPath, string? ValueName, bool OnlyIfEmpty = false);

/// <summary>
/// What an app of the suite registers in the Windows registry to be offered for its file type. Only the registration is
/// written (ProgId, "Open with", capabilities); the choice of the default app stays with the user, so nothing here
/// touches <c>UserChoice</c> or <c>FileExts</c>. Pure data, the writer is <c>WindowsFileTypeRegistry</c> in the app.
/// </summary>
public static class FileTypeRegistration
{
    private const string SharedKey = @"Software\Raffica";
    private const string RegisteredApplicationsKey = @"Software\RegisteredApplications";

    /// <summary>Gets the values to write for <paramref name="app"/> with the executable <paramref name="exePath"/>.</summary>
    public static IReadOnlyList<RegistryEntry> Entries(SuiteApp app, string exePath)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
        var command = $"\"{exePath}\" \"%1\"";
        var progIdKey = ProgIdKey(app);
        return
        [
            new(progIdKey, null, app.DocumentName),
            new(progIdKey + @"\DefaultIcon", null, $"\"{exePath}\",0"),
            new(progIdKey + @"\shell\open\command", null, command),
            new(OpenWithProgidsKey(app), app.ProgId, string.Empty),
            new(ApplicationKey(app) + @"\shell\open\command", null, command),
            new(app.CapabilitiesKey, "ApplicationName", app.RegisteredName),
            new(app.CapabilitiesKey, "ApplicationDescription", app.Description),
            new(app.CapabilitiesKey + @"\FileAssociations", app.Extension, app.ProgId),
            new(RegisteredApplicationsKey, app.RegisteredName, app.CapabilitiesKey),
        ];
    }

    /// <summary>Gets what removes everything <see cref="Entries"/> wrote for <paramref name="app"/> (and nothing else).</summary>
    public static IReadOnlyList<RegistryRemoval> Removals(SuiteApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The app's own key below the shared one: the capabilities themselves (PDF) or the folder that holds them (Write).
        var parent = app.CapabilitiesKey[..app.CapabilitiesKey.LastIndexOf('\\')];
        var own = parent == SharedKey ? app.CapabilitiesKey : parent;
        return
        [
            new(ProgIdKey(app), null),
            new(ApplicationKey(app), null),
            new(own, null),
            new(OpenWithProgidsKey(app), app.ProgId),
            new(RegisteredApplicationsKey, app.RegisteredName),
            new(SharedKey, null, OnlyIfEmpty: true),
        ];
    }

    private static string ProgIdKey(SuiteApp app) => @"Software\Classes\" + app.ProgId;

    private static string ApplicationKey(SuiteApp app) => @"Software\Classes\Applications\" + app.ExecutableName + ".exe";

    private static string OpenWithProgidsKey(SuiteApp app) => @"Software\Classes\" + app.Extension + @"\OpenWithProgids";
}
