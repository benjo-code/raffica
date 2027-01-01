using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <summary>
/// The steps in which a sheet is read. Each one is shown when it is done: the first is about a screen, and as every other one is ten times larger, the captures
/// between them cost little beside the reading.
/// </summary>
internal static class ReadSteps
{
    /// <summary>The rows of the first step.</summary>
    public const int First = 200;

    /// <summary>The number of rows up to which a sheet is read next when the rows before <paramref name="loadedRows"/> are there; <see cref="int.MaxValue"/> is its end.</summary>
    public static int Next(int loadedRows) => loadedRows switch
    {
        < First => First,
        < 2_000 => 2_000,
        < 20_000 => 20_000,
        < 200_000 => 200_000,
        _ => int.MaxValue,
    };
}

/// <summary>A step of a read as the worker is about to take it. <paramref name="Token"/> ends it when a short job is waiting or the session is disposed.</summary>
internal readonly record struct ReadStep(SheetId Sheet, int StopRow, CancellationToken Token);
