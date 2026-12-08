using System.Globalization;
using Raffica.Core.Distribution;
using Raffica.Shell.Localization;

namespace Raffica.Distribution;

/// <summary>
/// The texts of what every app of the suite shares about itself and the system (the About card, the default app offer, the update), English source and German
/// translation. {0} is the name of the app and {1} its file extension where a text names them (the note about the Windows settings page takes the
/// registered name for {0}); each app sets <see cref="Culture"/> at startup.
/// </summary>
internal static class DistributionStrings
{
    private static readonly StringTable Table = new("Raffica.Distribution.Strings", typeof(DistributionStrings).Assembly);

    /// <summary>The UI language; set once at startup, a change applies after a restart.</summary>
    public static CultureInfo Culture
    {
        get => Table.Culture;
        set => Table.Culture = value;
    }

    public static string AboutTitle => Table.Get("AboutTitle");
    public static string AboutVersionFormat => Table.Get("AboutVersionFormat");
    public static string AboutLicenseFormat => Table.Get("AboutLicenseFormat");
    public static string AboutProjectFormat => Table.Get("AboutProjectFormat");
    public static string AboutProjectLabel => Table.Get("AboutProjectLabel");
    public static string AboutNoticeTitleMoreFormat => Table.Get("AboutNoticeTitleMoreFormat");
    public static string AboutNoticesHeading => Table.Get("AboutNoticesHeading");
    public static string AboutNoticesName => Table.Get("AboutNoticesName");
    public static string DefaultAppTitle => Table.Get("DefaultAppTitle");
    public static string DefaultAppMessage => Table.Get("DefaultAppMessage");
    public static string DefaultAppSet => Table.Get("DefaultAppSet");
    public static string DefaultAppNotNow => Table.Get("DefaultAppNotNow");
    public static string DefaultAppDontAsk => Table.Get("DefaultAppDontAsk");
    public static string DefaultAppResultTitle => Table.Get("DefaultAppResultTitle");
    public static string DefaultAppDone => Table.Get("DefaultAppDone");
    public static string DefaultAppOpenedSettings => Table.Get("DefaultAppOpenedSettings");
    public static string DefaultAppNotAvailable => Table.Get("DefaultAppNotAvailable");
    public static string DefaultAppFailed => Table.Get("DefaultAppFailed");
    public static string UpdateTitle => Table.Get("UpdateTitle");
    public static string UpdateMessageFormat => Table.Get("UpdateMessageFormat");
    public static string UpdateButton => Table.Get("UpdateButton");
    public static string UpdateButtonNameFormat => Table.Get("UpdateButtonNameFormat");
    public static string UpdateStepCurrent => Table.Get("UpdateStepCurrent");
    public static string UpdateCheckedNote => Table.Get("UpdateCheckedNote");
    public static string UpdateRestartNote => Table.Get("UpdateRestartNote");
    public static string UpdateBusyNote => Table.Get("UpdateBusyNote");
    public static string UpdateCloseOtherAppFormat => Table.Get("UpdateCloseOtherAppFormat");
    public static string UpdateManualMessage => Table.Get("UpdateManualMessage");
    public static string UpdateInstall => Table.Get("UpdateInstall");
    public static string UpdateLater => Table.Get("UpdateLater");
    public static string UpdateOpenPage => Table.Get("UpdateOpenPage");
    public static string UpdateProgressTitle => Table.Get("UpdateProgressTitle");
    public static string UpdateStepDownload => Table.Get("UpdateStepDownload");
    public static string UpdateStepCheck => Table.Get("UpdateStepCheck");
    public static string UpdateStepInstall => Table.Get("UpdateStepInstall");
    public static string UpdateStepRestart => Table.Get("UpdateStepRestart");
    public static string UpdateStepDone => Table.Get("UpdateStepDone");
    public static string UpdateProgressBytesFormat => Table.Get("UpdateProgressBytesFormat");
    public static string UpdateFailedTitle => Table.Get("UpdateFailedTitle");
    public static string UpdateTryAgain => Table.Get("UpdateTryAgain");
    public static string UpdateCheckTitle => Table.Get("UpdateCheckTitle");
    public static string UpdateUpToDateFormat => Table.Get("UpdateUpToDateFormat");
    public static string UpdateCouldNotCheck => Table.Get("UpdateCouldNotCheck");
    public static string UpdateFailureUnreachable => Table.Get("UpdateFailureUnreachable");
    public static string UpdateFailureWithdrawn => Table.Get("UpdateFailureWithdrawn");
    public static string UpdateFailureSuperseded => Table.Get("UpdateFailureSuperseded");
    public static string UpdateFailureRejected => Table.Get("UpdateFailureRejected");
    public static string UpdateFailureChecksum => Table.Get("UpdateFailureChecksum");
    public static string UpdateFailureStorage => Table.Get("UpdateFailureStorage");
    public static string UpdateFailureNoInstaller => Table.Get("UpdateFailureNoInstaller");
    public static string UpdateFailureRunsFromDownload => Table.Get("UpdateFailureRunsFromDownload");
    public static string UpdateFailureInstallFailed => Table.Get("UpdateFailureInstallFailed");
    public static string UpdateFailureFolderWriteProtectedFormat => Table.Get("UpdateFailureFolderWriteProtectedFormat");
    public static string UpdateFailureNotStarted => Table.Get("UpdateFailureNotStarted");
    public static string UpdateFailureVersionMismatch => Table.Get("UpdateFailureVersionMismatch");
    public static string UpdateFailureHelperInstallFailed => Table.Get("UpdateFailureHelperInstallFailed");

    /// <summary>The text of a key in a given language (the current UI language is not touched); throws for a missing key.</summary>
    public static string GetIn(string key, CultureInfo culture) => Table.GetIn(key, culture);

    /// <summary>A text about <paramref name="app"/>: its name in the place {0}, its file extension in the place {1}.</summary>
    public static string For(string template, SuiteApp app) => Fill(template, app.ProductName, app.Extension);

    /// <summary>Puts the values into the places {0}, {1} and {2} of a text; numbers follow the UI language.</summary>
    public static string Fill(string template, object? first, object? second = null, object? third = null) =>
        template
            .Replace("{0}", Convert.ToString(first, Culture), StringComparison.Ordinal)
            .Replace("{1}", Convert.ToString(second, Culture), StringComparison.Ordinal)
            .Replace("{2}", Convert.ToString(third, Culture), StringComparison.Ordinal);
}
