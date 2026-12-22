namespace GridSpike;

/// <summary>A rectangle in DIPs of the control.</summary>
public readonly record struct RectD(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public bool IsEmpty => W <= 0 || H <= 0;

    public RectD Intersect(RectD o)
    {
        double x = Math.Max(X, o.X), y = Math.Max(Y, o.Y), r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
        return r > x && b > y ? new RectD(x, y, r - x, b - y) : default;
    }
}

/// <summary>A text of a cell: where its cell (or merged area) is, where it may draw (the cell, or the cell plus the empty neighbours it overflows into), and how.</summary>
public readonly record struct TextItem(RectD Cell, RectD Clip, string Text, CellAlign Align, byte Font, uint Ink, bool IsNumber, int Row, int Col);

/// <summary>How a fill meets the grid lines (all fills are drawn after the lines).</summary>
public enum FillLayer : byte
{
    /// <summary>A cell's fill: covers the cell and the four lines around it, as a filled cell in Excel shows no grid lines.</summary>
    Cell,
    /// <summary>A merged area: covers it and every line inside; its outline is drawn again afterwards.</summary>
    Merge,
    /// <summary>The empty cells a text overflows into: hides only the vertical lines between them.</summary>
    Overflow,
}

/// <summary>A filled rectangle of a cell, a merged area or an overflow (source row and column of the cell it belongs to).</summary>
public readonly record struct FillItem(RectD Rect, uint Color, FillLayer Layer, int Row, int Col);

/// <summary>One clip region of the grid (a frozen corner, frozen rows, frozen columns, the body, a header strip).</summary>
public sealed class SnapshotRegion
{
    public required string Name { get; init; }
    public required RectD Clip { get; init; }
    public uint Background { get; init; } = 0xFFFFFFFF;
    public FillItem[] Fills { get; init; } = [];
    /// <summary>Vertical grid lines (x) from <see cref="LinesTop"/> to <see cref="LinesBottom"/>, horizontal ones (y) from <see cref="LinesLeft"/> to <see cref="LinesRight"/>.</summary>
    public double[] XLines { get; init; } = [];
    public double[] YLines { get; init; } = [];
    public double LinesLeft { get; init; }
    public double LinesTop { get; init; }
    public double LinesRight { get; init; }
    public double LinesBottom { get; init; }
    public uint LineColor { get; init; } = 0xFFD4D4D4;
    public RectD[] MergeOutlines { get; init; } = [];
    public TextItem[] Texts { get; init; } = [];
}

/// <summary>
/// Everything one frame draws, taken on the UI thread by <see cref="GridControl.Render"/> and handed to the render thread: positions,
/// texts (immutable strings), colours. It holds no reference to the store, the sheet or the view, so the render thread never reads
/// the model, and a store that changes after the snapshot changes nothing the snapshot draws. Not changed after <see cref="Build"/>.
/// </summary>
public sealed class ViewportSnapshot
{
    public const double ColumnHeaderHeight = 20, ScrollBarSize = 14, MinThumb = 20;
    public const uint HeaderBackground = 0xFFF3F3F3, HeaderInk = 0xFF444444, FrozenLine = 0xFF9E9E9E;

