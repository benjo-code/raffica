using Raffica.Core.Saving;
using Raffica.Hosting.Saving;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Documents;

/// <summary>Begins to read a file and ends with its first screen. <paramref name="csv"/> null leaves everything about a text file to be found out.</summary>
internal delegate Task<WorkbookSession> SessionOpener(string path, bool isCsv, CsvOptions? csv, CancellationToken token);

/// <summary>
/// Opens files into the <see cref="SheetsWorkspace"/>. An open file is shown again, however its path is spelled, and one that does not open leaves nothing behind.
/// The files are read on pool threads and the tabs made on the thread that called, the UI thread. One file is opened after the other, so the same one dropped twice
/// is one tab.
/// </summary>
/// <param name="createTab">Makes the tab of a path, null for a new workbook, and a title.</param>
/// <param name="report">Tells the user what did not open; called once for a call of <see cref="OpenManyAsync"/>.</param>
internal sealed class OpenFlow(SheetsWorkspace workspace, SessionOpener opener, Func<string?, string, WorkbookSession, SheetsTab> createTab, Action<IReadOnlyList<OpenFailure>> report)
{
    private Task _tail = Task.CompletedTask;

    internal SessionOpener Opener { get; set; } = opener;

    /// <summary>Opens the files in their order; the last one that opened is shown. When the window closes this ends without a word.</summary>
    public async Task OpenManyAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var failures = new List<OpenFailure>();
        try
        {
            foreach (var path in paths)
            {
                if (await OpenAsync(path) is { } error)
                {
                    failures.Add(new OpenFailure(path, error));
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (failures.Count > 0)
        {
            report(failures);
        }
    }

    /// <summary>Makes an empty workbook and shows it, behind the files that are being opened. It has no file until it is saved.</summary>
    /// <param name="make">Begins the session.</param>
    /// <exception cref="OperationCanceledException">The window closed.</exception>
    public Task NewAsync(Func<Task<WorkbookSession>> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        return InTurnAsync<object?>(async () =>
        {
            workspace.Closed.ThrowIfCancellationRequested();
            var session = await Task.Run(make);
            Add(null, NextUntitled(), session);
            return null;
        });
    }

    /// <summary>
    /// Opens a recovery copy and shows it, behind the files that are being opened. It has the name that its workbook had, or that of a new one, and no file until it is saved. Null when
    /// it does not open; tells the user nothing.
    /// </summary>
    /// <param name="open">Begins the session.</param>
    /// <param name="originalPath">The file that the workbook had, null without one. It comes from a file and can be anything.</param>
    /// <exception cref="OperationCanceledException">The window closed.</exception>
    public Task<SheetsTab?> OpenRecoveredAsync(Func<CancellationToken, Task<WorkbookSession>> open, string? originalPath)
    {
        ArgumentNullException.ThrowIfNull(open);
        return InTurnAsync(async () =>
        {
            var token = workspace.Closed;
            token.ThrowIfCancellationRequested();
            try
            {
                var session = await Task.Run(() => open(token), token);
                var tab = Add(null, Path.GetFileName(originalPath) is { Length: > 0 } name ? name : NextUntitled(), session);
                tab.RestoredFrom = originalPath;
                return tab;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !token.IsCancellationRequested)
            {
                return null;
            }
        });
    }

    /// <summary>Opens a file and shows it. Returns why it did not open, or null; tells the user nothing.</summary>
    /// <exception cref="OperationCanceledException">The window closed.</exception>
    public Task<OpenError?> OpenAsync(string path) => InTurnAsync(async () =>
    {
        try
        {
            return await OpenInTurnAsync(path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !workspace.Closed.IsCancellationRequested)
        {
            // Whatever a file does, it is one that did not open.
            return OpenErrors.Of(ex);
        }
    });

    private async Task<T> InTurnAsync<T>(Func<Task<T>> work)
    {
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = _tail;
        _tail = turn.Task;
        await before;
        try
        {
            return await work();
        }
        finally
        {
            turn.SetResult();
        }
    }

    private async Task<OpenError?> OpenInTurnAsync(string path)
    {
        var token = workspace.Closed;
        token.ThrowIfCancellationRequested();

        // An empty path or one with a character no path has is an exception here.
        var full = Path.GetFullPath(path);
        while (true)
        {
            if (workspace.Find(full) is { } tab)
            {
                workspace.Select(tab);
                return null;
            }

            IReadOnlyList<string> open = [.. workspace.Tabs.Select(static t => t.Path).OfType<string>()];
            var found = await Task.Run(() => ReadAsync(full, open, token), token);
            if (found.OpenAs is { } other)
            {
                if (workspace.Find(other) is { } same)
                {
                    workspace.Select(same);
                    return null;
                }

                // Closed in the meantime.
                continue;
            }

            if (found.Session is { } session)
            {
                Add(full, Path.GetFileName(full), session);
            }

            return found.Error;
        }
    }

    private string NextUntitled() => UntitledNames.Next(workspace.Tabs.Where(static t => t.Path is null).Select(static t => t.Title));

    private SheetsTab Add(string? path, string title, WorkbookSession session)
    {
        SheetsTab tab;
        try
        {
            // The first screen can be there in the very moment in which the window closes.
            workspace.Closed.ThrowIfCancellationRequested();
            tab = createTab(path, title, session);
        }
        catch
        {
            session.Dispose();
            throw;
        }

        if (!workspace.TryAdd(tab))
        {
            tab.Dispose();
        }

        return tab;
    }

    private async Task<Found> ReadAsync(string path, IReadOnlyList<string> open, CancellationToken token)
    {
        // To open one is refused as if the user might not read it.
        if (Directory.Exists(path))
        {
            return new Found(Error: OpenError.Other);
        }

        if (open.FirstOrDefault(o => FileIdentity.AreSameFile(path, o) == true) is { } other)
        {
            return new Found(OpenAs: other);
        }

        FileContent content;
        await using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0))
        {
            content = FileSniffer.Of(file, Path.GetExtension(path));
        }

        return content switch
        {
            FileContent.OldWorkbook => new Found(Error: OpenError.OldWorkbook),
            FileContent.EncryptedWorkbook => new Found(Error: OpenError.Encrypted),
            FileContent.BinaryWorkbook => new Found(Error: OpenError.BinaryWorkbook),
            FileContent.OpenDocument => new Found(Error: OpenError.OpenDocument),
            _ => new Found(Session: await Opener(path, content == FileContent.Text, null, token)),
        };
    }

    /// <summary>What came of a file: one of the three.</summary>
    /// <param name="OpenAs">The path of the tab that has this file already.</param>
    private readonly record struct Found(OpenError? Error = null, string? OpenAs = null, WorkbookSession? Session = null);
}
