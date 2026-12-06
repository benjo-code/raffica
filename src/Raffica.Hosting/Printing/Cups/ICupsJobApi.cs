using System.Runtime.Versioning;

namespace Raffica.Hosting.Printing.Cups;

/// <summary>
/// The calls of a CUPS job that is fed in pieces: create it, start the one document, write its bytes, finish. A seam so
/// <see cref="CupsSubmission"/> is tested without a print server.
/// </summary>
internal interface ICupsJobApi
{
    /// <summary>Creates a job (<c>cupsCreateJob</c>); returns its id, or 0 when it could not be created.</summary>
    /// <param name="printer">The queue.</param>
    /// <param name="title">The job title (never document text).</param>
    /// <param name="options">The job options.</param>
    int CreateJob(string printer, string title, IReadOnlyList<(string Name, string Value)> options);

    /// <summary>Starts the PDF document of a job (<c>cupsStartDocument</c>, last document); returns whether the server accepted it.</summary>
    bool StartDocument(string printer, int job, string name);

    /// <summary>Writes bytes of the document (<c>cupsWriteRequestData</c>); returns whether the server took them.</summary>
    bool Write(ReadOnlySpan<byte> chunk);

    /// <summary>Ends the document (<c>cupsFinishDocument</c>); returns whether the server accepted the job.</summary>
    bool Finish(string printer);

    /// <summary>Cancels a job (<c>cupsCancelJob2</c>); never throws.</summary>
    void Cancel(string printer, int job);
}

/// <summary>The libcups implementation of <see cref="ICupsJobApi"/>. Linux and macOS.</summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macos")]
internal sealed unsafe class NativeCupsJobApi : ICupsJobApi
{
    private const int HttpContinue = 100;
    // IPP_STATUS_OK_EVENTS_COMPLETE: the last of the successful IPP statuses (0x0000 to 0x0007); everything above it is a failure of the job.
    private const int IppOkEventsComplete = 0x0007;

    /// <inheritdoc/>
    public int CreateJob(string printer, string title, IReadOnlyList<(string Name, string Value)> options)
    {
        CupsOption* native = null;
        var count = 0;
        try
        {
            foreach (var (name, value) in options)
            {
                count = CupsNative.cupsAddOption(name, value, count, &native);
            }

            return CupsNative.cupsCreateJob(0, printer, title, count, native);
        }
        finally
        {
            CupsNative.cupsFreeOptions(count, native);
        }
    }

    /// <inheritdoc/>
    public bool StartDocument(string printer, int job, string name) =>
        CupsNative.cupsStartDocument(0, printer, job, name, "application/pdf", 1) == HttpContinue;

    /// <inheritdoc/>
    public bool Write(ReadOnlySpan<byte> chunk)
    {
        fixed (byte* pointer = chunk)
        {
            return CupsNative.cupsWriteRequestData(0, pointer, (nuint)chunk.Length) == HttpContinue;
        }
    }

    /// <inheritdoc/>
    public bool Finish(string printer) => CupsNative.cupsFinishDocument(0, printer) is >= 0 and <= IppOkEventsComplete;

    /// <inheritdoc/>
    public void Cancel(string printer, int job)
    {
        try
        {
            CupsNative.cupsCancelJob2(0, printer, job, 0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Nothing more can be done for a library that vanished; the caller reports the first failure.
        }
    }
}
