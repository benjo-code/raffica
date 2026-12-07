using Raffica.Core.Distribution;
using Raffica.Distribution.Platform.Linux;
using Raffica.Distribution.Platform.MacOS;
using Raffica.Distribution.Platform.Windows;

namespace Raffica.Distribution.Platform;

/// <summary>Chooses the default app service of the operating system; called on first use, never at startup.</summary>
internal static class PlatformDefaultAppServices
{
    /// <summary>Creates the service of this system; elsewhere it is a stub that is not supported.</summary>
    public static IDefaultAppService Create(SuiteApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (OperatingSystem.IsWindows())
        {
            return new WindowsDefaultAppService(app);
        }

        if (OperatingSystem.IsLinux())
        {
            return new LinuxDefaultAppService(app);
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacDefaultAppService(app, new LaunchServicesNative(), MacBundle.PathOf(Environment.ProcessPath));
        }

        return new UnsupportedDefaultAppService();
    }

    private sealed class UnsupportedDefaultAppService : IDefaultAppService
    {
        public bool IsSupported => false;

        public Task<DefaultAppStatus> GetStatusAsync(CancellationToken cancellationToken) => Task.FromResult(DefaultAppStatus.Unknown);

        public Task<DefaultAppResult> MakeDefaultAsync(CancellationToken cancellationToken) => Task.FromResult(DefaultAppResult.NotAvailable);
    }
}
