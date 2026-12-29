using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;
using SheetsCorpus.Generate;

namespace SheetsCorpus;

/// <summary>
/// <c>sheets-corpus</c>: the compatibility corpus of Raffica Sheets (testdata/sheets-corpus) and the generator of its own files. Exit codes: 0 ok, 1 findings, 2 usage
/// or an input that cannot be read. The output names files by their id or their path in the corpus, parts, sheet numbers and cells, and never holds text of a file (<c>census</c> names only functions of Excel).
/// </summary>
internal static partial class Program
{
    /// <summary>The most differences <c>compare</c> prints.</summary>
    private const int MaxDifferences = 50;

    private const string Usage = """
        usage:
          sheets-corpus check --root <dir> [--allow-uncovered]
          sheets-corpus run --root <dir> [--out <csv>] [--keep <dir>]   (--keep leaves both saved forms of every workbook there, in plain/ and rewritten/)
          sheets-corpus add <xlsx|xlsm|csv> --root <dir> --id <id> --source <url|text> --license <spdx> --license-file <path>
          sheets-corpus compare <a.xlsx> <b.xlsx>
          sheets-corpus table --root <dir> --out <md>
          sheets-corpus generate --out <dir> [--large]   (the files generated-* of the corpus; with --large instead of them a CSV file and a workbook of 1,000,000 rows, and a workbook of 510,225 formulas)
          sheets-corpus edit --in <xlsx> --out <xlsx> --set <sheet>!<cell>=<number>   (the sheets count from 0: 0!B7=12.5)
          sheets-corpus edit --in <xlsx> --out <xlsx> --clear-formula <sheet>!<cell> [--keep-calc-chain]   (puts the result in the place of the formula; with --keep-calc-chain the file is damaged on purpose)
          sheets-corpus edit --in <xlsx> --out <xlsx> --insert-rows|--delete-rows <sheet>!<first>:<last>   (the rows count from 1: 0!3:4)
          sheets-corpus edit ... --calculate   (calculates what the change reaches before the save)
          sheets-corpus calculate --in <xlsx> --expect <xlsx>   (calculates everything and compares the cells with those of the other file, without the volatile ones)
          sheets-corpus functions --out <md> [--cases <tsv>]   (the functions of the engine; --cases is testdata/sheets-functions/cases.tsv by default)
          sheets-corpus census --root <dir>   (function names and counts of every .xlsx and .xlsm below the folder)
        """;

    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            return args switch
            {
                [] => Fail(error, "a command is missing"),
                ["check", .. var rest] => Check(rest, output, error),
                ["run", .. var rest] => RunCorpus(rest, output, error),
                ["add", .. var rest] => Add(rest, output, error),
                ["compare", .. var rest] => Compare(rest, output, error),
                ["table", .. var rest] => Table(rest, output, error),
                ["generate", .. var rest] => Generate(rest, output, error),
                ["edit", .. var rest] => EditCommand.Run(rest, output, error),
                ["calculate", .. var rest] => CalculateCommand.Run(rest, output, error),
                ["functions", .. var rest] => FunctionsCommand.Run(rest, output, error),
                ["census", .. var rest] => CensusCommand.Run(rest, output, error),
                _ => Fail(error, "unknown command"),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error.WriteLine($"sheets-corpus: failed ({CorpusRun.Describe(ex)})");
            return 1;
        }
    }

    internal static int Fail(TextWriter error, string message)
    {
        error.WriteLine("sheets-corpus: " + message);
        error.WriteLine(Usage);
        return 2;
    }

    /// <summary>Opens a workbook and reads all of it; one that cannot be read is a line on <paramref name="error"/> and null.</summary>
    internal static XlsxFile? TryRead(string path, TextWriter error)
    {
        XlsxFile? file = null;
        try
        {
            file = XlsxFile.Open(path);
            file.ReadAll();
            return file;
        }
        catch (Exception ex) when (ex is XlsxFormatException or XlsxLimitException or IOException or UnauthorizedAccessException)
        {
            file?.Dispose();
            error.WriteLine($"sheets-corpus: an input file cannot be read ({CorpusRun.Describe(ex)})");
            return null;
        }
    }

    private static int Check(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--root"], ["--allow-uncovered"], 0, out var options, out var problem) || options.Value("--root") is not { } root)
        {
            return Fail(error, problem ?? "check needs --root");
        }

        var problems = CorpusCheck.Run(root, requireCoverage: !options.Has("--allow-uncovered"));
        foreach (var line in problems)
        {
            output.WriteLine(line);
        }

        output.WriteLine(problems.Count == 0 ? "sheets-corpus check: ok" : string.Create(CultureInfo.InvariantCulture, $"sheets-corpus check: {problems.Count} problem(s)"));
        return problems.Count == 0 ? 0 : 1;
    }

    private static int RunCorpus(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--root", "--out", "--keep"], [], 0, out var options, out var problem) || options.Value("--root") is not { } root)
        {
            return Fail(error, problem ?? "run needs --root");
        }

        if (TryManifest(root, error) is not { } manifest)
        {
            return 2;
        }

        var csv = new StringBuilder(CorpusRun.Header).Append('\n');
        output.WriteLine(CorpusRun.Header);
        var passed = true;
        foreach (var (entry, row) in CorpusRun.Evaluate(root, manifest, options.Value("--keep")))
        {
            var line = string.Create(CultureInfo.InvariantCulture, $"{entry.Id},{Flag(row.Opens)},{Flag(row.Saves)},{Flag(row.UnloadedIdentical)},{Flag(row.RewriteEqual)},{row.Milliseconds}");
            output.WriteLine(line);
            csv.Append(line).Append('\n');
            passed &= row.Passed;
            if (!row.Passed)
            {
                error.WriteLine($"{entry.Id}: {row.Problem}");
            }
        }

        if (options.Value("--out") is { } path)
        {
            File.WriteAllText(path, csv.ToString());
        }

        return passed ? 0 : 1;

        static string Flag(bool value) => value ? "true" : "false";
    }

    private static int Compare(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, [], [], 2, out var options, out var problem))
        {
            return Fail(error, problem ?? "compare needs two files");
        }

        using var expected = TryRead(options.Positional[0], error);
        using var actual = expected is null ? null : TryRead(options.Positional[1], error);
        if (expected is null || actual is null)
        {
            return 2;
        }

        var differences = WorkbookComparer.Differences(expected.Workbook, actual.Workbook, MaxDifferences);
        foreach (var line in differences)
        {
            output.WriteLine(line);
        }

        var count = differences.Count < MaxDifferences ? differences.Count.ToString(CultureInfo.InvariantCulture) : MaxDifferences.ToString(CultureInfo.InvariantCulture) + " or more";
        output.WriteLine(differences.Count == 0 ? "sheets-corpus compare: equal" : $"sheets-corpus compare: {count} difference(s)");
        return differences.Count == 0 ? 0 : 1;
    }

    private static int Table(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--root", "--out"], [], 0, out var options, out var problem)
            || options.Value("--root") is not { } root || options.Value("--out") is not { } path)
        {
            return Fail(error, problem ?? "table needs --root and --out");
        }

        if (TryManifest(root, error) is not { } manifest)
        {
            return 2;
        }

        File.WriteAllText(path, CorpusTable.Build(root, manifest));
        output.WriteLine("sheets-corpus table: written");
        return 0;
    }

    private static int Generate(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--out"], ["--large"], 0, out var options, out var problem) || options.Value("--out") is not { } folder)
        {
            return Fail(error, problem ?? "generate needs --out");
        }

        if (options.Has("--large"))
        {
            LargeFiles.Write(folder, LargeFiles.Rows);
        }
        else
        {
            foreach (var file in Generator.Files)
            {
                var path = Path.Combine(folder, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Build());
            }
        }

        output.WriteLine("sheets-corpus generate: written");
        return 0;
    }

    /// <summary>The manifest of a corpus, or null after a line on <paramref name="error"/>.</summary>
    private static CorpusManifest? TryManifest(string root, TextWriter error)
    {
        try
        {
            var manifest = CorpusManifest.Load(root);
            if (manifest.Schema == CorpusManifest.CurrentSchema)
            {
                return manifest;
            }

            error.WriteLine($"sheets-corpus: the manifest has another schema than {CorpusManifest.CurrentSchema}");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Its message can hold a path or a value.
            error.WriteLine($"sheets-corpus: {CorpusManifest.FileName} cannot be read ({ex.GetType().Name})");
        }

        return null;
    }

    private static int Add(string[] args, TextWriter output, TextWriter error)
    {
        if (!Options.TryParse(args, ["--root", "--id", "--source", "--license", "--license-file"], [], 1, out var options, out var problem))
        {
            return Fail(error, problem ?? "add needs a file");
        }

        string?[] values = [options.Value("--root"), options.Value("--id"), options.Value("--source"), options.Value("--license"), options.Value("--license-file")];
        if (values.Any(string.IsNullOrWhiteSpace))
        {
            return Fail(error, "add needs --root, --id, --source, --license and --license-file");
        }

        var (file, root, id, source, license, licenseFile) = (options.Positional[0], values[0]!, values[1]!, values[2]!, values[3]!, values[4]!);
        if (!IdPattern().IsMatch(id))
        {
            return Refuse("the id must be lower-case letters, digits and hyphens");
        }

        if (!CorpusFeatures.AllowedLicenses.Contains(license, StringComparer.Ordinal))
        {
            return Refuse($"the licence is not in the allowed list ({string.Join(", ", CorpusFeatures.AllowedLicenses)})");
        }

        if (!CorpusEntry.IsCorpusFile(file) || !File.Exists(file) || !File.Exists(licenseFile))
        {
            return Refuse("the file must be an existing .xlsx, .xlsm or .csv and the licence file must exist");
        }

        var manifest = new CorpusManifest();
        if (File.Exists(CorpusManifest.PathIn(root)))
        {
            if (TryManifest(root, error) is not { } existing)
            {
                return 2;
            }

            manifest = existing;
        }

        if (manifest.Files.Any(f => f.Id == id))
        {
            return Refuse($"the id '{id}' is already in the manifest");
        }

        IReadOnlySet<string> features;
        try
        {
            features = FeatureDetector.Detect(file);
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException)
        {
            return Refuse("the file is not readable as a package");
        }

        var entry = new CorpusEntry
        {
            Id = id,
            Path = $"{id}/{id}{Path.GetExtension(file).ToLowerInvariant()}",
            Sha256 = CorpusCheck.HashOf(file),
            Source = source,
            License = license,
            LicenseFile = $"licenses/{id}-{Path.GetFileName(licenseFile)}",
            Retrieved = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Features = [.. features.Order(StringComparer.Ordinal)],
        };
        manifest.Files.Add(entry);
        CopyIn(root, manifest, [(file, entry.Path), (licenseFile, entry.LicenseFile)]);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sheets-corpus add: {id} ({features.Count} feature(s))"));
        return 0;

        int Refuse(string message)
        {
            error.WriteLine("sheets-corpus: " + message);
            return 1;
        }
    }

    /// <summary>Copies files into the corpus and saves its manifest. When one of it fails, what was created is removed again.</summary>
    private static void CopyIn(string root, CorpusManifest manifest, (string From, string To)[] files)
    {
        var undo = new Stack<Action>();
        try
        {
            foreach (var (from, to) in files)
            {
                var target = Path.Combine(root, to);
                var folder = Path.GetDirectoryName(target)!;
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                    undo.Push(() => Directory.Delete(folder));
                }

                File.Copy(from, target, overwrite: false);
                undo.Push(() => File.Delete(target));
            }

            manifest.Save(root);
        }
        catch
        {
            foreach (var step in undo)
            {
                step();
            }

            throw;
        }
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex IdPattern();
}
