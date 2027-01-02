using System.Buffers;

namespace Raffica.Sheets.Model;

/// <summary>Why a sheet cannot have a name.</summary>
public enum SheetNameProblem
{
    None,
    Empty,

    /// <summary>More than 31 characters, of which one outside the Basic Multilingual Plane (an emoji) is two.</summary>
    TooLong,

    /// <summary>One of <c>: \ / ? * [ ]</c>.</summary>
    Character,

    /// <summary>It begins or ends with <c>'</c>.</summary>
    Apostrophe,

    /// <summary>Another sheet has it, in whatever case.</summary>
    Taken,

    /// <summary>
    /// A formula names a sheet like it that is not there, and would begin to read the sheet that gets the name, a new one or a renamed one. An edit says this, not
    /// <see cref="SheetNameRules.Check"/>.
    /// </summary>
    InFormula,
}

/// <summary>
/// The names a sheet can have, which are those Excel takes (asked on 2027-01-01, <c>Docs/sheets-excel-check.md</c>, "Managing sheets (5.3.4)"): spaces alone,
/// <c>History</c> and control characters are among them.
/// </summary>
public static class SheetNameRules
{
    private const int MaxLength = 31;

    private static readonly SearchValues<char> s_refused = SearchValues.Create(":\\/?*[]");

    /// <summary>Says what is wrong with a name.</summary>
    /// <param name="name">The name.</param>
    /// <param name="workbook">The workbook whose other sheets have names already.</param>
    /// <param name="self">The sheet that gets the name, which may change its case; null for a new one.</param>
    public static SheetNameProblem Check(string name, Workbook workbook, SheetId? self)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        return Check(name, workbook.Sheets.Where(sheet => sheet.Id != self).Select(sheet => sheet.Name));
    }

    /// <summary>The same for whoever has no workbook.</summary>
    /// <param name="name">The name.</param>
    /// <param name="others">The names of all other sheets, the hidden ones included.</param>
    public static SheetNameProblem Check(string name, IEnumerable<string> others)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(others);
        return name.Length == 0 ? SheetNameProblem.Empty
            : name.Length > MaxLength ? SheetNameProblem.TooLong
            : name.AsSpan().ContainsAny(s_refused) ? SheetNameProblem.Character
            : name[0] == '\'' || name[^1] == '\'' ? SheetNameProblem.Apostrophe
            : IsTaken(name, others) ? SheetNameProblem.Taken
            : SheetNameProblem.None;
    }

    // Excel's case decides which names it takes for the same. Formulas find a sheet by the case of .NET, which knows some letters more: two such names would be one sheet to them.
    private static bool IsTaken(string name, IEnumerable<string> others)
    {
        var folded = ExcelCase.ForSearch(name);
        return others.Any(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase) || string.Equals(ExcelCase.ForSearch(other), folded, StringComparison.Ordinal));
    }
}
