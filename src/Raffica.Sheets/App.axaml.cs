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

    public App(SheetsOptions options, SingleInstance? instance = null)
    {
        _options = options;
        _instance = instance;
        _settings = new SheetsSettingsStore(options.SettingsFile);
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
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = CreateWindow(_options, _settings);

            // macOS keeps the app alive when its last window closes (the Dock icon stays, Finder files and "reopen" make a new window): the host owns the windows.
            // Windows and Linux end with the last window.
            if (OperatingSystem.IsMacOS())
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var host = new WindowHost(
                    files =>
                    {
                        var next = CreateWindow(_options with { Files = files }, new SheetsSettingsStore(_options.SettingsFile));
                        next.Show();
                        return next;
                    },
                    () => desktop.Shutdown(),
                    Dispatcher.UIThread);
                host.Adopt(window);
                StartHostedInput(window, host);
            }
            else if (_instance is not null)
            {
                window.Listen(_instance);
            }

            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static SheetsWindow CreateWindow(SheetsOptions options, SheetsSettingsStore settings) =>
        new(options, settings, new RecentService(new RecentFilesStore(AppFiles.Sheets.RecentPathFor(options.SettingsFile))), deferRibbon: true);

    // macOS hands files to the running app through the activation events, not the command line: the bridge subscribes now so nothing is lost before the first window opens, and the pipe of a
    // later launch starts at that window's Opened. Both feed the host, which decides which window gets the files.
    private void StartHostedInput(SheetsWindow first, WindowHost host)
    {
        FileActivationBridge? bridge = null;
        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
        {
            var source = new AvaloniaFileActivationSource(activatable);
            bridge = new FileActivationBridge(source);
            source.Reopened += host.Reopen;
        }

        void OnOpened(object? sender, EventArgs e)
        {
            first.Opened -= OnOpened;
            try
            {
                _instance?.StartListening(host.OpenFiles);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Without the listener a later launch opens a process of its own.
            }

            bridge?.Attach(host.OpenFiles);
        }

        first.Opened += OnOpened;
    }
}
