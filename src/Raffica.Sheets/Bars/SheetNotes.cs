using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Bars;

/// <summary>What is not shown as the file has it. Each kind is said once for a sheet, whatever its count becomes.</summary>
internal enum SheetNoteKind
{
    RulesSkipped,
    RightToLeft,
    NotDrawn,
    RowsMissing,
}

internal sealed record SheetNote(SheetNoteKind Kind, string Text);

/// <summary>What is to be said about a sheet that is shown.</summary>
internal static class SheetNotes
{
    /// <param name="scene">What is shown of the sheet.</param>
    /// <param name="isDrawnInPart">Whether a frame of the sheet could not be painted.</param>
    /// <param name="isLost">Whether the rows behind those that are shown cannot be read.</param>
    public static IReadOnlyList<SheetNote> Of(SheetEntry sheet, SheetScene scene, bool isDrawnInPart = false, bool isLost = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(scene);
        var notes = new List<SheetNote>();
        if (isDrawnInPart)
        {
            notes.Add(new SheetNote(SheetNoteKind.NotDrawn, SheetsStrings.NoteNotDrawn));
        }

        if (isLost)
        {
            notes.Add(new SheetNote(SheetNoteKind.RowsMissing, SheetsStrings.NoteRowsNotRead));
        }

        if (scene.Rules.SkippedRules is > 0 and var rules)
        {
            notes.Add(new SheetNote(SheetNoteKind.RulesSkipped, rules == 1 ? SheetsStrings.NoteOneRuleSkipped : SheetsStrings.Fill(SheetsStrings.NoteRulesSkipped, SheetsStrings.Count(rules))));
        }

        if (sheet.RightToLeft)
        {
            notes.Add(new SheetNote(SheetNoteKind.RightToLeft, SheetsStrings.NoteRightToLeft));
        }

        return notes;
    }
}
