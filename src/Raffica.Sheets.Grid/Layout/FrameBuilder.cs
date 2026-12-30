using System.Globalization;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Model;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>
/// Builds what is drawn of a sheet for one view. The cost depends on what is visible, not on the size of the sheet. Make one for a capture and a zoom and
/// keep it: it holds what it found out about the columns and the wrapped texts. One thread.
/// </summary>
public sealed partial class FrameBuilder
{
    // Rows and columns of these sizes at zoom 1 (10.5 points; less than two characters) are ordinary and always shown. Of thinner ones only some are
    // looked at when the cells are smaller on average than the area, as in a hostile file with a million rows of one pixel.
    private const double OrdinaryRow = 14;
    private const double OrdinaryColumn = 12;
    private const float SmallestCellArea = 12;
    private const int LeastCells = 10_000;

    // More than a 4K window shows of ordinary cells at Excel's smallest zoom, 10 %: only here ordinary ones are left out too.
    private const int MaxCells = 4_000_000;
    private const double MaxHeaderFontPt = 11;

    // How far an edge that is scrolled out stands outside the cells.
    private const double Outside = 4;

    private readonly GridSheet _sheet;
    private readonly CellStyles _styles;
    private readonly GridGeometry _geometry;
    private readonly TextShaper _shaper;
    private readonly ConditionalRules? _rules;
    private readonly ValueFitter _fitter;
    private readonly TextWrapper _wrapper;
    private readonly FormatContext _context;
    private readonly float _zoom;
    private readonly CellLook _headerLook;

    // The columns with a width, in order, and the place of each column in that list: the search for free neighbours goes through it.
    private readonly int[] _shown;
    private readonly int[] _ordinals;
    private readonly int _lastUsed = -1;
    private readonly int[] _columnStyles;

    // Of the frame that is built.
    private RuleAnswers? _answers;
    private Func<CellRef, BoxMark>? _marks;

    /// <param name="sheet">The capture to show.</param>
    /// <param name="styles">The looks of its workbook.</param>
    /// <param name="geometry">The sizes of the same capture.</param>
    /// <param name="shaper">Shapes the texts; it may be shared by the builders of one thread.</param>
    /// <param name="rules">The colour rules of the same capture, null for none.</param>
    public FrameBuilder(GridSheet sheet, CellStyles styles, GridGeometry geometry, TextShaper shaper, ConditionalRules? rules)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(styles);
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(shaper);
        _sheet = sheet;
        _styles = styles;
        _geometry = geometry;
        _shaper = shaper;
        _rules = rules;
        _zoom = (float)geometry.Zoom;
        _context = new FormatContext(sheet.Date1904, styles.Culture);
        _fitter = new ValueFitter(shaper, _context, _zoom);
        _wrapper = new TextWrapper(shaper);

        var font = styles.Default.Font;
        _headerLook = new CellLook(
            font with { SizePt = Math.Min(font.SizePt, MaxHeaderFontPt), Bold = false, Italic = false, Underline = false, Strike = false },
            null,
            default,
            HAlign.Center,
            VAlign.Center,
            false,
            0,
            false,
            NumberFormat.General);

        var count = geometry.Columns.Count;
        var owners = ColumnOwners.Of(sheet.Columns, count);
        var shown = new List<int>(count);
        _ordinals = new int[count];
        _columnStyles = new int[count];
        for (var col = 0; col < count; col++)
        {
            _ordinals[col] = shown.Count;
            _columnStyles[col] = owners[col]?.Style ?? 0;
            if (geometry.Columns.Size(col) > 0)
            {
                _lastUsed = col < sheet.UsedColumns ? shown.Count : _lastUsed;
                shown.Add(col);
            }
        }

