using System.Runtime.ExceptionServices;

namespace Raffica.Sheets.Csv;

internal static class CsvParallel
{
    /// <summary>Runs an action for 0 to <paramref name="count"/> - 1 on several threads and throws what one of them threw as it is.</summary>
    public static void For(int count, Action<int> action, CancellationToken token)
    {
        if (count == 1)
        {
            action(0);
            return;
        }

        try
        {
            Parallel.For(0, count, new ParallelOptions { CancellationToken = token }, action);
        }
        catch (AggregateException e)
        {
            ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
        }
    }
}
