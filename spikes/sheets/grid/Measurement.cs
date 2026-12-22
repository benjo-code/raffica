using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace GridSpike;

/// <summary>
/// The timed runs of the grid (<c>--measure</c>), in the real window on the real display, refused unless the process is a Native AOT
/// publish. Every input is injected the way Write's typing run injects keys: an event raised on the grid (<see cref="Interactive.RaiseEvent"/>)
/// inside an animation-frame callback, so it takes the control's own input path; the next input follows only after the frame that shows
/// this one was drawn, so frames never overlap.
///
/// Per input, three times are taken (<see cref="Stopwatch"/> ticks) and their sum is the judged <b>frame cost</b> (Write's reading of its
/// 16 ms criterion): the input handler (from the raise to its return: scroll math, sort or filter), the UI render pass that shows it
/// (<see cref="GridControl.Render"/>: building the snapshot, the colour rules over the visible cells) and the draw of that snapshot on the
/// render thread (<see cref="GridDrawOperation.Render"/>: text from the cache or shaped, fills, lines). The <b>latency</b> (from the raise
/// to the end of that draw) also holds the wait for the next display frame and is recorded apart. For a jump, sort and filter the
/// latency is the judged number (input to the next drawn frame).
/// </summary>
sealed class Measurement
{
    readonly GridControl _grid;
    readonly Window _window;
    readonly Options _o;
    readonly Action<int> _exit;
    readonly Dispatcher _ui;
    readonly Pointer _pointer = new(Pointer.GetNextFreeId(), PointerType.Mouse, true);
    readonly List<(string Engine, string Metric, List<double> Values, string Unit)> _rows = [];
    Pending? _pending;
    static readonly TimeSpan s_noFrame = TimeSpan.FromSeconds(10);

    public readonly record struct Frame(double Handler, double Render, double Draw, double Latency, double Rules)
    {
        public double Cost => Handler + Render + Draw;
    }

    sealed class Pending
    {
        public required TaskCompletionSource<Frame> Done;
        public int Target;
        public long Start, Handler, Render;
        public int RenderSeq;
        public double Rules;
    }

    public Measurement(GridControl grid, Window window, Options o, Action<int> exit)
    {
        _grid = grid;
        _window = window;
        _o = o;
        _exit = exit;
        _ui = Dispatcher.UIThread;
        _grid.RenderPassDone += OnRenderPass;
        _grid.Drawn += OnDrawn;
    }

    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    void OnRenderPass(int seq, long start, long end)
    {
        var p = _pending;
        if (p is null || p.RenderSeq != 0 || seq < p.Target) return;
        p.RenderSeq = seq;
        p.Render = end - start;
        p.Rules = _grid.LastSnapshot?.RulesMs ?? 0;
    }

    // render thread: hand the times to the UI thread
    void OnDrawn(int seq, long start, long end) => _ui.Post(() =>
    {
        var p = _pending;
        if (p is null || p.RenderSeq == 0 || seq < p.RenderSeq) return;
        _pending = null;
        p.Done.TrySetResult(new Frame(Ms(p.Handler), Ms(p.Render), Ms(end - start), Ms(end - p.Start), p.Rules));
    });

    /// <summary>One input in the next animation frame, then the frame that shows it.</summary>
    async Task<Frame> Step(Action input)
    {
        var done = new TaskCompletionSource<Frame>(TaskCreationOptions.RunContinuationsAsynchronously);
        _window.RequestAnimationFrame(_ =>
        {
            var p = new Pending { Done = done, Target = _grid.Sequence + 1 };
            _pending = p;
            long t0 = Stopwatch.GetTimestamp();
            input();
            long t1 = Stopwatch.GetTimestamp();
            p.Start = t0;
            p.Handler = t1 - t0;
            _grid.InvalidateVisual();
        });
        var first = await Task.WhenAny(done.Task, Task.Delay(s_noFrame));
        if (first != done.Task) throw new TimeoutException("no frame was drawn within 10 s after an input");
        return await done.Task;
    }

    // ---- injected input -------------------------------------------------------------------------------------------------

    Point ToRoot(Point p) => _grid.TranslatePoint(p, _window) ?? p;
    static ulong Now => (ulong)Environment.TickCount64;

