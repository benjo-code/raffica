using Raffica.Sheets.Model;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

// The boxes of a region of cells: the visible cells, the merges, and the texts that run into the view from outside.
public sealed partial class FrameBuilder
{
    private const int MaxNeighbours = 256;

    // Kept between frames: 8 MiB always, up to 32 MiB while the frames need it.
    private const int AlwaysKeptValues = 262_144;
    private const int MaxKeptValues = 1_048_576;

    // The looks of merges whose edges have lines of their own. Kept as instances, because what is known of a value is kept by its look.
    private readonly FrameCache<CellRange, MergeLook> _mergeLooks = new(EqualityComparer<CellRange>.Default);

    private CellValue[] _values = [];
    private CellValue[] _run = [];

    private void AddCells(List<GridRegion> regions, RegionKind kind, in Part across, in Part down)
    {
        if (across.IsEmpty || down.IsEmpty)
        {
            return;
        }

        var clip = Rect(across.Start, down.Start, across.End, down.End);
        var boxes = new List<CellBox>();
        if (across.Slots.Count > 0)
        {
            ReadValues(across.Slots, down.Slots);
            HashSet<CellRange>? merges = null;
            for (var r = 0; r < down.Slots.Count; r++)
            {
                AddRow(boxes, across, down, r, ref merges);
            }
        }

        regions.Add(new GridRegion(kind, clip, boxes, _sheet.ShowGridLines ? Lines(across) : [], _sheet.ShowGridLines ? Lines(down) : [])
        {
            Origin = (across.Shift, down.Shift),
        });
    }

    private void ReleaseValues(int needed)
    {
        if (_values.Length > MaxKeptValues || (_values.Length > AlwaysKeptValues && needed < _values.Length / 8))
        {
            (_values, _run) = ([], []);
        }
    }

    private void AddRow(List<CellBox> boxes, in Part across, in Part down, int r, ref HashSet<CellRange>? merges)
    {
        var row = down.Slots[r];
        var columns = across.Slots;
        var isLoading = row.Index >= _sheet.LoadedRows;
        var rowStyle = RowStyle(row.Index);
        for (var c = 0; c < columns.Count; c++)
        {
            var column = columns[c];
            var cell = new CellRef(row.Index, column.Index);
            if (MergeAt(cell) is { } merge)
            {
                if ((merges ??= []).Add(merge))
                {
                    boxes.Add(MergeBox(merge, across, down));
                }

                continue;
            }

            var bounds = Rect(column.Start, row.Start, column.End, row.End);
            if (isLoading)
            {
                boxes.Add(Loading(cell, new CellRange(cell, cell), bounds));
                continue;
            }

            ref readonly var value = ref _values[(r * columns.Count) + c];
            var look = LookOf(cell, rowStyle, value, out var decoration);
            if (value.Kind != CellKind.Empty || look.Fill is not null || look.Borders != default || decoration is not null || MarkOf(cell) == BoxMark.Wrong)
            {
                boxes.Add(Marked(Box(new Place(cell, new CellRange(cell, cell), bounds, across, _ordinals[column.Index]), value, look, decoration)));
            }
        }

        if (!isLoading)
        {
            AddFromOutside(boxes, across, row, rowStyle, -1);
            AddFromOutside(boxes, across, row, rowStyle, 1);
        }
    }

