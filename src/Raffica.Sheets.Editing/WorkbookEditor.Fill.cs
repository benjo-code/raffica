using System.Globalization;
using Raffica.Sheets.Editing.Fill;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

public sealed partial class WorkbookEditor
{
    /// <summary>
    /// Copies cells. A target that is a multiple of them in both directions is filled with copies, and one row or column of it stands for as many as the cells have;
    /// otherwise its first cell says where the only one goes. References of formulas that are not fixed shift with them. The values are read before the first one is
    /// written, so source and target may overlap. A target under merged cells stands for all of them. When these are all there is, and one cell or a merged range of another
    /// size is copied, they stay as they are and get its value only.
    /// </summary>
    /// <param name="sheet">The place of the sheet with the cells.</param>
    /// <param name="source">The cells.</param>
    /// <param name="toSheet">The place of the sheet they go to.</param>
    /// <param name="target">Where they go.</param>
    /// <param name="what">What of them.</param>
    public EditOutcome Copy(SheetId sheet, CellRange source, SheetId toSheet, CellRange target, PasteWhat what)
    {
        if (!Enum.IsDefined(what))
        {
            throw new ArgumentOutOfRangeException(nameof(what));
        }

        var (from, to) = (SheetAt(sheet, source), SheetAt(toSheet, target));
        target = WholeTarget(to, target);
        if (TakesValueOnly(source, from.Merges, to, target, what))
        {
            return from == to && target.Contains(source.First) ? EditOutcome.Refused(EditRefusal.Nothing)
                : MakeCopy(CopySource.Of(workbook, calculator, from, to), to, ValueTiling(source, target), target, PasteWhat.Values);
        }

        return TilingOf(source, target, what) is not { } tiling ? EditOutcome.Refused(EditRefusal.TooLarge)
            : from == to && tiling.Target == source && what is not (PasteWhat.Values or PasteWhat.Transposed) ? EditOutcome.Refused(EditRefusal.Nothing)
            : MakeCopy(CopySource.Of(workbook, calculator, from, to), to, tiling, tiling.Target, what);
    }

    /// <summary>A target that lies in a merged range stands for all of it, as when a user chooses it.</summary>
    private static CellRange WholeTarget(Worksheet to, CellRange target) => to.Merges.Where(merge => merge.Contains(target)).Append(target).First();

    /// <summary>Whether cells that are pasted with everything leave a merged range as it is and give it their value only: those that Excel does not find of the same shape.</summary>
    private static bool TakesValueOnly(CellRange source, IEnumerable<CellRange> merges, Worksheet to, CellRange target, PasteWhat what)
    {
        var (rows, columns) = what == PasteWhat.Transposed ? (source.Columns, source.Rows) : (source.Rows, source.Columns);
        return what is PasteWhat.All or PasteWhat.Transposed && to.Merges.Contains(target)
            && (source.First == source.Last || ((rows, columns) != (target.Rows, target.Columns) && merges.Contains(source)));
    }

    private static Tiling ValueTiling(CellRange source, CellRange target) => new(new CellRange(source.First, source.First), new CellRange(target.First, target.First));

    /// <summary>Where copied cells go, once or several times, when a user has chosen <paramref name="target"/> for them; null when they would leave the sheet.</summary>
    private static Tiling? TilingOf(CellRange source, CellRange target, PasteWhat what)
    {
        var isTransposed = what == PasteWhat.Transposed;
        var (rows, columns) = isTransposed ? (source.Columns, source.Rows) : (source.Rows, source.Columns);
        var isFilled = (target.Rows == 1 || target.Rows % rows == 0) && (target.Columns == 1 || target.Columns % columns == 0);
        var (height, width) = isFilled ? (Math.Max(target.Rows, rows), Math.Max(target.Columns, columns)) : (rows, columns);
        return height > CellRef.MaxRows - target.First.Row || width > CellRef.MaxColumns - target.First.Col ? null
            : new Tiling(source, target with { Last = new CellRef(target.First.Row + height - 1, target.First.Col + width - 1) }, isTransposed);
    }

