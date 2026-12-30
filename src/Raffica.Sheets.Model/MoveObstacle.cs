namespace Raffica.Sheets.Model;

/// <summary>
/// What stands in the way when cells cannot go to another place, or cannot be cut: something that has places, or reads cells, and cannot follow them. It says which kind of
/// thing it is, never which one.
/// </summary>
public enum MoveObstacle
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>A pivot table that stands on the sheet or takes its data from there, or a rule of one.</summary>
    PivotTable,

    /// <summary>What Excel keeps in the extensions of a sheet since 2010: newer colour rules and validations, data bars, sparklines.</summary>
    NewerRules,

    /// <summary>Controls, embedded objects and add-ins that are bound to cells.</summary>
    Controls,

    /// <summary>A picture, a shape, or the frame of a chart, that would lose its place.</summary>
    Picture,

    /// <summary>A chart that could not say any more what it shows.</summary>
    Chart,

    /// <summary>Notes or comments.</summary>
    Notes,

    /// <summary>A formula in a cell that would mean something else, or that Sheets cannot write anew.</summary>
    Formula,

    /// <summary>A defined name.</summary>
    Name,

    /// <summary>A colour rule, or a rule for what may be entered.</summary>
    Rule,

    /// <summary>A table, or the filter or sort order of a sheet.</summary>
    Table,

    /// <summary>Something else: what Sheets does not know, or cannot read.</summary>
    Other,
}
