using Raffica.Sheets.Csv;
using Raffica.Sheets.Xlsx;

namespace Raffica.Sheets.Documents;

/// <summary>Why a file is not opened. Each has a wording of its own (<see cref="OpenErrors.Reason"/>).</summary>
internal enum OpenError
{
    NotFound,

    /// <summary>Another program holds it, or the user may not read it.</summary>
    AccessDenied,

    /// <summary>A file of Office before 2007.</summary>
    OldWorkbook,
    Encrypted,
    BinaryWorkbook,
    OpenDocument,
    Utf16,
    Utf32,

    /// <summary>Bytes no text has, in a file that does not claim to be a workbook.</summary>
    NotText,

    /// <summary>A damaged package, one of another kind, or a workbook as Strict Open XML.</summary>
    NotAWorkbook,

    /// <summary>More than is read: of a workbook as a whole, or in a line or field of a text file.</summary>
    TooLarge,
    Other,
}

/// <summary>A file that was not opened, by the path it was asked for.</summary>
internal sealed record OpenFailure(string Path, OpenError Error);

internal static class OpenErrors
{
    // What Windows says when another program holds the file, or a part of it.
    private const int SharingViolation = 32;
    private const int LockViolation = 33;

    /// <summary>What an exception of the file system or of a reader means.</summary>
    public static OpenError Of(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => OpenError.NotFound,
        UnauthorizedAccessException => OpenError.AccessDenied,
        XlsxLimitException or OutOfMemoryException => OpenError.TooLarge,
        XlsxFormatException => OpenError.NotAWorkbook,
        CsvFormatException csv => csv.Problem switch
        {
            CsvProblem.Binary => OpenError.NotText,
            CsvProblem.Utf16 => OpenError.Utf16,
            CsvProblem.Utf32 => OpenError.Utf32,
            _ => OpenError.TooLarge,
        },
        IOException when (ex.HResult & 0xFFFF) is SharingViolation or LockViolation => OpenError.AccessDenied,
        _ => OpenError.Other,
    };

    /// <summary>Why a file that is open could not be read to its end. It was there and was a workbook or a text, so that much is not in doubt.</summary>
    public static string ReasonForRest(OpenError error) => error switch
    {
        OpenError.TooLarge => SheetsStrings.ErrorTooLarge,
        OpenError.NotFound or OpenError.AccessDenied => SheetsStrings.ReadFailedStopped,

        // Also a mistake of the app: nothing is said about the file.
        OpenError.Other => SheetsStrings.ReadFailedOther,
        _ => SheetsStrings.ReadFailedDamaged,
    };

    public static string Reason(OpenError error) => error switch
    {
        OpenError.NotFound => SheetsStrings.ErrorNotFound,
        OpenError.AccessDenied => SheetsStrings.ErrorAccessDenied,
        OpenError.OldWorkbook => SheetsStrings.ErrorOldWorkbook,
        OpenError.Encrypted => SheetsStrings.ErrorEncrypted,
        OpenError.BinaryWorkbook => SheetsStrings.ErrorBinaryWorkbook,
        OpenError.OpenDocument => SheetsStrings.ErrorOpenDocument,
        OpenError.Utf16 => SheetsStrings.ErrorUtf16,
        OpenError.Utf32 => SheetsStrings.ErrorUtf32,
        OpenError.NotText => SheetsStrings.ErrorNotText,
        OpenError.NotAWorkbook => SheetsStrings.ErrorNotAWorkbook,
        OpenError.TooLarge => SheetsStrings.ErrorTooLarge,
        _ => SheetsStrings.ErrorOther,
    };
}