    /// <summary>
    /// Copies the first row of a range into the rows below it, or the row above into a range of one row. Series do not go on.
    /// </summary>
    public EditOutcome FillDown(SheetId sheet, CellRange range)
    {
        var worksheet = SheetAt(sheet, range);
        var row = range.Rows == 1 ? range.First.Row - 1 : range.First.Row;
        return row < 0 ? EditOutcome.Refused(EditRefusal.Nothing)
            : MakeCopy(CopySource.Of(workbook, calculator, worksheet, worksheet), worksheet, new Tiling(new CellRange(range.First with { Row = row }, range.Last with { Row = row }), range with { First = range.First with { Row = row + 1 } }), range, PasteWhat.All, isFill: true);
    }

    /// <summary>Copies the first column of a range into the ones on its right, or the column on the left into a range of one column. Series do not go on.</summary>
    public EditOutcome FillRight(SheetId sheet, CellRange range)
    {
        var worksheet = SheetAt(sheet, range);
        var col = range.Columns == 1 ? range.First.Col - 1 : range.First.Col;
        return col < 0 ? EditOutcome.Refused(EditRefusal.Nothing)
            : MakeCopy(CopySource.Of(workbook, calculator, worksheet, worksheet), worksheet, new Tiling(new CellRange(range.First with { Col = col }, range.Last with { Col = col }), range with { First = range.First with { Col = col + 1 } }), range, PasteWhat.All, isFill: true);
    }

    /// <summary>
    /// Does what the fill handle does: goes on with the series that cells begin (numbers, dates, times, names of days and months, texts with a number) and repeats
    /// everything else, formats and rules too.
    /// </summary>
    /// <param name="sheet">The place of the sheet.</param>
    /// <param name="source">The cells that are there.</param>
    /// <param name="target">These and the ones to be filled, on one side of them.</param>
    /// <param name="culture">The language of the user: how the formats of dates are read, and which of two languages a name is taken for.</param>
    public EditOutcome Fill(SheetId sheet, CellRange source, CellRange target, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var worksheet = SheetAt(sheet, target);
        var ((top, left), (bottom, right)) = target;
        var sides = 0;
        var filled = target;
        foreach (var (isThere, range) in ((bool, CellRange)[])[
            (top < source.First.Row, target with { Last = target.Last with { Row = source.First.Row - 1 } }), (bottom > source.Last.Row, target with { First = target.First with { Row = source.Last.Row + 1 } }),
            (left < source.First.Col, target with { Last = target.Last with { Col = source.First.Col - 1 } }), (right > source.Last.Col, target with { First = target.First with { Col = source.Last.Col + 1 } })])
        {
            (sides, filled) = isThere ? (sides + 1, range) : (sides, filled);
        }

        return !target.Contains(source) || source.First.Row > source.Last.Row || source.First.Col > source.Last.Col || sides > 1
            ? throw new ArgumentOutOfRangeException(nameof(target), "Cells are filled on one side of those that are there.")
            : sides == 0 ? EditOutcome.Refused(EditRefusal.Nothing)
            : MakeCopy(CopySource.Of(workbook, calculator, worksheet, worksheet), worksheet, new Tiling(source, filled, origin: source.First), target, PasteWhat.All, isFill: true, new SeriesOrder(target.Columns == source.Columns, culture));
    }

    private EditOutcome MakeCopy(CopySource source, Worksheet to, Tiling tiling, CellRange changed, PasteWhat what, bool isFill = false, SeriesOrder? series = null)
    {
        var plan = new CopyPlan(workbook, source, to, tiling, what, isFill, series);
        var refusal = plan.Make(cells => HasRoom(to, tiling.Target, cells, Math.Min(cells, BlocksOf(tiling.Target))));
        return refusal.IsRefused ? EditOutcome.Refused(refusal) : Edit([(to.Id, changed)], [to.Id], plan.Apply);
    }
}
