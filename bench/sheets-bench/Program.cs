using System.Globalization;
using System.Runtime;

namespace SheetsBench;

/// <summary>
/// <c>sheets-bench</c>: the headless speed bench of the Sheets libraries, on the large files of <c>sheets-corpus generate --large</c>. Every sample is a process of
/// its own. Exit codes: 0 ok, 1 a judged figure over its limit (with <c>--check</c>) or a failure, 2 usage, a missing file or a build that is not Native AOT.
/// The output holds file names, figures and counts, never text of a file.
/// </summary>
internal static class Program
{
    private const string Usage = """
        usage:
          sheets-bench run --data <dir> --machine <label> --commit <sha> --out <csv> [--runs 10] [--warmup 2] [--check]
          sheets-bench first-screen --file <xlsx|csv>   (one sample: the first 101 rows, then one line)
          sheets-bench whole --file <xlsx|csv>          (one sample: the whole file, for a workbook also viewports and two saves)
          sheets-bench raw --file <xlsx>                (one sample: a bare XmlReader loop over the same parts)
          sheets-bench scroll --file <xlsx|csv>         (one sample: 1,000 frames built and painted, the 95th and 99th percentile)
          sheets-bench calculate --file <xlsx>          (one sample: the formulas read, then cells changed)
          sheets-bench render --file <xlsx|csv> --out <png> [--sheet <n>] [--at <A1>] [--scale <s>]   (a picture of a sheet from a cell on)
        """;

    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            return args switch
            {
                ["run", .. var rest] => RunAll(rest, output, error),
                ["first-screen", "--file", var file] when File.Exists(file) => Samples.FirstScreen(file, output),
                ["whole", "--file", var file] when File.Exists(file) => Samples.Whole(file, output),
                ["raw", "--file", var file] when File.Exists(file) => Samples.Raw(file, output),
                ["scroll", "--file", var file] when File.Exists(file) => Scroll.Sample(file, output),
                ["calculate", "--file", var file] when File.Exists(file) => Calculate.Sample(file, output, error),
                ["render", .. var rest] => Render.Options.Parse(rest) is { } options && File.Exists(options.File)
                    ? Render.Picture(options, output)
                    : Fail(error, "render needs --file and --out <png>, and its other options in their form, or the file is missing"),
                _ => Fail(error, "unknown command, or a file is missing"),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The message of an exception can hold a path.
            error.WriteLine($"sheets-bench: failed ({ex.GetType().Name})");
            return 1;
        }
    }

    private static int RunAll(string[] args, TextWriter output, TextWriter error)
    {
        // RuntimeFeature.IsDynamicCodeSupported is false in a plain build too, because PublishAot writes its switch into every build. A JIT has compiled methods by now.
        if (JitInfo.GetCompiledMethodCount() > 0)
        {
            error.WriteLine("sheets-bench: this is not a Native AOT publish, so its times mean nothing. Use dotnet publish -c Release -r <rid>.");
            return 2;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["--runs"] = "10", ["--warmup"] = "2" };
        var isChecked = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--check":
                    isChecked = true;
                    break;
                case "--data" or "--machine" or "--commit" or "--out" or "--runs" or "--warmup" when i + 1 < args.Length:
                    values[args[i]] = args[++i];
                    break;
                default:
                    return Fail(error, $"unexpected argument '{args[i]}'");
            }
        }

        if (!values.TryGetValue("--data", out var data) || !values.TryGetValue("--machine", out var machine)
            || !values.TryGetValue("--commit", out var commit) || !values.TryGetValue("--out", out var csv)
            || !int.TryParse(values["--runs"], NumberStyles.None, CultureInfo.InvariantCulture, out var runs) || runs < 1
            || !int.TryParse(values["--warmup"], NumberStyles.None, CultureInfo.InvariantCulture, out var warmup))
        {
            return Fail(error, "run needs --data, --machine, --commit and --out, and at least one run");
        }

        if (new[] { Measurement.CsvName, Measurement.WorkbookName, Measurement.FormulasName }.Any(name => !File.Exists(Path.Combine(data, name))))
        {
            return Fail(error, "the large files are missing: sheets-corpus generate --large --out <dir>");
        }

        var rows = Measurement.Run(data, runs, warmup, output);
        Report.Append(csv, rows, machine, commit);
        return Report.Judge(rows, output) || !isChecked ? 0 : 1;
    }

    private static int Fail(TextWriter error, string message)
    {
        error.WriteLine("sheets-bench: " + message);
        error.WriteLine(Usage);
        return 2;
    }
}