    void Wheel(double dy)
    {
        var at = ToRoot(new Point(_grid.Bounds.Width / 2, _grid.Bounds.Height / 2));
        _grid.RaiseEvent(new PointerWheelEventArgs(_grid, _pointer, _window, at, Now,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None, new Vector(0, dy))
        { RoutedEvent = InputElement.PointerWheelChangedEvent });
    }

    void Press(Point p) => _grid.RaiseEvent(new PointerPressedEventArgs(_grid, _pointer, _window, ToRoot(p), Now,
        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));

    void Move(Point p) => _grid.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, _grid, _pointer, _window, ToRoot(p), Now,
        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));

    void Release(Point p) => _grid.RaiseEvent(new PointerReleasedEventArgs(_grid, _pointer, _window, ToRoot(p), Now,
        new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));

    void Key(Key key, KeyModifiers mods) => _grid.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = mods, Source = _grid });

    // ---- the runs -------------------------------------------------------------------------------------------------------

    public async void Start()
    {
        try
        {
            // the first screen, drawn
            await Step(() => { });
            await Step(() => { });
            Record("memory/working-set", [WorkingSetMiB()], "MiB");
            var modes = _o.Measure == "all" ? new[] { "scroll", "jump", "sort", "filter", "rules" } : [_o.Measure!];
            foreach (var mode in modes)
            {
                for (int run = 0; run < _o.Warmup + _o.Runs; run++)
                {
                    bool warm = run < _o.Warmup;
                    var line = mode switch
                    {
                        "scroll" => await ScrollRun(warm),
                        "jump" => await JumpRun(warm),
                        "sort" => await SortRun(warm),
                        "filter" => await FilterRun(warm),
                        "rules" => await RulesRun(warm),
                        _ => throw new ArgumentException(mode),
                    };
                    Console.WriteLine($"  {mode} run {run + 1}: {line}{(warm ? " (warm-up)" : "")}");
                }
            }
            Record("memory/working-set-after", [WorkingSetMiB()], "MiB");
            Record("load/whole-file", [App.LoadMs], "ms");
            var exe = Environment.ProcessPath!;
            Record("native-size", [new FileInfo(exe).Length / 1048576.0], "MiB");
            Write();
            _exit(0);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"measurement failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            _exit(1);
        }
    }

    readonly Dictionary<string, List<double>> _series = new();

    void Add(string metric, double value, string unit = "ms")
    {
        if (!_series.TryGetValue(metric + "|" + unit, out var list)) _series[metric + "|" + unit] = list = [];
        list.Add(value);
    }

    void Record(string metric, List<double> values, string unit) => _rows.Add((Engine, metric, values, unit));

    // the culture build names its collation library (grid-default-icu): its rows are a separate reading from the invariant build's
    readonly string _collation = SortFilter.CultureAvailable ? "-" + SortFilter.Collation.ToLowerInvariant() : "";
    string Engine => "grid-" + _o.Rendering + _collation;
    string File => Path.GetFileName(_o.File!);

    static double Percentile(List<double> xs, double p)
    {
        var s = xs.Order().ToList();
        int k = Math.Clamp((int)Math.Ceiling(p * s.Count) - 1, 0, s.Count - 1);
        return s[k];
    }

    static double Median(List<double> xs)
    {
        var s = xs.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    /// <summary>Per run: the percentiles of one kind of frame; the CSV row is the median of the runs (min and max over the runs).</summary>
    void Frames(string kind, List<Frame> frames, bool warm)
    {
        if (warm) return;
        var cost = frames.Select(f => f.Cost).ToList();
        var lat = frames.Select(f => f.Latency).ToList();
        Add($"{kind}-cost-p95/{File}", Percentile(cost, 0.95));
        Add($"{kind}-cost-p99/{File}", Percentile(cost, 0.99));
        Add($"{kind}-cost-median/{File}", Median(cost));
        Add($"{kind}-cost-max/{File}", cost.Max());
        Add($"{kind}-handler-p95/{File}", Percentile([.. frames.Select(f => f.Handler)], 0.95));
        Add($"{kind}-render-p95/{File}", Percentile([.. frames.Select(f => f.Render)], 0.95));
        Add($"{kind}-draw-p95/{File}", Percentile([.. frames.Select(f => f.Draw)], 0.95));
        Add($"{kind}-latency-p95/{File}", Percentile(lat, 0.95));
        Add($"{kind}-latency-median/{File}", Median(lat));
    }

    async Task<string> ScrollRun(bool warm)
    {
        await Step(() => _grid.JumpHome());
        var wheel = new List<Frame>(_o.ScrollFrames);
        for (int i = 0; i < _o.ScrollFrames; i++) wheel.Add(await Step(() => Wheel(-1)));
        Frames("scroll-wheel", wheel, warm);

        await Step(() => _grid.JumpHome());
        var (vTrack, vThumb, _, _) = ViewportSnapshot.ScrollBars(_grid.View, _grid.Bounds.Width, _grid.Bounds.Height);
        double x = vThumb.X + vThumb.W / 2, y0 = vThumb.Y + vThumb.H / 2;
        double travel = vTrack.H - vThumb.H;
        if (travel < 100) throw new InvalidOperationException("the scroll bar is too short to drag");
        await Step(() => Press(new Point(x, y0)));
        var drag = new List<Frame>(_o.ScrollFrames);
        int topBefore = _grid.View.TopBodyRow;
        for (int i = 1; i <= _o.ScrollFrames; i++)
        {
            double y = y0 + travel * i / _o.ScrollFrames;
            drag.Add(await Step(() => Move(new Point(x, y))));
        }
        int topAfter = _grid.View.TopBodyRow;
        await Step(() => Release(new Point(x, y0 + travel)));
        if (topAfter - topBefore < _grid.View.BodyRows / 2) throw new InvalidOperationException("the drag did not move the view through the file");
        Frames("scroll-drag", drag, warm);
        return FormattableString.Invariant($"wheel p95 {Percentile([.. wheel.Select(f => f.Cost)], 0.95):F2} p99 {Percentile([.. wheel.Select(f => f.Cost)], 0.99):F2} ms, drag p95 {Percentile([.. drag.Select(f => f.Cost)], 0.95):F2} p99 {Percentile([.. drag.Select(f => f.Cost)], 0.99):F2} ms (rows {topBefore} to {topAfter})");
    }

    async Task<string> JumpRun(bool warm)
    {
        await Step(() => _grid.JumpHome());
        int before = _grid.View.TopBodyRow;
        var end = await Step(() => Key(Avalonia.Input.Key.End, KeyModifiers.Control));
        int atEnd = _grid.View.TopBodyRow;
        var home = await Step(() => Key(Avalonia.Input.Key.Home, KeyModifiers.Control));
        if (atEnd <= before || _grid.View.TopBodyRow != before) throw new InvalidOperationException("Ctrl+End or Ctrl+Home did not move the view");
        if (!warm)
        {
            Add($"jump-end-latency/{File}", end.Latency); Add($"jump-end-cost/{File}", end.Cost);
            Add($"jump-home-latency/{File}", home.Latency); Add($"jump-home-cost/{File}", home.Cost);
        }
        return FormattableString.Invariant($"Ctrl+End {end.Latency:F2} ms (cost {end.Cost:F2}), Ctrl+Home {home.Latency:F2} ms (cost {home.Cost:F2})");
    }

    async Task<string> SortRun(bool warm)
    {
        var parts = new List<string>();
        foreach (var (key, label) in new[] { (Avalonia.Input.Key.S, "sort-text"), (Avalonia.Input.Key.N, "sort-number") })
        {
            await Step(() => _grid.SetOrder(null, "source order"));
            var f = await Step(() => Key(key, KeyModifiers.Control | KeyModifiers.Shift));
            if (_grid.View.Order is null || _grid.View.Order.Length != _grid.View.Sheet.Rows - _grid.View.Sheet.FrozenRows) throw new InvalidOperationException(label + " did not sort");
            if (!warm)
            {
                Add($"{label}-latency/{File}", f.Latency); Add($"{label}-permutation/{File}", _grid.LastOrderMs);
                Add($"{label}-cost/{File}", f.Cost);
            }
            parts.Add(FormattableString.Invariant($"{label} {f.Latency:F1} ms (permutation {_grid.LastOrderMs:F1}{(Prof.Take() is { Length: > 0 } prof ? "; " + prof : "")})"));
        }
        // the culture variant (a build with -p:SheetsCulture=true only): F by the collation of en-US and de-DE, ignoring case
        if (SortFilter.CultureAvailable)
            foreach (var name in new[] { "en-US", "de-DE" })
            {
                _grid.SortCulture = System.Globalization.CultureInfo.GetCultureInfo(name).CompareInfo;
                await Step(() => _grid.SetOrder(null, "source order"));
                var f = await Step(() => Key(Avalonia.Input.Key.C, KeyModifiers.Control | KeyModifiers.Shift));
                if (_grid.View.Order is null || _grid.View.Order.Length != _grid.View.Sheet.Rows - _grid.View.Sheet.FrozenRows) throw new InvalidOperationException(name + " culture sort did not sort");
                string label = "sort-text-culture-" + name;
                if (!warm)
                {
                    Add($"{label}-latency/{File}", f.Latency); Add($"{label}-permutation/{File}", _grid.LastOrderMs);
                    Add($"{label}-cost/{File}", f.Cost);
                }
                parts.Add(FormattableString.Invariant($"{label} {f.Latency:F1} ms (permutation {_grid.LastOrderMs:F1}{(Prof.Take() is { Length: > 0 } prof ? "; " + prof : "")})"));
            }
        await Step(() => _grid.SetOrder(null, "source order"));
        return string.Join(", ", parts);
    }

    async Task<string> FilterRun(bool warm)
    {
        await Step(() => _grid.SetOrder(null, "source order"));
        var f = await Step(() => Key(Avalonia.Input.Key.F, KeyModifiers.Control | KeyModifiers.Shift));
        int kept = _grid.View.Order?.Length ?? -1;
        if (kept <= 0 || kept >= _grid.View.Sheet.Rows - 1) throw new InvalidOperationException("the filter kept no row or every row");
        if (!warm)
        {
            Add($"filter-latency/{File}", f.Latency); Add($"filter-permutation/{File}", _grid.LastOrderMs);
            Add($"filter-cost/{File}", f.Cost);
        }
        await Step(() => _grid.SetOrder(null, "source order"));
        return FormattableString.Invariant($"filter {f.Latency:F1} ms (permutation {_grid.LastOrderMs:F1}, {kept} rows kept)");
    }

    async Task<string> RulesRun(bool warm)
    {
        await Step(() => _grid.JumpHome());
        var frames = new List<Frame>(_o.RulesFrames);
        for (int i = 0; i < _o.RulesFrames; i++) frames.Add(await Step(() => Wheel(-1)));
        var sheet = _grid.View.Sheet;
        double dup = sheet.Rules.NeedsDuplicates ? sheet.Rules.PrepareDuplicates(sheet.Store, sheet.Sheet) : double.NaN;
        var rules = frames.Select(f => f.Rules).ToList();
        if (!warm)
        {
            Add($"rules-visible-p95/{File}", Percentile(rules, 0.95));
            Add($"rules-visible-median/{File}", Median(rules));
            Add($"rules-visible-max/{File}", rules.Max());
            if (!double.IsNaN(dup)) Add($"rules-duplicates/{File}", dup);
        }
        return FormattableString.Invariant($"visible pass p95 {Percentile(rules, 0.95):F3} ms, duplicates pass {dup:F1} ms");
    }

    static double WorkingSetMiB()
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        return p.WorkingSet64 / 1048576.0;
    }

    void Write()
    {
        foreach (var (key, values) in _series)
        {
            var parts = key.Split('|');
            _rows.Add((Engine, parts[0], values, parts[1]));
        }
        var outPath = _o.Out!;
        bool header = !System.IO.File.Exists(outPath) || new FileInfo(outPath).Length == 0;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        using var w = new StreamWriter(outPath, true) { NewLine = "\n" };
        if (header) w.WriteLine("date,machine,os,engine,metric,median,min,max,unit,commit");
        string date = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string os = RuntimeInformation.OSDescription.Replace(',', ' ').Trim();
        foreach (var (engine, metric, values, unit) in _rows)
            w.WriteLine(string.Join(',', date, _o.Machine, os, engine, metric,
                Median(values).ToString("F3", CultureInfo.InvariantCulture), values.Min().ToString("F3", CultureInfo.InvariantCulture),
                values.Max().ToString("F3", CultureInfo.InvariantCulture), unit, _o.Commit));
        Console.WriteLine($"wrote {_rows.Count} rows to {outPath}");
    }
}
