namespace Raffica.Sheets.Csv;

/// <summary>Why a delimited text file is not read.</summary>
public enum CsvProblem
{
    /// <summary>The file holds bytes no text has.</summary>
    Binary,

    /// <summary>The text is UTF-16, which is not read yet.</summary>
    Utf16,

    /// <summary>The text is UTF-32.</summary>
    Utf32,

    /// <summary>A record has more fields than a sheet has columns.</summary>
    TooManyColumns,

    /// <summary>A field has more characters than a cell holds.</summary>
    CellTooLong,

    /// <summary>A record is longer than <see cref="CsvSegment.MaxBytes"/>, most often because a quote is never closed.</summary>
    RecordTooLong,

    /// <summary>The cells are spread over more columns and rows than is kept in memory.</summary>
    TooManyCells,
}

/// <summary>A file that is refused whole. The message says which problem it is and nothing of the content.</summary>
public sealed class CsvFormatException(CsvProblem problem) : Exception(Describe(problem))
{
    public CsvProblem Problem { get; } = problem;

    private static string Describe(CsvProblem problem) => problem switch
    {
        CsvProblem.Binary => "The file is not a text file.",
        CsvProblem.Utf16 => "The file is UTF-16 text, which is not read.",
        CsvProblem.Utf32 => "The file is UTF-32 text, which is not read.",
        CsvProblem.TooManyColumns => "A record has more fields than a sheet has columns.",
        CsvProblem.CellTooLong => "A field is longer than a cell can be.",
        CsvProblem.RecordTooLong => "A record is too long.",
        CsvProblem.TooManyCells => "The file has more cells than can be kept.",
        _ => "The file cannot be read.",
    };
}
