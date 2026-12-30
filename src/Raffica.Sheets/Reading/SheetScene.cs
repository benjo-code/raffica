using Raffica.Sheets.Csv;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <summary>
/// What is shown of a sheet, as far as it was read when this was made. Any thread may read it but for <paramref name="Rules"/>, which belong to the one thread that
/// builds the frames. After an edit these can still go by the values before it: they are prepared behind the scene, and another scene follows then.
/// </summary>
/// <param name="Styles">The looks of the workbook: the same object in every scene of a session, so the same look is the same instance.</param>
/// <param name="Links">Empty until the sheet was read to its end, as the merges and the colour rules are.</param>
/// <param name="Formulas">The texts of the formulas, by the numbers that the cells have for them (<see cref="CellSnapshot.Formula"/>).</param>
/// <param name="Facts">What is known of the cells in view (<see cref="WorkbookSession.ShowView"/>).</param>
/// <param name="State">The number of the workbook when this was made, see <see cref="EditStatus.State"/>. An edit that does not touch the sheet leaves the scene as it is.</param>
internal sealed record SheetScene(
    GridSheet Sheet, CellStyles Styles, ConditionalRules Rules, IReadOnlyList<Hyperlink> Links, FormulaSnapshot Formulas, ViewFacts Facts, long State)
{
    /// <summary>The colour rules that are not applied, at least not everywhere. One that waits for the engine is not among them.</summary>
    public int SkippedRules => Rules.SkippedWith(Facts.Answers);
}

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
