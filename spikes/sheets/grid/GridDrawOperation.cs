using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace GridSpike;

/// <summary>
/// Draws a <see cref="ViewportSnapshot"/> into a Skia canvas whose matrix is a whole-pixel translation: every coordinate of the snapshot
/// (DIPs) is multiplied by the scale (device pixels per DIP) and rounded, so grid lines are one device pixel at every scaling and text
/// is shaped at its pixel size. A grid line of a boundary at <c>p</c> is the pixel column (or row) <c>round(p × scale) − 1</c>, the last
/// one of the cell before it. Reads nothing but the snapshot; the text shapes come from the <see cref="TextCache"/>.
/// </summary>
public sealed class GridRenderer(TextCache texts)
{
    public const double FontDips = 11.0 * 96 / 72;   // Calibri 11 pt
    public const double TextPadding = 3;

    public TextCache Texts { get; } = texts;

    readonly SKPaint _fill = new() { IsAntialias = false, Style = SKPaintStyle.Fill };
    readonly SKPaint _text = new() { IsAntialias = true };
    readonly SKPaint _thumb = new() { IsAntialias = true, Color = new SKColor(0xFFC1C1C1) };
    readonly Dictionary<int, string> _hashes = new();

    static int P(double v, float s) => (int)Math.Round(v * s, MidpointRounding.AwayFromZero);

    void Rect(SKCanvas c, int l, int t, int r, int b, uint color)
    {
        if (r <= l || b <= t) return;
        _fill.Color = new SKColor(color);
        c.DrawRect(SKRect.Create(l, t, r - l, b - t), _fill);
    }

    public void Draw(SKCanvas canvas, ViewportSnapshot s, float scale)
    {
        Texts.SetSize((float)(FontDips * scale));
        var font = Texts.Font(0);
        var metrics = font.Metrics;
        float descent = metrics.Descent;
        int pad = Math.Max(1, P(TextPadding, scale));

        Rect(canvas, 0, 0, P(s.Width, scale), P(s.Height, scale), 0xFFFFFFFF);
        foreach (var region in s.Regions)
        {
            int cl = P(region.Clip.X, scale), ct = P(region.Clip.Y, scale), cr = P(region.Clip.Right, scale), cb = P(region.Clip.Bottom, scale);
            if (cr <= cl || cb <= ct) continue;
            int save = canvas.Save();
            canvas.ClipRect(SKRect.Create(cl, ct, cr - cl, cb - ct));
            Rect(canvas, cl, ct, cr, cb, region.Background);

            // grid lines
            int lt = P(region.LinesTop, scale) - 1, lb = P(region.LinesBottom, scale), ll = P(region.LinesLeft, scale) - 1, lr = P(region.LinesRight, scale);
            foreach (var x in region.XLines) { int px = P(x, scale) - 1; Rect(canvas, px, lt, px + 1, lb, region.LineColor); }
            foreach (var y in region.YLines) { int py = P(y, scale) - 1; Rect(canvas, ll, py, lr, py + 1, region.LineColor); }

            // fills: cells and overflows, then merged areas over them, then the merged areas' outlines
            foreach (var f in region.Fills)
            {
                if (f.Layer == FillLayer.Merge) continue;
                int l = P(f.Rect.X, scale) - 1, t = P(f.Rect.Y, scale), r = P(f.Rect.Right, scale), b = P(f.Rect.Bottom, scale);
                if (f.Layer == FillLayer.Cell) Rect(canvas, l, t - 1, r, b, f.Color);
                else Rect(canvas, l, t, Math.Min(r - 1, OverflowEnd(region, f, scale, pad)), b - 1, f.Color);
            }
            foreach (var f in region.Fills)
            {
                if (f.Layer != FillLayer.Merge) continue;
                Rect(canvas, P(f.Rect.X, scale) - 1, P(f.Rect.Y, scale) - 1, P(f.Rect.Right, scale), P(f.Rect.Bottom, scale), f.Color);
            }
            foreach (var m in region.MergeOutlines)
            {
                int l = P(m.X, scale) - 1, t = P(m.Y, scale) - 1, r = P(m.Right, scale) - 1, b = P(m.Bottom, scale) - 1;
                Rect(canvas, l, t, r + 1, t + 1, region.LineColor);
                Rect(canvas, l, b, r + 1, b + 1, region.LineColor);
                Rect(canvas, l, t, l + 1, b + 1, region.LineColor);
                Rect(canvas, r, t, r + 1, b + 1, region.LineColor);
            }

            // texts, bottom-aligned as in Excel
            foreach (var t in region.Texts) DrawText(canvas, t, scale, pad, descent);
            canvas.RestoreToCount(save);
        }

        // frozen-pane dividers
        if (s.FrozenX >= 0) { int x = P(s.FrozenX, scale) - 1; Rect(canvas, x, 0, x + 1, P(s.Height - ViewportSnapshot.ScrollBarSize, scale), ViewportSnapshot.FrozenLine); }
        if (s.FrozenY >= 0) { int y = P(s.FrozenY, scale) - 1; Rect(canvas, 0, y, P(s.Width - ViewportSnapshot.ScrollBarSize, scale), y + 1, ViewportSnapshot.FrozenLine); }

        // scroll bars
        Bar(canvas, s.VTrack, s.VThumb, scale);
        Bar(canvas, s.HTrack, s.HThumb, scale);
        Rect(canvas, P(s.VTrack.X, scale), P(s.HTrack.Y, scale), P(s.Width, scale), P(s.Height, scale), 0xFFF0F0F0);
    }

