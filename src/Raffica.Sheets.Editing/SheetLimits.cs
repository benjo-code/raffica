namespace Raffica.Sheets.Editing;

/// <summary>What a workbook may hold after an edit: the limits of the XLSX reader, or a file that was saved could not be opened again. A test compares them.</summary>
internal static class SheetLimits
{
    /// <summary>The most cells of a workbook. A row with something of its own counts as one.</summary>
    public const long MaxCells = 50_000_000;

    /// <summary>The most blocks of 1,024 rows of one column that have a cell.</summary>
    public const int MaxCellBlocks = 250_000;

    /// <summary>The most characters of a text in a cell.</summary>
    public const int MaxText = 32_767;

    /// <summary>The most formats of cells.</summary>
    public const int MaxCellFormats = 65_490;

    /// <summary>The most sheets. Each is an entry of the file, which has others too: drawings, notes, tables. The reader takes 10,000 entries.</summary>
    public const int MaxSheets = 5_000;
}
