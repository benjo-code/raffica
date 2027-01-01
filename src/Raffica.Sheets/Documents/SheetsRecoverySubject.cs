using Raffica.Hosting.Recovery;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Documents;

/// <summary>A tab as the autosave sees it. The copy is made by the worker of its session and a pool thread, so nothing here holds up an edit.</summary>
/// <param name="tab">The tab.</param>
/// <param name="id">The id of the copy; a restored workbook goes on with its own, null makes a new one.</param>
internal sealed class SheetsRecoverySubject(SheetsTab tab, string? id = null) : IRecoverySubject
{
    // How many times as long as the last copy took nothing is copied: a large workbook keeps a processor and the disk busy for seconds.
    private const int PauseFactor = 10;

    public string Id { get; } = id ?? RecoveryStore.NewId();

    public string Title => tab.Title;

    /// <summary>The file of the workbook. A restored one has none and remembers the old one, for the copies that follow too.</summary>
    public string? OriginalPath => tab.Path ?? tab.RestoredFrom;

    public object File => tab.Session;

    public long Revision => tab.Session.Status.State;

    public bool IsDirty => tab.IsDirty;

    public SnapshotSkip? CannotSnapshotNow => tab.IsClosed ? SnapshotSkip.Disposed
        : tab.Session.Csv is CsvDetails { RowsNotLoaded: > 0 } || tab.Session is { Csv: not null, Failure: not null } ? SnapshotSkip.Prefix
        : tab.IsSaving ? SnapshotSkip.Saving
        : null;

    public TimeSpan MinimumPause => tab.Session.CopyTime * PauseFactor;

    public Task<SnapshotWrite> WriteAsync(string path, CancellationToken token) => tab.Session.WriteCopyAsync(path, token);
}
