using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Raffica.Core.Hosting;
using Raffica.Core.Settings;
using Raffica.Distribution;
using Raffica.Hosting;
using Raffica.Hosting.Recovery;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Sheets.Settings;
using Raffica.Shell;
using Raffica.Shell.Localization;

namespace Raffica.Sheets;

internal sealed partial class App : Application
{
    private readonly SheetsOptions _options;
    private readonly SingleInstance? _instance;

    // Read once for the language, the theme and the first window; every later window (macOS) reads the files again.
    private readonly SheetsSettingsStore _settings;

    // Whether the windows belong to a host and have their menus in the menu bar: on macOS, where the app goes on without a window. A measurement has one window and ends with it.
    private readonly bool _isHosted;

    // The recovery copies are offered once, whichever window comes first.
    private readonly RecoveryCoordinator _recovery = new();

    // On macOS: the owner of the windows, and the menu under the name of the app, which is there first.
    private WindowHost? _host;
    private SheetsMacMenu? _menu;

    /// <param name="isMacOs">Whether the app runs on macOS (null: asks the system).</param>
    public App(SheetsOptions options, SingleInstance? instance = null, bool? isMacOs = null)
    {
        _options = options;
        _instance = instance;
        _settings = new SheetsSettingsStore(options.SettingsFile);
        _isHosted = (isMacOs ?? OperatingSystem.IsMacOS()) && !options.IsMeasuring;
    }

    public override void Initialize()
    {
        // The language at start: --lang, then the stored setting, then the UI language of the operating system.
        var culture = Languages.Resolve(_options.Lang ?? _settings.Shell.Language, CultureInfo.CurrentUICulture);
        ShellStrings.Culture = culture;
        SheetsStrings.Culture = culture;
        DistributionStrings.Culture = culture;

        AvaloniaXamlLoader.Load(this);
        ShellTheme.Apply(this, _options.Theme ?? _settings.Shell.Theme, AppInk.Sheets, _options.HighContrast ? true : null);

        // Here and no later: Avalonia takes the menu of the application right after this method, makes one of its own when there is none, and never looks again.
        if (_isHosted)
        {
            _menu = CreateMenu();
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = CreateWindow(_options, _settings);

            // macOS keeps the app alive when its last window closes (the Dock icon stays, Finder files and "reopen" make a new window): the host owns the windows.
            // Windows and Linux end with the last window.
            if (_isHosted)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var host = _host = new WindowHost(
                    files =>
                    {
                        var next = CreateWindow(_options with { Files = files }, new SheetsSettingsStore(_options.SettingsFile));
                        next.Show();
                        return next;
                    },
                    () => desktop.Shutdown(),
                    Dispatcher.UIThread);
                host.Adopt(window);
                HostedInput.Start(window, host, this.TryGetFeature<IActivatableLifetime>(), _instance);
                host.CurrentChanged += _menu!.Refresh;
                _menu.Refresh();
            }
            else if (_instance is not null)
            {
                window.Listen(_instance);
            }

            desktop.MainWindow = window;
            if (_options.IsMeasuring)
            {
                // Held by its watchdog and the events of the window until it ends.
                new Measurement(_options, window, Console.Out, code => desktop.Shutdown(code)).Start();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private SheetsWindow CreateWindow(SheetsOptions options, SheetsSettingsStore settings)
    {
        var window = new SheetsWindow(options, settings, new RecentService(new RecentFilesStore(AppFiles.Sheets.RecentPathFor(options.SettingsFile))), deferRibbon: true)
        {
            RecoveryOffer = _recovery,
        };
        if (_isHosted)
        {
            SheetsMacMenu.Attach(window);
        }

        return window;
    }

    // The menu under the name of the app; the others belong to the windows. Its Open is there while no window is, and the file dialog needs one: the host makes it first.
    private SheetsMacMenu CreateMenu()
    {
        var ui = Dispatcher.UIThread;
        var menu = new SheetsMacMenu(() => _host?.Current as ISheetsMenuWindow, () => _ = SheetsWindow.GuardAsync(OpenInNewWindowAsync), SheetsMenuPart.App);
        NativeMenu.SetMenu(this, menu.Menu);
        menu.Refresh();
        return menu;

        async Task OpenInNewWindowAsync()
        {
            if (_host is not { } host)
            {
                return;
            }

            host.Reopen();

            // The host has posted the window; this runs behind it.
            await ui.InvokeAsync(static () => { });
            if (host.Current is SheetsWindow window)
            {
                await window.OpenFromDialogAsync();
            }
        }
    }
}
