using Raffica.Sheets.Bars;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

// What a frame shows besides the scene: the entries that no scene has yet, nothing in the cell whose box is open, and #NAME? for a function that Sheets lacks.
internal sealed partial class GridView
{
    private const string UnknownName = "#NAME?";

    // More of a text than fits into its cell need not be shaped.
    private const float WideEnough = 16;
    private const int LongEnough = 1_000;

    private PendingEntries? _pending;
    private SheetId _pendingSheet;

    // The frame without them. It is built once however many entries come and go.
    private GridFrame? _plain;
    private bool _arePendingStale;

    // Whether a formula has a function that Sheets lacks, by its text in the file. The same ones are asked for with each frame.
    private readonly Dictionary<string, bool> _unknown = [];

    // What the cells of a scene show in the place of their values.
    private (SheetScene Scene, Dictionary<CellRef, string> Texts)? _besides;

    /// <summary>How often a frame got its entries, for tests.</summary>
    internal int Overlays { get; private set; }

    /// <summary>Shows these entries over the cells of a sheet, those of other sheets not.</summary>
    /// <param name="sheet">The place of the sheet that is shown.</param>
    public void ShowPending(PendingEntries pending, SheetId sheet)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (!ReferenceEquals(_pending, pending))
        {
            _pending = pending;
            pending.Changed += PendingChanged;
        }

