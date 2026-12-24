namespace Raffica.Sheets.Model;

/// <summary>What a sheet of a workbook holds. Only a sheet of cells is read.</summary>
public enum SheetKind
{
    Cells,
    Chart,

    /// <summary>A dialog or macro sheet, or one of a kind that is not known.</summary>
    Other,
}
