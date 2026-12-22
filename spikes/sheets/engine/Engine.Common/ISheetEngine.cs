namespace Engine.Common;

/// <summary>The one interface both candidates sit behind, so they differ only in the engine.</summary>
public interface ISheetEngine : IDisposable
{
    string Name { get; }
    void Load(WorkbookInput workbook);
    void RecalculateAll();
    void SetValue(CellRef cell, CellValue value);
    /// <summary>Only what the edits since the last recalculation made dirty (and the volatile cells).</summary>
    void Recalculate();
    CellValue Get(CellRef cell);
    void ReadRange(int sheet, int row, int col, int rows, int cols, Span<CellValue> into);
    /// <summary>False: the cell's formula uses a function or feature the candidate lacks.</summary>
    bool Computes(CellRef cell);
}
