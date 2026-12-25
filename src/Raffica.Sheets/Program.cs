using System.Globalization;
using Avalonia;
using Raffica.Core.Hosting;
using Raffica.Hosting;
using Raffica.Shell.Localization;

namespace Raffica.Sheets;

internal static class Program
{
    private const int UsageError = 1;
    private static readonly TimeSpan HandOverTimeout = TimeSpan.FromSeconds(1);

    [STAThread]
    public static int Main(string[] args)
    {
        // Native AOT: AppContext must be initialized before any other thread starts.
        _ = AppContext.GetData("System.GC.Server");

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

        // The first instance keeps the lock; a later one hands its files over and ends before any Avalonia start. If the first one does not answer in time, this process starts as an
        // ordinary window. Sheets has its own name, so it never meets the other apps.
        var name = AppFiles.Sheets.InstanceName(options.SettingsFile);
        using var instance = SingleInstance.TryBecomePrimary(name);
        if (instance is null && TryHandOver(name, options))
        {
            return 0;
        }

        try
        {
            return BuildAvaloniaApp(options, instance).StartWithClassicDesktopLifetime([]);
        }
        catch (Exception ex)
        {
            // No display, no usable backend.
            Console.Error.WriteLine($"error: the window could not be shown: {ex.GetType().Name}: {ex.Message}");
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

    // Whatever goes wrong with the hand-over, this process starts as an ordinary window instead of failing without one.
    private static bool TryHandOver(string name, SheetsOptions options)
    {
        try
        {
            return InstanceHandover.TryHandOver(name, options.Files, HandOverTimeout);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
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
