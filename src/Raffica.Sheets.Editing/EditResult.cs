using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>What the history of a <see cref="WorkbookEditor"/> may hold.</summary>
/// <param name="MaxSteps">The most steps that can be undone; the oldest go first.</param>
/// <param name="MaxBytes">About the most memory that all steps together take.</param>
/// <param name="AllowUnrecorded">Whether an edit that is too large for the history is made all the same. The history is empty afterwards.</param>
public sealed record EditOptions(int MaxSteps = 1000, long MaxBytes = 16L << 20, bool AllowUnrecorded = false);

/// <summary>What became of an edit. <paramref name="Changed"/> are the ranges the user edited, none for a refusal or a change of the sheets themselves; the results of formulas elsewhere may follow from them.</summary>
public readonly record struct EditOutcome(EditRefusal Refusal, IReadOnlyList<(SheetId Sheet, CellRange Range)> Changed)
{
    /// <summary>Whether the edit was made.</summary>
    public bool IsDone => Refusal == EditRefusal.None;

    /// <summary>Whether what was typed looks like something else than a text and was kept as one, because it would have been shown otherwise: the user is told so.</summary>
    public bool KeptAsText { get; init; }

    /// <summary>
    /// What pasted cells had besides and have not here, because a <see cref="Clipboard.CellFragment"/> does not hold it: the user is told so. It is said too when there was
    /// nothing else to paste (<see cref="EditRefusal.Nothing"/>). Notes and comments are not among it, as with <see cref="PasteWhat.All"/>.
    /// </summary>
    public LeftOut LeftOut { get; init; }

    /// <summary>
    /// What stands in the way when the refusal is <see cref="EditRefusal.CannotMove"/> or <see cref="EditRefusal.CannotChangeSheet"/>, and <see cref="MoveObstacle.None"/>
    /// with every other one. When there are several things, it is the first that was found.
    /// </summary>
    public MoveObstacle Obstacle { get; init; }

    /// <summary>What is wrong with the name of a sheet when the refusal is <see cref="EditRefusal.SheetName"/>, and <see cref="SheetNameProblem.None"/> with every other one.</summary>
    public SheetNameProblem NameProblem { get; init; }

    /// <summary>
    /// The sheet to show after a sheet was added, renamed, deleted or moved: the active one, and after an undo or redo the sheet that it was about, as long as it is there
    /// and visible (<see cref="Workbook.SheetToShow"/> otherwise). It can be one without cells. Null after an edit of cells.
    /// </summary>
    public SheetId? Sheet { get; init; }

    /// <summary>The sheet that was added, renamed, deleted or moved, by this or by what was taken back or made again. It can be gone. Null after an edit of cells.</summary>
    public SheetId? EditedSheet { get; init; }

    internal static EditOutcome Refused(Reason reason) => new(reason.Refusal, []) { Obstacle = reason.Obstacle, NameProblem = reason.NameProblem };
}

/// <summary>What <see cref="WorkbookEditor.Copy"/> takes along and a paste of a <see cref="Clipboard.CellFragment"/> cannot.</summary>
[Flags]
public enum LeftOut
{
    None = 0,

    /// <summary>Colour rules.</summary>
    ColorRules = 1,

    /// <summary>Links.</summary>
    Links = 1 << 1,

    /// <summary>Ranges of a protected sheet that some people may change.</summary>
    ProtectedRanges = 1 << 2,

    /// <summary>The formats inside of a text, in another workbook.</summary>
    TextFormats = 1 << 3,
}

/// <summary>What <see cref="WorkbookEditor.Clear"/> takes away.</summary>
public enum ClearWhat
{
    /// <summary>Values, formulas and links. Formats, merged cells, colour rules and what may be entered stay.</summary>
    Contents,

    /// <summary>Formats, merged cells and colour rules.</summary>
    Formats,

    /// <summary>Both, and what may be entered.</summary>
    All,
}
