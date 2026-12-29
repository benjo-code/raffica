using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Clipboard;

/// <summary>What a fragment says about the cells and the workbook it was made of, so that a paste that needs it can be refused.</summary>
[Flags]
internal enum FragmentFlags
{
    None = 0,

    /// <summary>The days of the workbook count from 1904.</summary>
    Date1904 = 1,

    /// <summary>The sheet has formulas without a text.</summary>
    LostFormulas = 1 << 1,

    /// <summary>A filter hides some of the rows.</summary>
    HiddenByFilter = 1 << 2,

    /// <summary>A whole table is among the cells.</summary>
    Table = 1 << 3,

    /// <summary>A rule or data bar that is only kept applies to some.</summary>
    KeptRules = 1 << 4,

    /// <summary>Some have a sparkline, or a validation, that is only kept.</summary>
    KeptParts = 1 << 5,

    /// <summary>Some have a value that Sheets has no form for.</summary>
    OtherValues = 1 << 6,

    DataTable = 1 << 7,

    /// <summary>The result of a formula is not calculated.</summary>
    UnknownResults = 1 << 8,

    /// <summary>The workbook has colours of its own for the numbers of the palette.</summary>
    OwnPalette = 1 << 9,

    /// <summary>A formula calls a defined name.</summary>
    CallsNames = 1 << 10,

    /// <summary>Some have colour rules, which are not in the fragment.</summary>
    ColorRules = 1 << 11,

    /// <summary>Some have links, which are not in it.</summary>
    Links = 1 << 12,

    /// <summary>Some are in a range that is protected in a way of its own, which is not in it.</summary>
    ProtectedRanges = 1 << 13,

    All = (1 << 14) - 1,
}

/// <summary>A cell of a fragment.</summary>
/// <param name="At">Its place in the sheet it comes from.</param>
/// <param name="Value">The value, or the result of its formula.</param>
/// <param name="Style">Its style, a place in the list of the fragment.</param>
/// <param name="Formula">Its own formula.</param>
/// <param name="Shared">The place of its formula among those that several cells have, -1 for none.</param>
/// <param name="TextId">The entry of a formatted text in the pool of its workbook, -1 for another one.</param>
internal readonly record struct FragmentCell(CellRef At, CellValue Value, int Style, string? Formula, int Shared, int TextId);

/// <summary>A formula as it is in the cell <paramref name="At"/>.</summary>
internal readonly record struct SharedText(CellRef At, string Text);

/// <summary>An array formula. One that spills has <paramref name="Metadata"/>, a number in its workbook.</summary>
internal readonly record struct FragmentArray(CellRange Range, string Text, string? Metadata);
