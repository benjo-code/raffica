using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Common;
using ReadBench.Csv;
using ReadBench.Xlsx;

namespace ReadBench;

static class Program
{
    const string Usage =
        "usage: sheets-read check --data <dir> [--excel <dir>] [--work <dir>]\n" +
        "       sheets-read run --data <dir> [--excel <dir>] --runs 10 --warmup 2 --machine <label> --commit <sha> --out <csv>\n" +
        "       sheets-read csv-load --file <csv>                    (the child process of run)\n" +
        "       sheets-read xlsx-load --reader <span|sdk|raw> --file <xlsx>   (the child process of run)\n" +
        "       sheets-read probe --out <dir> [--data <dir>]          (writes the Excel probe files, checks them and the checks themselves)\n" +
        "       sheets-read probe-check --out <dir> [--data <dir>]    (checks the probe files of a folder)\n" +
        "       sheets-read lo-check --probes <dir> --data <dir> [--soffice <path>] [--work <dir>]   (LibreOffice on the probe files; formulas.xlsx against Excel's copy; counts only)\n" +
        "       sheets-read probe-roundtrip --file <xlsx> --out <xlsx>   (saves a file through the round trip's writer, one cell changed, and compares the parts)";

    // the first thing the process does: the in-process times count from the process start the OS recorded
    static readonly DateTime s_start = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    static int Main(string[] args)
    {
        if (args.Length == 0) { Console.Error.WriteLine(Usage); return 2; }
        var o = new Options();
        for (int i = 1; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value after " + args[i]);
            switch (args[i])
            {
                case "--data": o.Data = Next(); break;
                case "--excel": o.Excel = Next(); break;
                case "--work": o.Work = Next(); break;
                case "--runs": o.Runs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--warmup": o.Warmup = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--machine": o.Machine = Next(); break;
                case "--commit": o.Commit = Next(); break;
                case "--out": o.Out = Next(); break;
                case "--file": o.File = Next(); break;
                case "--reader": o.Reader = Next(); break;
                case "--soffice": o.Soffice = Next(); break;
                case "--probes": o.Probes = Next(); break;
                default: Console.Error.WriteLine("unknown option " + args[i] + "\n" + Usage); return 2;
            }
        }
        try
        {
            switch (args[0])
            {
                case "check":
                    if (o.Data is null) { Console.Error.WriteLine(Usage); return 2; }
                    Console.WriteLine($"check --data {o.Data}{(o.Excel is null ? "" : " --excel " + o.Excel)}");
                    return new Checks(o.Data, o.Excel, o.Work ?? Path.Combine(o.Data, "roundtrip")).Run();
                case "run":
                    // RuntimeFeature.IsDynamicCodeSupported is no proof: PublishAot puts its switch (false) into the runtimeconfig of a
                    // plain build too, so a JIT run read false and went on. A JIT has compiled methods by now, Native AOT has none.
                    if (System.Runtime.JitInfo.GetCompiledMethodCount() > 0)
                    {
                        Console.Error.WriteLine("refusing to run: this is not a Native AOT publish (the JIT compiled methods). Use dotnet publish -c Release -r <rid>.");
                        return 2;
                    }
                    if (o.Data is null || o.Machine is null || o.Commit is null || o.Out is null) { Console.Error.WriteLine(Usage); return 2; }
                    return Bench.Run(o);
                case "probe":
                    if (o.Out is null) { Console.Error.WriteLine(Usage); return 2; }
                    return ReadBench.Probe.ProbeFiles.Write(o.Out, o.Data ?? DefaultData());
                case "probe-check":
                    if (o.Out is null) { Console.Error.WriteLine(Usage); return 2; }
                    return ReadBench.Probe.ProbeCheck.Run(o.Out, Path.Combine(o.Data ?? DefaultData(), "formulas.xlsx"));
                case "lo-check":
                    return ReadBench.Probe.LoCheck.Run(o.Soffice, o.Data ?? DefaultData(), o.Probes ?? Path.Combine(o.Data ?? DefaultData(), "probe"),
                        o.Work ?? Path.Combine(Path.GetTempPath(), "sheets-lo-check"));
                case "probe-roundtrip":
                    if (o.File is null || o.Out is null) { Console.Error.WriteLine(Usage); return 2; }
                    return ReadBench.Probe.ProbeFiles.RoundTrip(o.File, o.Out);
                case "csv-load":
                    if (o.File is null) { Console.Error.WriteLine(Usage); return 2; }
                    return CsvLoad(o.File);
                case "xlsx-load":
                    if (o.File is null || o.Reader is null) { Console.Error.WriteLine(Usage); return 2; }
                    return XlsxLoad(o.Reader, o.File);
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"crash: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            return 2;
        }
    }

    static string DefaultData() => Path.Combine("artifacts", "spikes", "sheets");

    static double SinceStart() => (DateTime.UtcNow - s_start).TotalMilliseconds;

    static void Say(string line)
    {
        Console.Out.WriteLine(line);
        Console.Out.Flush();
    }

    /// <summary>
    /// The child of the CSV rows: the first screen (header and 100 records, parsed and typed, in the column store), a line; then
    /// the whole file (every record, final column types), a line; then the working set after a full collection, a line.
    /// </summary>
    static int CsvLoad(string file)
    {
        using var reader = CsvReader.Open(file);
        var first = reader.ReadFirstScreen();
        double firstMs = SinceStart();
        if (first.Rows < 101 && !first.Complete) throw new InvalidDataException("first screen short");
        Say(FormattableString.Invariant($"first in-process-ms={firstMs:F3} rows={first.Rows}"));
        var whole = reader.ReadRest();
        double wholeMs = SinceStart();
        Say(FormattableString.Invariant($"whole in-process-ms={wholeMs:F3} rows={whole.Rows} chunks={whole.Chunks}"));
        Memory(whole);
        return 0;
    }

    /// <summary>The child of the XLSX rows: the same three lines for the active sheet (first 101 rows, then the rest and every shared string).</summary>
    static int XlsxLoad(string name, string file)
    {
        using IXlsxReader reader = name switch
        {
            "span" => SpanXlsxReader.Open(file),
            "sdk" => SdkXlsxReader.Open(file),
            "raw" => RawXmlPass.Open(file),
            _ => throw new ArgumentException("unknown reader " + name),
        };
        reader.FirstScreen(101);
        double firstMs = SinceStart();
        Say(FormattableString.Invariant($"first in-process-ms={firstMs:F3}"));
        reader.Rest();
        double wholeMs = SinceStart();
        Say(FormattableString.Invariant($"whole in-process-ms={wholeMs:F3}"));
#if PROFILE
        Say(ReadBench.Shared.Prof.Line());
#endif
        Memory(reader);
        return 0;
    }

    static void Memory(object keep)
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        Say(FormattableString.Invariant($"memory ws-bytes={p.WorkingSet64}"));
        GC.KeepAlive(keep);
    }
}