    public int Sequence { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public SnapshotRegion[] Regions { get; init; } = [];
    public RectD VTrack { get; init; }
    public RectD VThumb { get; init; }
    public RectD HTrack { get; init; }
    public RectD HThumb { get; init; }
    /// <summary>The frozen-pane dividers (x of the vertical one, y of the horizontal one; negative when there is none).</summary>
    public double FrozenX { get; init; } = -1;
    public double FrozenY { get; init; } = -1;
    /// <summary>Display rows of the body that are visible (first, last).</summary>
    public int FirstBodyRow { get; init; }
    public int LastBodyRow { get; init; }
    /// <summary>The time of this build's colour-rule pass over the visible cells, in milliseconds.</summary>
    public double RulesMs { get; init; }

    public IEnumerable<TextItem> AllTexts => Regions.SelectMany(r => r.Texts);

    /// <summary>The width of the row-number column for a sheet of <paramref name="rows"/> rows (digits of the largest number).</summary>
    public static double RowHeaderWidth(int rows) => Math.Max(32, 8 * rows.ToString(System.Globalization.CultureInfo.InvariantCulture).Length + 12);

    /// <summary>The body: right of the row numbers and frozen columns, below the column letters and frozen rows, left of and above the scroll bars.</summary>
    public static RectD BodyRect(GridView v, double width, double height)
    {
        double hw = RowHeaderWidth(v.DisplayRows), x0 = hw + v.FrozenWidth, y0 = ColumnHeaderHeight + v.FrozenHeight;
        return new RectD(x0, y0, Math.Max(0, width - ScrollBarSize - x0), Math.Max(0, height - ScrollBarSize - y0));
    }

    /// <summary>The scroll bars: tracks and thumbs (the thumb's length is the visible part of the body, at least <see cref="MinThumb"/>).</summary>
    public static (RectD VTrack, RectD VThumb, RectD HTrack, RectD HThumb) ScrollBars(GridView v, double width, double height)
    {
        var body = BodyRect(v, width, height);
        double hw = RowHeaderWidth(v.DisplayRows);
        var vTrack = new RectD(width - ScrollBarSize, ColumnHeaderHeight, ScrollBarSize, Math.Max(0, height - ScrollBarSize - ColumnHeaderHeight));
        var hTrack = new RectD(hw, height - ScrollBarSize, Math.Max(0, width - ScrollBarSize - hw), ScrollBarSize);
        static RectD Thumb(RectD track, bool vertical, double total, double visible, double offset, double max)
        {
            double len = vertical ? track.H : track.W;
            double thumb = total <= visible || total <= 0 ? len : Math.Max(MinThumb, len * visible / total);
            double pos = max <= 0 ? 0 : (len - thumb) * Math.Clamp(offset / max, 0, 1);
            return vertical ? new RectD(track.X + 2, track.Y + pos, track.W - 4, thumb) : new RectD(track.X + pos, track.Y + 2, thumb, track.H - 4);
        }
        double totalY = v.RowAxis.Total - v.FrozenHeight, totalX = v.ColAxis.Total - v.FrozenWidth;
        return (vTrack, Thumb(vTrack, true, totalY, body.H, v.ScrollY, v.MaxScrollY(body.H)),
                hTrack, Thumb(hTrack, false, totalX, body.W, v.ScrollX, v.MaxScrollX(body.W)));
    }

    /// <summary>
    /// Takes the frame of <paramref name="view"/> at a control size of <paramref name="width"/> × <paramref name="height"/> DIPs: the four
    /// cell regions (frozen corner, frozen rows, frozen columns, body), the header strips and the scroll bars. Only visible rows and
    /// columns are read (found by the axes' prefix sums), plus, per visible row, the nearest non-empty cell left of the view when it is
    /// a text that may overflow into it. UI thread only: it reads the store.
    /// </summary>
    public static ViewportSnapshot Build(GridView view, double width, double height, int sequence)
    {
        var sheet = view.Sheet;
        int frozenRows = Math.Min(sheet.FrozenRows, view.DisplayRows), frozenCols = Math.Min(sheet.FrozenCols, view.DisplayCols);
        double hw = RowHeaderWidth(view.DisplayRows), hh = ColumnHeaderHeight, fh = view.FrozenHeight, fw = view.FrozenWidth;
        var body = BodyRect(view, width, height);
        var rows = view.RowAxis;
        var cols = view.ColAxis;

        int r0 = frozenRows, r1 = frozenRows - 1, c0 = frozenCols, c1 = frozenCols - 1;
        if (body.H > 0 && view.DisplayRows > frozenRows)
        {
            r0 = Math.Max(frozenRows, rows.IndexAt(fh + view.ScrollY));
            r1 = Math.Max(r0, rows.IndexAt(fh + view.ScrollY + body.H));
        }
        if (body.W > 0 && view.DisplayCols > frozenCols)
        {
            c0 = Math.Max(frozenCols, cols.IndexAt(fw + view.ScrollX));
            c1 = Math.Max(c0, cols.IndexAt(fw + view.ScrollX + body.W));
        }

        double bodyX(int c) => body.X + cols.Offset(c) - fw - view.ScrollX;
        double frozenX(int c) => hw + cols.Offset(c);
        double bodyY(int d) => body.Y + rows.Offset(d) - fh - view.ScrollY;
        double frozenY(int d) => hh + rows.Offset(d);

        var b = new Builder(view);
        var regions = new List<SnapshotRegion>(9);
        if (r1 >= r0 && c1 >= c0) regions.Add(b.Cells("body", body, r0, r1, c0, c1, frozenCols, bodyX, bodyY));
        if (frozenRows > 0 && c1 >= c0) regions.Add(b.Cells("frozen-rows", new RectD(body.X, hh, body.W, fh), 0, frozenRows - 1, c0, c1, frozenCols, bodyX, frozenY));
        if (frozenCols > 0 && r1 >= r0) regions.Add(b.Cells("frozen-cols", new RectD(hw, body.Y, fw, body.H), r0, r1, 0, frozenCols - 1, 0, frozenX, bodyY));
        if (frozenRows > 0 && frozenCols > 0) regions.Add(b.Cells("frozen-corner", new RectD(hw, hh, fw, fh), 0, frozenRows - 1, 0, frozenCols - 1, 0, frozenX, frozenY));

        // headers: column letters over the frozen and the scrolled columns, row numbers beside the frozen and the scrolled rows
        if (frozenCols > 0) regions.Add(Builder.ColumnHeader("header-cols-frozen", new RectD(hw, 0, fw, hh), 0, frozenCols - 1, frozenX, cols));
        if (c1 >= c0) regions.Add(Builder.ColumnHeader("header-cols", new RectD(body.X, 0, body.W, hh), c0, c1, bodyX, cols));
        if (frozenRows > 0) regions.Add(Builder.RowHeader("header-rows-frozen", new RectD(0, hh, hw, fh), 0, frozenRows - 1, frozenY, view));
        if (r1 >= r0) regions.Add(Builder.RowHeader("header-rows", new RectD(0, body.Y, hw, body.H), r0, r1, bodyY, view));
        regions.Add(new SnapshotRegion { Name = "header-corner", Clip = new RectD(0, 0, hw, hh), Background = HeaderBackground, LineColor = 0xFFC8C8C8,
            XLines = [hw], YLines = [hh], LinesLeft = 0, LinesTop = 0, LinesRight = hw, LinesBottom = hh });

        var (vTrack, vThumb, hTrack, hThumb) = ScrollBars(view, width, height);
        return new ViewportSnapshot
        {
            Sequence = sequence, Width = width, Height = height, Regions = [.. regions],
            VTrack = vTrack, VThumb = vThumb, HTrack = hTrack, HThumb = hThumb,
            FrozenX = frozenCols > 0 ? hw + fw : -1, FrozenY = frozenRows > 0 ? hh + fh : -1,
            FirstBodyRow = r0, LastBodyRow = r1, RulesMs = b.RulesTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency,
        };
    }

    /// <summary>The work of one build: reads the cells of a region, runs the colour rules over them, lays out texts and fills.</summary>
    sealed class Builder(GridView view)
    {
        readonly GridSheet _sheet = view.Sheet;
        public long RulesTicks;

        public SnapshotRegion Cells(string name, RectD clip, int r0, int r1, int c0, int c1, int domainStart, Func<int, double> xOf, Func<int, double> yOf)
        {
            var store = _sheet.Store;
            int sh = _sheet.Sheet;
            int nr = r1 - r0 + 1, nc = c1 - c0 + 1;
            var src = new int[nr];
            for (int i = 0; i < nr; i++) src[i] = view.SourceRow(r0 + i);
            var values = new Engine.Common.CellValue[nr * nc];
            for (int j = 0; j < nc; j++)
                for (int i = 0; i < nr; i++) values[i * nc + j] = store.Get(sh, src[i], c0 + j);

            // merged areas (only in the source order: Excel refuses to sort or filter across merged cells)
            List<Merge>? merges = null;
            if (view.Order is null && _sheet.Merges.Count > 0)
            {
                int srcTop = src[0], srcBottom = src[nr - 1];
                foreach (var m in _sheet.Merges)
                {
                    if (m.Row1 > srcBottom) break;
                    if (m.Row2 >= srcTop && m.Col2 >= c0 && m.Col1 <= c1) (merges ??= []).Add(m);
                }
            }
            // per grid cell: 0 plain, 1 covered by a merge (not its top-left), 2 the top-left of a merge
            byte[]? mergeState = null;
            if (merges is not null)
            {
                mergeState = new byte[nr * nc];
                foreach (var m in merges)
                    for (int i = 0; i < nr; i++)
                    {
                        if (src[i] < m.Row1 || src[i] > m.Row2) continue;
                        for (int j = Math.Max(0, m.Col1 - c0); j <= Math.Min(nc - 1, m.Col2 - c0); j++)
                            mergeState[i * nc + j] = src[i] == m.Row1 && c0 + j == m.Col1 ? (byte)2 : (byte)1;
                    }
            }
            bool Covered(int i, int j) => mergeState is not null && mergeState[i * nc + j] == 1;
            RectD CellRect(int i, int j) => new(xOf(c0 + j), yOf(r0 + i), view.ColAxis.Size(c0 + j), view.RowAxis.Size(r0 + i));
            RectD MergeRect(Merge m)
            {
                // a merge's rows are source rows; in the source order display row = source row
                double x = xOf(m.Col1), y = yOf(m.Row1);
                return new RectD(x, y, xOf(m.Col2 + 1) - x, yOf(m.Row2 + 1) - y);
            }

            var fills = new List<FillItem>();
            var texts0 = new List<TextItem>();
            var outlines = new List<RectD>();
            var ink = new uint[nr * nc];
            var hasFill = new bool[nr * nc];

            // the colour rules over the visible cells (timed apart)
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var rules = _sheet.Rules;
            if (rules.Rules.Count > 0)
            {
                for (int j = 0; j < nc; j++)
                {
                    if (!rules.HasRulesIn(c0 + j)) continue;
                    for (int i = 0; i < nr; i++)
                    {
                        if (Covered(i, j)) continue;
                        if (!rules.TryMatch(store, sh, src[i], c0 + j, values[i * nc + j], out var fill, out var color)) continue;
                        ink[i * nc + j] = color;
                        hasFill[i * nc + j] = true;
                        bool merged = mergeState is not null && mergeState[i * nc + j] == 2;
                        var rect = merged ? MergeRect(merges!.First(m => m.Row1 == src[i] && m.Col1 == c0 + j)) : CellRect(i, j);
                        fills.Add(new FillItem(rect, fill, merged ? FillLayer.Merge : FillLayer.Cell, src[i], c0 + j));
                    }
                }
            }
            RulesTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;

            // merged areas: one rectangle over the lines inside (white unless a rule coloured it), an outline, then the text below
            if (merges is not null)
                foreach (var m in merges)
                {
                    var rect = MergeRect(m);
                    outlines.Add(rect);
                    int i = Array.IndexOf(src, m.Row1), j = m.Col1 - c0;
                    bool inGrid = i >= 0 && j >= 0 && j < nc;
                    bool coloured = inGrid && hasFill[i * nc + j];
                    if (!coloured) fills.Add(new FillItem(rect, 0xFFFFFFFF, FillLayer.Merge, m.Row1, m.Col1));
                    if (!inGrid)
                    {
                        // the top-left cell is scrolled away: its text still shows in the visible part of the area
                        var mv = store.Get(sh, m.Row1, m.Col1);
                        if (!mv.IsEmpty)
                        {
                            var text = _sheet.Format.Shown(m.Row1, m.Col1, mv, out var align);
                            texts0.Add(new TextItem(rect, rect, text, align, (byte)_sheet.Format.Font(m.Row1, m.Col1), 0, mv.Kind == Engine.Common.CellKind.Number, m.Row1, m.Col1));
                        }
                    }
                }

            var texts = texts0;
            for (int i = 0; i < nr; i++)
            {
                int row = src[i];
                // a text left of the view that overflows into it
                if (c0 > domainStart && (mergeState is null || mergeState[i * nc] == 0))
                {
                    for (int k = c0 - 1; k >= domainStart; k--)
                    {
                        var lv = store.Get(sh, row, k);
                        if (lv.IsEmpty) continue;
                        if (lv.Kind == Engine.Common.CellKind.Text && !InMerge(row, k))
                        {
                            var text = _sheet.Format.Shown(row, k, lv, out var align);
                            if (align == CellAlign.Left && text.Length > 0)
                            {
                                double x = xOf(k), w = view.ColAxis.Size(k);
                                var cell = new RectD(x, yOf(r0 + i), w, view.RowAxis.Size(r0 + i));
                                int stop = NextOccupied(values, mergeState, i, nc, -1);
                                double right = stop < nc ? xOf(c0 + stop) : clip.Right;
                                uint color = 0;
                                if (rules.HasRulesIn(k) && rules.TryMatch(store, sh, row, k, lv, out var lf, out var li)) { color = li; fills.Add(new FillItem(cell, lf, FillLayer.Cell, row, k)); }
                                texts.Add(new TextItem(cell, new RectD(x, cell.Y, right - x, cell.H), text, align, (byte)_sheet.Format.Font(row, k), color, false, row, k));
                                AddOverflowMask(fills, cell, right, hasFill, i, nc, -1, stop, row, k, xOf, c0);
                            }
                        }
                        break;
                    }
                }
                for (int j = 0; j < nc; j++)
                {
                    var v = values[i * nc + j];
                    byte ms = mergeState?[i * nc + j] ?? 0;
                    if (ms == 1 || v.IsEmpty) continue;
                    var text = _sheet.Format.Shown(row, c0 + j, v, out var align);
                    if (text.Length == 0) continue;
                    bool isNumber = v.Kind == Engine.Common.CellKind.Number;
                    byte font = (byte)_sheet.Format.Font(row, c0 + j);
                    if (ms == 2)
                    {
                        var rect = MergeRect(merges!.First(m => m.Row1 == row && m.Col1 == c0 + j));
                        texts.Add(new TextItem(rect, rect, text, align, font, ink[i * nc + j], isNumber, row, c0 + j));
                        continue;
                    }
                    var cell = CellRect(i, j);
                    var clipRect = cell;
                    if (align == CellAlign.Left && !isNumber)
                    {
                        int stop = NextOccupied(values, mergeState, i, nc, j);
                        double right = stop < nc ? xOf(c0 + stop) : Math.Max(cell.Right, clip.Right);
                        if (right > cell.Right)
                        {
                            clipRect = new RectD(cell.X, cell.Y, right - cell.X, cell.H);
                            AddOverflowMask(fills, cell, right, hasFill, i, nc, j, stop, row, c0 + j, xOf, c0);
                        }
                    }
                    texts.Add(new TextItem(cell, clipRect, text, align, font, ink[i * nc + j], isNumber, row, c0 + j));
                }
            }

            // grid lines: the left edge of the first column and the right edge of each, the bottom edge of each row
            var xl = new double[nc + 1];
            xl[0] = xOf(c0);
            for (int j = 0; j < nc; j++) xl[j + 1] = xOf(c0 + j + 1);
            var yl = new double[nr];
            for (int i = 0; i < nr; i++) yl[i] = yOf(r0 + i + 1);
            return new SnapshotRegion
            {
                Name = name, Clip = clip, Fills = [.. fills], XLines = xl, YLines = yl,
                LinesLeft = xl[0], LinesRight = xl[nc], LinesTop = yOf(r0), LinesBottom = yl[nr - 1],
                MergeOutlines = [.. outlines], Texts = [.. texts],
            };
        }

        bool InMerge(int row, int col)
        {
            if (view.Order is not null) return false;
            foreach (var m in _sheet.Merges)
            {
                if (m.Row1 > row) break;
                if (m.Contains(row, col)) return true;
            }
            return false;
        }

        /// <summary>The first grid column after <paramref name="j"/> in row <paramref name="i"/> that holds a value or belongs to a merge (nc when none).</summary>
        static int NextOccupied(Engine.Common.CellValue[] values, byte[]? mergeState, int i, int nc, int j)
        {
            for (int k = j + 1; k < nc; k++)
                if (!values[i * nc + k].IsEmpty || (mergeState is not null && mergeState[i * nc + k] != 0)) return k;
            return nc;
        }

        /// <summary>Hides the vertical lines in the empty cells a text overflows into, unless a rule coloured one of them.</summary>
        static void AddOverflowMask(List<FillItem> fills, RectD cell, double right, bool[] hasFill, int i, int nc, int j, int stop, int row, int col, Func<int, double> xOf, int c0)
        {
            for (int k = j + 1; k < Math.Min(stop, nc); k++) if (hasFill[i * nc + k]) { right = Math.Min(right, xOf(c0 + k)); break; }
            if (right > cell.Right) fills.Add(new FillItem(new RectD(cell.Right, cell.Y, right - cell.Right, cell.H), 0xFFFFFFFF, FillLayer.Overflow, row, col));
        }

        public static SnapshotRegion ColumnHeader(string name, RectD clip, int c0, int c1, Func<int, double> xOf, AxisIndex cols)
        {
            var texts = new TextItem[c1 - c0 + 1];
            var xl = new double[c1 - c0 + 2];
            xl[0] = xOf(c0);
            for (int c = c0; c <= c1; c++)
            {
                var cell = new RectD(xOf(c), clip.Y, cols.Size(c), clip.H);
                texts[c - c0] = new TextItem(cell, cell, Letters(c), CellAlign.Center, 0, HeaderInk, false, -1, c);
                xl[c - c0 + 1] = cell.Right;
            }
            return new SnapshotRegion { Name = name, Clip = clip, Background = HeaderBackground, LineColor = 0xFFC8C8C8, Texts = texts,
                XLines = xl, YLines = [clip.Bottom], LinesLeft = xl[0], LinesRight = xl[^1], LinesTop = clip.Y, LinesBottom = clip.Bottom };
        }

        public static SnapshotRegion RowHeader(string name, RectD clip, int r0, int r1, Func<int, double> yOf, GridView view)
        {
            var texts = new TextItem[r1 - r0 + 1];
            var yl = new double[r1 - r0 + 1];
            for (int d = r0; d <= r1; d++)
            {
                var cell = new RectD(clip.X, yOf(d), clip.W, view.RowAxis.Size(d));
                int row = view.SourceRow(d);
                texts[d - r0] = new TextItem(cell, cell, (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), CellAlign.Center, 0, HeaderInk, false, row, -1);
                yl[d - r0] = cell.Bottom;
            }
            return new SnapshotRegion { Name = name, Clip = clip, Background = HeaderBackground, LineColor = 0xFFC8C8C8, Texts = texts,
                XLines = [clip.Right], YLines = yl, LinesLeft = clip.X, LinesRight = clip.Right, LinesTop = yOf(r0), LinesBottom = yl[^1] };
        }
    }

    static readonly string[] s_letters = [.. Enumerable.Range(0, 702).Select(LettersOf)];

    public static string Letters(int col) => col < s_letters.Length ? s_letters[col] : LettersOf(col);

    static string LettersOf(int col)
    {
        var s = "";
        for (int n = col + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }
}