        _shown = [.. shown];
    }

    /// <param name="viewport">The part of the sheet to show.</param>
    /// <param name="selection">What is selected.</param>
    /// <param name="answers">What the engine has said of the rules that need it (<see cref="ConditionalRules.Formulas"/>), null for nothing.</param>
    /// <param name="marks">What is to be said of the value of a cell, null for nothing of any. Asked for each cell, so it should be null when it can be.</param>
    public GridFrame Build(in GridViewport viewport, GridSelection selection, RuleAnswers? answers = null, Func<CellRef, BoxMark>? marks = null)
    {
        ArgumentNullException.ThrowIfNull(selection);
        (_answers, _marks) = (answers, marks);
        var panes = ViewPanes.Of(_geometry, _sheet, viewport);
        var (width, height) = (panes.Width, panes.Height);
        var (rows, columns) = (_geometry.Rows, _geometry.Columns);
        var (vertical, horizontal) = (new Axis(panes.Down), new Axis(panes.Across));
        var (top, left) = (panes.Down.Start, panes.Across.Start);

        List<Slot> frozenRows, bodyRows, frozenColumns, bodyColumns;
        var most = (long)Math.Max(LeastCells, (double)width * height / SmallestCellArea);
        var (ordinaryRow, ordinaryColumn) = (OrdinaryRow * _zoom, OrdinaryColumn * _zoom);
        int cells;
        for (var step = 1.0; ; step *= 2)
        {
            (frozenRows, bodyRows) = (vertical.Frozen(rows, step, ordinaryRow), vertical.Body(rows, step, ordinaryRow));
            (frozenColumns, bodyColumns) = (horizontal.Frozen(columns, step, ordinaryColumn), horizontal.Body(columns, step, ordinaryColumn));
            var count = (long)(frozenRows.Count + bodyRows.Count) * (frozenColumns.Count + bodyColumns.Count);
            var isThinned = step > Math.Max(width, height);
            if (count <= most || (isThinned && count <= MaxCells))
            {
                cells = (int)count;
                break;
            }

            if (isThinned && double.IsFinite(ordinaryRow))
            {
                (ordinaryRow, ordinaryColumn, most, step) = (double.PositiveInfinity, double.PositiveInfinity, MaxCells, 0.5);
            }
        }

        _shaper.Reserve(cells);
        _wrapper.Reserve(cells);
        _rules?.Reserve(cells);
        _fits.Limit = FrameCache<FitKey, Fit>.LimitFor(cells);
        _mergeLooks.Limit = FrameCache<CellRange, MergeLook>.LimitFor(cells);
        ReleaseValues(cells);

        var regions = new List<GridRegion>(9);
        AddCells(regions, RegionKind.Body, horizontal.BodyPart(bodyColumns), vertical.BodyPart(bodyRows));
        AddCells(regions, RegionKind.FrozenRows, horizontal.BodyPart(bodyColumns), vertical.FrozenPart(frozenRows));
        AddCells(regions, RegionKind.FrozenColumns, horizontal.FrozenPart(frozenColumns), vertical.BodyPart(bodyRows));
        AddCells(regions, RegionKind.Corner, horizontal.FrozenPart(frozenColumns), vertical.FrozenPart(frozenRows));
        AddHeaders(regions, RegionKind.ColumnHeaders, horizontal.FrozenPart(frozenColumns), new Part(0, top, 0, []));
        AddHeaders(regions, RegionKind.ColumnHeaders, horizontal.BodyPart(bodyColumns), new Part(0, top, 0, []));
        AddHeaders(regions, RegionKind.RowHeaders, new Part(0, left, 0, []), vertical.FrozenPart(frozenRows));
        AddHeaders(regions, RegionKind.RowHeaders, new Part(0, left, 0, []), vertical.BodyPart(bodyRows));
        AddHeaders(regions, RegionKind.HeaderCorner, new Part(0, left, 0, []), new Part(0, top, 0, []));

        var selected = new List<SKRect>(selection.Others.Count + 1);
        foreach (var range in selection.Others)
        {
            AddRange(selected, range, horizontal, vertical);
        }

        AddRange(selected, selection.Primary, horizontal, vertical);
        var cell = selection.Start ?? selection.Active;
        var active = InView(new CellRange(cell, cell), horizontal, vertical);
        return new GridFrame(regions, selected, active ?? SKRect.Empty, width, height)
        {
            SelectedRows = Spans(selection, isRows: true),
            SelectedColumns = Spans(selection, isRows: false),
        };
    }

    /// <summary>The rows or columns of the selected ranges as spans; the parts that are selected whole are spans of their own.</summary>
    private List<LineSpan> Spans(GridSelection selection, bool isRows)
    {
        var all = new List<(int First, int Last)>(selection.Others.Count + 1);
        var whole = new List<(int First, int Last)>();
        foreach (var range in selection.Others.Append(selection.Primary))
        {
            var shown = WithMerge(range);
            var (line, isWhole) = isRows
                ? ((shown.First.Row, shown.Last.Row), shown.First.Col == 0 && shown.Last.Col == CellRef.MaxColumns - 1)
                : ((shown.First.Col, shown.Last.Col), shown.First.Row == 0 && shown.Last.Row == CellRef.MaxRows - 1);
            all.Add(line);
            if (isWhole)
            {
                whole.Add(line);
            }
        }

        whole = Joined(whole);
        var spans = new List<LineSpan>();
        var next = 0;
        foreach (var (first, last) in Joined(all))
        {
            // Every whole span lies in one of all of them.
            var at = first;
            for (; next < whole.Count && whole[next].Last <= last; next++)
            {
                if (whole[next].First > at)
                {
                    spans.Add(new LineSpan(at, whole[next].First - 1, false));
                }

                spans.Add(new LineSpan(whole[next].First, whole[next].Last, true));
                at = whole[next].Last + 1;
            }

            if (at <= last)
            {
                spans.Add(new LineSpan(at, last, false));
            }
        }

        return spans;
    }

    /// <summary>The spans in order, those that touch or overlap made one.</summary>
    private static List<(int First, int Last)> Joined(List<(int First, int Last)> spans)
    {
        spans.Sort();
        var joined = new List<(int First, int Last)>(spans.Count);
        foreach (var (first, last) in spans)
        {
            if (joined.Count > 0 && first <= joined[^1].Last + 1)
            {
                joined[^1] = (joined[^1].First, Math.Max(joined[^1].Last, last));
            }
            else
            {
                joined.Add((first, last));
            }
        }

        return joined;
    }

    private void AddHeaders(List<GridRegion> regions, RegionKind kind, in Part across, in Part down)
    {
        if (across.IsEmpty || down.IsEmpty)
        {
            return;
        }

        var clip = Rect(across.Start, down.Start, across.End, down.End);
        var boxes = new List<CellBox>(across.Slots.Count + down.Slots.Count);
        foreach (var column in across.Slots)
        {
            var cell = new CellRef(0, column.Index);

            // The A1 reference without its row, which is 1.
            boxes.Add(Header(cell, cell.ToString()[..^1], Rect(column.Start, down.Start, column.End, down.End)));
        }

        foreach (var row in down.Slots)
        {
            boxes.Add(Header(new CellRef(row.Index, 0), (row.Index + 1).ToString(CultureInfo.InvariantCulture), Rect(across.Start, row.Start, across.End, row.End)));
        }

        regions.Add(new GridRegion(kind, clip, boxes, Lines(across), Lines(down)));
    }

    private CellBox Header(CellRef cell, string text, SKRect bounds)
    {
        var size = FontSize(_headerLook);
        var shaped = size < SmallestText || bounds.Width < NarrowestText(size) || bounds.Height < LowestText ? null : _shaper.Shape(text, _headerLook.Font, size, float.PositiveInfinity);
        var origin = shaped is null
            ? default
            : new SKPoint(bounds.MidX - (shaped.Width / 2), bounds.MidY + ((shaped.Ascent - shaped.Descent) / 2));
        return new CellBox(cell, new CellRange(cell, cell), bounds, bounds, text, shaped, _headerLook, origin, null, false);
    }

    private void AddRange(List<SKRect> rects, CellRange range, in Axis horizontal, in Axis vertical)
    {
        if (InView(range, horizontal, vertical) is { } rect)
        {
            rects.Add(rect);
        }
    }

    /// <summary>The visible part of a range, one rectangle also over frozen panes: what is scrolled out between them is not in view.</summary>
    private SKRect? InView(CellRange range, in Axis horizontal, in Axis vertical)
    {
        range = WithMerge(range);
        return horizontal.InView(_geometry.Columns, range.First.Col, range.Last.Col) is var (left, right)
            && vertical.InView(_geometry.Rows, range.First.Row, range.Last.Row) is var (top, bottom)
                ? Rect(left, top, right, bottom)
                : null;
    }

    private CellRange? MergeAt(CellRef cell) => _sheet.Merges.Count == 0 ? null : _sheet.MergeAt(cell);

    /// <summary>The range, for a cell of a merge alone the whole merge.</summary>
    private CellRange WithMerge(CellRange range) => range.First == range.Last && MergeAt(range.First) is { } merge ? merge : range;

    private static SKRect Rect(double left, double top, double right, double bottom) => new((float)left, (float)top, (float)right, (float)bottom);

    private static List<float> Lines(in Part part)
    {
        var lines = new List<float>(part.Slots.Count);
        foreach (var slot in part.Slots)
        {
            if (slot.End > part.Start && slot.End <= part.End)
            {
                lines.Add((float)slot.End);
            }
        }

        return lines;
    }

    /// <summary>A visible row or column and its place in the view.</summary>
    private readonly record struct Slot(int Index, double Start, double End);

    /// <summary>The rows or columns of a region: from where to where they are seen, and what is added to a place in the sheet to get one in the view.</summary>
    private readonly record struct Part(double Start, double End, double Shift, List<Slot> Slots)
    {
        public bool IsEmpty => End <= Start;
    }

    /// <summary>The rows or columns of the view: the cells start at <paramref name="Start"/>, first the frozen ones, then those that scroll.</summary>
    private readonly record struct Axis(ViewPane Pane)
    {
        private double Start => Pane.Start;

        private double End => Pane.End;

        private double Split => Pane.Split;

        private double FrozenSize => Pane.FrozenSize;

        public List<Slot> Frozen(AxisIndex axis, double step, double ordinary) =>
            Slots(axis, Pane.FrozenStart, Split - Pane.FrozenShift, Pane.FrozenFrom, Pane.FrozenTo, Pane.FrozenShift, step, ordinary);

        public List<Slot> Body(AxisIndex axis, double step, double ordinary) =>
            Slots(axis, Pane.BodyStart + Pane.Scrolled, Pane.BodyStart + Pane.Scrolled + End - Split, Pane.FrozenTo, axis.Count, Pane.BodyShift, step, ordinary);

        public Part FrozenPart(List<Slot> slots) => new(Start, Split, Pane.FrozenShift, slots);

        public Part BodyPart(List<Slot> slots) => new(Split, End, Pane.BodyShift, slots);

        /// <summary>The visible part of the items from <paramref name="first"/> to <paramref name="last"/>, null for none.</summary>
        public (double From, double To)? InView(AxisIndex axis, int first, int last)
        {
            // Counted from the first frozen item: what is before it is scrolled out for good.
            var from = axis.Offset(Math.Clamp(first, 0, axis.Count)) - Pane.FrozenStart;
            var to = axis.Offset(Math.Clamp(last, -1, axis.Count - 1) + 1) - Pane.FrozenStart;
            if (to <= Math.Max(from, 0))
            {
                return null;
            }

            var body = Start - Pane.Scrolled;
            var start = from < 0 ? Start - Outside
                : from < FrozenSize ? Start + from
                : Math.Max(from + body, Split - (FrozenSize > 0 ? 0 : Outside));
            var end = to <= FrozenSize ? Start + to : Math.Max(to + body, from < FrozenSize ? Split : double.NegativeInfinity);
            var most = to <= FrozenSize ? Split : End + Outside;
            end = Math.Min(end, most);
            return start < End && end > start && end > (from < FrozenSize ? Start : Split) ? (start, end) : null;
        }

        /// <summary>
        /// The items with a size between two places of the sheet: every one that is at least <paramref name="ordinary"/>, and of the thinner ones only
        /// those that start <paramref name="step"/> or more behind the last thin one taken.
        /// </summary>
        private static List<Slot> Slots(AxisIndex axis, double from, double to, int first, int end, double shift, double step, double ordinary)
        {
            var slots = new List<Slot>();

            // Looking at places no further apart than an ordinary item is wide meets each of those.
            var stride = Math.Min(step, ordinary);
            var nextThin = double.NegativeInfinity;
            for (var at = from; at < to;)
            {
                var index = axis.IndexAt(at);
                if (index < first || index >= end)
                {
                    break;
                }

                var (start, stop) = (axis.Offset(index), axis.Offset(index + 1));
                if (stop <= at)
                {
                    break;
                }

                // The size and not the difference of the places, which is a little off far from the start.
                var isThin = axis.Size(index) < ordinary;
                if (!isThin || start >= nextThin)
                {
                    slots.Add(new Slot(index, start + shift, stop + shift));
                    nextThin = isThin ? start + step : nextThin;
                }

                at = Math.Max(stop, at + (isThin ? stride : 0));
            }

            return slots;
        }
    }
}