sealed class Options
{
    public string? Data, Excel, Work, Machine, Commit, Out, File, Reader, Soffice, Probes;
    public int Runs = 10, Warmup = 2;
}

static class Bench
{
    sealed record Row(string Engine, string Metric, double Median, double Min, double Max, string Unit);

    static Row Stats(string engine, string metric, List<double> xs, string unit)
    {
        var s = xs.Order().ToList();
        double median = s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        return new Row(engine, metric, median, s[0], s[^1], unit);
    }

    /// <summary>
    /// One child process per run. The parent's stopwatch starts right before <c>Process.Start</c> and stops when the child's line
    /// arrives on its standard output: that is the first-screen and the whole-file time (process creation, runtime start, the
    /// read, and the pipe). The child also reports the same moments counted from the process start time the OS recorded.
    /// </summary>
    static (double First, double Whole, double FirstIn, double WholeIn, double Ws) Child(string[] args)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        double first = -1, whole = -1, firstIn = -1, wholeIn = -1, ws = -1;
        var err = p.StandardError.ReadToEndAsync();
        string? line;
        while ((line = p.StandardOutput.ReadLine()) is not null)
        {
            double at = sw.Elapsed.TotalMilliseconds;
            var kv = line.Split(' ').Skip(1).Select(x => x.Split('=')).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
            if (line.StartsWith("first ", StringComparison.Ordinal)) { first = at; firstIn = D(kv["in-process-ms"]); }
            else if (line.StartsWith("whole ", StringComparison.Ordinal)) { whole = at; wholeIn = D(kv["in-process-ms"]); }
            else if (line.StartsWith("memory ", StringComparison.Ordinal)) ws = D(kv["ws-bytes"]) / 1048576;
        }
        p.WaitForExit();
        if (p.ExitCode != 0 || first < 0 || whole < 0 || ws < 0)
            throw new InvalidOperationException($"child {string.Join(' ', args)} failed (exit {p.ExitCode}): {err.Result}");
        return (first, whole, firstIn, wholeIn, ws);
    }

    static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    public static int Run(Options o)
    {
        var rows = new List<Row>();
        string exe = Environment.ProcessPath!;

        void Series(string engine, string fileLabel, string firstMetric, string wholeMetric, string[] args)
        {
            var first = new List<double>(); var whole = new List<double>(); var firstIn = new List<double>(); var wholeIn = new List<double>(); var ws = new List<double>();
            for (int i = 0; i < o.Warmup + o.Runs; i++)
            {
                var r = Child(args);
                Console.WriteLine(FormattableString.Invariant($"  {engine} {fileLabel} run {i + 1}: first screen {r.First:F1} ms ({r.FirstIn:F1} in-process), whole {r.Whole:F1} ms ({r.WholeIn:F1}), working set {r.Ws:F1} MiB{(i < o.Warmup ? " (warm-up)" : "")}"));
                if (i < o.Warmup) continue;
                first.Add(r.First); whole.Add(r.Whole); firstIn.Add(r.FirstIn); wholeIn.Add(r.WholeIn); ws.Add(r.Ws);
            }
            rows.Add(Stats(engine, $"{firstMetric}/{fileLabel}", first, "ms"));
            rows.Add(Stats(engine, $"{firstMetric}-in-process/{fileLabel}", firstIn, "ms"));
            rows.Add(Stats(engine, $"{wholeMetric}/{fileLabel}", whole, "ms"));
            rows.Add(Stats(engine, $"{wholeMetric}-in-process/{fileLabel}", wholeIn, "ms"));
            rows.Add(Stats(engine, $"memory/{fileLabel}", ws, "MiB"));
        }

        // CSV: the large firewall export
        Series("csv", "firewall-1m.csv", "csv-first-screen", "csv-whole", ["csv-load", "--file", Path.Combine(o.Data!, "firewall-1m.csv")]);

        // XLSX: the big formula workbook, three readers; with --excel Excel's own copy as a second input
        var inputs = new List<(string Label, string Path)> { ("formulas-1m.xlsx", Path.Combine(o.Data!, "formulas-1m.xlsx")) };
        if (o.Excel is not null) inputs.Add(("excel/formulas-1m.xlsx", Path.Combine(o.Excel, "formulas-1m.xlsx")));
        foreach (var (label, path) in inputs)
        {
            foreach (var reader in new[] { "span", "sdk", "raw" })
                Series(reader, label, "xlsx-first-screen", "xlsx-whole", ["xlsx-load", "--reader", reader, "--file", path]);
            // the decision limit: the hand-written reader within 2x of the raw pass over the same parts
            double span = rows.Single(r => r.Engine == "span" && r.Metric == "xlsx-whole/" + label).Median;
            double raw = rows.Single(r => r.Engine == "raw" && r.Metric == "xlsx-whole/" + label).Median;
            double spanIn = rows.Single(r => r.Engine == "span" && r.Metric == "xlsx-whole-in-process/" + label).Median;
            double rawIn = rows.Single(r => r.Engine == "raw" && r.Metric == "xlsx-whole-in-process/" + label).Median;
            rows.Add(new Row("span", "span-over-raw/" + label, span / raw, span / raw, span / raw, "ratio"));
            rows.Add(new Row("span", "span-over-raw-in-process/" + label, spanIn / rawIn, spanIn / rawIn, spanIn / rawIn, "ratio"));
        }

        // the round trip's save: rules.xlsx read once (untimed), then three cells changed and saved, timed per save
        {
            var src = Path.Combine(o.Data!, "rules.xlsx");
            using var reader = SpanXlsxReader.Open(src);
            reader.LoadAll();
            var part = reader.Book.Sheets[reader.Book.ActiveSheet].Part;
            var target = Path.Combine(Path.GetTempPath(), "sheets-read-roundtrip-" + Environment.ProcessId + ".xlsx");
            var times = new List<double>();
            for (int i = 0; i < o.Warmup + o.Runs; i++)
            {
                var edits = new List<CellEdit> { new(2, 12, CellValue.Num(4242 + i)), new(3, 1, CellValue.Str("changed " + i)), new(1, 13, CellValue.Str("2026-12-21")) };
                var sw = Stopwatch.StartNew();
                SheetWriter.Save(src, target, part, edits);
                double ms = sw.Elapsed.TotalMilliseconds;
                Console.WriteLine(FormattableString.Invariant($"  roundtrip-save run {i + 1}: {ms:F1} ms{(i < o.Warmup ? " (warm-up)" : "")}"));
                if (i >= o.Warmup) times.Add(ms);
            }
            File.Delete(target);
            rows.Add(Stats("span", "roundtrip-save/rules.xlsx", times, "ms"));
        }

        double size = new FileInfo(exe).Length / 1048576.0;
        rows.Add(new Row("sheets-read", "native-size", size, size, size, "MiB"));

        bool header = !File.Exists(o.Out!) || new FileInfo(o.Out!).Length == 0;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.Out!))!);
        using (var w = new StreamWriter(o.Out!, true) { NewLine = "\n" })
        {
            if (header) w.WriteLine("date,machine,os,engine,metric,median,min,max,unit,commit");
            string date = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var r in rows)
                w.WriteLine(string.Join(',', date, o.Machine, RuntimeInformation.OSDescription.Replace(',', ' ').Trim(), r.Engine, r.Metric,
                    F(r.Median), F(r.Min), F(r.Max), r.Unit, o.Commit));
        }
        foreach (var r in rows) Console.WriteLine($"{r.Engine,-12} {r.Metric,-48} median {F(r.Median),12} {r.Unit}  (min {F(r.Min)}, max {F(r.Max)})");
        return 0;
    }

    static string F(double v) => v.ToString(v < 1 ? "0.0000" : "0.000", CultureInfo.InvariantCulture);
}