    /// <summary>Reads the visible cells row by row into <see cref="_values"/>, each stretch without a hidden row or column between at once.</summary>
    private void ReadValues(List<Slot> columns, List<Slot> rows)
    {
        var width = columns.Count;
        if (_values.Length < rows.Count * width)
        {
            _values = new CellValue[rows.Count * width];
        }

        for (var top = 0; top < rows.Count;)
        {
            var height = Stretch(rows, top);
            for (var left = 0; left < width;)
            {
                var stretch = Stretch(columns, left);
                if (stretch == width)
                {
                    _sheet.Cells.Read(rows[top].Index, columns[left].Index, height, width, _values.AsSpan(top * width));
                }
                else
                {
                    if (_run.Length < height * stretch)
                    {
                        _run = new CellValue[height * stretch];
                    }

                    _sheet.Cells.Read(rows[top].Index, columns[left].Index, height, stretch, _run);
                    for (var r = 0; r < height; r++)
                    {
                        _run.AsSpan(r * stretch, stretch).CopyTo(_values.AsSpan(((top + r) * width) + left));
                    }
                }

                left += stretch;
            }

            top += height;
        }

        // The strings of the texts that will be shown are made here one after the other and not between the shapes of the cells, which made the 95th percentile of a
        // scrolled frame of a large text file about 6 percent lower. None is made at a zoom where no text is shown, nor for more cells than the pool keeps strings
        // for.
        var count = rows.Count * width;
        if (count <= StringPool.KeptTexts && FontSize(_styles.Default) >= SmallestText)
        {
            foreach (ref readonly var value in _values.AsSpan(0, count))
            {
                _ = value.Text;
            }
        }
    }

    private static int Stretch(List<Slot> slots, int from)
    {
        var next = from + 1;
        while (next < slots.Count && slots[next].Index == slots[next - 1].Index + 1)
        {
            next++;
        }

        return next - from;
    }

    private int? RowStyle(int row) => _sheet.Rows.TryGetValue(row, out var info) ? info.Style : null;

    /// <summary>The look of a cell with its own style, else that of its row, else that of its column.</summary>
    private CellLook PlainLook(CellRef cell, int? rowStyle) => _styles.Look(
        _sheet.Cells.Contains(cell.Row, cell.Col) ? _sheet.Cells.Style(cell.Row, cell.Col)
        : rowStyle ?? (cell.Col < _columnStyles.Length ? _columnStyles[cell.Col] : 0));

    /// <summary>The look of a cell that is drawn with its value, and what is added to it by the colour rules.</summary>
    private CellLook LookOf(CellRef cell, int? rowStyle, in CellValue value, out CellDecoration? decoration)
    {
        decoration = null;
        var plain = PlainLook(cell, rowStyle);

        // No rule can be asked about a formula whose result is not known.
        return _rules is null || (value.Kind == CellKind.Empty && _sheet.Cells.Formula(cell.Row, cell.Col) >= 0)
            ? plain
            : _rules.Apply(plain, cell, value, out decoration, _answers);
    }

    private BoxMark MarkOf(CellRef cell) => _marks is null ? BoxMark.None : _marks(cell);

    private CellBox Marked(CellBox box) => MarkOf(box.Cell) is not BoxMark.None and var mark ? box with { Mark = mark } : box;

    private CellBox Loading(CellRef cell, CellRange merge, SKRect bounds) =>
        new(cell, merge, bounds, bounds, string.Empty, null, _styles.Default, default, null, true);

    private CellBox MergeBox(CellRange merge, in Part across, in Part down)
    {
        var (rows, columns) = (_geometry.Rows, _geometry.Columns);
        var (first, last) = (merge.First, merge.Last);
        var bounds = Rect(
            columns.Offset(Math.Min(first.Col, columns.Count)) + across.Shift,
            rows.Offset(Math.Min(first.Row, rows.Count)) + down.Shift,
            columns.Offset(Math.Min(last.Col + 1, columns.Count)) + across.Shift,
            rows.Offset(Math.Min(last.Row + 1, rows.Count)) + down.Shift);
        if (first.Row >= _sheet.LoadedRows)
        {
            return Loading(first, merge, bounds);
        }

        var value = _sheet.Cells.Get(first.Row, first.Col);
        var look = LookOf(first, RowStyle(first.Row), value, out var decoration);

        // The lines on the right and at the bottom are those of the cells there; a cell that was not read yet has none.
        var borders = look.Borders with
        {
            Right = first.Col == last.Col ? look.Borders.Right : PlainLook(new CellRef(first.Row, last.Col), RowStyle(first.Row)).Borders.Right,
            Bottom = first.Row == last.Row ? look.Borders.Bottom
                : last.Row >= _sheet.LoadedRows ? default
                : PlainLook(new CellRef(last.Row, first.Col), RowStyle(last.Row)).Borders.Bottom,
        };
        return Marked(Box(new Place(first, merge, bounds, across, -1), value, WithBorders(merge, look, borders), decoration));
    }

