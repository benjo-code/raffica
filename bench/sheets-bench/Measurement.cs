using System.Diagnostics;
using System.Globalization;

namespace SheetsBench;

/// <summary>
/// The timed run. Every sample is a process of its own, so nothing is warm but the files in the cache of the system. The span reader and the raw pass take turns, so a
/// machine that gets slower or faster meanwhile does it to both.
/// </summary>
internal static class Measurement
{
    // As sheets-corpus generate --large names them.
    public const string CsvName = "firewall-1m.csv";
    public const string WorkbookName = "formulas-1m.xlsx";
    public const string FormulasName = "formulas-50k.xlsx";

    // Section 5 of the Sheets spec, and the decision "Raffica Sheets: CSV import and XLSX open (M5)" for the ratio.
    private const double FirstScreenLimit = 100;
    private const double ViewportLimit = 2;
    private const double SpanOverRawLimit = 2;
    private const double ScrollP95Limit = 16;
    private const double ScrollP99Limit = 25;

    // Section 5 of the Sheets spec: an edit with few dependents, also the first one, and the values of a viewport.
    private const double EditLimit = 16;
    private const double CalcViewportLimit = ViewportLimit;

    public static List<Figure> Run(string folder, int runs, int warmup, TextWriter output)
    {
        var samples = new Dictionary<(string Metric, string File), List<double>>();
        for (var i = 0; i < warmup + runs; i++)
        {
            var isWarmup = i < warmup;
            var line = new List<string>();
            foreach (var file in new[] { CsvName, WorkbookName })
            {
                var (first, _) = Child("first-screen", Path.Combine(folder, file));
                Add("first-screen", file, first);
                foreach (var (name, value) in Child("whole", Path.Combine(folder, file)).Values)
                {
                    Add(name, file, value);
                }

                foreach (var (name, value) in Child("scroll", Path.Combine(folder, file)).Values)
                {
                    Add(name, file, value);
                }
            }

            foreach (var (name, value) in Child("raw", Path.Combine(folder, WorkbookName)).Values)
            {
                Add(name, WorkbookName, value);
            }

            foreach (var file in new[] { WorkbookName, FormulasName })
            {
                foreach (var (name, value) in Child("calculate", Path.Combine(folder, file)).Values)
                {
                    Add(name, file, value);
                }
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"run {i + 1}{(isWarmup ? " (warm-up)" : string.Empty)}: {string.Join(", ", line)}"));

            void Add(string metric, string file, double value)
            {
                line.Add(string.Create(CultureInfo.InvariantCulture, $"{metric}{(file == CsvName ? "/csv" : file == FormulasName ? "/50k" : "/xlsx")} {value:0.00}"));
                if (!isWarmup)
                {
                    (samples.TryGetValue((metric, file), out var list) ? list : samples[(metric, file)] = []).Add(value);
                }
            }
        }

        return Figures(samples);
    }

    /// <summary>The figures of the samples, those with a limit first. The ratio is that of the two medians.</summary>
    internal static List<Figure> Figures(IReadOnlyDictionary<(string Metric, string File), List<double>> samples)
    {
        var figures = new List<Figure>
        {
            new("first-screen", CsvName, "ms", FirstScreenLimit, samples[("first-screen", CsvName)]),
            new("first-screen", WorkbookName, "ms", FirstScreenLimit, samples[("first-screen", WorkbookName)]),
        };
        var span = new Figure("read", WorkbookName, "ms", null, samples[("read", WorkbookName)]);
        var raw = new Figure("raw", WorkbookName, "ms", null, samples[("raw", WorkbookName)]);
        figures.Add(new Figure("span-over-raw", WorkbookName, "ratio", SpanOverRawLimit, [span.Median / raw.Median]));
        figures.Add(new Figure("viewport", WorkbookName, "ms", ViewportLimit, samples[("viewport", WorkbookName)]));
        foreach (var file in new[] { CsvName, WorkbookName })
        {
            figures.Add(new Figure("scroll-p95", file, "ms", ScrollP95Limit, samples[("scroll-p95", file)]));
            figures.Add(new Figure("scroll-p99", file, "ms", ScrollP99Limit, samples[("scroll-p99", file)]));
        }

        foreach (var file in new[] { WorkbookName, FormulasName })
        {
            figures.Add(new Figure("first-edit", file, "ms", EditLimit, samples[("first-edit", file)]));
            figures.Add(new Figure("edit-few", file, "ms", EditLimit, samples[("edit-few", file)]));
            figures.Add(new Figure("calc-viewport", file, "ms", CalcViewportLimit, samples[("calc-viewport", file)]));
        }

        figures.AddRange(samples
            .Where(entry => entry.Key.Metric is not ("first-screen" or "viewport" or "scroll-p95" or "scroll-p99" or "first-edit" or "edit-few" or "calc-viewport"))
            .Select(entry => new Figure(entry.Key.Metric, entry.Key.File, entry.Key.Metric.EndsWith("memory", StringComparison.Ordinal) ? "MiB" : "ms", null, entry.Value)));
        return figures;
    }

    /// <summary>One child: the time from right before its start to its first line, and the figures (<c>name=value</c>) of all its lines.</summary>
    private static (double FirstLine, List<(string Name, double Value)> Values) Child(string command, string file)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add(command);
        start.ArgumentList.Add("--file");
        start.ArgumentList.Add(file);
        var watch = Stopwatch.StartNew();
        using var process = Process.Start(start)!;
        var firstLine = -1d;
        var values = new List<(string, double)>();
        while (process.StandardOutput.ReadLine() is { } line)
        {
            firstLine = firstLine < 0 ? watch.Elapsed.TotalMilliseconds : firstLine;
            foreach (var part in line.Split(' '))
            {
                var at = part.IndexOf('=', StringComparison.Ordinal);
                if (at > 0)
                {
                    values.Add((part[..at], double.Parse(part.AsSpan(at + 1), CultureInfo.InvariantCulture)));
                }
            }
        }

        process.WaitForExit();
        return process.ExitCode == 0 && firstLine >= 0 ? (firstLine, values) : throw new InvalidOperationException("A sample failed.");
    }
}
