using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Engine.Common;

namespace EngineBench;

static class Program
{
    const string Usage =
        "usage: sheets-engine check --engine <csharp|formualizer> --data <dir> [--excel <dir>] [--results <dir>] [--explained <file>]\n" +
        "       sheets-engine run --engine <e> --data <dir> --runs 10 --warmup 2 --machine <label> --commit <sha> --out <csv>\n" +
        "       sheets-engine profile --engine csharp --data <dir>   (where the time of an edit goes; build with -p:SheetsProfile=true)\n" +
        "       sheets-engine measure-file --engine <e> --file <xlsx>   (the child process of run)";

    static int Main(string[] args)
    {
        if (args.Length == 0) { Console.Error.WriteLine(Usage); return 2; }
        var o = new Options();
        for (int i = 1; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value after " + args[i]);
            switch (args[i])
            {
                case "--engine": o.Engine = Next(); break;
                case "--data": o.Data = Next(); break;
                case "--excel": o.Excel = Next(); break;
                case "--results": o.Results = Next(); break;
                case "--explained": o.Explained = Next(); break;
                case "--runs": o.Runs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--warmup": o.Warmup = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--machine": o.Machine = Next(); break;
                case "--commit": o.Commit = Next(); break;
                case "--out": o.Out = Next(); break;
                case "--file": o.File = Next(); break;
                default: Console.Error.WriteLine("unknown option " + args[i] + "\n" + Usage); return 2;
            }
        }
        var factory = Engines.Find(o.Engine, out var problem);
        if (factory is null) { Console.Error.WriteLine("engine not available: " + problem); return 2; }
        try
        {
            switch (args[0])
            {
                case "check":
                    if (o.Data is null) { Console.Error.WriteLine(Usage); return 2; }
                    Console.WriteLine($"check --engine {o.Engine} --data {o.Data}{(o.Excel is null ? "" : " --excel " + o.Excel)}");
                    return new Checks(factory, o.Engine, o.Data, o.Excel, o.Results ?? SpikePath("results"), o.Explained ?? SpikePath("explained.json")).Run();
                case "run":
                    // RuntimeFeature.IsDynamicCodeSupported is no proof: PublishAot puts its switch (false) into the runtimeconfig of a
                    // plain build too, so a JIT run read false and went on. A JIT has compiled methods by now, Native AOT has none.
                    if (System.Runtime.JitInfo.GetCompiledMethodCount() > 0)
                    {
                        Console.Error.WriteLine("refusing to run: this is not a Native AOT publish (the JIT compiled methods). Use dotnet publish -c Release -r <rid>.");
                        return 2;
                    }
                    if (Engines.TimingProblem(o.Engine) is { } notTimed)
                    {
                        Console.Error.WriteLine("refusing to run: " + notTimed);
                        return 2;
                    }
                    if (o.Data is null || o.Machine is null || o.Commit is null || o.Out is null) { Console.Error.WriteLine(Usage); return 2; }
                    return Bench.Run(factory, o);
                case "profile":
                    if (o.Data is null) { Console.Error.WriteLine(Usage); return 2; }
                    return Profile.Run(factory, o.Data);
                case "measure-file":
                    if (o.File is null) { Console.Error.WriteLine(Usage); return 2; }
                    return Bench.MeasureFile(factory, o.File);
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

    /// <summary>A path in spikes/sheets/engine, found from the working folder upwards; else next to the working folder.</summary>
    static string SpikePath(string name)
    {
        for (var d = new DirectoryInfo(Environment.CurrentDirectory); d is not null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "spikes", "sheets", "engine");
            if (Directory.Exists(p)) return Path.Combine(p, name);
        }
        return Path.Combine(Environment.CurrentDirectory, name);
    }
}

sealed class Options
{
    public string Engine = "csharp";
    public string? Data, Excel, Results, Explained, Machine, Commit, Out, File;
    public int Runs = 10, Warmup = 2;
}

static class Bench
{
    sealed record Row(string Metric, double Median, double Min, double Max, string Unit);

    static Row Stats(string metric, List<double> xs, string unit)
    {
        var s = xs.Order().ToList();
        double median = s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        return new Row(metric, median, s[0], s[^1], unit);
    }

    /// <summary>The child: read the file (untimed), then Load and RecalculateAll timed, then the working set with the input dropped.</summary>
    public static int MeasureFile(Func<ISheetEngine> factory, string file)
    {
        var e = factory();
        double loadMs, recalcMs;
        {
            var input = WorkbookLoader.Read(file);
            var sw = Stopwatch.StartNew();
            e.Load(input);
            loadMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            e.RecalculateAll();
            recalcMs = sw.Elapsed.TotalMilliseconds;
        }
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        Console.WriteLine(FormattableString.Invariant($"result load-ms={loadMs:F3} recalc-ms={recalcMs:F3} ws-bytes={p.WorkingSet64}"));
        GC.KeepAlive(e);
        e.Dispose();
        return 0;
    }

    public static int Run(Func<ISheetEngine> factory, Options o)
    {
        var rows = new List<Row>();
        string exe = Environment.ProcessPath!;

        foreach (var file in new[] { "formulas.xlsx", "formulas-1m.xlsx" })
        {
            var path = Path.Combine(o.Data!, file);
            var load = new List<double>();
            var recalc = new List<double>();
            var ws = new List<double>();
            for (int i = 0; i < o.Warmup + o.Runs; i++)
            {
                var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, UseShellExecute = false };
                foreach (var a in new[] { "measure-file", "--engine", o.Engine, "--file", path }) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi)!;
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                var line = output.Split('\n').LastOrDefault(l => l.StartsWith("result ", StringComparison.Ordinal));
                if (p.ExitCode != 0 || line is null) { Console.Error.WriteLine($"child failed on {file} (exit {p.ExitCode}): {output}"); return 1; }
                var kv = line[7..].Trim().Split(' ').Select(x => x.Split('=')).ToDictionary(x => x[0], x => double.Parse(x[1], CultureInfo.InvariantCulture));
                Console.WriteLine($"  {file} run {i + 1}: load {kv["load-ms"]:F1} ms, full recalc {kv["recalc-ms"]:F1} ms, working set {kv["ws-bytes"] / 1048576:F1} MiB{(i < o.Warmup ? " (warm-up)" : "")}");
                if (i < o.Warmup) continue;
                load.Add(kv["load-ms"]); recalc.Add(kv["recalc-ms"]); ws.Add(kv["ws-bytes"] / 1048576);
            }
            rows.Add(Stats("load/" + file, load, "ms"));
            rows.Add(Stats("full-recalc/" + file, recalc, "ms"));
            if (file == "formulas-1m.xlsx") rows.Add(Stats("memory/" + file, ws, "MiB"));
        }

        // the edits and the viewport read on formulas.xlsx, in this process
        var m = Manifest.Load(Path.Combine(o.Data!, "manifest.json"));
        var input = WorkbookLoader.Read(Path.Combine(o.Data!, "formulas.xlsx"));
        int Sheet(string name) { for (int s = 0; s < input.Sheets.Count; s++) if (input.Sheets[s].Name == name) return s; throw new InvalidDataException(name); }
        using var e = factory();
        e.Load(input);
        e.RecalculateAll();

        var (fs, fr, fc) = A1.ParseAddress(m.EditFew.Sheet + "!" + m.EditFew.Cell);
        var few = new CellRef(Sheet(fs), fr, fc);
        // the ten dependents of editFew: Calc!O2:O11
        int calc = Sheet("Calc");
        var fewOut = new CellValue[10];
        rows.Add(Stats("edit-few", Repeat(o, k =>
        {
            e.SetValue(few, CellValue.Num(k % 2 == 0 ? 250 : 100));
            e.Recalculate();
            e.ReadRange(calc, 1, 14, 10, 1, fewOut);
        }), "ms"));

        var (ms, mr, mc) = A1.ParseAddress(m.EditMany.Sheet + "!" + m.EditMany.Cell);
        var many = new CellRef(Sheet(ms), mr, mc);
        var manyOut = new CellValue[50_000];
        rows.Add(Stats("edit-many", Repeat(o, k =>
        {
            e.SetValue(many, CellValue.Str(k % 2 == 0 ? "other" : "unknown"));
            e.Recalculate();
            e.ReadRange(calc, 1, 0, 50_000, 1, manyOut);
        }), "ms"));

        var vp = m.Viewport;
        int vs = Sheet(vp.Sheet);
        var buf = new CellValue[vp.Rows * vp.Cols];
        for (int i = 0; i < 50; i++) e.ReadRange(vs, vp.Row, vp.Col, vp.Rows, vp.Cols, buf);
        var reads = new List<double>(1000);
        for (int i = 0; i < 1000; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            e.ReadRange(vs, vp.Row, vp.Col, vp.Rows, vp.Cols, buf);
            reads.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        rows.Add(Stats("viewport-read", reads, "ms"));

        // The size of another engine's executable is its native-size only when the Formualizer shim is not linked in
        // (publish with -p:LinkFormualizer=false); otherwise the row is named so that it cannot be read as one.
        long bytes = new FileInfo(exe).Length;
        if (o.Engine != "formualizer" && Engines.ShimLinked)
            rows.Add(new Row("native-size-with-shim", bytes, bytes, bytes, "bytes"));
        else
        {
            double size = bytes / 1048576.0;
            rows.Add(new Row("native-size", size, size, size, "MiB"));
        }

        bool header = !File.Exists(o.Out!) || new FileInfo(o.Out!).Length == 0;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.Out!))!);
        using (var w = new StreamWriter(o.Out!, true) { NewLine = "\n" })
        {
            if (header) w.WriteLine("date,machine,os,engine,metric,median,min,max,unit,commit");
            string date = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var r in rows)
                w.WriteLine(string.Join(',', date, o.Machine, RuntimeInformation.OSDescription.Replace(',', ' ').Trim(), o.Engine, r.Metric,
                    F(r.Median), F(r.Min), F(r.Max), r.Unit, o.Commit));
        }
        foreach (var r in rows) Console.WriteLine($"{r.Metric,-28} median {F(r.Median),12} {r.Unit}  (min {F(r.Min)}, max {F(r.Max)})");
        return 0;
    }

    static string F(double v) => v.ToString(v < 1 ? "0.0000" : "0.000", CultureInfo.InvariantCulture);

    static List<double> Repeat(Options o, Action<int> body)
    {
        var xs = new List<double>();
        for (int i = 0; i < o.Warmup + o.Runs; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            body(i);
            double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (i >= o.Warmup) xs.Add(ms);
        }
        return xs;
    }
}
