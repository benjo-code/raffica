using System.Globalization;
using Raffica.Core.Distribution;
using Raffica.Shell;

namespace Raffica.Write;

/// <summary>The command line of the Write app. An invalid switch throws <see cref="ArgumentException"/>; anything that is not a switch is a file to open.</summary>
internal sealed class WriteOptions
{
    /// <summary>The files named on the command line, in order.</summary>
    public IReadOnlyList<string> Files { get; private init; } = [];

    /// <summary>The UI language given with <c>--lang</c> (<c>en</c> or <c>de</c>); null: the stored setting, then the language of the system.</summary>
    public string? Lang { get; private init; }

    public ThemeMode Theme { get; private init; } = ThemeMode.System;

    /// <summary>True if <c>--theme</c> was given; it then wins over the stored theme.</summary>
    public bool ThemeGiven { get; private init; }

    public bool HighContrast { get; private init; }

    /// <summary>The JSON file with the settings instead of the default one; the other files of the app lie next to it.</summary>
    public string? SettingsFile { get; private init; }

    /// <summary>Prints the value of this string key and exits before any window exists (the CI smoke test).</summary>
    public string? PrintString { get; private init; }

    /// <summary>Registers the app for <c>.docx</c> files in this scope (<c>--register-file-types=user|machine</c>, run by the installer) and exits before any window exists.</summary>
    public RegistrationScope? RegisterFileTypes { get; private init; }

    /// <summary>Removes that registration (<c>--unregister-file-types=user|machine</c>, run by the uninstaller) and exits before any window exists.</summary>
    public RegistrationScope? UnregisterFileTypes { get; private init; }

    /// <summary>
    /// The staging folder given with <c>--finish-update</c> (the Windows update helper, a copy of the program): it waits, verifies the download, runs the installer,
    /// shows its progress and ends; it runs before the instance check and never opens the normal window.
    /// </summary>
    public string? FinishUpdate { get; private init; }

    /// <summary>The process to wait for before anything else (<c>--after-process &lt;id&gt;</c>): the app that started the helper or the new program after an update.</summary>
    public int? AfterProcess { get; private init; }

    /// <summary>True for <c>--restore-session</c>: the start after an update opens the documents of the session file once and deletes the file.</summary>
    public bool RestoreSession { get; private init; }

    /// <summary>The file that is the active tab once all of <see cref="Files"/> are open (the session of an update names it); null: the last file opened stays active.</summary>
    public string? ActiveFile { get; private init; }

#if DEBUG
    /// <summary>A Debug build only (the live pass of milestone 4.8): <c>--simulate-crash</c> makes the app throw an unhandled exception on the UI thread after the first sharp page, so that the crash card shows. A Release build has no such switch (it is an unknown switch there).</summary>
    public bool SimulateCrash { get; private init; }
#endif

    /// <summary>
    /// The measurement switch of the run (at most one): <c>--measure-startup</c> (the line <c>first-page</c>), <c>--measure-second</c>
    /// (also <c>second-page</c> for a file handed over by a second launch), <c>--measure-scroll</c> (also <c>scroll ...</c>) or
    /// <c>--measure-memory</c> (also <c>memory-bytes ...</c>) <c>--measure-typing</c> (also <c>typing ...</c> rows) or <c>--measure-typing-background</c> (also one <c>typing-background ...</c> row), <c>--measure-typing-pane</c> (the typing rows with the formatting pane open) or <c>--measure-format</c> (also <c>format ...</c> rows) or <c>--measure-structure</c> (also <c>structure ...</c> rows) or <c>--measure-sections</c> (also <c>sections ...</c> rows) or <c>--measure-typing-sections-pane</c> (the typing rows with the Sections pane open) or <c>--measure-objects</c> (also <c>objects ...</c> rows) or <c>--measure-gesture</c> (also <c>gesture ...</c> rows) or <c>--measure-typing-objects</c> (the typing rows at a picture and in a cell) or <c>--measure-typing-snapshot</c> (the typing rows while recovery snapshots are written back to back, also one <c>snapshot ...</c> row) or <c>--measure-fields</c> (the field commands and the field refresh, <c>fields ...</c> rows) or <c>--measure-typing-fields</c> (the typing rows in a document with a table of contents, with the field refresh between the keys) or <c>--measure-find</c> (search, replace and a link, <c>find ...</c> rows) or <c>--measure-typing-find</c> (the typing rows with the find bar open while the search works) or <c>--measure-review</c> (the Review commands on the thesis with 200 tracked changes, <c>review ...</c> rows) or <c>--measure-typing-review</c> (the typing rows with the revisions pane open) or <c>--measure-typing-outline</c> (the typing rows with the Outline pane open) or <c>--measure-comments</c> and <c>--measure-typing-comments</c> (the comment commands and the typing rows with the comments pane open) or <c>--measure-spell</c> (the spell check: dictionary loads, the first pass over the view, the full pass and suggestions, <c>spell ...</c> rows) or <c>--measure-typing-spell</c> (the typing rows with the spell check on and the marks drawn); null for a normal run. See <see cref="Measurement"/>.
    /// </summary>
    public string? MeasureSwitch { get; private init; }

