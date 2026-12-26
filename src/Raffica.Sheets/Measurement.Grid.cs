using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Grid;

namespace Raffica.Sheets;

/// <summary>
/// The runs on the grid. A step is a notch of the wheel or a jump, and costs the time of its call, of the build of the frame and of its painting on the render thread. The next step begins in
/// the animation frame behind that painting, so none has to wait for the work of the one before. <c>grid-scroll</c> has the cost of 600 notches down the sheet, the times between them, and
/// what the garbage collector did meanwhile; it begins once there are rows for all of them, when a large workbook is still being read and a text file is not any more. <c>grid-jump</c> has the
/// medians of 20 jumps to the last cell and 20 back to the first, in turn, on a file that was read to its end.
/// </summary>
internal sealed partial class Measurement
{
    /// <summary>The jumps in each direction.</summary>
    private const int Jumps = 20;

    private const string TooShort = "the sheet has too few rows to scroll through";

    private readonly List<double> _costs = [];
    private readonly List<double> _gaps = [];
    private readonly List<double> _latencies = [];
    private StepTimer? _step;
    private long _lastStep;
    private int _gen2;
    private TimeSpan _paused;

    /// <summary>The line <c>grid-scroll ...</c>, with nearest-rank percentiles.</summary>
    /// <param name="costs">Of the steps, in milliseconds.</param>
    /// <param name="gaps">The times from one step to the next, in milliseconds.</param>
    /// <param name="gen2">The collections of the oldest generation during the run.</param>
    /// <param name="paused">How long the collections of all generations stopped the app.</param>
    internal static string GridScrollLine(IEnumerable<double> costs, IEnumerable<double> gaps, int gen2, TimeSpan paused)
    {
        var (cost, gap) = (Sorted(costs), Sorted(gaps));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"grid-scroll p95-ms={Percentile(cost, 0.95):0.00} p99-ms={Percentile(cost, 0.99):0.00} max-ms={cost[^1]:0.00} gap-p99-ms={Percentile(gap, 0.99):0.00} gen2={gen2} gc-pause-ms={paused.TotalMilliseconds:0.00}");
    }

    /// <summary>The line <c>grid-jump ...</c>: medians, and the dearest jump of both directions.</summary>
    /// <param name="ends">The costs of the jumps to the last cell, in milliseconds.</param>
    /// <param name="homes">Likewise of those to the first.</param>
    /// <param name="latencies">From the call to the end of the painting, both directions.</param>
    internal static string GridJumpLine(IEnumerable<double> ends, IEnumerable<double> homes, IEnumerable<double> latencies)
    {
        var (end, home) = (Sorted(ends), Sorted(homes));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"grid-jump end-ms={Median(end):0.00} home-ms={Median(home):0.00} max-ms={Math.Max(end[^1], home[^1]):0.00} latency-ms={Median(Sorted(latencies)):0.00}");
    }

    private static double[] Sorted(IEnumerable<double> values) => [.. values.Order()];

    private static double Percentile(double[] sorted, double share) => sorted[(int)Math.Ceiling(share * sorted.Length) - 1];

    private static double Median(double[] sorted) => (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;

    // Every step is to go down over cells. The first rows are too few for that, so the run waits for as many as it needs; the rest of the file is still read while it scrolls.
    private void ScrollOnceThereAreRows()
    {
        if (IsFinished)
        {
            return;
        }

        if (_window.Workspace.Active?.View.Cells is not { } cells)
        {
            Fail("no document is shown");
        }
        else if (cells.ScrollRoomBelow >= GridView.ScrollOf(_scrollSteps))
        {
            _step = new StepTimer(cells, (cost, latency) => OnStep(cells, cost, latency, () => Scroll(cells)));
            (_gen2, _paused) = (GC.CollectionCount(2), GC.GetTotalPauseDuration());
            Scroll(cells);
        }
        else if (cells.Scene?.Sheet.IsComplete == false)
        {
            _window.RequestAnimationFrame(_ => ScrollOnceThereAreRows());
        }
        else
        {
            Fail(TooShort);
        }
    }

    private void Scroll(GridView cells)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastStep != 0)
        {
            _gaps.Add(Stopwatch.GetElapsedTime(_lastStep, now).TotalMilliseconds);
        }

        _lastStep = now;
        if (_costs.Count == _scrollSteps)
        {
            Write(GridScrollLine(_costs, _gaps, GC.CollectionCount(2) - _gen2, GC.GetTotalPauseDuration() - _paused));
            Finish(Success);
        }
        else if (!_step!.Take(() => cells.ScrollByWheel(-1)))
        {
            Fail(TooShort);
        }
    }

    // From the first cell, wherever the file was saved, and with the whole sheet on the screen: what the last rows brought is not a cost of the first jump.
    private void StartJumps(GridView cells)
    {
        cells.Jump(toEnd: false);
        _window.RequestAnimationFrame(_ => _window.RequestAnimationFrame(_ =>
        {
            if (!IsFinished)
            {
                _step = new StepTimer(cells, (cost, latency) => OnStep(cells, cost, latency, () => Jump(cells)));
                Jump(cells);
            }
        }));
    }

    private void Jump(GridView cells)
    {
        if (_costs.Count == 2 * Jumps)
        {
            Write(GridJumpLine(_costs.Where((_, i) => i % 2 == 0), _costs.Where((_, i) => i % 2 == 1), _latencies));
            Finish(Success);
        }
        else if (!_step!.Take(() => cells.Jump(toEnd: _costs.Count % 2 == 0)))
        {
            Fail("the sheet has no other cell to jump to");
        }
    }

    private void OnStep(GridView cells, double cost, double latency, Action next)
    {
        if (cells.IsDrawnInPart)
        {
            // Empty paper costs nothing, and its line would pass for a perfect result.
            Fail("a frame could not be painted");
            return;
        }

        _costs.Add(cost);
        _latencies.Add(latency);
        _window.RequestAnimationFrame(_ =>
        {
            if (!IsFinished)
            {
                next();
            }
        });
    }

    /// <summary>Times one step after the other: the call, and the first frame that is drawn behind it. The grid times its frames as long as this is there.</summary>
    private sealed class StepTimer : IDisposable
    {
        private readonly GridView _cells;
        private readonly Action<double, double> _done;
        private bool _isUnderWay;
        private int _framesBefore;
        private long _from;
        private double _callMs;

        /// <param name="cells">What is scrolled.</param>
        /// <param name="done">Told the cost of a step and the time from its call to the end of the painting, in milliseconds.</param>
        public StepTimer(GridView cells, Action<double, double> done)
        {
            (_cells, _done) = (cells, done);
            cells.FrameMeasured = OnFrame;
        }

        /// <summary>Takes a step. False when nothing moved: no frame follows then.</summary>
        public bool Take(Func<bool> move)
        {
            (_framesBefore, _from) = (_cells.MeasuredFrames, Stopwatch.GetTimestamp());
            _isUnderWay = move();
            _callMs = Stopwatch.GetElapsedTime(_from).TotalMilliseconds;
            return _isUnderWay;
        }

        public void Dispose() => _cells.FrameMeasured = null;

        private void OnFrame(FrameCost cost)
        {
            // More rows can come between two steps, and the frame that shows them is not the one of the step.
            if (_isUnderWay && cost.Number > _framesBefore)
            {
                _isUnderWay = false;
                _done(_callMs + cost.BuildMs + cost.PaintMs, Stopwatch.GetElapsedTime(_from, cost.PaintedAt).TotalMilliseconds);
            }
        }
    }
}
