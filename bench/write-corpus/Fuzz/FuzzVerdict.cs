using System.Text;
using System.Xml;
using Raffica.Core.Saving;
using Raffica.Write.Docx;

namespace WriteCorpus.Fuzz;

/// <summary>What one case came to: fine, a typed refusal (also fine), or a finding with its kind.</summary>
internal readonly record struct FuzzVerdict(bool IsFinding, string Kind, string Detail)
{
    public static FuzzVerdict Ok { get; } = new(false, "ok", string.Empty);

    /// <summary>The file was refused with a typed exception while it was opened.</summary>
    public static FuzzVerdict RefusedAtOpen { get; } = new(false, "refused-open", string.Empty);

    /// <summary>The save stopped with a typed exception; nothing was written.</summary>
    public static FuzzVerdict RefusedAtSave { get; } = new(false, "refused-save", string.Empty);

    /// <summary>
    /// The verdict of the exception a case ended with (null: it opened and every later step passed). The typed refusals are <see cref="DocxFormatException"/> and <see cref="DocxLimitException"/> (the file is refused while it is
    /// opened) and <see cref="SaveFailureException"/> and <see cref="DocxSaveException"/> (the save stopped, nothing was written; the app shows both as a failed save). Any other exception is a finding. So is a typed refusal that wraps
    /// an exception thrown by our own code (<see cref="IsOurs"/>): the broad catch of the package layer relabelled a bug of ours as a bad file. An <see cref="XmlException"/> or a format or invalid-data exception counts as the
    /// file's own fault even from our code (the readers throw them on purpose for malformed content). A <see cref="DocxSaveException"/> after XML-level changes only is a finding too: the container of such a mutant is a valid package
    /// as it was, so the save guard has no excuse (<paramref name="kinds"/> null or empty: the container is not known to be intact).
    /// </summary>
    public static FuzzVerdict Judge(Exception? exception, IReadOnlyList<MutationKind>? kinds = null)
    {
        switch (exception)
        {
            case null:
                return Ok;
            case DocxLimitException:
                return RefusedAtOpen;
            case FuzzStepException { InnerException: { } cause }:
                return new FuzzVerdict(true, "reopen", Describe(cause));
            case DocxFormatException or SaveFailureException or DocxSaveException when exception.InnerException is { } inner && inner is not (DocxFormatException or XmlException or InvalidDataException or FormatException) && IsOurs(inner):
                return new FuzzVerdict(true, "relabelled", Describe(inner));
            case DocxSaveException when kinds is { Count: > 0 } && kinds.All(IsXmlLevel):
                return new FuzzVerdict(true, "save-refused", Describe(exception));
            case DocxFormatException:
                return RefusedAtOpen;
            case SaveFailureException or DocxSaveException:
                return RefusedAtSave;
            default:
                return new FuzzVerdict(true, "unexpected", Describe(exception));
        }
    }

    /// <summary>True for the kinds that change one XML part and write the package again: the container is a valid zip afterwards.</summary>
    internal static bool IsXmlLevel(MutationKind kind) => kind >= MutationKind.XmlDeleteElement;

    /// <summary>
    /// Whether the exception was thrown by our code. The frames are walked from the top: a frame of the framework (<c>System.</c>, <c>Microsoft.</c>) is skipped, because a bug of ours that throws inside the base library (a
    /// <c>First</c> on an empty list, a dictionary indexer, an overflow) has framework frames on top; the first frame of the Open XML SDK or of <c>System.IO.Packaging</c> ends the walk as a framework fault (not ours); the first
    /// <c>Raffica.</c> frame makes it ours.
    /// </summary>
    public static bool IsOurs(Exception exception)
    {
        foreach (var line in (exception.StackTrace ?? string.Empty).Split('\n'))
        {
            if (FrameName(line) is not { } frame)
            {
                continue;
            }

            if (frame.StartsWith("DocumentFormat.OpenXml", StringComparison.Ordinal) || frame.StartsWith("System.IO.Packaging", StringComparison.Ordinal))
            {
                return false;
            }

            if (frame.StartsWith("Raffica.", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The start check of the tool: an exception thrown by our code carries a stack trace that names a <c>Raffica.</c> frame in this very binary. If a build (trimmed, Native AOT) left no such frame, <see cref="IsOurs"/> would
    /// silently judge nothing, so the command refuses to run.
    /// </summary>
    public static bool StackTracesNameOurFrames()
    {
        try
        {
            using var file = DocxFile.Open(Array.Empty<byte>());
        }
        catch (DocxFormatException ex)
        {
            return (ex.StackTrace ?? string.Empty).Split('\n').Any(line => FrameName(line)?.StartsWith("Raffica.", StringComparison.Ordinal) == true);
        }

        return false;
    }

    /// <summary>The exception type and the names of its first stack frames: never the message, which can hold values of the file.</summary>
    public static string Describe(Exception exception) => Describe(exception, null);

    /// <summary>The frames that name code of the tool or of Raffica: what a failure of the mutators is described by (the first frame of all is kept too, the framework method that threw).</summary>
    public static bool ToolFrames(string frame) => frame.StartsWith("WriteCorpus.", StringComparison.Ordinal) || frame.StartsWith("Raffica.", StringComparison.Ordinal);

    /// <summary>As <see cref="Describe(Exception)"/>, keeping only the frames <paramref name="keep"/> accepts (and always the first frame); null keeps all.</summary>
    public static string Describe(Exception exception, Func<string, bool>? keep)
    {
        var text = new StringBuilder(exception.GetType().Name);
        var frames = 0;
        foreach (var line in (exception.StackTrace ?? string.Empty).Split('\n'))
        {
            var frame = FrameName(line);
            if (frame is null || (keep is not null && frames > 0 && !keep(frame)))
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
