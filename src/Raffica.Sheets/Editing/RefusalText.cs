using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>Why an edit was refused, in the language of the user.</summary>
internal static class RefusalText
{
    public static string Of(EditOutcome outcome) => outcome.Refusal switch
    {
        EditRefusal.CannotMove => Of(outcome.Obstacle),
        EditRefusal.SheetName => Of(outcome.NameProblem),
        _ => Of(outcome.Refusal),
    };

    /// <summary>What is wrong with the name of a sheet.</summary>
    public static string Of(SheetNameProblem problem) => problem switch
    {
        SheetNameProblem.Empty => SheetsStrings.SheetNameEmpty,
        SheetNameProblem.TooLong => SheetsStrings.SheetNameTooLong,
        SheetNameProblem.Character => SheetsStrings.SheetNameCharacter,
        SheetNameProblem.Apostrophe => SheetsStrings.SheetNameApostrophe,
        SheetNameProblem.Taken => SheetsStrings.SheetNameTaken,
        SheetNameProblem.InFormula => SheetsStrings.SheetNameInFormula,
        _ => SheetsStrings.RefusedSheetName,
    };

    public static string Of(EditRefusal refusal) => refusal switch
    {
        EditRefusal.PartOfArray => SheetsStrings.RefusedPartOfArray,
        EditRefusal.SheetNotLoaded => SheetsStrings.RefusedNotRead,
        EditRefusal.LostFormulas => SheetsStrings.RefusedLostFormulas,
        EditRefusal.DoesNotFitHistory => SheetsStrings.RefusedHistory,
        EditRefusal.WouldPushCellsOff => SheetsStrings.RefusedPushesOff,
        EditRefusal.SplitsMerge => SheetsStrings.RefusedSplitsMerge,
        EditRefusal.SplitsTable => SheetsStrings.RefusedSplitsTable,
        EditRefusal.TableHeader => SheetsStrings.RefusedTableHeader,
        EditRefusal.TableTotals => SheetsStrings.RefusedTableTotals,
        EditRefusal.FileNotReadable => SheetsStrings.RefusedFileNotReadable,
        EditRefusal.TooLarge => SheetsStrings.RefusedTooLarge,
        EditRefusal.BadFormula => SheetsStrings.RefusedBadFormula,
        EditRefusal.NotCalculated => SheetsStrings.RefusedNotCalculated,
        EditRefusal.HiddenByFilter => SheetsStrings.RefusedHiddenByFilter,
        EditRefusal.Truncated => SheetsStrings.RefusedTruncated,
        EditRefusal.SheetName => SheetsStrings.RefusedSheetName,
        EditRefusal.LastSheet => SheetsStrings.RefusedLastSheet,
        EditRefusal.StructureProtected => SheetsStrings.RefusedStructureProtected,
        EditRefusal.SharedWorkbook => SheetsStrings.RefusedSharedWorkbook,
        EditRefusal.SheetSpan => SheetsStrings.RefusedSheetSpan,
        EditRefusal.CannotChangeSheet => SheetsStrings.RefusedCannotChangeSheet,
        EditRefusal.NameTaken => SheetsStrings.RefusedNameTaken,
        EditRefusal.Nothing => SheetsStrings.RefusedNothing,
        _ => SheetsStrings.RefusedOther,
    };

    // What cannot follow the cells that move.
    private static string Of(MoveObstacle obstacle) => obstacle switch
    {
        MoveObstacle.PivotTable => SheetsStrings.RefusedPivotTable,
        MoveObstacle.NewerRules => SheetsStrings.RefusedNewerRules,
        MoveObstacle.Controls => SheetsStrings.RefusedControls,
        MoveObstacle.Picture => SheetsStrings.RefusedPicture,
        MoveObstacle.Chart => SheetsStrings.RefusedChart,
        MoveObstacle.Notes => SheetsStrings.RefusedNotes,
        MoveObstacle.Formula => SheetsStrings.RefusedFormula,
        MoveObstacle.Name => SheetsStrings.RefusedName,
        MoveObstacle.Rule => SheetsStrings.RefusedRule,
        MoveObstacle.Table => SheetsStrings.RefusedTable,
        MoveObstacle.Other => SheetsStrings.RefusedCannotMove,
        _ => SheetsStrings.RefusedOther,
    };
}
