using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Media;
using SkiaSharp;

namespace GridSpike;

sealed class Options
{
    public string? File, Measure, Machine, Commit, Out, Png, Data;
    public string Rendering = "default";
    public double Scale = 1;
    public int Runs = 10, Warmup = 2, Width = 1280, Height = 860;
    public int ScrollFrames = 1000, RulesFrames = 200;
}

sealed class App : Application
{
    public static Options Options { get; set; } = new();
    public static GridSheet? Sheet { get; set; }
    public static double LoadMs { get; set; }
    public static double DuplicatesMs { get; set; }
    public static int ExitCode { get; set; }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var o = Options;
            var grid = new GridControl(new GridView(Sheet!));
            var window = new Window { Width = o.Width, Height = o.Height, Title = $"sheets-grid: {Sheet!.Name}" };
            // --scale: the grid inside a layout transform, so the draw sees that many device pixels per DIP (see README, "Scaling")
            Control content = o.Scale == 1 ? grid : new LayoutTransformControl { LayoutTransform = new ScaleTransform(o.Scale, o.Scale), Child = grid };
            GridControl.ApplyBareTemplate(window, content);
            grid.OrderChanged += label => window.Title = $"sheets-grid: {Sheet.Name} ({label})";
            if (o.Measure is not null)
            {
                var m = new Measurement(grid, window, o, code => { ExitCode = code; desktop.Shutdown(code); });
                window.Opened += (_, _) => m.Start();
            }
            else window.Opened += (_, _) => grid.Focus();
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

static class Program
{
    const string Usage =
        "usage: sheets-grid --check [--data <dir>]\n" +
        "       sheets-grid <file> [--rendering default|software] [--scale <f>] [--width <dip> --height <dip>]\n" +
        "       sheets-grid <file> --measure <scroll|jump|sort|filter|rules|all> --machine <label> --commit <sha> --out <csv> [--runs 10 --warmup 2] [--rendering default|software]\n" +
        "       sheets-grid <file> --png <out.png> [--scale <f>] [--width <dip> --height <dip>]   (draws the first screen without a window)";

    [STAThread]
    static int Main(string[] args)
    {
        var o = new Options();
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value after " + args[i]);
                switch (args[i])
                {
                    case "--check": o.Measure = "check"; break;
                    case "--data": o.Data = Next(); break;
                    case "--measure": o.Measure = Next(); break;
                    case "--machine": o.Machine = Next(); break;
                    case "--commit": o.Commit = Next(); break;
                    case "--out": o.Out = Next(); break;
                    case "--png": o.Png = Next(); break;
                    case "--rendering": o.Rendering = Next(); break;
                    case "--scale": o.Scale = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--width": o.Width = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--height": o.Height = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--runs": o.Runs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--warmup": o.Warmup = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--scroll-frames": o.ScrollFrames = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    default:
                        if (args[i].StartsWith("--", StringComparison.Ordinal) || o.File is not null) { Console.Error.WriteLine("unknown option " + args[i] + "\n" + Usage); return 2; }
                        o.File = args[i];
                        break;
                }
            }

            if (o.Measure == "check")
            {
                AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
                return new Checks(o.Data ?? Path.Combine("artifacts", "spikes", "sheets")).Run();
            }
            if (o.File is null) { Console.Error.WriteLine(Usage); return 2; }
            if (o.Measure is not null)
            {
                if (o.Measure is not ("scroll" or "jump" or "sort" or "filter" or "rules" or "all")) { Console.Error.WriteLine(Usage); return 2; }
                // RuntimeFeature.IsDynamicCodeSupported is no proof (PublishAot writes its switch into the runtimeconfig of a plain build too);
                // a JIT has compiled methods by now, Native AOT has none.
                if (System.Runtime.JitInfo.GetCompiledMethodCount() > 0)
                {
                    Console.Error.WriteLine("refusing to measure: this is not a Native AOT publish (the JIT compiled methods). Use dotnet publish -c Release -r <rid>.");
                    return 2;
                }
                if (o.Machine is null || o.Commit is null || o.Out is null) { Console.Error.WriteLine(Usage); return 2; }
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var sheet = GridSheet.Load(o.File);
            App.LoadMs = sw.Elapsed.TotalMilliseconds;
            if (sheet.Rules.NeedsDuplicates) App.DuplicatesMs = sheet.Rules.PrepareDuplicates(sheet.Store, sheet.Sheet);
            Console.WriteLine(FormattableString.Invariant($"loaded {sheet.Name}: {sheet.Rows} rows, {sheet.Cols} columns in {App.LoadMs:F0} ms; {sheet.Rules.Rules.Count} colour rules (duplicates pass {App.DuplicatesMs:F1} ms); {sheet.Merges.Count} merged areas; collation {SortFilter.Collation}"));

            if (o.Png is not null) return Png(sheet, o);

            App.Options = o;
            App.Sheet = sheet;
            Build(o).StartWithClassicDesktopLifetime([]);
            return App.ExitCode;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"crash: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            return 2;
        }
    }

    static AppBuilder Build(Options o)
    {
        var b = AppBuilder.Configure<App>().UsePlatformDetect();
        if (o.Rendering == "software")
        {
            b = b.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
                 .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] })
                 .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] });
        }
        else if (o.Rendering != "default") throw new ArgumentException("--rendering is default or software");
        return b;
    }

    /// <summary>Draws the first screen of a sheet into a PNG through the same snapshot and renderer (no window, no Avalonia).</summary>
    static int Png(GridSheet sheet, Options o)
    {
        var view = new GridView(sheet);
        var snap = ViewportSnapshot.Build(view, o.Width, o.Height, 1);
        int w = (int)Math.Round(o.Width * o.Scale), h = (int)Math.Round(o.Height * o.Scale);
        using var cache = new TextCache(TextCache.DefaultFaces());
        var renderer = new GridRenderer(cache);
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp)) renderer.Draw(canvas, snap, (float)o.Scale);
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        using (var f = File.Create(o.Png!)) data.SaveTo(f);
        Console.WriteLine($"wrote {o.Png} ({w} x {h}, font {cache.FamilyName})");
        return 0;
    }
}
