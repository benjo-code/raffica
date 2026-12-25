using Raffica.Shell;

namespace Raffica.Sheets;

/// <summary>The command line of the Sheets app. An invalid switch throws <see cref="ArgumentException"/>; anything that is not a switch is a file to open.</summary>
internal sealed record SheetsOptions
{
    /// <summary>The files named on the command line, in order.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>The UI language given with <c>--lang</c> (<c>en</c> or <c>de</c>); null: the stored setting, then the language of the system.</summary>
    public string? Lang { get; init; }

    /// <summary>The theme given with <c>--theme</c>, which wins over the stored one; null: the stored theme.</summary>
    public ThemeMode? Theme { get; init; }

    public bool HighContrast { get; init; }

    /// <summary>The JSON file with the settings instead of the default one; the other files of the app lie next to it.</summary>
    public string? SettingsFile { get; init; }

    /// <summary>Prints the value of this string key and exits before any window exists (the CI smoke test).</summary>
    public string? PrintString { get; init; }

    public static SheetsOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var options = new SheetsOptions();
        var files = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--lang":
                    options = options with
                    {
                        Lang = Value(args, ref i) switch
                        {
                            "en" => "en",
                            "de" => "de",
                            var other => throw new ArgumentException($"unknown language '{other}' (expected en or de)"),
                        },
                    };
                    break;
                case "--theme":
                    options = options with
                    {
                        Theme = Value(args, ref i) switch
                        {
                            "light" => ThemeMode.Light,
                            "dark" => ThemeMode.Dark,
                            "system" => ThemeMode.System,
                            var other => throw new ArgumentException($"unknown theme '{other}' (expected light, dark or system)"),
                        },
                    };
                    break;
                case "--high-contrast":
                    options = options with { HighContrast = true };
                    break;
                case "--settings-file":
                    options = options with { SettingsFile = Value(args, ref i) };
                    break;
                case "--print-string":
                    options = options with { PrintString = Value(args, ref i) };
                    break;
                case var other when other.StartsWith("-psn_", StringComparison.Ordinal):
                    // The process serial number that older macOS puts into argv when the Finder starts the app: not a file, not a switch.
                    break;
                case var other when other.StartsWith("--", StringComparison.Ordinal):
                    throw new ArgumentException($"unknown switch '{other}'");
                default:
                    files.Add(args[i]);
                    break;
            }
        }

        return options with { Files = files };
    }

    private static string Value(string[] args, ref int i) =>
        i + 1 < args.Length ? args[++i] : throw new ArgumentException($"the switch '{args[i]}' needs a value");
}
