using System.Globalization;
using Avalonia;
using Raffica.Core.Hosting;
using Raffica.Hosting;
using Raffica.Shell.Localization;

namespace Raffica.Sheets;

internal static class Program
{
    private const int UsageError = 1;

    [STAThread]
    public static int Main(string[] args)
    {
        // Native AOT: AppContext must be initialized before any other thread starts.
        _ = AppContext.GetData("System.GC.Server");

        if (args is ["--tmp-font-probe"])
        {
            Raffica.Fonts.TmpFontProbe.Run(Console.Out);
            return 0;
        }

        if (args is ["--tmp-emoji-probe", var way])
        {
            Raffica.Fonts.TmpEmojiProbe.Run(Console.Out, way);
            return 0;
        }

        SheetsOptions options;
        try
        {
            options = SheetsOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return UsageError;
        }

        if (options.PrintString is { } key)
        {
            return PrintString(key, options.Lang, Console.Out, Console.Error);
        }

        // A measurement is a process of its own: it hands its file to no running app, and only the run that waits for a second file takes those of a later launch. It says of an
        // error only what it is.
        if (options.IsMeasuring)
        {
            return RunMeasurement(options);
        }

        // The first instance keeps the lock; a later one hands its files over and ends before any Avalonia start. If the first one does not answer in time, this process starts as an
        // ordinary window. Sheets has its own name, so it never meets the other apps.
        var name = AppFiles.Sheets.InstanceName(options.SettingsFile);
        using var instance = SingleInstance.TryBecomePrimary(name);
        if (instance is null && InstanceHandover.TryHandOver(name, options.Files))
        {
            return 0;
        }

        return Run(options, instance, static ex => $"{ex.GetType().Name}: {ex.Message}");
    }

    private static int RunMeasurement(SheetsOptions options)
    {
        if (MeasurementRun.KindOf(options.MeasureSwitch) != MeasurementKind.Second)
        {
            return Run(options, null, static ex => ex.GetType().Name);
        }

        // Without the lock the second launch would hand its file to somebody else, and the run would wait for it until its watchdog.
        using var instance = SingleInstance.TryBecomePrimary(AppFiles.Sheets.InstanceName(options.SettingsFile));
        if (instance is not { IsCoordinated: true })
        {
            Console.Error.WriteLine(instance is null ? "error: another instance uses the settings file of this run" : "error: the lock of this run cannot be used");
            return MeasurementRun.Failed;
        }

        return Run(options, instance, static ex => ex.GetType().Name);
    }

    private static int Run(SheetsOptions options, SingleInstance? instance, Func<Exception, string> describe)
    {
        try
        {
            return BuildAvaloniaApp(options, instance).StartWithClassicDesktopLifetime([]);
        }
        catch (Exception ex)
        {
            // No display, no usable backend.
            Console.Error.WriteLine($"error: the window could not be shown: {describe(ex)}");
            return UsageError;
        }
    }

    /// <summary>The <c>--print-string</c> switch: prints a string of the app or, failing that, of the shell. Returns the exit code: 0, or 1 for an unknown key.</summary>
    internal static int PrintString(string key, string? lang, TextWriter output, TextWriter error)
    {
        var culture = Languages.Resolve(lang, CultureInfo.CurrentUICulture);
        foreach (var get in new Func<string, CultureInfo, string>[] { SheetsStrings.GetIn, ShellStrings.GetIn })
        {
            try
            {
                output.WriteLine(get(key, culture));
                return 0;
            }
            catch (InvalidOperationException)
            {
                // Not a key of this table.
            }
        }

        error.WriteLine($"error: unknown string '{key}'");
        return UsageError;
    }

    private static AppBuilder BuildAvaloniaApp(SheetsOptions options, SingleInstance? instance)
    {
        var builder = AppBuilder.Configure(() => new App(options, instance)).UsePlatformDetect();

        // The rendering choice of the suite (Docs/DECISIONS.md, "Raffica PDF: software rendering is the Windows default"): software on Windows, on macOS only when RAFFICA_RENDERING=software,
        // untouched on Linux. RAFFICA_RENDERING=default opts out on Windows.
        var choice = RenderingChoiceParser.For(RenderingChoiceParser.CurrentPlatform, Environment.GetEnvironmentVariable(RenderingChoiceParser.VariableName));
        if (choice == RenderingChoice.Software)
        {
            if (OperatingSystem.IsWindows())
            {
                builder = builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
            }
            else if (OperatingSystem.IsMacOS())
            {
                builder = builder.With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] });
            }
        }

        return builder;
    }
}