    void Bar(SKCanvas canvas, RectD track, RectD thumb, float scale)
    {
        if (track.IsEmpty) return;
        Rect(canvas, P(track.X, scale), P(track.Y, scale), P(track.Right, scale), P(track.Bottom, scale), 0xFFF0F0F0);
        if (thumb.IsEmpty) return;
        float r = (float)(Math.Min(thumb.W, thumb.H) * scale / 2);
        canvas.DrawRoundRect(SKRect.Create((float)(thumb.X * scale), (float)(thumb.Y * scale), (float)(thumb.W * scale), (float)(thumb.H * scale)), r, r, _thumb);
    }

    /// <summary>
    /// The device pixel where the overflow mask of <paramref name="f"/> ends: the vertical line after the last cell the text reaches
    /// stays (Excel hides the lines only as far as the text runs). The snapshot gives the most the text may take (to the next value or
    /// the end of the view); the width of the text is known only here, where it is shaped.
    /// </summary>
    int OverflowEnd(SnapshotRegion region, in FillItem f, float scale, int pad)
    {
        foreach (var t in region.Texts)
        {
            if (t.Row != f.Row || t.Col != f.Col || t.Align != CellAlign.Left) continue;
            float end = P(t.Cell.X, scale) + pad + Texts.Get(t.Text, t.Font).Width;
            foreach (var x in region.XLines)
                if (x > t.Cell.Right - 0.01 && P(x, scale) - 1 >= end) return P(x, scale) - 1;
            return int.MaxValue;
        }
        return int.MaxValue;
    }

    void DrawText(SKCanvas canvas, in TextItem t, float scale, int pad, float descent)
    {
        var e = Texts.Get(t.Text, t.Font);
        int cl = P(t.Cell.X, scale), cr = P(t.Cell.Right, scale) - 1, cb = P(t.Cell.Bottom, scale) - 1;
        int room = cr - cl - 2 * pad;
        if (t.IsNumber && e.Width > room)
        {
            // a number that does not fit shows #### in Excel
            var hash = Texts.Get("#", 0);
            int n = hash.Width > 0 ? Math.Max(1, (int)(room / hash.Width)) : 1;
            if (!_hashes.TryGetValue(n, out var hashes)) _hashes[n] = hashes = new string('#', n);
            e = Texts.Get(hashes, t.Font);
        }
        float x = t.Align switch
        {
            CellAlign.Right => cr - pad - e.Width,
            CellAlign.Center => (cl + cr) / 2f - e.Width / 2f,
            _ => cl + pad,
        };
        float baseline = MathF.Round(cb - descent - scale);
        int ql = P(t.Clip.X, scale), qr = P(t.Clip.Right, scale) - 1, qt = P(t.Clip.Y, scale), qb = P(t.Clip.Bottom, scale) - 1;
        bool clip = x < ql || x + e.Width > qr;
        int save = 0;
        if (clip)
        {
            save = canvas.Save();
            canvas.ClipRect(SKRect.Create(ql, qt, qr - ql, qb - qt));
        }
        _text.Color = new SKColor(t.Ink != 0 ? t.Ink : 0xFF000000);
        for (int k = 0; k < e.Runs.Length; k++)
            if (e.Runs[k] is { } blob) canvas.DrawText(blob, x + e.RunX[k], baseline, _text);
        if (clip) canvas.RestoreToCount(save);
    }
}

/// <summary>
/// Lets the render thread's draws and the end of the text cache meet safely (as Write's <c>DrawGate</c>): a draw enters for its length,
/// closing refuses later draws and runs its action once no draw is in flight. Never waits.
/// </summary>
public sealed class DrawGate
{
    readonly object _lock = new();
    int _inFlight;
    bool _closed;
    Action? _whenIdle;

    public bool TryEnter()
    {
        lock (_lock)
        {
            if (_closed) return false;
            _inFlight++;
            return true;
        }
    }

    public void Exit()
    {
        Action? run = null;
        lock (_lock)
        {
            _inFlight--;
            if (_inFlight == 0 && _closed) { run = _whenIdle; _whenIdle = null; }
        }
        run?.Invoke();
    }

    public void Close(Action whenIdle)
    {
        bool now = false;
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
            if (_inFlight == 0) now = true; else _whenIdle = whenIdle;
        }
        if (now) whenIdle();
    }
}

/// <summary>
/// The draw of one frame on the render thread (as Write's <c>PageDrawOperation</c>): takes the Skia canvas, puts its origin on a whole
/// device pixel, draws the snapshot it was made with and reports (sequence, start, end) in <see cref="System.Diagnostics.Stopwatch"/>
/// ticks. It touches no visual and reads no model.
/// </summary>
public sealed class GridDrawOperation(Rect bounds, ViewportSnapshot snapshot, GridRenderer renderer, DrawGate gate, Action<int, long, long>? drawn) : ICustomDrawOperation
{
    public Rect Bounds => bounds;
    public bool HitTest(Point p) => bounds.Contains(p);
    public bool Equals(ICustomDrawOperation? other) => false;
    public void Dispose() { }

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature || !gate.TryEnter()) return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            var matrix = canvas.TotalMatrix;
            float scale = matrix.ScaleX;
            if (!(scale > 0f) || !float.IsFinite(scale)) return;
            var origin = matrix.MapPoint((float)bounds.X, (float)bounds.Y);
            int save = canvas.Save();
            try
            {
                canvas.SetMatrix(SKMatrix.CreateTranslation(MathF.Round(origin.X), MathF.Round(origin.Y)));
                canvas.ClipRect(SKRect.Create(0, 0, MathF.Round((float)bounds.Width * scale), MathF.Round((float)bounds.Height * scale)));
                renderer.Draw(canvas, snapshot, scale);
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }
        finally
        {
            gate.Exit();
        }
        drawn?.Invoke(snapshot.Sequence, start, System.Diagnostics.Stopwatch.GetTimestamp());
    }
}
