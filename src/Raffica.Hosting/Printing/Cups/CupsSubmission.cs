using Raffica.Core.Printing;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Printing.Cups;

/// <summary>
/// Sends a PDF stream to a CUPS queue as one job in chunks, so a cancel after the job exists really cancels the job.
/// The CUPS error text is English and may name paths and hosts; it is never shown.
/// </summary>
internal static class CupsSubmission
{
    /// <summary>The size of a piece of the document that is written at a time.</summary>
    public const int ChunkSize = 65536;

    /// <summary>Submits a document.</summary>
    /// <param name="printer">The queue name (already checked).</param>
    /// <param name="title">The job title (<see cref="CupsOptions.SanitizeTitle"/>).</param>
    /// <param name="options">The job options.</param>
    /// <param name="document">The PDF bytes; read to the end, not disposed.</param>
    /// <param name="token">Cancels the job; checked before the job is created and before every chunk.</param>
    /// <param name="api">The CUPS calls; <see langword="null"/> takes libcups.</param>
    /// <returns>The job id.</returns>
    /// <exception cref="PrintException">A call failed; a job that was created is cancelled.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled; a job that was created is cancelled.</exception>
    public static Task<int> SubmitAsync(
        string printer,
        string title,
        IReadOnlyList<(string Name, string Value)> options,
        Stream document,
        CancellationToken token,
        ICupsJobApi? api = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        token.ThrowIfCancellationRequested();
        return Task.Run(() => Submit(printer, title, options, document, api ?? NativeApi(), token), CancellationToken.None);
    }

    private static NativeCupsJobApi NativeApi()
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            return new NativeCupsJobApi();
        }

        throw new PrintException(ShellStrings.PrintNoService);
    }

    private static int Submit(string printer, string title, IReadOnlyList<(string Name, string Value)> options, Stream document, ICupsJobApi api, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var job = api.CreateJob(printer, title, options);
        if (job <= 0)
        {
            throw new PrintException(ShellStrings.PrintErrorStart);
        }

        var done = false;
        try
        {
            if (!api.StartDocument(printer, job, title))
            {
                throw new PrintException(ShellStrings.PrintErrorStart);
            }

            var buffer = new byte[ChunkSize];
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var length = Fill(document, buffer);
                if (length == 0)
                {
                    break;
                }

                if (!api.Write(buffer.AsSpan(0, length)))
                {
                    throw new PrintException(ShellStrings.PrintErrorStart);
                }
            }

            token.ThrowIfCancellationRequested();
            if (!api.Finish(printer))
            {
                throw new PrintException(ShellStrings.PrintErrorStart);
            }

            done = true;
            return job;
        }
        finally
        {
            if (!done)
            {
                api.Cancel(printer, job);
            }
        }
    }

    private static int Fill(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
