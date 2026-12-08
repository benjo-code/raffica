using System.Runtime.InteropServices;
using Raffica.Core.Distribution;
using Raffica.Core.Updates;
using Raffica.Distribution.Platform;
using Raffica.Distribution.Platform.MacOS;

namespace Raffica.Distribution.Updating;

/// <summary>Composes the update flow of the shipped program from its parts; called on first use (after the first sharp page or by the command), never at startup.</summary>
internal static class UpdateServices
{
    /// <summary>
    /// Whether a measurement run (<paramref name="isMeasuring"/>) keeps the update flow off. It does in every build that can reach the real release
    /// storage: a measurement must not open a connection. Only a TEST BUILD of the updater (<c>-p:RafficaUpdateTestBuild=true</c>, whose compiled-in addresses are
    /// the loopback server <c>http://127.0.0.1:&lt;port&gt;</c> of <c>tools/update-testserver.cs</c>, see <see cref="UpdateTrust"/>) lets a measurement run
    /// keep it on, so the cost of the check can be measured against a server on this machine. This is derived from the compiled addresses alone: no switch, no
    /// environment variable and no setting is added, and a release build (https GitHub addresses) behaves as before.
    /// </summary>
    public static bool MeasurementKeepsUpdatesOff(bool isMeasuring)
    {
        return isMeasuring && !UpdateTrust.ReleasesLatestUrl.StartsWith("http://127.0.0.1:", StringComparison.Ordinal);
    }

    /// <summary>
    /// Creates the flow: the source of the project's release storage (no connection yet), the checker over it with the keys compiled into
    /// <see cref="UpdateTrust"/>, the installation form of the running program and the applier for it. Nothing in the environment or the
    /// command line changes an address or a key.
    /// </summary>
    /// <param name="app">The app that is updated.</param>
    /// <param name="configDirectory">The config folder of the app; the update files lie in <see cref="SuiteApp.UpdateDirectory"/> of it.</param>
    /// <param name="enabled">Whether the background check is switched on.</param>
    /// <param name="shutdown">Ends the app once an installer took over (the app passes the end of its lifetime); without it nothing installs, and the flow only points to the download page.</param>
    public static UpdateFlow Create(SuiteApp app, string configDirectory, Func<bool> enabled, Action? shutdown = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(enabled);
        var updates = app.UpdateDirectory(configDirectory);
        var source = GitHubUpdateSource.Create(app);
        var running = UpdateApplierSupport.RunningVersion();
        var checker = new UpdateChecker(source, new UpdateStatusStore(Path.Combine(updates, UpdateStatusStore.FileName)), TimeProvider.System, running, UpdateTrust.Keys);
        // The process architecture, never the machine's: an Intel build under Rosetta must pick the x64 image.
        var form = PackageFormDetector.Detect(
            app,
            OperatingSystem.IsWindows(),
            Environment.ProcessPath,
            File.Exists,
            Environment.GetEnvironmentVariable,
            isMacOS: OperatingSystem.IsMacOS(),
            isArm64: RuntimeInformation.ProcessArchitecture == Architecture.Arm64);
        var processPath = Environment.ProcessPath;

        // The folder the installer replaces: the program's own folder, the folder of the AppImage file, or the folder that holds the macOS bundle.
        var appImage = form == PackageForm.AppImage ? Environment.GetEnvironmentVariable("APPIMAGE") : null;
        var bundle = OperatingSystem.IsMacOS() ? PackageFormDetector.BundlePathOf(processPath) : null;
        var target = bundle is not null ? Path.GetDirectoryName(bundle) : string.IsNullOrEmpty(appImage) ? Path.GetDirectoryName(processPath) : Path.GetDirectoryName(appImage);
        return new UpdateFlow(app, checker, source, shutdown is null ? null : PlatformUpdateApplier.Create(app, form, updates, shutdown), form, enabled, TimeProvider.System, updates)
        {
            ProcessPath = processPath,
            TargetDirectory = target,
            BeforeStagingDelete = StagingReleaseFor(OperatingSystem.IsMacOS()),
        };
    }

    /// <summary>
    /// What runs before a staging folder is deleted: on macOS the detach of a disk image an earlier update left mounted inside it, elsewhere nothing
    /// (<see langword="null"/>). The runner is made when the hook runs, never at startup.
    /// </summary>
    /// <param name="isMacOS">Whether the program runs on macOS.</param>
    /// <param name="runner">The runner of the system programs; <see langword="null"/> is <see cref="SystemProcessRunner"/> (tests pass a fake).</param>
    internal static Func<string, Task>? StagingReleaseFor(bool isMacOS, IProcessRunner? runner = null) =>
        isMacOS ? directory => MacStagingMount.ReleaseAsync(runner ?? new SystemProcessRunner(), directory) : null;
}