        _pendingSheet = sheet;
        PendingChanged();
    }

    private void PendingChanged()
    {
        _arePendingStale = true;
        InvalidateVisual();
    }

    /// <summary>What a cell shows in the place of its value, null for the value.</summary>
    private string? InsteadOf(CellRef cell) =>
        Scene is { } scene && scene.Sheet.Cells.KindOf(cell.Row, cell.Col) == CellKind.Empty && HasUnknownFunction(scene, cell) ? UnknownName : null;

    private bool HasUnknownFunction(SheetScene scene, CellRef cell)
    {
        if (scene.Formulas.TextAt(scene.Sheet.Cells.Formula(cell.Row, cell.Col), cell) is not { } text)
        {
            return false;
        }

        if (!_unknown.TryGetValue(text, out var isUnknown))
        {
            if (_unknown.Count >= 10_000)
            {
                _unknown.Clear();
            }

            isUnknown = _unknown[text] = FormulaText.Read("=" + FormulaText.Shown(text)).UnknownFunction is not null;
        }

        return isUnknown;
    }

    private GridFrame WithPending(GridFrame plain)
    {
        _arePendingStale = false;
        var scene = Scene!;
        var others = TextsBesides(scene);
        if (others.Count == 0 && _pending is not { IsEmpty: false } && !_isEntryHere)
        {
            return plain;
        }

        Overlays++;
        var (columns, rows) = (Headers(plain, RegionKind.ColumnHeaders), Headers(plain, RegionKind.RowHeaders));
        var pending = _pending is null ? [] : _pending.Entries.Where(entry => entry.Sheet == _pendingSheet).Reverse().ToList();
        return plain with { Regions = [.. plain.Regions.Select(With)] };

        GridRegion With(GridRegion region)
        {
            if (region.Kind is not (RegionKind.Body or RegionKind.FrozenRows or RegionKind.FrozenColumns or RegionKind.Corner))
            {
                return region;
            }

            var frozen = scene.Sheet.FrozenTo;
            var (hasFrozenRows, hasFrozenColumns) = (region.Kind is RegionKind.FrozenRows or RegionKind.Corner, region.Kind is RegionKind.FrozenColumns or RegionKind.Corner);
            var changed = new Dictionary<CellRef, CellBox>();
            Dictionary<CellRef, CellBox>? before = null;
            foreach (var row in rows.Where(box => box.Cell.Row < frozen.Row == hasFrozenRows))
            {
                foreach (var column in columns.Where(box => box.Cell.Col < frozen.Col == hasFrozenColumns))
                {
                    var cell = new CellRef(row.Cell.Row, column.Cell.Col);
                    if ((EntryIn(cell) ?? others.GetValueOrDefault(cell)) is { } text)
                    {
                        before ??= region.Cells.ToDictionary(box => box.Cell);
                        Add(cell, text, new SKRect(column.Bounds.Left, row.Bounds.Top, column.Bounds.Right, row.Bounds.Bottom));
                    }
                }
            }

            return changed.Count == 0 ? region : region with { Cells = [.. region.Cells.Where(box => !changed.ContainsKey(box.Cell)).Select(Beside), .. changed.Values] };

            void Add(CellRef cell, string text, SKRect bounds)
            {
                var merge = scene.Sheet.MergeAt(cell);
                if (merge is { } covered && covered.First != cell)
                {
                    return;
                }

                before!.TryGetValue(cell, out var old);
                changed[cell] = BoxOf(scene, cell, text, old?.Bounds ?? bounds, merge ?? new CellRange(cell, cell)) with { Mark = EntryIn(cell) is null ? BoxMark.Wrong : BoxMark.None };
            }

            // A long text ends where a cell with a new one begins, as it will when that is there.
            CellBox Beside(CellBox box)
            {
                var clip = box.TextClip;
                foreach (var other in changed.Values)
                {
                    if (other.Text.Length == 0 || !clip.IntersectsWith(other.Bounds) || box.Bounds.IntersectsWith(other.Bounds))
                    {
                        continue;
                    }

                    if (other.Bounds.Left >= box.Bounds.Right)
                    {
                        clip.Right = Math.Min(clip.Right, other.Bounds.Left);
                    }
                    else if (other.Bounds.Right <= box.Bounds.Left)
                    {
                        clip.Left = Math.Max(clip.Left, other.Bounds.Right);
                    }
                }

                return clip == box.TextClip ? box : box with { TextClip = clip };
            }
        }

        // An entry is no value yet that could be a wrong one.
        string? EntryIn(CellRef cell) =>
            _isEntryHere && _entry!.Edit.Cell == cell ? string.Empty
            : pending.Find(entry => entry.Ranges.Any(range => range.Contains(cell)))?.Text;
    }

    private Dictionary<CellRef, string> TextsBesides(SheetScene scene)
    {
        if (_besides is { } known && ReferenceEquals(known.Scene, scene))
        {
            return known.Texts;
        }

        var texts = new Dictionary<CellRef, string>();
        foreach (var (cell, mark) in scene.Facts.Marks)
        {
            if (mark == CellMark.Stale && InsteadOf(cell) is { } text)
            {
                texts[cell] = text;
            }
        }

        _besides = (scene, texts);
        return texts;
    }

    private static List<CellBox> Headers(GridFrame frame, RegionKind kind) => [.. frame.Regions.Where(region => region.Kind == kind).SelectMany(region => region.Cells)];

    /// <summary>A cell with a typed text in the look that the cell has.</summary>
    private CellBox BoxOf(SheetScene scene, CellRef cell, string typed, SKRect bounds, CellRange merge)
    {
        var look = scene.Styles.Look(scene.Sheet.StyleAt(cell));
        var box = new CellBox(cell, merge, bounds, bounds, string.Empty, null, look, default, null, IsLoading: false);
        if (typed.Length == 0)
        {
            return box;
        }

        var kind = typed == UnknownName ? CellKind.Error : EntryParser.Parse(typed, scene.Styles.Culture, look.Format, scene.Sheet.Date1904).Value.Kind;
        var text = CellContent.Cut(CellContent.OneLine(typed[0] == '\'' ? typed[1..] : typed), LongEnough);
        var zoom = _zoom / 100f;
        var shaped = _shaper.Shape(text, look.Font, (float)(look.Font.SizePt * 96 / 72 * zoom), bounds.Width + WideEnough);
        var room = (Left: bounds.Left + (2 * zoom), Right: bounds.Right - ((ValueFitter.Padding - 2) * zoom) - shaped.Width, Center: bounds.MidX - (shaped.Width / 2));
        var x = look.Horizontal switch
        {
            HAlign.Right => room.Right,
            HAlign.Center or HAlign.CenterAcross => room.Center,
            HAlign.General when kind == CellKind.Number => room.Right,
            HAlign.General when kind is CellKind.Bool or CellKind.Error => room.Center,
            _ => room.Left,
        };
        var y = look.Vertical switch
        {
            VAlign.Top => bounds.Top + shaped.Ascent,
            VAlign.Center => bounds.MidY + ((shaped.Ascent - shaped.Descent) / 2),
            _ => bounds.Bottom - zoom - shaped.Descent,
        };
        return box with { Text = text, Shaped = shaped, TextOrigin = new SKPoint(x, y) };
    }
}
