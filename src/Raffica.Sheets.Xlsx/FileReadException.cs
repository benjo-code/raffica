namespace Raffica.Sheets.Xlsx;

/// <summary>
/// The file itself could not be read: a drive or network that failed, a file cut off or changed while it was read. A type of its own tells it from data that does
/// not inflate, so that no reader calls it a broken workbook. The message is a fixed sentence.
/// </summary>
internal sealed class FileReadException : IOException
{
    public FileReadException(string message, Exception? inner = null)
        : base(message, inner)
    {
        if (inner is not null)
        {
            HResult = inner.HResult;
        }
    }

    /// <summary>The failed read behind an exception, which the package layer may have put into one of its own.</summary>
    public static FileReadException? In(Exception? error)
    {
        while (error is not null and not FileReadException)
        {
            error = error.InnerException;
        }

        return (FileReadException?)error;
    }
}
