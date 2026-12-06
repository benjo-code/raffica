using System.Text;
using System.Xml;
using Raffica.Core.Saving;
using Raffica.Write.Docx;

namespace WriteCorpus.Fuzz;

/// <summary>What one case came to: fine, a typed refusal (also fine), or a finding with its kind.</summary>
internal readonly record struct FuzzVerdict(bool IsFinding, string Kind, string Detail)
{
    public static FuzzVerdict Ok { get; } = new(false, "ok", string.Empty);

    public static FuzzVerdict Refused { get; } = new(false, "refused", string.Empty);

    /// <summary>
    /// The verdict of the exception a case ended with (null: it opened and every later step passed). A <see cref="DocxFormatException"/> and a <see cref="DocxLimitException"/> are the file's typed refusals, and so is a
    /// <see cref="SaveFailureException"/> (a save that cannot write the package) and a <see cref="DocxSaveException"/> (the save stopped at its own check, nothing was written): the app shows both as a failed save. Any other exception is a finding. So is a typed refusal that wraps an exception thrown in a <c>Raffica.</c>
    /// namespace: the broad catch of the package layer relabelled a bug of ours as a bad file. An <see cref="XmlException"/> or a format, overflow or invalid-data exception counts as the file's own fault even from
    /// our code (the readers throw them on purpose for malformed content, and an inlined framework frame cannot be told from ours).
    /// </summary>
    public static FuzzVerdict Judge(Exception? exception)
    {
        switch (exception)
        {
            case null:
                return Ok;
            case DocxLimitException:
                return Refused;
            case FuzzStepException { InnerException: { } cause }:
                return new FuzzVerdict(true, "reopen", Describe(cause));
            case DocxFormatException or SaveFailureException or DocxSaveException when exception.InnerException is { } inner && inner is not (DocxFormatException or XmlException or InvalidDataException or FormatException or OverflowException) && IsOurs(inner):
                return new FuzzVerdict(true, "relabelled", Describe(inner));
            case DocxFormatException or SaveFailureException or DocxSaveException:
                return Refused;
            default:
                return new FuzzVerdict(true, "unexpected", Describe(exception));
        }
    }

    /// <summary>The exception type and the names of its first stack frames: never the message, which can hold values of the file.</summary>
    public static string Describe(Exception exception)
    {
        var text = new StringBuilder(exception.GetType().Name);
        var frames = 0;
        foreach (var line in (exception.StackTrace ?? string.Empty).Split('\n'))
        {
            var frame = FrameName(line);
            if (frame is null)
            {
                continue;
            }

            text.Append(frames == 0 ? " at " : " < ").Append(frame);
            if (++frames == 5)
            {
                break;
            }
        }

        return text.ToString();
    }

    private static bool IsOurs(Exception exception)
    {
        foreach (var line in (exception.StackTrace ?? string.Empty).Split('\n'))
        {
            if (FrameName(line) is { } frame)
            {
                return frame.StartsWith("Raffica.", StringComparison.Ordinal);
            }
        }

        return false;
    }

    /// <summary>The method of a stack trace line ("   at Namespace.Type.Method(args) in file:line"), without arguments and file; null for a line that is no frame.</summary>
    private static string? FrameName(string line)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith("at ", StringComparison.Ordinal))
        {
            return null;
        }

        var name = trimmed[3..];
        var paren = name.IndexOf('(', StringComparison.Ordinal);
        return paren > 0 ? name[..paren] : name;
    }
}
