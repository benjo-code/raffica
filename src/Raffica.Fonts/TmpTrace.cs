#pragma warning disable
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace Raffica.Fonts;

/// <summary>Throwaway: time stamps of one run, written to the standard error when the process ends.</summary>
public static class TmpTrace
{
    private static readonly ConcurrentQueue<(long At, int Thread, string What)> s_marks = new();
    private static long s_zero = Stopwatch.GetTimestamp();

    public static readonly bool IsOn = Environment.GetEnvironmentVariable("TMP_TRACE") == "1";
    public static readonly string Font = Environment.GetEnvironmentVariable("TMP_FONT") ?? "once";
    public static readonly bool NoFallback = Environment.GetEnvironmentVariable("TMP_NO_FALLBACK") == "1";
    public static readonly int Hold = int.TryParse(Environment.GetEnvironmentVariable("TMP_HOLD_MS"), out var hold) ? hold : 500;
    public static readonly int Pause = int.TryParse(Environment.GetEnvironmentVariable("TMP_PAUSE_S"), out var pause) ? pause : 0;

    static TmpTrace()
    {
        if (IsOn)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
        }
    }

    public static void Zero()
    {
        s_zero = Stopwatch.GetTimestamp();
        Mark("handover arrived (zero)");
    }

    public static void Mark(string what)
    {
        if (IsOn)
        {
            s_marks.Enqueue((Stopwatch.GetTimestamp(), Environment.CurrentManagedThreadId, what));
        }
    }

    public static string Memory()
    {
        var info = GC.GetGCMemoryInfo(GCKind.Any);
        static string M(long b) => (b / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);
        var g = info.GenerationInfo;
        return $"live={M(GC.GetTotalMemory(false))} heap={M(info.HeapSizeBytes)} committed={M(info.TotalCommittedBytes)} fragmented={M(info.FragmentedBytes)} gen2={M(g[2].SizeAfterBytes)} loh={M(g[3].SizeAfterBytes)} poh={M(g[4].SizeAfterBytes)} gcs={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} pause-ms={GC.GetTotalPauseDuration().TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)}";
    }

    public static void Flush()
    {
        while (s_marks.TryDequeue(out var m))
        {
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"T {(m.At - s_zero) * 1000.0 / Stopwatch.Frequency,9:0.00} t{m.Thread} {m.What}"));
        }
    }
}
