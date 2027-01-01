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

/// <summary>Where the cells of a workbook go in one change of it. They stay where they are when a sheet gets another name or is removed, and formulas are all that follows.</summary>
internal sealed class CellStep
{
    private const string Lost = "#REF!";

    private readonly SheetId _sheet;
    private readonly SheetId _toSheet;
    private readonly CellRange _area;
    private readonly CellRange _target;
    private readonly ShiftPlaces? _places;
    private readonly Func<string, SheetId?, string?>? _rewrite;
    private readonly RecordedRemoval? _removal;

    /// <param name="change">The change.</param>
    public CellStep(RecordedChange change)
    {
        if (change is not RecordedShift { Shift: var shift } recorded)
        {
            _removal = change as RecordedRemoval;
            _rewrite = change is RecordedRename rename ? (formula, _) => rename.Rewrite(formula) : null;
            return;
        }

        IsShift = true;
        (_sheet, _toSheet, _area, _rewrite) = (shift.Sheet, shift.Sheet, shift.Area, recorded.Rewrite);
        if (shift.Kind != ShiftKind.Move)
        {
            _places = new ShiftPlaces(shift);
            return;
        }

        _toSheet = shift.ToSheet == SheetId.None ? shift.Sheet : shift.ToSheet;
        _target = new CellRange(shift.To, new CellRef(shift.To.Row + _area.Rows - 1, shift.To.Col + _area.Columns - 1));
    }

    /// <summary>Whether a sheet was removed.</summary>
    public bool IsRemoval => _removal is not null;

    /// <summary>Whether cells go to other places. What else there is of a sheet follows nothing but that.</summary>
    private bool IsShift { get; }

    /// <summary>The sheets on which cells go to other places.</summary>
    public IEnumerable<SheetId> Sheets => !IsShift ? [] : _toSheet == _sheet ? [_sheet] : [_sheet, _toSheet];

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
    /// A formula of a chart or a shape afterwards, null when it cannot be followed. That is also so for one whose cells are all gone, or some of them with their sheet, unless
    /// it may lose them.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="home">The sheet that a reference without one means, null when that is not known.</param>
    /// <param name="mayBeLost">Whether it may read nothing but a lost reference afterwards.</param>
    /// <param name="isLost">Whether a removed sheet took something of what it reads, and when it is the same as before, whether a name that it reads has lost it.</param>
    public string? Follow(string formula, SheetId? home, bool mayBeLost, out bool isLost)
    {
        isLost = false;
        if (string.IsNullOrWhiteSpace(formula))
        {
            return formula;
        }

        if (_removal is not null)
        {
            if (_removal.Rewrite(formula, home) is not { } after || (after.Text != formula && !mayBeLost))
            {
                return null;
            }

            isLost = after.IsLost;
            return after.Text;
        }

        return _rewrite!(formula, home) is { } now && (ReferenceEquals(now, formula) || Count(now) <= Count(formula) || (mayBeLost && IsOnlyLost(now))) ? now : null;

        static bool IsOnlyLost(string text) => text.EndsWith('!' + Lost, StringComparison.Ordinal) && Count(text) == 1 && !text.Contains(',');

        static int Count(string text) => text.AsSpan().Count(Lost);
    }
}
