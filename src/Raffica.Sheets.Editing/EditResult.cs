using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>What the history of a <see cref="WorkbookEditor"/> may hold.</summary>
/// <param name="MaxSteps">The most steps that can be undone; the oldest go first.</param>
/// <param name="MaxBytes">About the most memory that all steps together take.</param>
/// <param name="AllowUnrecorded">Whether an edit that is too large for the history is made all the same. The history is empty afterwards.</param>
public sealed record EditOptions(int MaxSteps = 1000, long MaxBytes = 16L << 20, bool AllowUnrecorded = false);

/// <summary>What became of an edit. <paramref name="Changed"/> are the ranges the user edited, none for a refusal; the results of formulas elsewhere may follow from them.</summary>
public readonly record struct EditOutcome(EditRefusal Refusal, IReadOnlyList<(int Sheet, CellRange Range)> Changed)
{
    /// <summary>Whether the edit was made.</summary>
    public bool IsDone => Refusal == EditRefusal.None;

    /// <summary>Whether what was typed looks like something else than a text and was kept as one, because it would have been shown otherwise: the user is told so.</summary>
    public bool KeptAsText { get; init; }

    internal static EditOutcome Refused(EditRefusal refusal) => new(refusal, []);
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
