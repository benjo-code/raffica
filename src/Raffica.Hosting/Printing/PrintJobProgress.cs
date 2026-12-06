using Avalonia.Threading;
using Raffica.Core.Printing;

namespace Raffica.Hosting.Printing;

/// <summary>
/// Takes the progress of a print job from the thread of the job: the failed pages are kept at once (so the report is complete when the job returns), the
/// <see cref="PrintJobCard"/> is updated on the UI thread.
/// </summary>
/// <param name="dispatcher">The dispatcher of the UI thread, captured there by the caller (reports arrive on the thread of the job, which must never read the static one).</param>
/// <param name="card">The card that shows the job.</param>
internal sealed class PrintJobProgress(Dispatcher dispatcher, PrintJobCard card) : IProgress<PrintProgress>
{
    private IReadOnlyList<int> _failed = [];

    /// <summary>The pages that failed so far, from 0.</summary>
    public IReadOnlyList<int> FailedPages => Volatile.Read(ref _failed);

    /// <inheritdoc/>
    public void Report(PrintProgress value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Volatile.Write(ref _failed, value.FailedPages);
        dispatcher.Post(() => card.Report(value));
    }
}
