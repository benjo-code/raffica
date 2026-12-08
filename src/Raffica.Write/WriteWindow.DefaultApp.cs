using Raffica.Core.Distribution;
using Raffica.Core.Settings;
using Raffica.Distribution.DefaultApp;
using Raffica.Distribution.Platform;

namespace Raffica.Write;

/// <summary>
/// The default app offer and command for <c>.docx</c> (M4.9), as in Raffica PDF. Nothing of it exists before it is used: the flow and its service are made by the first offer
/// (after the first sharp page of a tab, or once a window with no file has opened, and only while the setting asks and the app gave the window a service) or by the first command.
/// Write never makes itself the default app without being asked. The offer waits for the offer of the recovery copies.
/// </summary>
internal sealed partial class WriteWindow
{
    private DefaultAppFlow? _defaultAppFlow;
    private bool _defaultAppOfferStarted;

    /// <summary>
    /// What makes the default app service of the system. The app sets it (<see cref="PlatformDefaultAppServices.Create"/>, not in a measurement run);
    /// while it is null the window offers nothing and the command does nothing, so a test window never touches the system. Called on first use only.
    /// </summary>
    internal Func<IDefaultAppService>? DefaultAppServices { get; set; }

    /// <summary>Whether the flow exists (it is made by the first offer or command; for tests).</summary>
    internal bool DefaultAppFlowCreated => _defaultAppFlow is not null;

    private DefaultAppFlow? DefaultAppFlow => _defaultAppFlow ??= DefaultAppServices is { } make
        ? new DefaultAppFlow(SuiteApp.Write, make(), DefaultAppSettingsNow, Settings.SetDefaultAppPrompt, Dialogs, snooze: Settings.SnoozeDefaultAppPrompt)
        : null;

    private DefaultAppSettings DefaultAppSettingsNow() => new(Settings.App.DefaultAppPrompt, Settings.App.DefaultAppPromptSnoozedUntil);

    // What a window does once it shows something: the recovery copies first, the default app after that was answered; the update check runs beside them and only shows a title bar button.
    private void RequestStartOffers()
    {
        RequestRecoveryOffer();
        _ = GuardAsync(OfferDefaultAppAsync);
        _ = GuardAsync(CheckForUpdateAtStartAsync);
    }

    /// <summary>
    /// Offers once per window to make Raffica Write the default app. Nothing is made while the setting is "never" or snoozed, in a measurement run, or without a service;
    /// the flow itself asks the system and shows the card only when another app is the default.
    /// </summary>
    internal async Task OfferDefaultAppAsync()
    {
        if (_defaultAppOfferStarted || _options.IsMeasuring || IsClosing || DefaultAppServices is null
            || Settings.App.DefaultAppPrompt != DefaultAppPromptSetting.Ask || Raffica.Distribution.DefaultApp.DefaultAppFlow.IsSnoozed(DefaultAppSettingsNow(), null))
        {
            return;
        }

        _defaultAppOfferStarted = true;
        if (RecoveryOfferTask is { } recovery)
        {
            await recovery;
        }

        if (!IsClosing && DefaultAppFlow is { } flow)
        {
            await flow.OfferAtStartAsync(_closeToken);
        }
    }

    /// <summary>The command "Set as default app" (the ribbon, the command search, the menu, the settings dialog).</summary>
    internal void MakeDefaultApp()
    {
        if (_options.IsMeasuring || DefaultAppFlow is not { } flow)
        {
            return;
        }

        _ = GuardAsync(() => flow.MakeDefaultFromCommandAsync(_closeToken));
    }
}
