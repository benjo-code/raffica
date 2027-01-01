using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>What becomes of something that belongs to a cell.</summary>
internal enum CellFate
{
    /// <summary>It is at a cell, the same or another one.</summary>
    Kept,

    /// <summary>Its cell was deleted.</summary>
    Gone,

    /// <summary>Its cell goes to another sheet or off the sheet, or another one is moved onto it: what Excel makes of it then was not asked.</summary>
    Unclear,
}

/// <summary>Where the cells of a workbook go in one shift.</summary>
internal sealed class CellStep
{
    private const string Lost = "#REF!";

    private readonly SheetId _sheet;
    private readonly SheetId _toSheet;
    private readonly CellRange _area;
    private readonly CellRange _target;
    private readonly ShiftPlaces? _places;
    private readonly Func<string, SheetId?, Workbook, string?> _rewrite;
    private readonly Workbook _workbook;

    /// <param name="recorded">The shift.</param>
    /// <param name="workbook">The workbook that is saved, for the names of its sheets.</param>
    public CellStep(RecordedShift recorded, Workbook workbook)
    {
        _workbook = workbook;
        var shift = recorded.Shift;
        (_sheet, _toSheet, _area, _rewrite) = (shift.Sheet, shift.Sheet, shift.Area, recorded.Rewrite);
        if (shift.Kind != ShiftKind.Move)
        {
            _places = new ShiftPlaces(shift);
            return;
        }

        _toSheet = shift.ToSheet == SheetId.None ? shift.Sheet : shift.ToSheet;
        _target = new CellRange(shift.To, new CellRef(shift.To.Row + _area.Rows - 1, shift.To.Col + _area.Columns - 1));
    }

    /// <summary>The sheets on which cells go to other places.</summary>
    public IEnumerable<SheetId> Sheets => _toSheet == _sheet ? [_sheet] : [_sheet, _toSheet];

    /// <summary>Follows the cell that something of a sheet belongs to.</summary>
    public CellFate Follow(SheetId sheet, ref CellRef cell)
    {
        if (_places is { } places)
        {
            return sheet != _sheet || places.TryMove(cell, out cell) ? CellFate.Kept : places.IsInsert ? CellFate.Unclear : CellFate.Gone;
        }

        if (sheet == _sheet && _area.Contains(cell))
        {
            cell = new CellRef(cell.Row - _area.First.Row + _target.First.Row, cell.Col - _area.First.Col + _target.First.Col);
            return _toSheet == _sheet ? CellFate.Kept : CellFate.Unclear;
        }

        return sheet == _toSheet && _target.Contains(cell) ? CellFate.Unclear : CellFate.Kept;
    }

    /// <summary>Follows an anchor of a sheet. False when it is not known, or not certain, where it goes.</summary>
    public bool TryFollow(SheetId sheet, ref Anchor anchor) =>
        _places is { } places
            ? sheet != _sheet || anchor.TryFollow(places)
            : _toSheet == _sheet ? sheet != _sheet || anchor.TryFollow(_area, _target)
            : !(sheet == _sheet && anchor.Cells.Overlaps(_area)) && !(sheet == _toSheet && anchor.Cells.Overlaps(_target));

    /// <summary>
    /// A formula of a chart or a shape afterwards, null when it cannot be followed. That is also so for one whose cells are all gone, unless it may lose them.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="home">The sheet that a reference without one means, null when that is not known.</param>
    /// <param name="mayBeLost">Whether it may read nothing but a lost reference afterwards.</param>
    public string? Follow(string formula, SheetId? home, bool mayBeLost = false)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return formula;
        }

        return _rewrite(formula, home, _workbook) is { } now && (ReferenceEquals(now, formula) || Count(now) <= Count(formula) || (mayBeLost && IsLost(now))) ? now : null;

        static bool IsLost(string text) => text.EndsWith('!' + Lost, StringComparison.Ordinal) && Count(text) == 1 && !text.Contains(',');

        static int Count(string text) => text.AsSpan().Count(Lost);
    }
}