    /// <summary>True for a measurement run.</summary>
    public bool IsMeasuring => MeasureSwitch is not null;

    /// <summary>True for the two measurement runs that follow the field refresh (every other measurement run has none).</summary>
    public bool MeasuresFields => MeasureSwitch is "--measure-fields" or "--measure-typing-fields";

    /// <summary>True for the two measurement runs that measure a copy of the thesis with tracked changes (see <see cref="ReviewSeed"/>).</summary>
    public bool MeasuresReview => MeasureSwitch is "--measure-review" or "--measure-typing-review";

    /// <summary>True for the two measurement runs that measure a copy of the thesis with comments (see <see cref="CommentSeed"/>).</summary>
    public bool MeasuresComments => MeasureSwitch is "--measure-comments" or "--measure-typing-comments";

    /// <summary>True for the typing run with the spell check (<c>--measure-typing-spell</c>): the one measurement run whose window makes a spell runner. Every other run has none; <c>--measure-spell</c> makes and times its own.</summary>
    public bool RunsSpelling => MeasureSwitch == "--measure-typing-spell";

    /// <summary>The same options with other files to open (a window of the macOS host starts with the files it was given; the session of an update also names the file to select).</summary>
    public WriteOptions WithFiles(IReadOnlyList<string> files, string? activeFile = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new WriteOptions
        {
            MeasureSwitch = MeasureSwitch,
            Files = files,
            Lang = Lang,
            Theme = Theme,
            ThemeGiven = ThemeGiven,
            HighContrast = HighContrast,
            SettingsFile = SettingsFile,
            PrintString = PrintString,
            RegisterFileTypes = RegisterFileTypes,
            UnregisterFileTypes = UnregisterFileTypes,
            FinishUpdate = FinishUpdate,
            AfterProcess = AfterProcess,
            RestoreSession = RestoreSession,
            ActiveFile = activeFile,
#if DEBUG
            SimulateCrash = SimulateCrash,
#endif
        };
    }

    public static WriteOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var files = new List<string>();
        string? measure = null;
        string? lang = null;
        var theme = ThemeMode.System;
        var themeGiven = false;
        var highContrast = false;
        string? settingsFile = null;
        string? printString = null;
        RegistrationScope? register = null;
        RegistrationScope? unregister = null;
        string? finishUpdate = null;
        int? afterProcess = null;
        var restoreSession = false;
#if DEBUG
        var simulateCrash = false;
#endif

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--lang":
                    lang = Value(args, ref i) switch
                    {
                        "en" => "en",
                        "de" => "de",
                        var other => throw new ArgumentException($"unknown language '{other}' (expected en or de)"),
                    };
                    break;
                case "--theme":
                    theme = Value(args, ref i) switch
                    {
                        "light" => ThemeMode.Light,
                        "dark" => ThemeMode.Dark,
                        "system" => ThemeMode.System,
                        var other => throw new ArgumentException($"unknown theme '{other}' (expected light, dark or system)"),
                    };
                    themeGiven = true;
                    break;
                case "--high-contrast":
                    highContrast = true;
                    break;
                case "--settings-file":
                    settingsFile = Value(args, ref i);
                    break;
                case "--print-string":
                    printString = Value(args, ref i);
                    break;
                case "--finish-update":
                    finishUpdate = Value(args, ref i);
                    if (string.IsNullOrWhiteSpace(finishUpdate))
                    {
                        throw new ArgumentException("the switch '--finish-update' needs the staging folder");
                    }

