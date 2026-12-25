using System.Text.Json;
using System.Text.Json.Serialization;
using Raffica.Core.Settings;
using Raffica.Hosting;
using Raffica.Shell.Frame;
using ShellSettingsStore = Raffica.Shell.Frame.SettingsStore;

namespace Raffica.Sheets.Settings;

/// <summary>The settings only Sheets has; theme, language, the ribbon and the window placement are in <see cref="ShellSettings"/>.</summary>
/// <param name="ShowNavigator">Whether the navigator pane is open.</param>
internal sealed record SheetsSettings(bool ShowNavigator = false);

/// <summary>Source-generated JSON metadata for the settings file (no reflection, Native AOT safe).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(SheetsSettings))]
internal sealed partial class SheetsSettingsJsonContext : JsonSerializerContext;

/// <summary>
/// The two settings files of a window: the shell file and the Sheets file beside it. Both are read once, when the store is made; a missing or damaged file gives the defaults. A save changes the
/// value in memory first, so a file that cannot be written leaves it for this run only. Each later window (macOS) gets a store of its own, which reads what the window before it wrote.
/// </summary>
internal sealed class SheetsSettingsStore
{
    private readonly ShellSettingsStore _shell;
    private readonly string _appPath;

    /// <param name="settingsFile">The file given with <c>--settings-file</c>, or null for the user's own.</param>
    public SheetsSettingsStore(string? settingsFile)
    {
        _shell = new ShellSettingsStore(AppFiles.Sheets.ShellPathFor(settingsFile));
        _appPath = AppFiles.Sheets.AppSettingsPathFor(settingsFile);
        Shell = _shell.Load();
        App = Load(_appPath);
    }

    /// <summary>The shell settings in force.</summary>
    public ShellSettings Shell { get; private set; }

    /// <summary>The Sheets settings in force.</summary>
    public SheetsSettings App { get; private set; }

    /// <summary>Takes the shell settings over and writes their file; false when that failed. Nothing is written for settings that did not change.</summary>
    public bool TrySave(ShellSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings == Shell)
        {
            return true;
        }

        Shell = settings;
        return _shell.TrySave(settings);
    }

    /// <summary>Takes the Sheets settings over and writes their file; false when that failed. Nothing is written for settings that did not change.</summary>
    public bool TrySave(SheetsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings == App)
        {
            return true;
        }

        App = settings;
        return JsonFile.TryWrite(_appPath, JsonSerializer.Serialize(settings, SheetsSettingsJsonContext.Default.SheetsSettings));
    }

    private static SheetsSettings Load(string path)
    {
        try
        {
            return JsonFile.ReadText(path) is { } text && JsonSerializer.Deserialize(text, SheetsSettingsJsonContext.Default.SheetsSettings) is { } settings
                ? settings
                : new SheetsSettings();
        }
        catch (JsonException)
        {
            return new SheetsSettings();
        }
    }
}
