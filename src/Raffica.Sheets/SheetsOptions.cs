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

    /// <summary>
    /// The measurement of this run (<c>--measure-startup</c>, <c>--measure-second</c>, <c>--measure-scroll</c>, <c>--measure-jump</c>, <c>--measure-edit</c>, <c>--measure-edit-early</c>,
    /// <c>--measure-work</c> or <c>--measure-memory</c>), or null; see <see cref="Measurement"/>.
    /// </summary>
    public string? MeasureSwitch { get; init; }

    /// <summary>
    /// Whether this is a measurement: one window that asks and says nothing, and neither uses nor stores where it was, what was open and the recent files. Only <c>--measure-second</c> takes the
    /// files of a later launch.
    /// </summary>
    public bool IsMeasuring => MeasureSwitch is not null;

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
                case "--measure-startup" or "--measure-second" or "--measure-scroll" or "--measure-jump" or "--measure-edit" or "--measure-edit-early" or "--measure-work"
                    or "--measure-memory":
                    var measure = args[i];
                    if (options.MeasureSwitch is { } first)
                    {
                        throw new ArgumentException($"'{first}' and '{measure}' cannot be combined (one measurement per run)");
                    }

                    options = options with { MeasureSwitch = measure };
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

        if (options.MeasureSwitch is { } wanted)
        {
            if (options.SettingsFile is null)
            {
                throw new ArgumentException($"'{wanted}' needs --settings-file (a measurement never reads or writes the settings of the user)");
            }

            if (files.Count != 1)
            {
                throw new ArgumentException($"'{wanted}' needs one file to open");
            }
        }

        return options with { Files = files };
    }

    private static string Value(string[] args, ref int i) =>
        i + 1 < args.Length ? args[++i] : throw new ArgumentException($"the switch '{args[i]}' needs a value");
}
