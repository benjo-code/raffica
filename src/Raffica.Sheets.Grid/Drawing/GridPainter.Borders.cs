using System.Buffers;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

public sealed partial class GridPainter
{
    // The borders of the cells. Equal borders of cells in a row are drawn as one line, and so is one that two cells share. Of two different ones on the same
    // edge only the stronger style shows, as in Excel, and of two equal styles the one of the cell further right or down.
    private sealed partial class Painting
    {
        // Lengths of dash and gap in thin lines.
        private static readonly int[] s_hair = [1, 1];
        private static readonly int[] s_dotted = [2, 2];
        private static readonly int[] s_dash = [4, 2];
        private static readonly int[] s_dashDot = [8, 3, 3, 3];
        private static readonly int[] s_dashDotDot = [8, 3, 3, 3, 3, 3];

        private readonly Dictionary<(int[] Dashes, bool IsDown), SKShader> _dashes = [];

        private readonly List<EdgeRun> _runs = [];

        // The run that still grows on each side of each edge, as a place in the list.
        private readonly Dictionary<EdgeSide, int> _growing = [];
        private readonly List<EdgeRun> _shown = [];

        private SKPaint? _dashed;
        private (double X, double Y) _origin;

        /// <param name="IsDown">Whether the edge goes down.</param>
        /// <param name="At">The place of the edge.</param>
        /// <param name="IsAfter">Whether the cells lie to the right of it or below, so that they win over equal ones.</param>
        private readonly record struct EdgeSide(bool IsDown, int At, bool IsAfter);

        /// <summary>One border of cells beside each other, from the first pixel of the first cell to the one behind the last.</summary>
        /// <param name="Behind">What shows between two lines.</param>
        private readonly record struct EdgeRun(EdgeSide Side, Edge Edge, SKColor Behind, int From, int To);

        private void AddBorders(CellBox box, SKRectI clip)
        {
            var borders = box.Look.Borders;
            if (borders == default)
            {
                return;
            }

            var cell = Place(box.Bounds, clip);
            var behind = box.Look.Fill is { } fill ? new SKColor(fill) : palette.Background;
            AddEdge(borders.Top, new EdgeSide(false, cell.Top, true), cell.Left, cell.Right, behind);
            AddEdge(borders.Left, new EdgeSide(true, cell.Left, true), cell.Top, cell.Bottom, behind);
            AddEdge(borders.Right, new EdgeSide(true, cell.Right, false), cell.Top, cell.Bottom, behind);
            AddEdge(borders.Bottom, new EdgeSide(false, cell.Bottom, false), cell.Left, cell.Right, behind);
        }

        private void AddEdge(Edge edge, EdgeSide side, int from, int to, SKColor behind)
        {
            if (edge.Style == BorderStyle.None || from >= to)
            {
                return;
            }

            var run = new EdgeRun(side, edge, edge.Style == BorderStyle.DoubleLine ? behind : default, from, to);
            ref var growing = ref CollectionsMarshal.GetValueRefOrAddDefault(_growing, side, out var exists);
            if (exists)
            {
                ref var last = ref CollectionsMarshal.AsSpan(_runs)[growing];
                if (last.Edge == edge && last.Behind == run.Behind && from >= last.From && from <= last.To)
                {
                    last = last with { To = Math.Max(last.To, to) };
                    return;
                }
            }

            growing = _runs.Count;
            _runs.Add(run);
        }

        private void FlushBorders(SKRectI clip)
        {
            // The sort is not stable, so the order of the cells decides at the end.
            var order = Enumerable.Range(0, _runs.Count).ToArray();
            Array.Sort(order, (x, y) =>
            {
                var (a, b) = (_runs[x].Side, _runs[y].Side);
                var result = a.IsDown.CompareTo(b.IsDown);
                result = result != 0 ? result : a.At.CompareTo(b.At);
                result = result != 0 ? result : a.IsAfter.CompareTo(b.IsAfter);
                return result != 0 ? result : x.CompareTo(y);
            });

            for (var i = 0; i < order.Length;)
            {
                var (first, side) = (i, _runs[order[i]].Side);
                while (i < order.Length && _runs[order[i]].Side is var other && other.IsDown == side.IsDown && other.At == side.At)
                {
                    i++;
                }

                AddShown(order.AsSpan(first, i - first));
            }

            // The strongest at last: its ends close the corners over the others.
            foreach (var run in _shown.OrderBy(r => Strength(r.Edge.Style)))
            {
                PaintEdge(run, run.Side.IsDown ? clip.Left : clip.Top);
            }

            _runs.Clear();
            _growing.Clear();
            _shown.Clear();
        }

        /// <summary>Finds for each pixel along one edge which of its borders shows, and adds what stays of them.</summary>
        private void AddShown(ReadOnlySpan<int> runs)
        {
            if (runs.Length == 1)
            {
                _shown.Add(_runs[runs[0]]);
                return;
            }

            var (from, to) = (int.MaxValue, int.MinValue);
            foreach (var run in runs)
            {
                from = Math.Min(from, _runs[run].From);
                to = Math.Max(to, _runs[run].To);
            }

            // The run of each pixel counted from 1, 0 for none.
            var pixels = ArrayPool<int>.Shared.Rent(to - from);
            var winners = pixels.AsSpan(0, to - from);
            winners.Clear();
            foreach (var index in runs)
            {
                var run = _runs[index];
                var strength = Strength(run.Edge.Style);
                foreach (ref var winner in winners[(run.From - from)..(run.To - from)])
                {
                    if (winner == 0 || strength >= Strength(_runs[winner - 1].Edge.Style))
                    {
                        winner = index + 1;
                    }
                }
            }

            for (var i = 0; i < winners.Length;)
            {
                var (first, winner) = (i, winners[i]);
                while (i < winners.Length && winners[i] == winner)
                {
                    i++;
                }

                if (winner == 0)
                {
                    continue;
                }

                var part = _runs[winner - 1] with { From = from + first, To = from + i };
                if (first > 0 && winners[first - 1] != 0 && _shown[^1] is var last && last.Edge == part.Edge && last.Behind == part.Behind)
                {
                    _shown[^1] = last with { To = part.To };
                }
                else
                {
                    _shown.Add(part);
                }
            }

            ArrayPool<int>.Shared.Return(pixels);
        }

