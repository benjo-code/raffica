#if PROFILE
using System.Diagnostics;

namespace ReadBench.Shared;

/// <summary>
/// Phase counters of the profile build (<c>-p:SheetsProfile=true</c>, symbol PROFILE): where the whole-file time of the span
/// reader goes. They exist only in that build; a timed build has none of them.
/// </summary>
static class Prof
{
    public static long SstReadTicks, SstInternTicks, SstItems;

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public static string Line() => FormattableString.Invariant(
        $"profile sst-read-ms={Ms(SstReadTicks):F1} sst-intern-ms={Ms(SstInternTicks):F1} sst-items={SstItems}");
}
#endif
