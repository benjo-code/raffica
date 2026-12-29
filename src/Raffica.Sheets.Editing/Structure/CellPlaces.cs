using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>Where the cells of a sheet with formulas go.</summary>
internal interface ICellPlaces
{
    /// <summary>The cells whose formulas this is about. Others are the matter of another plan.</summary>
    CellRange Cells { get; }

    /// <summary>Whether the calculator knows by itself that a cell may be another one.</summary>
    bool IsKnown(CellRef at);

    /// <summary>Whether a cell goes with others that a move takes along, so that its references are those of a moved formula.</summary>
    bool IsCarried(CellRef at);

    /// <summary>Where a cell goes; false when it is gone from here.</summary>
    bool TryMove(CellRef at, out CellRef to);

    /// <summary>The places that the cells of a range go to, one for each piece that stays together.</summary>
    void Move(CellRange range, List<CellRange> pieces);

    /// <summary>Whether the results of a spilled formula can be cut, as they are made again.</summary>
    bool CanCut(CellRange spill);
}

/// <summary>The places after cells were inserted or deleted.</summary>
internal sealed class ShiftedCells(ShiftPlaces places) : ICellPlaces
{
    public CellRange Cells => MovePlaces.WholeSheet;

    public bool IsKnown(CellRef at) => places.Region.Contains(at);

    public bool IsCarried(CellRef at) => false;

    public bool TryMove(CellRef at, out CellRef to) => places.TryMove(at, out to);

    public void Move(CellRange range, List<CellRange> pieces) => places.Move(range, pieces);

    public bool CanCut(CellRange spill) => true;
}
