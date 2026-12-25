using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <summary>
/// What is shown of a sheet, as far as it was read when this was made. <paramref name="Sheet"/>, <paramref name="Styles"/> and <paramref name="Links"/> may be read by
/// any thread; <paramref name="Rules"/> are prepared and belong to the one thread that builds the frames.
/// </summary>
/// <param name="Styles">The looks of the workbook: the same object in every scene of a session, so the same look is the same instance.</param>
/// <param name="Links">Empty until the sheet was read to its end, as the merges and the colour rules are.</param>
internal sealed record SheetScene(GridSheet Sheet, CellStyles Styles, ConditionalRules Rules, IReadOnlyList<Hyperlink> Links);

/// <summary>What was found out about a text file, and how it was read. Of the first screen alone until <paramref name="IsComplete"/>.</summary>
/// <param name="Options">What the user chose. To read the file with another choice change this and never pass what <paramref name="Format"/> says.</param>
internal sealed record CsvDetails(
    CsvFormat Format,
    IReadOnlyList<CsvColumn> Columns,
    bool IsComplete,
    long RowsNotLoaded,
    bool FellBackToWindows1252,
    bool HasInvalidBytes,
    CsvOptions Options)
{
    public static CsvDetails Of(CsvImport import, CsvOptions options) =>
        new(import.Format, import.Columns, import.Complete, import.RowsNotLoaded, import.FellBackToWindows1252, import.HasInvalidBytes, options);
}