                    break;
                case "--after-process":
                    afterProcess = int.TryParse(Value(args, ref i), NumberStyles.None, CultureInfo.InvariantCulture, out var process) && process > 0
                        ? process
                        : throw new ArgumentException("the switch '--after-process' needs a process id");
                    break;
                case "--restore-session":
                    restoreSession = true;
                    break;
#if DEBUG
                case "--simulate-crash":
                    simulateCrash = true;
                    break;
#endif
                case var other when other.StartsWith("--register-file-types", StringComparison.Ordinal):
                    register = Scope(other, "--register-file-types");
                    break;
                case var other when other.StartsWith("--unregister-file-types", StringComparison.Ordinal):
                    unregister = Scope(other, "--unregister-file-types");
                    break;
                case "--measure-startup" or "--measure-second" or "--measure-scroll" or "--measure-memory" or "--measure-typing" or "--measure-typing-background" or "--measure-typing-pane" or "--measure-format" or "--measure-structure" or "--measure-sections" or "--measure-objects" or "--measure-gesture" or "--measure-typing-objects" or "--measure-typing-sections-pane" or "--measure-typing-snapshot" or "--measure-fields" or "--measure-typing-fields" or "--measure-find" or "--measure-typing-find" or "--measure-review" or "--measure-typing-review" or "--measure-typing-outline" or "--measure-comments" or "--measure-typing-comments" or "--measure-spell" or "--measure-typing-spell":
                    if (measure is not null)
                    {
                        throw new ArgumentException($"'{args[i]}' and '{measure}' cannot be combined (one measurement per run)");
                    }

                    measure = args[i];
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

        if (register is not null && unregister is not null)
        {
            throw new ArgumentException("'--register-file-types' and '--unregister-file-types' cannot be combined");
        }

        if (measure is not null)
        {
            // A measurement never meets the settings, the recent files or the instance pipe of the user: they all follow --settings-file.
            if (string.IsNullOrWhiteSpace(settingsFile))
            {
                throw new ArgumentException($"'{measure}' needs --settings-file (a measurement never reads or writes the settings of the user)");
            }

            if (files.Count == 0)
            {
                throw new ArgumentException($"'{measure}' needs the file to open");
            }
        }

        return new WriteOptions
        {
            MeasureSwitch = measure,
            Files = files,
            Lang = lang,
            Theme = theme,
            ThemeGiven = themeGiven,
            HighContrast = highContrast,
            SettingsFile = settingsFile,
            PrintString = printString,
            RegisterFileTypes = register,
            UnregisterFileTypes = unregister,
            FinishUpdate = finishUpdate,
            AfterProcess = afterProcess,
            RestoreSession = restoreSession,
#if DEBUG
            SimulateCrash = simulateCrash,
#endif
        };
    }

    private static RegistrationScope Scope(string arg, string name)
    {
        var value = arg.StartsWith(name + "=", StringComparison.Ordinal) ? arg[(name.Length + 1)..] : null;
        return value switch
        {
            "user" => RegistrationScope.User,
            "machine" => RegistrationScope.Machine,
            _ => throw new ArgumentException($"'{name}' needs =user or =machine"),
        };
    }

    private static string Value(string[] args, ref int i)
    {
        var name = args[i];
        if (i + 1 >= args.Length)
        {
            throw new ArgumentException($"the switch '{name}' needs a value");
        }

        return args[++i];
    }
}
