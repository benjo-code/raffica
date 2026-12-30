namespace Raffica.Sheets.Editing;

/// <summary>Why an edit was refused, in the language of the user.</summary>
internal static class RefusalText
{
    public static string Of(EditRefusal refusal) => refusal switch
    {
        EditRefusal.PartOfArray => SheetsStrings.RefusedPartOfArray,
        EditRefusal.SheetNotLoaded => SheetsStrings.RefusedNotRead,
        EditRefusal.LostFormulas => SheetsStrings.RefusedLostFormulas,
        EditRefusal.DoesNotFitHistory => SheetsStrings.RefusedHistory,
        EditRefusal.TableHeader => SheetsStrings.RefusedTableHeader,
        EditRefusal.TableTotals => SheetsStrings.RefusedTableTotals,
        EditRefusal.FileNotReadable => SheetsStrings.RefusedFileNotReadable,
        EditRefusal.TooLarge => SheetsStrings.RefusedTooLarge,
        EditRefusal.BadFormula => SheetsStrings.RefusedBadFormula,
        EditRefusal.Truncated => SheetsStrings.RefusedTruncated,
        _ => SheetsStrings.RefusedOther,
    };
}