    private CellLook WithBorders(CellRange merge, CellLook look, CellBorders borders)
    {
        if (borders == look.Borders)
        {
            return look;
        }

        if (!_mergeLooks.TryGet(merge, out var known) || !ReferenceEquals(known.Cell, look))
        {
            known = new MergeLook(look, look with { Borders = borders });
            _mergeLooks.Add(merge, known);
        }

        return known.Whole;
    }

    /// <summary>The look of the first cell of a merge and the one of the whole merge made from it.</summary>
    private readonly record struct MergeLook(CellLook Cell, CellLook Whole);

    /// <summary>
    /// The text that runs into the view from the next filled cell outside of it, to the left (<paramref name="direction"/> -1) or right. It passes through
    /// the outermost visible cell, so there is none when that one is filled.
    /// </summary>
    private void AddFromOutside(List<CellBox> boxes, in Part across, in Slot row, int? rowStyle, int direction)
    {
        var edge = _ordinals[across.Slots[direction < 0 ? 0 : ^1].Index];
        if (IsFilled(row.Index, _shown[edge]))
        {
            return;
        }

        // Nothing stands behind the last used column.
        var ordinal = direction < 0 ? Math.Min(edge - 1, _lastUsed) : edge + 1;
        var end = direction < 0 ? Math.Max(-1, edge - MaxNeighbours - 1) : Math.Min(_lastUsed + 1, edge + MaxNeighbours + 1);
        while (ordinal != end && (direction < 0 ? ordinal > end : ordinal < end) && !HasContent(row.Index, _shown[ordinal]))
        {
            ordinal += direction;
        }

        if (direction < 0 ? ordinal <= end : ordinal >= end)
        {
            return;
        }

        var cell = new CellRef(row.Index, _shown[ordinal]);
        var value = _sheet.Cells.Get(cell.Row, cell.Col);
        if (value.Kind != CellKind.Text || MergeAt(cell) is not null)
        {
            return;
        }

        var plain = PlainLook(cell, rowStyle);
        if (!RunsOut(plain) || plain.Horizontal == (direction < 0 ? HAlign.Right : HAlign.Left) || (direction > 0 && plain.Horizontal == HAlign.General))
        {
            return;
        }

        var look = LookOf(cell, rowStyle, value, out var decoration);
        var (left, right) = ColumnEdges(ordinal, across.Shift);
        var bounds = Rect(left, row.Start, right, row.End);
        var box = Marked(Box(new Place(cell, new CellRange(cell, cell), bounds, across, ordinal), value, look, decoration));
        if (box.TextClip.Right > across.Start && box.TextClip.Left < across.End)
        {
            boxes.Add(box);
        }
    }

    private (double Left, double Right) ColumnEdges(int ordinal, double shift)
    {
        var col = _shown[ordinal];
        return (_geometry.Columns.Offset(col) + shift, _geometry.Columns.Offset(col + 1) + shift);
    }

    /// <summary>Whether a cell has a value, an empty text included, or a formula whose result is not known.</summary>
    private bool HasContent(int row, int col) => _sheet.Cells.KindOf(row, col) != CellKind.Empty || _sheet.Cells.Formula(row, col) >= 0;

    private bool IsFilled(int row, int col) => HasContent(row, col) || MergeAt(new CellRef(row, col)) is not null;
}
