using Raffica.Core.Saving;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets.Documents;

/// <summary>Why a workbook was not saved. Each has a wording of its own (<see cref="SaveProblems.Reason"/>).</summary>
internal enum SaveProblem
{
    NotWritable,
    DiskFull,

    /// <summary>Also when another program holds the target.</summary>
    WriteFailed,

    /// <summary>Another program changed or removed the file that is open, or it is one that was open before a save under another name. The user is asked.</summary>
    OriginalChanged,

    /// <summary>There is a file now where the user was not asked whether it may be replaced.</summary>
    TargetExists,

    /// <summary>The target is a file of another kind, the text file the cells came from for one.</summary>
    TargetIsNoWorkbook,

    /// <summary>Another tab has the target open, or is being saved there.</summary>
    OpenElsewhere,

    /// <summary>It is a template or an add-in, and would be a workbook under another name that Excel does not open.</summary>
    NoWorkbook,

    /// <summary>A cell in the header of a table does not have the name of its column, <see cref="SaveFailure.Cell"/>.</summary>
    TableHeader,

    /// <summary>A text or formula is longer than a cell can hold, or the workbook has more of something than is read again.</summary>
    TooLarge,

    /// <summary>Only a part of the file could be read.</summary>
    NotRead,

    /// <summary>What was written is not what it should be. It never took the place of the target.</summary>
    CheckFailed,
    Other,
}

/// <param name="Sheet">The index of the sheet of <paramref name="Cell"/>, -1 for a problem of no cell.</param>
internal sealed record SaveFailure(SaveProblem Problem, int Sheet = -1, CellRef Cell = default);

internal static class SaveProblems
{
    /// <summary>What an exception of a save means. Its message is never shown.</summary>
    public static SaveFailure Of(Exception ex) => ex switch
    {
        SaveFailureException failure => new SaveFailure(failure.Reason switch
        {
            SaveFailureReason.NotWritable => SaveProblem.NotWritable,
            SaveFailureReason.DiskFull => SaveProblem.DiskFull,
            SaveFailureReason.WriteFailed => SaveProblem.WriteFailed,
            SaveFailureReason.OriginalChanged => SaveProblem.OriginalChanged,
            SaveFailureReason.TargetExists => SaveProblem.TargetExists,
            SaveFailureReason.VerificationFailed => SaveProblem.CheckFailed,
            _ => SaveProblem.Other,
        }),
        XlsxSaveException { Problem: XlsxSaveProblem.TableHeader, SheetIndex: { } sheet, Cell: { } cell } => new SaveFailure(SaveProblem.TableHeader, sheet, cell),
        XlsxSaveException { Problem: XlsxSaveProblem.TargetIsNoWorkbook } => new SaveFailure(SaveProblem.TargetIsNoWorkbook),
        XlsxSaveException => new SaveFailure(SaveProblem.CheckFailed),
        XlsxLimitException => new SaveFailure(SaveProblem.TooLarge),
        _ => new SaveFailure(SaveProblem.Other),
    };

    /// <summary>What is said of it: what is wrong and what helps.</summary>
    /// <param name="cell">The cell of the failure as the user writes it, for a problem of one.</param>
    public static string Reason(SaveProblem problem, string cell = "") => problem switch
    {
        SaveProblem.NotWritable => SheetsStrings.SaveNotWritable,
        SaveProblem.DiskFull => SheetsStrings.SaveDiskFull,
        SaveProblem.WriteFailed => SheetsStrings.SaveWriteFailed,
        SaveProblem.OriginalChanged => SheetsStrings.SaveOriginalChanged,
        SaveProblem.TargetExists => SheetsStrings.SaveTargetExists,
        SaveProblem.TargetIsNoWorkbook => SheetsStrings.SaveTargetIsNoWorkbook,
        SaveProblem.OpenElsewhere => SheetsStrings.SaveOpenElsewhere,
        SaveProblem.NoWorkbook => SheetsStrings.SaveNoWorkbook,
        SaveProblem.TableHeader => SheetsStrings.Fill(SheetsStrings.SaveTableHeader, cell),
        SaveProblem.TooLarge => SheetsStrings.SaveTooLarge,
        SaveProblem.NotRead => SheetsStrings.SaveNotRead,
        SaveProblem.CheckFailed => SheetsStrings.SaveCheckFailed,
        _ => SheetsStrings.SaveOther,
    };
}
