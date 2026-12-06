using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Raffica.Hosting.Printing.Cups;

/// <summary><c>cups_option_t</c> from <c>cups/options.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CupsOption
{
    public byte* Name;
    public byte* Value;
}

/// <summary><c>cups_dest_t</c> from <c>cups/dest.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CupsDest
{
    public byte* Name;
    public byte* Instance;
    public int IsDefault;
    public int OptionCount;
    public CupsOption* Options;
}

/// <summary><c>cups_job_t</c> from <c>cups/cups.h</c> (<c>time_t</c> is 64 bits on the 64-bit Linux and macOS this runs on).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CupsJob
{
    public int Id;
    public byte* Dest;
    public byte* Title;
    public byte* User;
    public byte* Format;
    public int State;
    public int Size;
    public int Priority;
    public long CompletedTime;
    public long CreationTime;
    public long ProcessingTime;
}

/// <summary>
/// The few functions of libcups 2 that printing needs (<c>cups/cups.h</c>, <c>cups/dest.h</c>). The library is looked
/// for on first use, never at startup; <see cref="IsAvailable"/> says whether it is there. On Linux and macOS.
/// The imports use the logical name <c>cups</c>; a resolver set in the static constructor maps it to the file name
/// of the system.
/// </summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macos")]
internal static unsafe partial class CupsNative
{
    private const string Library = "cups";

    private static readonly Lazy<bool> Available = new(Probe);

    static CupsNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(CupsNative).Assembly, Resolve);
    }

    /// <summary>Gets whether libcups can be loaded.</summary>
    public static bool IsAvailable => Available.Value;

    /// <summary><c>cupsGetDests2</c>: lists the destinations; returns their number.</summary>
    [LibraryImport(Library)]
    public static partial int cupsGetDests2(nint http, CupsDest** dests);

    [LibraryImport(Library)]
    public static partial void cupsFreeDests(int count, CupsDest* dests);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial CupsDest* cupsGetNamedDest(nint http, string? name, string? instance);

    [LibraryImport(Library)]
    public static partial nint cupsCopyDestInfo(nint http, CupsDest* dest);

    [LibraryImport(Library)]
    public static partial void cupsFreeDestInfo(nint info);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int cupsCheckDestSupported(nint http, CupsDest* dest, nint info, string option, string? value);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int cupsAddOption(string name, string value, int count, CupsOption** options);

    [LibraryImport(Library)]
    public static partial void cupsFreeOptions(int count, CupsOption* options);

    /// <summary><c>cupsCreateJob</c>: creates a job; returns its id, or 0.</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int cupsCreateJob(nint http, string printer, string title, int count, CupsOption* options);

    /// <summary><c>cupsStartDocument</c>: starts the document of a job; returns an HTTP status (100 is continue).</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int cupsStartDocument(nint http, string printer, int jobId, string docName, string format, int lastDocument);

    /// <summary><c>cupsWriteRequestData</c>: writes document bytes; returns an HTTP status (100 is continue).</summary>
    [LibraryImport(Library)]
    public static partial int cupsWriteRequestData(nint http, byte* buffer, nuint length);

    /// <summary><c>cupsFinishDocument</c>: ends the document; returns an IPP status (0x0000 to 0x0007 is success).</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int cupsFinishDocument(nint http, string printer);

    /// <summary><c>cupsCancelJob2</c>: cancels a job (purge 0); returns an IPP status.</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int cupsCancelJob2(nint http, string printer, int jobId, int purge);

    /// <summary><c>cupsGetJobs2</c>: lists the jobs of a queue (<paramref name="whichJobs"/> -1 all, 0 active, 1 completed); returns their number, -1 on an error.</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int cupsGetJobs2(nint http, CupsJob** jobs, string? name, int myJobs, int whichJobs);

    [LibraryImport(Library)]
    public static partial void cupsFreeJobs(int count, CupsJob* jobs);

    /// <summary>
    /// The IPP state of a job of a queue as the server lists it among all its jobs (3 pending, 4 held, 5 processing, 6 stopped, 7 canceled, 8 aborted, 9 completed), or null when
    /// it lists no such job (it keeps no history) or cannot be asked.
    /// </summary>
    /// <param name="printer">The queue.</param>
    /// <param name="job">The job id.</param>
    internal static int? JobState(string printer, int job)
    {
        CupsJob* jobs = null;
        var count = cupsGetJobs2(0, &jobs, printer, 0, -1);
        try
        {
            for (var i = 0; i < count; i++)
            {
                if (jobs[i].Id == job)
                {
                    return jobs[i].State;
                }
            }

            return null;
        }
        finally
        {
            if (count > 0)
            {
                cupsFreeJobs(count, jobs);
            }
        }
    }

    /// <summary><c>cupsLastError</c>: the IPP status of the last call of the thread.</summary>
    [LibraryImport(Library)]
    public static partial int cupsLastError();

    [LibraryImport(Library)]
    public static partial byte* cupsLastErrorString();

    /// <summary>Gets the file name of libcups on a system: <c>libcups.so.2</c> on Linux, <c>libcups.2.dylib</c> on macOS (found in <c>/usr/lib</c>), else <see langword="null"/>.</summary>
    /// <param name="linux">Whether the system is Linux.</param>
    /// <param name="macOs">Whether the system is macOS.</param>
    /// <returns>The file name, or <see langword="null"/> when CUPS is not used on this system.</returns>
    internal static string? LibraryNameFor(bool linux, bool macOs) =>
        linux ? "libcups.so.2" : macOs ? "libcups.2.dylib" : null;

    private static string? CurrentLibraryName() => LibraryNameFor(OperatingSystem.IsLinux(), OperatingSystem.IsMacOS());

    private static nint Resolve(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != Library)
        {
            return 0;
        }

        var name = CurrentLibraryName();
        return name is not null && NativeLibrary.TryLoad(name, assembly, searchPath, out var handle) ? handle : 0;
    }

    private static bool Probe()
    {
        var name = CurrentLibraryName();
        if (name is null || !NativeLibrary.TryLoad(name, typeof(CupsNative).Assembly, null, out var handle))
        {
            return false;
        }

        NativeLibrary.Free(handle);
        return true;
    }
}
