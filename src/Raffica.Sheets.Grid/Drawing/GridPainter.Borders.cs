using System.Runtime.InteropServices;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

public sealed partial class GridPainter
{
    // The borders of the cells. Equal borders of cells in a row are drawn as one line, and so is one that two cells share. Of two different ones on the same
    // edge the one of the cell further right or down shows.
    private sealed partial class Painting
    {
        // Lengths of dash and gap in thin lines.
        private static readonly int[] s_hair = [1, 1];
        private static readonly int[] s_dotted = [2, 2];
        private static readonly int[] s_dash = [4, 2];
        private static readonly int[] s_dashDot = [8, 3, 3, 3];
        private static readonly int[] s_dashDotDot = [8, 3, 3, 3, 3, 3];

        private readonly Dictionary<(int[] Dashes, bool IsDown), SKShader> _dashes = [];

        // The line that still grows on each edge, by the place of the edge. The other lines on it are drawn when the next one begins.
        private readonly Dictionary<int, EdgeLine> _across = [];
        private readonly Dictionary<int, EdgeLine> _down = [];

        private SKPaint? _dashed;
        private (double X, double Y) _origin;

        /// <param name="Edge">The border, <see cref="BorderStyle.None"/> for no line.</param>
        /// <param name="Behind">What shows between two lines.</param>
        /// <param name="First">Its first pixel across.</param>
        /// <param name="From">Its first pixel along the edge.</param>
        /// <param name="To">The pixel behind its last one.</param>
        private readonly record struct EdgeLine(Edge Edge, SKColor Behind, int First, int From, int To);

        private void AddBorders(CellBox box, SKRectI clip)
        {
            var borders = box.Look.Borders;
            if (borders == default)
            {
                return;
            }

            var cell = Place(box.Bounds, clip);
            var behind = box.Look.Fill is { } fill ? new SKColor(fill) : palette.Background;
            AddEdge(borders.Top, false, cell.Top, clip.Top, cell.Left, cell.Right, behind);
            AddEdge(borders.Left, true, cell.Left, clip.Left, cell.Top, cell.Bottom, behind);
            AddEdge(borders.Right, true, cell.Right, clip.Left, cell.Top, cell.Bottom, behind);
            AddEdge(borders.Bottom, false, cell.Bottom, clip.Top, cell.Left, cell.Right, behind);
        }

        /// <param name="edge">The border.</param>
        /// <param name="isDown">Whether it goes down.</param>
        /// <param name="at">The edge of the cell it stands on.</param>
        /// <param name="start">The first pixel of the region in the same direction.</param>
        /// <param name="from">Where the cell begins along the line.</param>
        /// <param name="to">Where it ends.</param>
        /// <param name="behind">What shows between two lines.</param>
        private void AddEdge(Edge edge, bool isDown, int at, int start, int from, int to, SKColor behind)
        {
            if (edge.Style == BorderStyle.None)
            {
                return;
            }

            // From the line before the cell to the one at its end, so that the corners are closed.
            var thickness = Thickness(edge.Style);
            var before = 1 + ((thickness - 1) / 2);
            var line = new EdgeLine(edge, edge.Style == BorderStyle.DoubleLine ? behind : default, LineStart(at, thickness, start), from - before, to - before + thickness);
            ref var last = ref CollectionsMarshal.GetValueRefOrAddDefault(isDown ? _down : _across, at, out _);
            if (last.Edge == line.Edge && last.Behind == line.Behind && line.From >= last.From && line.From <= last.To)
            {
                last = last with { To = Math.Max(last.To, line.To) };
                return;
            }

            PaintEdge(last, isDown);
            last = line;
        }

        private void FlushBorders()
        {
            foreach (var line in _across.Values)
            {
                PaintEdge(line, false);
            }

            foreach (var line in _down.Values)
            {
                PaintEdge(line, true);
            }

            _across.Clear();
            _down.Clear();
        }

        private int Thickness(BorderStyle style) => style switch
        {
            BorderStyle.Medium or BorderStyle.MediumDashed or BorderStyle.MediumDashDot or BorderStyle.MediumDashDotDot or BorderStyle.SlantDashDot => Thick(2),
            BorderStyle.Thick => Thick(3),
            BorderStyle.DoubleLine => 3 * Thick(1),
            _ => Thick(1),
        };

        private void PaintEdge(in EdgeLine line, bool isDown)
        {
            var dashes = line.Edge.Style switch
            {
                BorderStyle.Hair => s_hair,
                BorderStyle.Dotted => s_dotted,
                BorderStyle.Dashed or BorderStyle.MediumDashed => s_dash,
                BorderStyle.DashDot or BorderStyle.MediumDashDot or BorderStyle.SlantDashDot => s_dashDot,
                BorderStyle.DashDotDot or BorderStyle.MediumDashDotDot => s_dashDotDot,
                _ => null,
            };
            var color = new SKColor(line.Edge.Color);
            var thickness = Thickness(line.Edge.Style);
            switch (line.Edge.Style)
            {
                case BorderStyle.None:
                    break;
                case BorderStyle.DoubleLine:
                    var one = thickness / 3;
                    PaintLine(color, isDown, line.First, one, line.From, line.To);
                    PaintLine(line.Behind, isDown, line.First + one, one, line.From + one, line.To - one);
                    PaintLine(color, isDown, line.First + (2 * one), one, line.From, line.To);
                    break;
                default:
                    if (dashes is null)
                    {
                        PaintLine(color, isDown, line.First, thickness, line.From, line.To);
                    }
                    else
                    {
                        PaintDashes(dashes, color, isDown, line.First, thickness, line.From, line.To);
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
