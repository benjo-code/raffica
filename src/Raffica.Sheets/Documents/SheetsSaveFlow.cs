using Raffica.Core.Saving;
using Raffica.Hosting.Cards;
using Raffica.Hosting.Saving;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Documents;

/// <summary>What a save asks of the window. Whatever is about a tab brings it to the front.</summary>
internal interface ISaveDesk
{
    /// <summary>Ends the entry that is open, and waits for what was entered before. False when something of it was refused, which is shown.</summary>
    Task<bool> EndEntriesForSaveAsync(SheetsTab tab);

    /// <summary>Asks for a place and a name; null when the user does not want to save after all.</summary>
    Task<SavePick?> PickSavePathAsync(SheetsTab tab);

    /// <summary>Asks what to do when another program changed the file.</summary>
    Task<ChangedChoice> AskChangedAsync(SheetsTab tab);

    /// <summary>Tells why there is no new file, and ends when the user has read it.</summary>
    /// <param name="fileName">The name of the target.</param>
    Task ShowSaveFailureAsync(SheetsTab tab, string fileName, SaveFailure failure);

    /// <summary>The workbook is in its file.</summary>
    /// <param name="hasNewPath">Whether that is another file than before.</param>
    void Saved(SheetsTab tab, SaveReply reply, bool hasNewPath);
}

/// <summary>
/// Save and Save as of the open files: the questions around <see cref="SheetsTab.SaveAsync"/>. There is one save of a tab at a time; what the user enters meanwhile is made
/// behind it. UI thread only.
/// </summary>
internal sealed class SheetsSaveFlow(ISaveDesk desk, SheetsWorkspace workspace)
{
    // The files that Sheets opens. A target that ends in one of them gets the one of a workbook in its place; everything else belongs to the name.
    private static readonly string[] s_extensions = [".xlsx", ".xlsm", ".xls", ".xlsb", ".xltx", ".xltm", ".ods", ".csv", ".tsv", ".txt"];

    // Where the saves under another name that are under way write. The tab has its new path only when its save is over.
    private readonly Dictionary<SheetsTab, string> _targets = [];

    /// <summary>Saves the workbook in its file; one that has none gets a name first. True when everything that was entered before is in a file now.</summary>
    public Task<bool> SaveAsync(SheetsTab tab) => RunAsync(tab, isSaveAs: false);

    /// <summary>Saves the workbook under a name that the user chooses. That is its file from then on.</summary>
    public Task<bool> SaveAsAsync(SheetsTab tab) => RunAsync(tab, isSaveAs: true);

    private async Task<bool> RunAsync(SheetsTab tab, bool isSaveAs)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.IsSaving || tab.IsClosed)
        {
            return false;
        }

        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tab.FollowSave(over.Task);
        try
        {
            return await desk.EndEntriesForSaveAsync(tab) && !tab.IsClosed && await SaveCoreAsync(tab, isSaveAs);
        }
        catch (OperationCanceledException)
        {
            // The tab was closed. There is nobody to tell.
            return false;
        }
        finally
        {
            tab.FollowSave(Task.CompletedTask);
            over.SetResult();
        }
    }

    private async Task<bool> SaveCoreAsync(SheetsTab tab, bool isSaveAs)
    {
        if (isSaveAs || tab.NeedsName)
        {
            return await SaveUnderNameAsync(tab);
        }

        if (!tab.IsDirty)
        {
            // What was entered changed nothing.
            return true;
        }

        var path = tab.Path!;
        var reply = await WriteAsync(tab, path, isSaveAs: false, overwriteChanged: false);
        if (reply.Failure is { Problem: SaveProblem.OriginalChanged })
        {
            switch (await desk.AskChangedAsync(tab))
            {
                case ChangedChoice.Overwrite:
                    reply = await WriteAsync(tab, path, isSaveAs: false, overwriteChanged: true);
                    break;
                case ChangedChoice.SaveAs:
                    return await SaveUnderNameAsync(tab);
                default:
                    return false;
            }
        }

        if (reply.Failure is { } failure)
        {
            await desk.ShowSaveFailureAsync(tab, tab.Title, failure);
            return false;
        }

        desk.Saved(tab, reply, hasNewPath: false);
        return true;
    }

    // Asks again as long as it is the name that is wrong.
    private async Task<bool> SaveUnderNameAsync(SheetsTab tab)
    {
        if (tab.KeepsItsName)
        {
            // From the question about a changed file: the command is off.
            await desk.ShowSaveFailureAsync(tab, tab.Title, new SaveFailure(SaveProblem.NoWorkbook));
            return false;
        }

        while (await desk.PickSavePathAsync(tab) is { } pick && !tab.IsClosed)
        {
            // The dialog asked whether a file may be replaced for the name that it returned, not for another one.
            var path = WithExtension(pick.Path, tab.Extension);
            var mayReplace = pick.Existed && path == pick.Path;
            var reply = await WriteToTargetAsync(tab, path, mayReplace);
            if (reply.Failure is not { } failure)
            {
                desk.Saved(tab, reply, hasNewPath: true);
                return true;
            }

            await desk.ShowSaveFailureAsync(tab, Path.GetFileName(path), failure);
            if (failure.Problem is not (SaveProblem.OpenElsewhere or SaveProblem.TargetIsNoWorkbook or SaveProblem.TargetExists))
            {
                return false;
            }
        }

        return false;
    }

    private async Task<SaveReply> WriteToTargetAsync(SheetsTab tab, string path, bool mayReplace)
    {
        // The others are asked for first, and before anything is waited for: of two tabs with the same target only one can find it free.
        var isTaken = IsOpenElsewhereAsync(tab, path);
        _targets[tab] = path;
        try
        {
            return await isTaken
                ? new SaveReply(new SaveFailure(SaveProblem.OpenElsewhere), State: 0, NotCurrent: 0)
                : await WriteAsync(tab, path, isSaveAs: true, mayReplace);
        }
        finally
        {
            _targets.Remove(tab);
        }
    }

    private static async Task<SaveReply> WriteAsync(SheetsTab tab, string path, bool isSaveAs, bool overwriteChanged)
    {
        try
        {
            return await tab.SaveAsync(path, isSaveAs, overwriteChanged);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // The user has to learn that there is no new file, whatever happened.
            return new SaveReply(SaveProblems.Of(ex), State: 0, NotCurrent: 0);
        }
    }

    // Two tabs of one file would write over each other. Files are asked for off the UI thread: a dead network drive can stall.
    private Task<bool> IsOpenElsewhereAsync(SheetsTab tab, string path)
    {
        var others = workspace.Tabs.Where(t => !ReferenceEquals(t, tab)).Select(static t => t.Path).OfType<string>()
            .Concat(_targets.Where(target => !ReferenceEquals(target.Key, tab)).Select(static target => target.Value)).ToList();
        return others.Exists(other => PathRules.AreEqual(other, path)) ? Task.FromResult(true)
            : others.Count == 0 ? Task.FromResult(false)

            // An answer that cannot be had counts as the same file.
            : Task.Run(() => others.Exists(other => FileIdentity.AreSameFile(other, path) != false));
    }

    private static string WithExtension(string path, string wanted)
    {
        var found = Path.GetExtension(path);
        return string.Equals(found, wanted, StringComparison.OrdinalIgnoreCase) ? path
            : s_extensions.Contains(found, StringComparer.OrdinalIgnoreCase) ? Path.ChangeExtension(path, wanted)
            : path + wanted;
    }
}