        /// <summary>Which of two borders on one edge Excel shows: the higher one (Docs/sheets-excel-check.md, "The grid's look (5.2a)").</summary>
        private static int Strength(BorderStyle style) => style switch
        {
            BorderStyle.Hair => 1,
            BorderStyle.DashDotDot => 2,
            BorderStyle.DashDot => 3,
            BorderStyle.Dotted => 4,
            BorderStyle.Dashed => 5,
            BorderStyle.Thin => 6,
            BorderStyle.MediumDashDotDot => 7,
            BorderStyle.SlantDashDot => 8,
            BorderStyle.MediumDashDot => 9,
            BorderStyle.MediumDashed => 10,
            BorderStyle.Medium => 11,
            BorderStyle.Thick => 12,
            BorderStyle.DoubleLine => 13,
            _ => 0,
        };

        private int Thickness(BorderStyle style) => style switch
        {
            BorderStyle.Medium or BorderStyle.MediumDashed or BorderStyle.MediumDashDot or BorderStyle.MediumDashDotDot or BorderStyle.SlantDashDot => Thick(2),
            BorderStyle.Thick => Thick(3),
            BorderStyle.DoubleLine => 3 * Thick(1),
            _ => Thick(1),
        };

        /// <param name="run">The border.</param>
        /// <param name="start">The first pixel of the region across the edge.</param>
        private void PaintEdge(in EdgeRun run, int start)
        {
            var dashes = run.Edge.Style switch
            {
                BorderStyle.Hair => s_hair,
                BorderStyle.Dotted => s_dotted,
                BorderStyle.Dashed or BorderStyle.MediumDashed => s_dash,
                BorderStyle.DashDot or BorderStyle.MediumDashDot or BorderStyle.SlantDashDot => s_dashDot,
                BorderStyle.DashDotDot or BorderStyle.MediumDashDotDot => s_dashDotDot,
                _ => null,
            };
            var (color, isDown) = (new SKColor(run.Edge.Color), run.Side.IsDown);
            var thickness = Thickness(run.Edge.Style);

            // From the line before the cells to the one at their end, so that the corners are closed.
            var before = 1 + ((thickness - 1) / 2);
            var (first, from, to) = (LineStart(run.Side.At, thickness, start), run.From - before, run.To - before + thickness);
            switch (run.Edge.Style)
            {
                case BorderStyle.None:
                    break;
                case BorderStyle.DoubleLine:
                    var one = thickness / 3;
                    PaintLine(color, isDown, first, one, from, to);
                    PaintLine(run.Behind, isDown, first + one, one, from + one, to - one);
                    PaintLine(color, isDown, first + (2 * one), one, from, to);
                    break;
                default:
                    if (dashes is null)
                    {
                        PaintLine(color, isDown, first, thickness, from, to);
                    }
                    else
                    {
                        PaintDashes(dashes, color, isDown, first, thickness, from, to);
                    }

                    break;
            }
        }

        private void PaintLine(SKColor color, bool isDown, int first, int thickness, int from, int to) =>
            Rect(isDown ? new SKRectI(first, from, first + thickness, to) : new SKRectI(from, first, to, first + thickness), color);

        private void PaintDashes(int[] dashes, SKColor color, bool isDown, int first, int thickness, int from, int to)
        {
            if (!_dashes.TryGetValue((dashes, isDown), out var shader))
            {
                shader = Dashes(dashes, isDown, Thick(1));
                _dashes.Add((dashes, isDown), shader);
            }

            // The dashes keep their places in the sheet: they neither begin anew in each cell nor move along the line while the sheet scrolls.
            var period = dashes.Sum() * Thick(1);
            var origin = Math.Round((isDown ? _origin.Y : _origin.X) * scale, MidpointRounding.AwayFromZero) % period;
            var shift = double.IsFinite(origin) ? (int)origin : 0;

            _dashed ??= new SKPaint { IsAntialias = false };
            _dashed.Color = color;
            _dashed.Shader = shader;
            canvas.Translate(isDown ? 0 : shift, isDown ? shift : 0);
            canvas.DrawRect(isDown ? new SKRectI(first, from - shift, first + thickness, to - shift) : new SKRectI(from - shift, first, to - shift, first + thickness), _dashed);
            canvas.Translate(isDown ? 0 : -shift, isDown ? -shift : 0);
        }

        /// <summary>One period of dashes and gaps, repeated. It holds only what is covered, the colour is that of the paint.</summary>
        private static SKShader Dashes(int[] dashes, bool isDown, int unit)
        {
            var period = dashes.Sum() * unit;
            using var bitmap = new SKBitmap(new SKImageInfo(isDown ? 1 : period, isDown ? period : 1, SKColorType.Alpha8, SKAlphaType.Premul));
            bitmap.Erase(SKColors.Transparent);
            var at = 0;
            for (var i = 0; i < dashes.Length; i++)
            {
                for (var end = at + (dashes[i] * unit); at < end; at++)
                {
                    if (i % 2 == 0)
                    {
                        bitmap.SetPixel(isDown ? 0 : at, isDown ? at : 0, SKColors.Black);
                    }
                }
            }

            using var image = SKImage.FromBitmap(bitmap);
            return image.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
        }
    }
}
