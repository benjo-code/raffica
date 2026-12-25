namespace Raffica.Sheets.Commands;

/// <summary>When a command may run, and why not. Asked for each shown button, so it reads no workbook.</summary>
/// <param name="hasWorkbook">Whether a workbook is open.</param>
/// <param name="isWired">Whether the window has an action for the command.</param>
internal sealed class SheetsCommandRules(Func<bool> hasWorkbook, Func<string, bool> isWired)
{
    public bool Allows(string id) => isWired(id) && (ActsOnTheWindow(id) || hasWorkbook());

    /// <summary>Why the command is off, or null while it may run.</summary>
    public string? ReasonFor(string id) => Allows(id) ? null : SheetsStrings.ReasonNoWorkbook;

    /// <summary>
    /// The commands that act on the window and not on the workbook in it: they run without one, and they keep Start on screen. Every other command leaves Start first.
    /// </summary>
    public static bool ActsOnTheWindow(string id) => id is SheetsCommandIds.Open or SheetsCommandIds.Settings or SheetsCommandIds.About;
}
