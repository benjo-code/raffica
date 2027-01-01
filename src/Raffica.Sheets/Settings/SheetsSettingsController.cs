using Avalonia;
using Raffica.Shell;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Settings;

/// <summary>Shows the settings dialog of the shell and applies what the user confirms: theme and compact ribbon at once, the language after a restart, which the dialog says.</summary>
/// <param name="store">The settings files.</param>
/// <param name="host">Where the dialog is shown.</param>
/// <param name="setCompact">Applies the compact ribbon to the frame.</param>
/// <param name="highContrast">Whether the command line asked for high contrast, which stays for the whole run.</param>
internal sealed class SheetsSettingsController(SheetsSettingsStore store, DialogHost host, Action<bool> setCompact, bool highContrast)
{
    /// <summary>Remembers where the window was when it closed.</summary>
    public void RememberWindow(WindowPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        if (placement.IsUsable)
        {
            _ = store.TrySave(store.Shell with { WindowPlacement = placement });
        }
    }

    /// <summary>Remembers "tabs only" (the chevron of the tab row).</summary>
    public void SaveTabsOnly(bool tabsOnly) => _ = store.TrySave(store.Shell with { TabsOnly = tabsOnly });

    /// <summary>Whether the navigator was open when it was last opened or closed.</summary>
    public bool ShowsNavigator => store.App.ShowNavigator;

    /// <summary>Remembers whether the navigator is open.</summary>
    public void SaveNavigator(bool isShown) => _ = store.TrySave(store.App with { ShowNavigator = isShown });

    /// <summary>Whether recovery copies of unsaved work are kept, as it was last chosen.</summary>
    public bool KeepsCopies => store.Shell.Autosave;

    /// <summary>Shows the dialog; does nothing while another dialog is open.</summary>
    public void Open()
    {
        if (host.IsOpen)
        {
            return;
        }

        host.Show(SettingsDialog.Create(
            store.Shell,
            chosen =>
            {
                host.Close();
                Apply(chosen);
            },
            host.Close,
            new SettingsDialogOptions(AutosaveLabel: SheetsStrings.SettingsAutosaveLabel)));
    }

    private void Apply(ShellSettings settings)
    {
        // Applied first: whatever happens to the file, the choice is in force for this run.
        if (Application.Current is { } app)
        {
            ShellTheme.Apply(app, settings.Theme, AppInk.Sheets, highContrast ? true : null);
        }

        setCompact(settings.CompactCommandBar);
        _ = store.TrySave(settings);
    }
}
