namespace Raffica.Sheets.Editing;

/// <summary>What of copied cells is pasted.</summary>
public enum PasteWhat
{
    /// <summary>Everything: contents, formats, merged cells, colour rules, validations and links. Relative references shift with their formulas.</summary>
    All,

    /// <summary>What the cells show, without formulas. The formats of the target stay.</summary>
    Values,

    /// <summary>Contents without formats.</summary>
    Formulas,

    /// <summary>Formats, merged cells and colour rules, without contents.</summary>
    Formats,

    /// <summary>Everything, with the rows as columns. Of the formulas too: what stood above a cell is on its left then.</summary>
    Transposed,
}
