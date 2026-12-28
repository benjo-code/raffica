namespace Raffica.Sheets.Editing;

/// <summary>What of copied cells is pasted.</summary>
public enum PasteWhat
{
    /// <summary>
    /// Contents, formats, merged cells, colour rules, validations and links. Relative references shift with their formulas. Notes and comments of the cells are not copied,
    /// and nothing says so: Sheets keeps them in the file and does not know them.
    /// </summary>
    All,

    /// <summary>What the cells show, without formulas. The formats of the target stay.</summary>
    Values,

    /// <summary>Contents without formats.</summary>
    Formulas,

    /// <summary>Formats, merged cells and colour rules, without contents.</summary>
    Formats,

    /// <summary>The same as <see cref="All"/>, with the rows as columns. Of the formulas too: what stood above a cell is on its left then.</summary>
    Transposed,
}
